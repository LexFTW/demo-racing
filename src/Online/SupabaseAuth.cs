using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>
/// Sign-in with Google through Supabase Auth (the same project as the web), for the online server.
///
/// The OAuth flow is PKCE, with the game server relaying the code (see the server's <c>AuthRelay</c>):
/// the game makes a random state and a PKCE challenge, opens <c>{server}/auth/start</c> in the browser
/// (which goes on to Google through Supabase and comes back to <c>{server}/auth/callback</c>), and polls
/// <c>{server}/auth/poll</c> until the code is there. Then it swaps the code for the session itself
/// (<c>/token?grant_type=pkce</c>, with the verifier only the game knows). It works even when the phone
/// freezes the game while the browser is open: polling resumes when the manager comes back.
/// The session (access and refresh token) is kept by the game and refreshed before it expires.
/// </summary>
public sealed class SupabaseAuthService : IAuthService
{
    private sealed class Session
    {
        public string AccessToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public long ExpiresAt { get; set; }   // unix seconds
        public UserSession User { get; set; } = new();
    }

    private readonly string _url;
    private readonly string _serverUrl;
    private readonly HttpClient _http;
    private readonly HttpClient _server;
    private readonly Action<string> _openBrowser;
    private readonly Action<string?> _save;
    private Session? _session;
    private readonly object _refreshLock = new();

    /// <param name="supabaseUrl">https://&lt;project&gt;.supabase.co</param>
    /// <param name="publishableKey">The project's public (publishable / anon) key.</param>
    /// <param name="serverUrl">The game server (it relays the sign-in code).</param>
    /// <param name="openBrowser">Opens a URL in the system browser (OS.ShellOpen in the game).</param>
    /// <param name="savedSession">The session JSON saved last time, if any.</param>
    /// <param name="saveSession">Keeps the session JSON (null = forget it).</param>
    public SupabaseAuthService(string supabaseUrl, string publishableKey, string serverUrl, Action<string> openBrowser,
        string? savedSession, Action<string?> saveSession)
    {
        _url = supabaseUrl.TrimEnd('/');
        _openBrowser = openBrowser;
        _save = saveSession;
        _http = new HttpClient { BaseAddress = new Uri(_url + "/auth/v1/"), Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.Add("apikey", publishableKey);
        _serverUrl = serverUrl.TrimEnd('/');
        _server = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        if (!string.IsNullOrEmpty(savedSession))
        {
            try { _session = JsonSerializer.Deserialize<Session>(savedSession, Json.Options); }
            catch (JsonException) { _session = null; }
        }
    }

    public UserSession? Current => _session?.User;

    /// <summary>Online there are no local names: sign in with Google.</summary>
    public Task<ApiResult<UserSession>> SignIn(string displayName) =>
        Task.FromResult(ApiResult<UserSession>.Fail("Unsupported", "Entra con tu cuenta de Google"));

    /// <summary>
    /// Opens Google in the browser and waits (up to ten minutes) for the code to reach the game server.
    /// </summary>
    public async Task<ApiResult<UserSession>> SignInWithGoogle(CancellationToken ct = default)
    {
        string state = RandomUrlSafe(32);
        string verifier = RandomUrlSafe(48);
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        try
        {
            _openBrowser($"{_serverUrl}/auth/start?state={state}&challenge={challenge}");

            var until = DateTime.UtcNow.AddMinutes(10);
            string? code = null;
            while (code == null)
            {
                if (DateTime.UtcNow > until) return ApiResult<UserSession>.Fail("AuthTimeout", "Se acabó el tiempo para iniciar sesión");
                await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                try
                {
                    using var poll = await _server.GetAsync($"{_serverUrl}/auth/poll?state={state}", ct).ConfigureAwait(false);
                    if (poll.StatusCode != HttpStatusCode.OK) continue;   // 202: not yet
                    using var doc = JsonDocument.Parse(await poll.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                    if (doc.RootElement.TryGetProperty("error", out var err))
                        return ApiResult<UserSession>.Fail("AuthCancelled", err.GetString() ?? "Inicio de sesión cancelado");
                    code = doc.RootElement.GetProperty("code").GetString();
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
            }

            var body = JsonSerializer.Serialize(new { auth_code = code, code_verifier = verifier });
            using var res = await _http.PostAsync("token?grant_type=pkce", new StringContent(body, Encoding.UTF8, "application/json"), ct).ConfigureAwait(false);
            string text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return ApiResult<UserSession>.Fail("AuthFailed", "Supabase no aceptó el inicio de sesión", (int)res.StatusCode);
            _session = ParseSession(text);
            _save(JsonSerializer.Serialize(_session, Json.Options));
            return ApiResult<UserSession>.Ok(_session.User);
        }
        catch (OperationCanceledException)
        {
            return ApiResult<UserSession>.Fail("AuthCancelled", "Inicio de sesión cancelado");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException or KeyNotFoundException)
        {
            return ApiResult<UserSession>.Fail("AuthFailed", "No se pudo conectar con el servidor de inicio de sesión");
        }
    }

    /// <summary>A random nonce for a native sign-in: the raw one for Supabase and its SHA-256 (hex) for Google.</summary>
    public static (string Raw, string Hashed) NewNonce()
    {
        string raw = RandomUrlSafe(32);
        return (raw, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant());
    }

    /// <summary>
    /// Signs in with a Google ID token from the phone's own account picker (Android Credential Manager),
    /// with the raw nonce whose hash was given to Google.
    /// </summary>
    public async Task<ApiResult<UserSession>> SignInWithIdToken(string idToken, string rawNonce)
    {
        try
        {
            var body = JsonSerializer.Serialize(new { provider = "google", id_token = idToken, nonce = rawNonce });
            using var res = await _http.PostAsync("token?grant_type=id_token", new StringContent(body, Encoding.UTF8, "application/json")).ConfigureAwait(false);
            string text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return ApiResult<UserSession>.Fail("AuthFailed", "Supabase no aceptó la cuenta de Google", (int)res.StatusCode);
            _session = ParseSession(text);
            _save(JsonSerializer.Serialize(_session, Json.Options));
            return ApiResult<UserSession>.Ok(_session.User);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            return ApiResult<UserSession>.Fail("AuthFailed", "No se pudo conectar con el servidor de inicio de sesión");
        }
    }

    /// <summary>
    /// The access token for the game server, refreshed first when it expires within a minute.
    /// Null when signed out or the session can no longer be refreshed.
    /// </summary>
    public string? AccessToken()
    {
        var s = _session;
        if (s == null) return null;
        if (s.ExpiresAt - DateTimeOffset.UtcNow.ToUnixTimeSeconds() > 60) return s.AccessToken;
        lock (_refreshLock)
        {
            if (_session != s) return _session?.AccessToken;   // someone else refreshed it
            try
            {
                var fresh = Task.Run(() => Refresh(s.RefreshToken)).GetAwaiter().GetResult();
                if (fresh == null) return null;
                fresh.User = MergeUser(fresh.User, s.User);
                _session = fresh;
                _save(JsonSerializer.Serialize(fresh, Json.Options));
                return fresh.AccessToken;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
            {
                return s.AccessToken;   // offline: the server will say if it's no longer valid
            }
        }
    }

    public void SignOut()
    {
        var s = _session;
        _session = null;
        _save(null);
        if (s == null) return;
        // Best effort: end the session on Supabase too.
        _ = Task.Run(async () =>
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "logout");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AccessToken);
                await _http.SendAsync(req).ConfigureAwait(false);
            }
            catch (Exception) { }
        });
    }

