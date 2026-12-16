using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>
/// Sign-in with Google through Supabase Auth (the same project as the web), for the online server.
///
/// The OAuth flow is PKCE with a loopback redirect, which works the same on a phone and on a desktop:
/// the game opens the browser at Supabase's <c>/authorize</c> (Google), listens on
/// <c>http://127.0.0.1:43823/auth/callback</c>, and Supabase sends the browser back there with a one-time
/// code that the game swaps for the session (<c>/token?grant_type=pkce</c>). The session (access and
/// refresh token) is kept by the game, and the access token is refreshed when it's about to expire.
/// Supabase only redirects to allowed URLs: <c>http://127.0.0.1:43823/**</c> must be in Authentication →
/// URL Configuration → Redirect URLs.
/// </summary>
public sealed class SupabaseAuthService : IAuthService
{
    public const int CallbackPort = 43823;
    public static string RedirectUrl => $"http://127.0.0.1:{CallbackPort}/auth/callback";

    private sealed class Session
    {
        public string AccessToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public long ExpiresAt { get; set; }   // unix seconds
        public UserSession User { get; set; } = new();
    }

    private readonly string _url;
    private readonly HttpClient _http;
    private readonly Action<string> _openBrowser;
    private readonly Action<string?> _save;
    private Session? _session;
    private readonly object _refreshLock = new();

    /// <param name="supabaseUrl">https://&lt;project&gt;.supabase.co</param>
    /// <param name="publishableKey">The project's public (publishable / anon) key.</param>
    /// <param name="openBrowser">Opens a URL in the system browser (OS.ShellOpen in the game).</param>
    /// <param name="savedSession">The session JSON saved last time, if any.</param>
    /// <param name="saveSession">Keeps the session JSON (null = forget it).</param>
    public SupabaseAuthService(string supabaseUrl, string publishableKey, Action<string> openBrowser,
        string? savedSession, Action<string?> saveSession)
    {
        _url = supabaseUrl.TrimEnd('/');
        _openBrowser = openBrowser;
        _save = saveSession;
        _http = new HttpClient { BaseAddress = new Uri(_url + "/auth/v1/"), Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.Add("apikey", publishableKey);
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
    /// Opens Google in the browser and waits (up to five minutes) for Supabase to send it back to the
    /// game with the sign-in code.
    /// </summary>
    public async Task<ApiResult<UserSession>> SignInWithGoogle(CancellationToken ct = default)
    {
        string verifier = RandomUrlSafe(48);
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        TcpListener listener;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, CallbackPort);
            listener.Start();
        }
        catch (SocketException)
        {
            return ApiResult<UserSession>.Fail("AuthBusy", "Ya hay un inicio de sesión abierto. Termínalo en el navegador o reinicia el juego.");
        }

        try
        {
            string authorize = $"{_url}/auth/v1/authorize?provider=google" +
                               $"&redirect_to={Uri.EscapeDataString(RedirectUrl)}" +
                               $"&code_challenge={challenge}&code_challenge_method=s256";
            _openBrowser(authorize);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            var (code, error) = await WaitForCallback(listener, timeout.Token).ConfigureAwait(false);
            if (code == null)
                return ApiResult<UserSession>.Fail("AuthCancelled", error ?? "No se completó el inicio de sesión");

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
            return ApiResult<UserSession>.Fail("AuthTimeout", "Se acabó el tiempo para iniciar sesión");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException)
        {
            return ApiResult<UserSession>.Fail("AuthFailed", "No se pudo conectar con el servidor de inicio de sesión");
        }
        finally
        {
            listener.Stop();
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

    /// <summary>
    /// Serves the loopback redirect: answers every request with a short page and returns the code (or the
    /// error) from the first one on /auth/callback.
    /// </summary>
    private static async Task<(string? Code, string? Error)> WaitForCallback(TcpListener listener, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            using var stream = client.GetStream();
            var buffer = new byte[8192];
            int n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            string request = Encoding.ASCII.GetString(buffer, 0, n);
            string line = request.Split("\r\n", 2)[0];                 // GET /auth/callback?code=... HTTP/1.1
            string[] parts = line.Split(' ');
            string target = parts.Length > 1 ? parts[1] : "/";
            bool callback = target.StartsWith("/auth/callback", StringComparison.Ordinal);

            string? code = null, error = null;
            if (callback)
            {
                var q = Query(target);
                code = q("code");
                error = q("error_description") ?? q("error");
            }
            string page = !callback ? "" : code != null
                ? Page("Sesión iniciada", "Ya puedes volver al juego.")
                : Page("No se pudo iniciar sesión", WebUtility.HtmlEncode(error ?? "Vuelve al juego e inténtalo otra vez."));
            byte[] body = Encoding.UTF8.GetBytes(page);
            string head = $"HTTP/1.1 {(callback ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\n" +
                          $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
            if (callback) return (code, code == null ? error ?? "Inicio de sesión cancelado" : null);
        }
    }

    private static Func<string, string?> Query(string target)
    {
        int i = target.IndexOf('?');
        string qs = i < 0 ? "" : target[(i + 1)..];
        return key =>
        {
            foreach (var pair in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                string k = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
                if (k == key) return Uri.UnescapeDataString((eq < 0 ? "" : pair[(eq + 1)..]).Replace('+', ' '));
            }
            return null;
        };
    }

    private static string Page(string title, string text) =>
        "<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
        $"<title>{title}</title></head><body style=\"font-family:sans-serif;background:#15151e;color:#fff;display:flex;" +
        "align-items:center;justify-content:center;height:100vh;margin:0;text-align:center\">" +
        $"<div><h1 style=\"font-size:28px\">{title}</h1><p style=\"font-size:18px;color:#bbb\">{text}</p></div></body></html>";

    private static string RandomUrlSafe(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
