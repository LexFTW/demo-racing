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
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, WebSocket>> _sockets = new();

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

    public async Task Serve(string leagueId, WebSocket socket, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var room = _sockets.GetOrAdd(leagueId, _ => new());
        room[id] = socket;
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
            if (socket.State == WebSocketState.Open)
                try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch (WebSocketException) { }
        }
    }

    private async Task Broadcast(string leagueId, RealtimeMessage msg)
    {
        if (!_sockets.TryGetValue(leagueId, out var room) || room.IsEmpty) return;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg, Json.Options));
        foreach (var (id, s) in room)
        {
            try
            {
                if (s.State == WebSocketState.Open) await s.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
                else room.TryRemove(id, out _);
            }
            catch (WebSocketException) { room.TryRemove(id, out _); }
        }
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
    public LeagueClock(GameHost host, ILogger<LeagueClock> log, TemplateSource? templates = null, RosterSettings? roster = null)
    { _host = host; _log = log; _templates = templates; _roster = roster; }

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
