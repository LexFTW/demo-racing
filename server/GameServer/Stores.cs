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

/// <summary>
/// The rules as they are in Supabase: <c>reglamentos</c> (the regulations), <c>normas</c> (what a season can vote) and
/// <c>reglamento_presion</c> (what makes the FIA change the regulation), the active rows of each. Read every five
/// minutes, so they can be retouched by hand without a release. A row that makes no sense is left out and logged.
/// </summary>
public sealed class RulebookSource
{
    private readonly HttpClient _http;
    /// <summary>The problems told last time: each is logged once, not every five minutes.</summary>
    private HashSet<string> _told = new();

    public RulebookSource(string supabaseUrl, string serviceKey)
    {
        _http = new HttpClient { BaseAddress = new Uri(supabaseUrl.TrimEnd('/') + "/rest/v1/"), Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.Add("apikey", serviceKey);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", serviceKey);
    }

    /// <summary>The rulebook (null when it can't be read: the server keeps the one it has) and what is wrong in the tables.</summary>
    public async Task<(Rulebook? Book, List<string> Problems)> Load()
    {
        var problems = new List<string>();
        Rulebook? book = null;
        try
        {
            async Task<string> Rows(string table)
            {
                var res = await _http.GetAsync($"{table}?activo=eq.true&select=*&order=orden.asc,id.asc");
                res.EnsureSuccessStatusCode();
                return await res.Content.ReadAsStringAsync();
            }
            book = RulebookRows.Read(await Rows("reglamentos"), await Rows("normas"), await Rows("reglamento_presion"), problems);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { problems.Add($"could not be read ({e.Message})"); }
        var fresh = problems.Where(p => !_told.Contains(p)).ToList();
        _told = problems.ToHashSet();
        return (book, fresh);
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

/// <summary>
/// The real staff of the grid as kept in Supabase (<c>public.staff_members</c>): the game's catalog takes the
/// active rows (invented members still fill the market), read at start and every five minutes, so a change
/// there reaches the leagues without a release. The admin endpoints write through here too.
/// </summary>
public sealed class StaffSource
{
    private readonly HttpClient _http;

    public StaffSource(string supabaseUrl, string serviceKey)
    {
        _http = new HttpClient { BaseAddress = new Uri(supabaseUrl.TrimEnd('/') + "/rest/v1/"), Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.Add("apikey", serviceKey);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", serviceKey);
    }

    private static readonly JsonSerializerOptions Snake = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <summary>A row of staff_members as the API shows and takes it.</summary>
    public sealed class Row
    {
        public string? Id { get; set; }
        /// <summary>The id the leagues use (staff-…): keep it when editing someone; new rows get one from their id.</summary>
        public string? CatalogId { get; set; }
        public Identity Identity { get; set; } = new();
        public string Role { get; set; } = StaffRole.RaceEngineer;
        public Dictionary<string, int> BaseStats { get; set; } = new();
        public Dictionary<string, int> PotentialBaseStats { get; set; } = new();
        public List<string> Specialties { get; set; } = new();
        public bool Active { get; set; } = true;
        public int Sort { get; set; }
        public string? Notes { get; set; }
        /// <summary>Only on writes: with no stats given, they are made around this rating (like the game does).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int? Overall { get; set; }
    }

    /// <summary>The identity JSON keeps the game's camelCase keys (like the drivers table), not snake_case.</summary>
    public sealed class Identity
    {
        [System.Text.Json.Serialization.JsonPropertyName("firstName")] public string FirstName { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("lastName")] public string LastName { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("country")] public Country Country { get; set; } = new();
        [System.Text.Json.Serialization.JsonPropertyName("dateOfBirth")] public string DateOfBirth { get; set; } = "";
    }

    /// <summary>A row as a catalog member (its stats made from Overall if it has none).</summary>
    public static StaffMemberResponse ToMember(Row r)
    {
        var m = new StaffMemberResponse
        {
            Id = r.CatalogId ?? $"staff-db-{r.Id}",
            FirstName = r.Identity.FirstName, LastName = r.Identity.LastName, Country = r.Identity.Country,
            DateOfBirth = r.Identity.DateOfBirth, Role = r.Role,
            BaseStats = r.BaseStats, PotentialBaseStats = r.PotentialBaseStats.Count > 0 ? r.PotentialBaseStats : new Dictionary<string, int>(r.BaseStats),
            Specialties = r.Role == StaffRole.DepartmentChief ? r.Specialties : new List<string>(),
            Real = true,
        };
        return m;
    }

    /// <summary>Fills the stats of a row written without them, around its rating (the game's own rule).</summary>
    public static void CompleteStats(Row r)
    {
        if (r.BaseStats.Count > 0 || r.Overall is not { } ovr) return;
        int born = int.TryParse(r.Identity.DateOfBirth.Split('-')[0], out var y) ? y : 1980;
        var gen = LocalGameApi.RealMember(r.Role, 0, new StaffRoster.Person(r.Identity.FirstName, r.Identity.LastName, r.Identity.Country.Code, born, ovr, r.Specialties.ToArray()));
        r.BaseStats = gen.BaseStats;
        r.PotentialBaseStats = gen.PotentialBaseStats;
    }

    public async Task<List<Row>?> All(bool activeOnly)
    {
        try
        {
            var res = await _http.GetAsync($"staff_members?select=id,catalog_id,identity,role,base_stats,potential_base_stats,specialties,active,sort,notes{(activeOnly ? "&active=eq.true" : "")}&order=sort.asc");
            if (!res.IsSuccessStatusCode) return null;
            return JsonSerializer.Deserialize<List<Row>>(await res.Content.ReadAsStringAsync(), Snake);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    /// <summary>The active rows as catalog members; null when they can't be read (the server keeps what it has).</summary>
    public async Task<List<StaffMemberResponse>?> Load()
    {
        var rows = await All(true);
        // Rows that didn't read right (no name) are not trusted: the server keeps the list it has.
        if (rows == null || rows.Any(r => string.IsNullOrWhiteSpace(r.Identity.LastName) || r.BaseStats.Count == 0)) return null;
        return rows.Select(ToMember).ToList();
    }

    private async Task<(Row? Row, string? Error)> Send(HttpMethod method, string path, Row? body)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Add("Prefer", "return=representation");
        if (body != null)
        {
            var json = JsonSerializer.SerializeToNode(body, Snake)!.AsObject();
            json.Remove("id"); json.Remove("overall");
            req.Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json");
        }
        try
        {
            var res = await _http.SendAsync(req);
            string text = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) return (null, text);
            var rows = JsonSerializer.Deserialize<List<Row>>(text, Snake);
            return (rows?.FirstOrDefault(), null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return (null, e.Message); }
    }

    public Task<(Row? Row, string? Error)> Create(Row r) => Send(HttpMethod.Post, "staff_members", r);
    public Task<(Row? Row, string? Error)> Update(string id, Row r) => Send(HttpMethod.Patch, $"staff_members?id=eq.{Uri.EscapeDataString(id)}", r);
    public Task<(Row? Row, string? Error)> Delete(string id) => Send(HttpMethod.Delete, $"staff_members?id=eq.{Uri.EscapeDataString(id)}", null);
}
