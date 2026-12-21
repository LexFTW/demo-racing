using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DemoRacing.Server;

/// <summary>The manager behind a request.</summary>
public sealed record Caller(string UserId, string FullName, string Email, string? Avatar = null);

/// <summary>
/// Checks a Supabase session token by asking Supabase Auth who it belongs to (<c>GET /auth/v1/user</c>),
/// so the server needs no signing keys. Answers are kept for a few minutes per token.
/// With <c>AUTH_DEV=1</c> (local runs only) the header <c>X-Dev-User</c> names the user instead.
/// </summary>
public sealed class SupabaseAuth
{
    private readonly HttpClient? _http;
    private readonly bool _dev;
    private readonly ConcurrentDictionary<string, (Caller Caller, DateTime Until)> _cache = new();

    public SupabaseAuth(string? supabaseUrl, string? anonKey, bool dev)
    {
        _dev = dev;
        if (!string.IsNullOrEmpty(supabaseUrl) && !string.IsNullOrEmpty(anonKey))
        {
            _http = new HttpClient { BaseAddress = new Uri(supabaseUrl.TrimEnd('/') + "/auth/v1/"), Timeout = TimeSpan.FromSeconds(10) };
            _http.DefaultRequestHeaders.Add("apikey", anonKey);
        }
    }

    public async Task<Caller?> Resolve(HttpContext ctx)
    {
        if (_dev && ctx.Request.Headers.TryGetValue("X-Dev-User", out var devUser) && !string.IsNullOrWhiteSpace(devUser))
            return new Caller(devUser!, devUser!, "");

        string? token = null;
        string auth = ctx.Request.Headers.Authorization.ToString();
        if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = auth[7..].Trim();
        else if (ctx.Request.Query.TryGetValue("access_token", out var q)) token = q;   // WebSocket clients
        if (string.IsNullOrEmpty(token) || _http == null) return null;

        if (_cache.TryGetValue(token, out var hit) && hit.Until > DateTime.UtcNow) return hit.Caller;

        using var req = new HttpRequestMessage(HttpMethod.Get, "user");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await _http.SendAsync(req);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        string id = root.GetProperty("id").GetString() ?? "";
        string email = root.TryGetProperty("email", out var e) ? e.GetString() ?? "" : "";
        string name = email;
        string? avatar = null;
        if (root.TryGetProperty("user_metadata", out var meta))
        {
            foreach (var k in new[] { "full_name", "name" })
                if (meta.TryGetProperty(k, out var n) && n.GetString() is { Length: > 0 } s) { name = s; break; }
            // The Google profile photo, for the other managers to see.
            foreach (var k in new[] { "avatar_url", "picture" })
                if (meta.TryGetProperty(k, out var a) && a.GetString() is { Length: > 0 } s && s.StartsWith("https://")) { avatar = s; break; }
        }
        var caller = new Caller(id, name, email, avatar);
        _cache[token] = (caller, DateTime.UtcNow.AddMinutes(5));
        if (_cache.Count > 5000)
            foreach (var old in _cache.Where(kv => kv.Value.Until < DateTime.UtcNow).ToList()) _cache.TryRemove(old.Key, out _);
        return caller;
    }
}
