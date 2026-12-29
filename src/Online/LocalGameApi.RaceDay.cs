using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>
/// Race day online: the Grand Prix starts at the league's hour for everyone, and its lobby opens
/// <see cref="LobbyMinutes"/> minutes before (who is in, who is ready, the countdown). Test leagues can
/// bring the next Grand Prix forward to a few minutes from now to try all of it.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>Minutes before the start that the lobby opens.</summary>
    public const int LobbyMinutes = 10;

    /// <summary>Test leagues: how soon "bring the GP forward" starts it (the lobby opens at once).</summary>
    public const int TestRaceMinutes = 2;

    /// <summary>A manager counts as in the lobby while he pinged it this recently.</summary>
    private static readonly TimeSpan LobbyPresence = TimeSpan.FromSeconds(40);

    /// <summary>True on the game server: Grands Prix are live at their hour, with a lobby before.</summary>
    public bool Online { get; set; }

    /// <summary>Online leagues may be created as test leagues (server setting).</summary>
    public bool AllowTestLeagues { get; set; } = true;

    /// <summary>Who is in each league's lobby (not saved: it only lasts the minutes before a race).</summary>
    private readonly Dictionary<string, (int Round, Dictionary<string, (DateTime Seen, bool Ready)> Teams)> _lobbies = new();

    private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss";

    /// <summary>When today's Grand Prix (that round) starts: the league's hour, or the test time.</summary>
    private DateTime RaceStart(LeagueResponse league, int round)
    {
        var now = Clock();
        if (league.TestMode && league.TestRaceRound == round && league.TestRaceAt is { } s
            && DateTime.TryParseExact(s, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return at;
        return now.Date.AddHours(league.RaceHour);
    }

    public Task<ApiResult<RaceLobbyResponse>> GetRaceLobby(string leagueId)
    {
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is not { } league) return Done(NotFound<RaceLobbyResponse>("Liga"));
        CatchUp(league);
        return Done(ApiResult<RaceLobbyResponse>.Ok(Lobby(league)));
    }

    /// <summary>Enters (or keeps alive) a team's place in the lobby, ready or not, or leaves it.</summary>
    public Task<ApiResult<RaceLobbyResponse>> EnterRaceLobby(string leagueId, RaceLobbyRequest req)
    {
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is not { } league) return Done(NotFound<RaceLobbyResponse>("Liga"));
        CatchUp(league);
        if (_s.LeagueTeams.FirstOrDefault(t => t.Id == req.LeagueTeamId && t.LeagueId == leagueId) is not { AssignedPlayerId: not null } team)
            return Done(NotFound<RaceLobbyResponse>("Equipo"));
        var tl = Timeline(league, team.Id);
        if (!tl.RaceToday || tl.NextGpRound is not { } round) return Done(Conflict<RaceLobbyResponse>("Hoy no hay Gran Premio"));
        if (!tl.LobbyOpen && Online) return Done(Conflict<RaceLobbyResponse>($"La sala previa abre {LobbyMinutes} minutos antes de la salida"));
        var room = Room(league.Id, round);
        var before = RoomKey(room);
        if (req.Leave) room.Remove(team.Id);
        else room[team.Id] = (Clock(), req.Ready);
        var lobby = Lobby(league);
        // Tell the others only when someone comes, goes or gets ready (not on every ping).
        if (RoomKey(room) != before) Publish(league.Id, "RaceLobbyChanged", lobby);
        return Done(ApiResult<RaceLobbyResponse>.Ok(lobby));
    }

    /// <summary>Closes the auction's current round now (local leagues, and test leagues online).</summary>
    public Task<ApiResult<List<DriverAuctionResponse>>> CloseAuctionRound(string leagueId)
    {
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is not { } league) return Done(NotFound<List<DriverAuctionResponse>>("Liga"));
        if (Online && !league.TestMode) return Done(Conflict<List<DriverAuctionResponse>>("Solo en las ligas de pruebas"));
        CatchUp(league);
        return AdvanceAuctionRound(leagueId);
    }

    /// <summary>Test leagues: skips to the next race day and starts its Grand Prix in a few minutes.</summary>
    public Task<ApiResult<TimelineResponse>> BringRaceForward(string leagueId, string? leagueTeamId, int minutes)
    {
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is not { } league) return Done(NotFound<TimelineResponse>("Liga"));
        if (Online && !league.TestMode) return Done(Conflict<TimelineResponse>("Solo en las ligas de pruebas"));
        if (league.Status == LeagueStatus.Waiting) return Done(Conflict<TimelineResponse>("La liga todavía no ha empezado"));
        CatchUp(league);
        if (!Timeline(league, leagueTeamId).RaceToday) HurryStaffAuctions(league, null, passTurns: true);
        for (int i = 0; i < 500 && !Timeline(league, leagueTeamId).RaceToday && league.Status != LeagueStatus.Closed; i++)
        {
            league.DayOffset++;
            CatchUp(league);
        }
        var tl = Timeline(league, leagueTeamId);
        if (!tl.RaceToday || tl.NextGpRound is not { } round) return Done(Conflict<TimelineResponse>("No queda ningún Gran Premio"));
        league.TestRaceRound = round;
        league.TestRaceAt = Clock().AddMinutes(Math.Clamp(minutes, 0, 120)).ToString(TimeFormat, CultureInfo.InvariantCulture);
        _lobbies.Remove(league.Id);
        Commit();
        tl = Timeline(league, leagueTeamId);
        Publish(league.Id, "RaceScheduled", new { round, startsAt = tl.RaceStartsAt });
        return Done(ApiResult<TimelineResponse>.Ok(tl));
    }

    private Dictionary<string, (DateTime Seen, bool Ready)> Room(string leagueId, int round)
    {
        if (!_lobbies.TryGetValue(leagueId, out var l) || l.Round != round) _lobbies[leagueId] = l = (round, new());
        return l.Teams;
    }

    private string RoomKey(Dictionary<string, (DateTime Seen, bool Ready)> room)
    {
        var now = Clock();
        return string.Join(",", room.Where(kv => now - kv.Value.Seen < LobbyPresence).OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key + (kv.Value.Ready ? "+" : "")));
    }

    private RaceLobbyResponse Lobby(LeagueResponse league)
    {
        var tl = Timeline(league, null);
        int round = tl.NextGpRound ?? 0;
        var r = new RaceLobbyResponse
        {
            LeagueId = league.Id, Round = round, Open = tl.LobbyOpen || !Online,
            StartsIn = tl.RaceStartsIn ?? 0, StartsAt = tl.RaceStartsAt ?? $"{league.RaceHour:00}:00",
            TrackId = round > 0 && round <= league.Calendar.Count ? league.Calendar[round - 1] : "",
        };
        var room = round > 0 ? Room(league.Id, round) : new();
        var now = Clock();
        foreach (var t in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            var user = t.AssignedPlayerId == null ? null : _s.Users.FirstOrDefault(u => u.Id == t.AssignedPlayerId);
            if (user == null || user.IsBot) { r.AiTeams++; continue; }
            bool present = room.TryGetValue(t.Id, out var seat) && now - seat.Seen < LobbyPresence;
            r.Managers.Add(new RaceLobbyManager
            {
                LeagueTeamId = t.Id, TeamId = t.TeamId, PlayerId = user.Id, Name = user.FullName, Avatar = user.Avatar,
                Present = present, Ready = present && seat.Ready,
            });
        }
        r.Managers = r.Managers.OrderByDescending(m => m.Ready).ThenByDescending(m => m.Present).ThenBy(m => m.Name, StringComparer.Ordinal).ToList();
        return r;
    }
}
