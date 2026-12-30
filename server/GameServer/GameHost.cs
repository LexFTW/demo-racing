using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DemoRacing.Online;

namespace DemoRacing.Server;

/// <summary>
/// The one game server: <see cref="LocalGameApi"/> (the rules the phone already runs) behind a lock, since
/// it keeps all leagues in memory and is not thread-safe. Its realtime messages go out to the league's
/// WebSocket clients.
/// </summary>
public sealed class GameHost
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LocalGameApi Api { get; }

    public GameHost(ILocalStore store, TimeZoneInfo zone)
    {
        Api = new LocalGameApi(store)
        {
            // One real day is one league day, in the league's time zone (Spain for now).
            Clock = () => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone),
            // Grands Prix live at their hour, with the lobby before; test leagues unless TEST_LEAGUES=0.
            Online = true,
            AllowTestLeagues = Environment.GetEnvironmentVariable("TEST_LEAGUES") != "0",
        };
        Api.Published += (leagueId, msg) => _ = Broadcast(leagueId, msg);
    }

    /// <summary>Runs a call alone (the rules mutate shared state).</summary>
    public async Task<T> Run<T>(Func<Task<T>> call)
    {
        await _gate.WaitAsync();
        try { return await call(); }
        finally { _gate.Release(); }
    }

    /// <summary>True when the user manages that team of that league.</summary>
    public async Task<bool> Owns(string userId, string leagueId, string leagueTeamId)
    {
        var teams = await Api.GetLeagueTeams(leagueId);
        return teams.IsSuccess && teams.Value!.Any(t => t.Id == leagueTeamId && t.AssignedPlayerId == userId);
    }

    // ---------- Realtime: /ws/leagues/{id} ----------

    /// <summary>A connected phone: its socket and what is waiting to be sent to it, in order (one send at a time).</summary>
    private sealed class Client
    {
        public required WebSocket Socket;
        public readonly System.Threading.Channels.Channel<byte[]> Out =
            System.Threading.Channels.Channel.CreateBounded<byte[]>(new System.Threading.Channels.BoundedChannelOptions(48)
            {
                // A phone that can't keep up loses the oldest frames, not the server's memory.
                FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            });
    }

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Client>> _clients = new();

    public async Task Serve(string leagueId, WebSocket socket, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var client = new Client { Socket = socket };
        var room = _clients.GetOrAdd(leagueId, _ => new());
        room[id] = client;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sender = Send(client, stop.Token);
        var buffer = new byte[1024];
        try
        {
            // Clients only listen; anything they send is ignored until the socket closes.
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var r = await socket.ReceiveAsync(buffer, ct);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { }
        finally
        {
            room.TryRemove(id, out _);
            stop.Cancel();
            try { await sender; } catch (OperationCanceledException) { }
            if (socket.State == WebSocketState.Open)
                try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch (WebSocketException) { }
        }
    }

    private static async Task Send(Client client, CancellationToken ct)
    {
        try
        {
            await foreach (var bytes in client.Out.Reader.ReadAllAsync(ct))
            {
                if (client.Socket.State != WebSocketState.Open) return;
                await client.Socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or InvalidOperationException) { }
    }

    private Task Broadcast(string leagueId, RealtimeMessage msg)
    {
        if (!_clients.TryGetValue(leagueId, out var room) || room.IsEmpty) return Task.CompletedTask;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg, Json.Options));
        foreach (var (_, c) in room) c.Out.Writer.TryWrite(bytes);
        return Task.CompletedTask;
    }
}

/// <summary>
/// The league clock online: every minute each league is caught up to today, so auction rounds, phases,
/// wages and unraced Grands Prix happen on time even when nobody opens the game.
/// </summary>
/// <summary>Where the server gets its drivers (<see cref="RosterSource"/>).</summary>
public sealed record RosterSettings(string CachePath, string Url, string? Bundled);

