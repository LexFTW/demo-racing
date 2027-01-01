using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DemoRacing.Online;

namespace DemoRacing.Server;

/// <summary>
/// Sends the phone notifications through Firebase Cloud Messaging (HTTP v1), without packages. Two
/// environment variables, both files from the Firebase console pasted whole:
///   FIREBASE_SERVICE_ACCOUNT   the service account's private key (secret: it can send to every phone)
///   FIREBASE_CONFIG            the Android app's google-services.json (identifiers the app asks for)
/// Without them there are no notifications and everything else works the same.
/// </summary>
public sealed class FirebasePush
{
    public const string Package = "com.sailex.demoracing";

    private sealed record Account(string Project, string Email, string TokenUri, RSA Key);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly Account? _account;
    private readonly string _base;
    private readonly ILogger _log;
    private readonly SemaphoreSlim _signIn = new(1, 1);
    private (string Token, DateTime Until) _access;

    /// <summary>What the app needs to ask Firebase for its token; null = notifications not set up.</summary>
    public PushConfigResponse? Config { get; }
    public bool Ready => _account != null && Config != null;

    public FirebasePush(string? serviceAccount, string? googleServices, string? baseUrl, ILogger log)
    {
        _log = log;
        _base = (baseUrl ?? "https://fcm.googleapis.com").TrimEnd('/');
        try { _account = serviceAccount == null ? null : ReadAccount(serviceAccount); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or ArgumentException or CryptographicException or InvalidOperationException)
        { log.LogWarning("Push: FIREBASE_SERVICE_ACCOUNT can't be read ({Error})", e.GetType().Name); }
        try { Config = googleServices == null ? null : ReadConfig(googleServices); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        { log.LogWarning("Push: FIREBASE_CONFIG can't be read ({Error})", e.GetType().Name); }
        if (googleServices != null && Config == null) log.LogWarning("Push: FIREBASE_CONFIG has no Android app {Package}", Package);
        if (Ready && _account!.Project != Config!.ProjectId) log.LogWarning("Push: the two Firebase files are of different projects");
        log.LogInformation("Push: {State}", Ready ? $"ready, Firebase project {Config!.ProjectId}" : "off (Firebase is not set up)");
    }

    private static Account ReadAccount(string json)
    {
        using var doc = JsonDocument.Parse(json);
        string S(string k) => doc.RootElement.GetProperty(k).GetString() ?? throw new JsonException(k);
        var key = RSA.Create();
        key.ImportFromPem(S("private_key"));
        return new Account(S("project_id"), S("client_email"), S("token_uri"), key);
    }

    private static PushConfigResponse? ReadConfig(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var project = doc.RootElement.GetProperty("project_info");
        foreach (var client in doc.RootElement.GetProperty("client").EnumerateArray())
        {
            var info = client.GetProperty("client_info");
            if (info.GetProperty("android_client_info").GetProperty("package_name").GetString() != Package) continue;
            return new PushConfigResponse
            {
                ProjectId = project.GetProperty("project_id").GetString() ?? "", SenderId = project.GetProperty("project_number").GetString() ?? "",
                AppId = info.GetProperty("mobilesdk_app_id").GetString() ?? "", ApiKey = client.GetProperty("api_key")[0].GetProperty("current_key").GetString() ?? "",
            };
        }
        return null;
    }

    private static string Url64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>An access token for the service account (signed JWT for OAuth), kept until shortly before it expires.</summary>
    private async Task<string> Access(CancellationToken ct)
    {
        await _signIn.WaitAsync(ct);
        try
        {
            if (_access.Until > DateTime.UtcNow) return _access.Token;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string head = Url64(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
            string claims = Url64(JsonSerializer.SerializeToUtf8Bytes(new { iss = _account!.Email, scope = "https://www.googleapis.com/auth/firebase.messaging", aud = _account.TokenUri, iat = now, exp = now + 3600 }));
            string signature = Url64(_account.Key.SignData(Encoding.ASCII.GetBytes($"{head}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            using var res = await _http.PostAsync(_account.TokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = $"{head}.{claims}.{signature}",
            }), ct);
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            _access = (doc.RootElement.GetProperty("access_token").GetString()!, DateTime.UtcNow.AddSeconds(doc.RootElement.GetProperty("expires_in").GetInt32() - 120));
            return _access.Token;
        }
        finally { _signIn.Release(); }
    }

    public enum Outcome { Sent, Gone, Failed }

    /// <summary>
    /// One phone. Everything goes as data, and the app builds the notification: that way it keeps quiet while
    /// the manager is playing, and a tap knows which league to open.
    /// </summary>
    public async Task<Outcome> Send(string token, LocalGameApi.OutgoingPush push, bool test, TimeSpan life, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            message = new
            {
                token,
                data = new Dictionary<string, string>
                {
                    ["title"] = push.Title, ["body"] = push.Body, ["league"] = push.LeagueId, ["link"] = push.Link ?? "", ["kind"] = push.Kind, ["tag"] = push.Tag, ["test"] = test ? "1" : "",
                },
                android = new { priority = "HIGH", ttl = $"{(int)Math.Clamp(life.TotalSeconds, 60, 86400)}s" },
            },
        });
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{_base}/v1/projects/{_account!.Project}/messages:send") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await Access(ct));
                using var res = await _http.SendAsync(req, ct);
                if (res.IsSuccessStatusCode) return Outcome.Sent;
                string error = await res.Content.ReadAsStringAsync(ct);
                // The game is no longer on that phone, or the token was never one of this project's.
                if (error.Contains("UNREGISTERED") || error.Contains("SENDER_ID_MISMATCH") || (int)res.StatusCode == 400 && error.Contains("registration token")) return Outcome.Gone;
                if ((int)res.StatusCode == 401) _access = default;
                bool again = (int)res.StatusCode is 401 or 429 or >= 500;
                if (!again || attempt == 3)
                {
                    _log.LogWarning("Push: Firebase answered {Status}: {Error}", (int)res.StatusCode, error.Length > 300 ? error[..300] : error);
                    return Outcome.Failed;
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                if (attempt == 3) { _log.LogWarning("Push: no answer from Google ({Error})", e.Message); return Outcome.Failed; }
            }
            await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
        }
    }

    /// <summary>Sends what the leagues have queued, and forgets the phones that no longer have the game.</summary>
    public async Task SendAll(GameHost host, IReadOnlyList<LocalGameApi.OutgoingPush> pushes, bool test, CancellationToken ct)
    {
        if (!Ready || pushes.Count == 0) return;
        var gone = new List<string>();
        int sent = 0, failed = 0;
        foreach (var p in pushes)
        {
            // Its time limit is on the league's clock.
            var life = p.Until is { } until ? until - host.Api.Clock() : TimeSpan.FromHours(12);
            foreach (string token in p.Tokens)
                switch (await Send(token, p, test, life, ct))
                {
                    case Outcome.Sent: sent++; break;
                    case Outcome.Gone: gone.Add(token); break;
                    default: failed++; break;
                }
        }
        if (gone.Count > 0) await host.Run(() => { host.Api.ForgetDevices(gone); return Task.FromResult(0); });
        _log.LogInformation("Push: {Sent} sent, {Failed} failed, {Gone} phones gone", sent, failed, gone.Count);
    }
}

/// <summary>Every 20 seconds: the notifications due go out.</summary>
public sealed class PushLoop : BackgroundService
{
    private readonly GameHost _host;
    private readonly FirebasePush _push;
    private readonly ILogger<PushLoop> _log;
    public PushLoop(GameHost host, FirebasePush push, ILogger<PushLoop> log) { _host = host; _push = push; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!_push.Ready) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        while (await timer.WaitForNextTickAsync(ct))
            try { await _push.SendAll(_host, await _host.Run(() => Task.FromResult(_host.Api.TakePushes())), false, ct); }
            catch (Exception e) when (!ct.IsCancellationRequested) { _log.LogError(e, "Sending notifications failed"); }
    }
}
