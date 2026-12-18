using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DemoRacing.Online;

namespace DemoRacing.Server;

/// <summary>
/// The league state as one JSON document (the same one the phone keeps in <c>user://league_server.json</c>),
/// stored in the Supabase table <c>public.game_server_state</c> through PostgREST with the service key.
/// The table has RLS on and no policies, so only this server can read or write it.
/// Saves are written behind: a request only hands over the new state and returns (it used to wait for
/// Supabase while holding the game lock); a writer sends the latest one, at most every half second.
/// </summary>
public sealed class SupabaseStore : ILocalStore
{
    private readonly HttpClient _http;
    private readonly string _key;
    private readonly object _sync = new();
    private string? _pending;
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly SemaphoreSlim _writing = new(1, 1);

    public SupabaseStore(string supabaseUrl, string serviceKey, string key = "main")
    {
        _key = key;
        _http = new HttpClient { BaseAddress = new Uri(supabaseUrl.TrimEnd('/') + "/rest/v1/"), Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.Add("apikey", serviceKey);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", serviceKey);
    }

    public string? Load()
    {
        var res = _http.GetAsync($"game_server_state?id=eq.{Uri.EscapeDataString(_key)}&select=state").GetAwaiter().GetResult();
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        if (doc.RootElement.GetArrayLength() == 0) return null;
        var state = doc.RootElement[0].GetProperty("state");
        return state.ValueKind == JsonValueKind.Null ? null : state.GetRawText();
    }

    public void Save(string json)
    {
        lock (_sync) _pending = json;
        if (_signal.CurrentCount == 0) try { _signal.Release(); } catch (SemaphoreFullException) { }
    }

    /// <summary>The writer: sends the newest state; a failed write is retried unless a newer one came in.</summary>
    public async Task RunWriter(CancellationToken stop, Action<Exception>? onError = null)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await _signal.WaitAsync(stop); } catch (OperationCanceledException) { break; }
            try { Flush(); }
            catch (Exception e)
            {
                onError?.Invoke(e);
                try { await Task.Delay(2000, stop); } catch (OperationCanceledException) { break; }
            }
            try { await Task.Delay(500, stop); } catch (OperationCanceledException) { break; }
        }
        try { Flush(); } catch (Exception e) { onError?.Invoke(e); }
    }

    /// <summary>Writes the pending state now (on shutdown too).</summary>
    public void Flush()
    {
        _writing.Wait();
        try
        {
            string? json;
            lock (_sync) { json = _pending; _pending = null; }
            if (json == null) return;
            try { Write(json); }
            catch
            {
                lock (_sync) _pending ??= json;
                if (_signal.CurrentCount == 0) try { _signal.Release(); } catch (SemaphoreFullException) { }
                throw;
            }
        }
        finally { _writing.Release(); }
    }

    private void Write(string json)
    {
        string body = $"{{\"id\":{JsonSerializer.Serialize(_key)},\"state\":{json},\"updated_at\":\"{DateTime.UtcNow:O}\"}}";
        using var req = new HttpRequestMessage(HttpMethod.Post, "game_server_state")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
        var res = _http.SendAsync(req).GetAwaiter().GetResult();
        res.EnsureSuccessStatusCode();
    }
}

/// <summary>
/// The team-message templates as they are in Supabase (<c>public.team_event_templates</c>, enabled rows),
/// so new messages or tweaks reach the leagues without a release. Null when they can't be read (the
/// server then keeps the ones it has).
/// </summary>
public sealed class TemplateSource
{
    private readonly HttpClient _http;

    public TemplateSource(string supabaseUrl, string serviceKey)
    {
        _http = new HttpClient { BaseAddress = new Uri(supabaseUrl.TrimEnd('/') + "/rest/v1/"), Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.Add("apikey", serviceKey);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", serviceKey);
    }

    public async Task<List<EventTemplate>?> Load()
    {
        try
        {
            var res = await _http.GetAsync("team_event_templates?enabled=eq.true&select=id,kind,sender,trigger,weight,cooldown,subject,body,options,enabled");
            if (!res.IsSuccessStatusCode) return null;
            var list = EventTemplates.Parse(await res.Content.ReadAsStringAsync());
            return list.Where(t => t.Options.Count > 0).ToList();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }
}

/// <summary>Development store: a file next to the server.</summary>
public sealed class FileStore : ILocalStore
{
    private readonly string _path;
    public FileStore(string path) => _path = path;
    public string? Load() => File.Exists(_path) ? File.ReadAllText(_path) : null;
    public void Save(string json)
    {
        File.WriteAllText(_path + ".tmp", json);
        File.Move(_path + ".tmp", _path, true);
    }
}