public sealed class LeagueClock : BackgroundService
{
    private readonly GameHost _host;
    private readonly ILogger<LeagueClock> _log;
    private readonly TemplateSource? _templates;
    private readonly RosterSettings? _roster;
    private readonly StaffSource? _staff;
    private readonly RulebookSource? _rules;
    public LeagueClock(GameHost host, ILogger<LeagueClock> log, TemplateSource? templates = null, RosterSettings? roster = null, StaffSource? staff = null, RulebookSource? rules = null)
    { _host = host; _log = log; _templates = templates; _roster = roster; _staff = staff; _rules = rules; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        int tick = 0;
        do
        {
            tick++;
            try
            {
                // The message templates from Supabase, every five minutes.
                if (_templates != null && tick % 5 == 1 && await _templates.Load() is { Count: > 0 } list)
                    await _host.Run(() => { _host.Api.Templates = list; return Task.FromResult(0); });
                // The regulations and the season's proposals: leagues take the edits in their next vote.
                if (_rules != null && tick % 5 == 1)
                {
                    var (book, problems) = await _rules.Load();
                    foreach (string p in problems) _log.LogWarning("Rulebook: {Problem}", p);
                    if (book != null)
                    {
                        if (tick == 1) _log.LogInformation("Rulebook: {Eras} regulations, {Norms} norms, {Causes} causes from Supabase", book.Eras.Count, book.Norms.Count, book.Causes.Count);
                        await _host.Run(() => { _host.Api.Rulebook = book; return Task.FromResult(0); });
                    }
                }
                // The real staff from Supabase, every five minutes: edits reach the catalog, new people the leagues.
                if (_staff != null && tick % 5 == 1 && await _staff.Load() is { Count: > 0 } staff)
                {
                    int joined = await _host.Run(() => { LocalGameApi.UseRealStaff(staff); return Task.FromResult(_host.Api.SyncStaffCatalog()); });
                    if (joined > 0) _log.LogInformation("Staff: {Joined} new members joined the leagues", joined);
                }
                // The drivers: new ones join every league (at start, then whenever the hourly check fetches a new roster).
                if (_roster != null && tick % 60 == 1)
                {
                    bool fetched = tick > 1 && await RosterSource.Refresh(_roster.CachePath, _roster.Url);
                    int added = await _host.Run(() =>
                    {
                        if (fetched) RosterSource.Apply(RosterSource.Cached(_roster.CachePath), _roster.Bundled);
                        return Task.FromResult(_host.Api.SyncRoster());
                    });
                    if (added > 0) _log.LogInformation("Roster: {Added} new drivers joined the leagues", added);
                }
                // Reading the leagues catches every one of them up (LocalGameApi.CatchUpAll).
                await _host.Run(() => _host.Api.GetLeagues(null));
            }
            catch (Exception e) { _log.LogError(e, "League clock tick failed"); }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}

/// <summary>
/// The live Grands Prix online (<see cref="LocalGameApi.TickLive"/>): 30 ticks a second of real time for the
/// weekends running, and once a second a look for the ones due to start.
/// </summary>
public sealed class LiveRaceLoop : BackgroundService
{
    private readonly GameHost _host;
    private readonly ILogger<LiveRaceLoop> _log;
    public LiveRaceLoop(GameHost host, ILogger<LiveRaceLoop> log) { _host = host; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long done = 0;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(10, ct); } catch (OperationCanceledException) { break; }
            long due = (long)(clock.Elapsed.TotalSeconds * LocalGameApi.LiveTicksPerSecond);
            int ticks = (int)Math.Min(due - done, 10);
            if (ticks <= 0) continue;
            // Fell far behind (the machine was busy): don't try to catch it all up at once.
            done = due;
            try { await _host.Run(() => { _host.Api.TickLive(ticks); return Task.FromResult(0); }); }
            catch (Exception e) { _log.LogError(e, "Live race tick failed"); }
        }
    }
}