    // ---------- Internals ----------

    private async Task<Session?> Refresh(string refreshToken)
    {
        var body = JsonSerializer.Serialize(new { refresh_token = refreshToken });
        using var res = await _http.PostAsync("token?grant_type=refresh_token", new StringContent(body, Encoding.UTF8, "application/json")).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return null;
        return ParseSession(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    private static Session ParseSession(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        long expiresAt = r.TryGetProperty("expires_at", out var ea) && ea.ValueKind == JsonValueKind.Number
            ? ea.GetInt64()
            : DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (r.TryGetProperty("expires_in", out var ei) ? ei.GetInt64() : 3600);
        var user = new UserSession();
        if (r.TryGetProperty("user", out var u))
        {
            user.UserId = u.GetProperty("id").GetString() ?? "";
            user.Email = u.TryGetProperty("email", out var e) ? e.GetString() ?? "" : "";
            user.FullName = user.Email;
            if (u.TryGetProperty("user_metadata", out var m))
            {
                foreach (var k in new[] { "full_name", "name" })
                    if (m.TryGetProperty(k, out var n) && n.GetString() is { Length: > 0 } s) { user.FullName = s; break; }
                foreach (var k in new[] { "avatar_url", "picture" })
                    if (m.TryGetProperty(k, out var a) && a.GetString() is { Length: > 0 } s) { user.Avatar = s; break; }
            }
        }
        return new Session
        {
            AccessToken = r.GetProperty("access_token").GetString() ?? "",
            RefreshToken = r.GetProperty("refresh_token").GetString() ?? "",
            ExpiresAt = expiresAt,
            User = user,
        };
    }

    private static UserSession MergeUser(UserSession fresh, UserSession old) =>
        string.IsNullOrEmpty(fresh.UserId) ? old : fresh;

    private static string RandomUrlSafe(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
