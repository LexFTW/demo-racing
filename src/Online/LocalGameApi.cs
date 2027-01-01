using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>Where the on-device server keeps its state (a file under user:// in the game, memory in tests).</summary>
public interface ILocalStore
{
    string? Load();
    void Save(string json);
}

public sealed class MemoryStore : ILocalStore
{
    public string? Json;
    public string? Load() => Json;
    public void Save(string json) => Json = json;
}

/// <summary>
/// The game server running on the phone while the online API is down. Same contracts and rules the
/// screens expect from the real server, persisted as one JSON document. What other managers and the
/// server clock would do online (filling seats, closing auction rounds, phase changes) is exposed through
/// <see cref="ILocalServerControls"/>, and AI managers play the teams nobody picked.
/// </summary>
public sealed partial class LocalGameApi : IGameApi, ILocalServerControls
{
    // ---------- Persisted state ----------

    public sealed class Bid
    {
        public string LeagueTeamId { get; set; } = "";
        public long Amount { get; set; }
        public int Seq { get; set; }
    }

    public sealed class Auction
    {
        public string Id { get; set; } = "";
        public string LeagueId { get; set; } = "";
        public string DriverId { get; set; } = "";
        public string MaskedCode { get; set; } = "";
        public string Status { get; set; } = "OPEN";
        public List<Bid> Bids { get; set; } = new();
        public AuctionWinner? Winner { get; set; }
        /// <summary>
        /// Two or more teams bid on him by the end of a round: he isn't awarded, his top bid goes public and
        /// he goes to it at the end of a round in which nobody beat it.
        /// </summary>
        public AuctionDispute? Dispute { get; set; }
    }

    public sealed class AuctionDispute
    {
        public string TeamId { get; set; } = "";
        public long Amount { get; set; }
        /// <summary>The round the dispute was declared or its top bid last beaten in (live, as bids come).</summary>
        public int Round { get; set; }
    }

    public sealed class LeagueExtra
    {
        public string LeagueId { get; set; } = "";
        /// <summary>1..4 while the auction runs; 5 once resolved.</summary>
        public int AuctionRound { get; set; }
        public int BidSeq { get; set; }
        /// <summary>The Grand Prix (season × 1000 + round) the managers' phones were last told of: in the morning, and with the lobby open.</summary>
        public int PushedRaceDay { get; set; }
        public int PushedLobby { get; set; }
    }

    public sealed class State
    {
        public int Version { get; set; } = 1;
        public List<ParticipantResponse> Users { get; set; } = new();
        public List<LeagueResponse> Leagues { get; set; } = new();
        public List<LeagueExtra> Extras { get; set; } = new();
        public List<LeagueTeamResponse> LeagueTeams { get; set; } = new();
        public List<LeagueStaffMarketItemResponse> Staff { get; set; } = new();
        public List<StaffNegotiationResponse> Negotiations { get; set; } = new();
        public List<LeagueDriverResponse> Drivers { get; set; } = new();
        public List<Auction> Auctions { get; set; } = new();
        public List<RaceReportResponse> Races { get; set; } = new();
        public List<CarPartResponse> Parts { get; set; } = new();
        public List<StoredProject> Projects { get; set; } = new();
        public List<StoredVote> EraVotes { get; set; } = new();
        public List<StoredRuleVote> RuleVotes { get; set; } = new();
        public List<SeasonSummary> History { get; set; } = new();
        public List<SponsorContractResponse> SponsorContracts { get; set; } = new();
        public List<SponsorOfferResponse> SponsorOffers { get; set; } = new();
        public List<DriverTransferResponse> Transfers { get; set; } = new();
        public List<StoredMessage> Messages { get; set; } = new();
        public List<DriverOfferResponse> DriverOffers { get; set; } = new();
        /// <summary>«Cronómetro a ciegas»: the target of each negotiation's contest, and every attempt.</summary>
        public List<BlindTimerChallenge> BlindTimers { get; set; } = new();
        public List<BlindTimerAttemptResponse> BlindTimerAttempts { get; set; } = new();
        /// <summary>Bids in the staff auctions.</summary>
        public List<StaffBidResponse> StaffBids { get; set; } = new();
        public List<TestLapResponse> TestLaps { get; set; } = new();
        /// <summary>Each team's preseason test: its car's hidden problems (never sent as they are) and its sessions.</summary>
        public List<TeamTest> Tests { get; set; } = new();
        /// <summary>The engineers' car analysis of each race (never sent as is: the post-race report reads it).</summary>
        public List<RaceAnalysis> Analyses { get; set; } = new();
        /// <summary>The managers' phones and the notifications waiting to go to them (LocalGameApi.Push; never sent to the game).</summary>
        public List<PushDevice> Devices { get; set; } = new();
        public List<QueuedPush> Pushes { get; set; } = new();
    }

    /// <summary>A blind-timer contest's settings (one per negotiation).</summary>
    public sealed class BlindTimerChallenge
    {
        public string LeagueId { get; set; } = "";
        public string NegotiationId { get; set; } = "";
        public int TargetMs { get; set; }
        public int Seq { get; set; }
        /// <summary>When the first bid opened the staff auction and when it ends (league clock, ISO).</summary>
        public string? OpenedAt { get; set; }
        public string? PlayUntil { get; set; }
        /// <summary>Whose turn it is (index in the priority order) and since when.</summary>
        public int TurnIndex { get; set; }
        public string? TurnStartedAt { get; set; }
    }

    /// <summary>The vote for the next era (one per league and season).</summary>
    public sealed class StoredVote
    {
        public string LeagueId { get; set; } = "";
        public int Season { get; set; }
        public List<string> Candidates { get; set; } = new();
        /// <summary>League team id → era id.</summary>
        public Dictionary<string, string> Votes { get; set; } = new();
        public int ClosesAfterRound { get; set; }
        public string? Winner { get; set; }
    }

    /// <summary>A design project with its rolled result (kept server-side).</summary>
    public sealed class StoredProject
    {
        public DesignProjectResponse Public { get; set; } = new();
        public int Gain { get; set; }
        public double Reliability { get; set; }
    }

    private readonly ILocalStore _store;
    private State _s;

    /// <summary>Raised for realtime messages (league id, message) — see <see cref="LocalRealtime"/>.</summary>
    public event Action<string, RealtimeMessage>? Published;

    public LocalGameApi(ILocalStore store)
    {
        _store = store;
        _s = Read(store.Load());
        // Leagues saved before calendars existed race the full season.
        foreach (var l in _s.Leagues.Where(l => l.Calendar.Count == 0)) l.Calendar = LeagueCalendar.Normalize(null);
        ReplaceWithdrawnCircuits();
        // Leagues saved before the real-time calendar: it starts today, the remaining races from today.
        foreach (var l in _s.Leagues.Where(l => l.Status != LeagueStatus.Waiting && string.IsNullOrEmpty(l.StartDate)))
        {
            StartCalendar(l);
            if (l.RaceWeekdays.Count == 0) l.RaceWeekdays = new() { 0 };
            int done = _s.Races.Count(r => r.LeagueId == l.Id && r.Season == l.SeasonNumber);
            if (l.Status is LeagueStatus.Season or LeagueStatus.Offseason)
                l.RaceDays = Enumerable.Repeat(-1, done).Concat(LeagueSchedule.RaceDays(StartOf(l), 0, l.Calendar.Count - done, l.RaceWeekdays)).ToList();
        }
        // Drivers saved before contracts get one (this season or the next) and a role.
        EnsureContracts();
        EnsureHeadquarters();
        // Staff payrolls were raised: leagues saved with the old (smaller) ones get the new amount.
        foreach (var t in _s.LeagueTeams)
            if (t.Finances.StaffPayroll.Available < StartingFinances(t.TeamId).StaffPayroll.Available)
                t.Finances.StaffPayroll.Available = StartingFinances(t.TeamId).StaffPayroll.Available;
        // Leagues saved with an older staff catalog: the members it now has (the real 2026 grid, more invented).
        UpdateLeagueStaff();
        // A preseason not started yet always lasts its five days (it used to be chosen by the creator).
        foreach (var l in _s.Leagues.Where(l => l.Status is LeagueStatus.Waiting or LeagueStatus.DriverAuction or LeagueStatus.StaffNegotiations))
            l.PreseasonDays = LeagueSchedule.DefaultPreseasonDays;
        // Regulations used to change every two seasons: a vote already under way (or decided) still changes them.
        foreach (var l in _s.Leagues.Where(l => l.EraLastSeason == 0 && (l.NextEraId != null || VoteOf(l) != null))) l.EraLastSeason = l.SeasonNumber;
    }

    /// <summary>
    /// Leagues with a circuit the game no longer has: the rounds still to run go to the one that took its place
    /// (same round, same date); the ones already run keep their name and results. Not under way yet: in season order.
    /// </summary>
    private void ReplaceWithdrawnCircuits()
    {
        foreach (var l in _s.Leagues.Where(l => l.Calendar.Any(t => LeagueCalendar.Current(t) != t)))
        {
            int done = l.Status is LeagueStatus.Season or LeagueStatus.Offseason
                ? _s.Races.Count(r => r.LeagueId == l.Id && r.Season == l.SeasonNumber) : 0;
            if (done == 0 && l.Status != LeagueStatus.Season) l.Calendar = LeagueCalendar.Normalize(l.Calendar);
            else
                for (int k = done; k < l.Calendar.Count; k++)
                    if (!l.Calendar.Contains(LeagueCalendar.Current(l.Calendar[k]))) l.Calendar[k] = LeagueCalendar.Current(l.Calendar[k]);
            foreach (var m in _s.Messages.Select(m => m.Message).Where(m => m.LeagueId == l.Id && m.Round > done)) m.TrackId = LeagueCalendar.Current(m.TrackId);
        }
    }

    private static State Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new State();
        try { return JsonSerializer.Deserialize<State>(json, Json.Options) ?? new State(); }
        catch (JsonException) { return new State(); }
    }

    private void Commit() => _store.Save(JsonSerializer.Serialize(_s, Json.Options));

    public bool IsLocal => true;

    public State Snapshot => _s;

    // ---------- Rules (tuning) ----------

    public const int AcceptanceScore = 80;
    public const int NegotiationPatience = 3;
    public const long MinRaise = 500_000;
    public static readonly string[] PhaseNames = { "Descubrimiento", "Investigación", "Evaluación", "Resolución" };
    public static readonly double[] PhaseMinBid = { 0.25, 0.4, 0.6, 0.8 };

    public static int MaxSlots(string role) => role switch
    {
        StaffRole.RaceEngineer => 2,
        StaffRole.DepartmentChief => 3,
        _ => 1,
    };

    public static readonly Dictionary<string, string[]> StatOrder = new()
    {
        [StaffRole.RaceEngineer] = new[] { "strategy", "setup", "communication", "experience", "motivation" },
        [StaffRole.DepartmentChief] = new[] { "design", "reliability", "innovation", "leadership" },
        [StaffRole.PitCrew] = new[] { "speed", "consistency", "composure", "teamwork" },
    };

    private static readonly Dictionary<string, double[]> OverallWeights = new()
    {
        [StaffRole.RaceEngineer] = new[] { 0.30, 0.25, 0.20, 0.15, 0.10 },
        [StaffRole.DepartmentChief] = new[] { 0.30, 0.25, 0.20, 0.25 },
        [StaffRole.PitCrew] = new[] { 0.35, 0.25, 0.20, 0.20 },
    };

    /// <summary>Same weights as the web client's <c>getStaffOverall</c>.</summary>
    public static int StaffOverall(string role, IReadOnlyDictionary<string, int> stats)
    {
        var keys = StatOrder[role];
        var w = OverallWeights[role];
        double total = 0;
        for (int i = 0; i < keys.Length; i++) total += (stats.TryGetValue(keys[i], out var v) ? v : 0) * w[i];
        return (int)Math.Round(total);
    }

    public static long SuggestedWeeklySalary(int overall) => overall * 1000L;

    /// <summary>Deterministic 0..1 roll from text (FNV-1a): same league, same answers.</summary>
    public static double Roll(string key)
    {
        uint h = 2166136261;
        foreach (char c in key) { h ^= c; h *= 16777619; }
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return (h & 0xFFFFFF) / (double)0x1000000;
    }

    private static string NewId() => Guid.NewGuid().ToString();
    private static string Now() => DateTime.UtcNow.ToString("o");

    private static ApiResult<T> NotFound<T>(string what) => ApiResult<T>.Fail("NotFound", $"{what} no encontrado", 404);
    private static ApiResult<T> Conflict<T>(string message) => ApiResult<T>.Fail("Conflict", message, 409);
    private static ApiResult<T> Invalid<T>(string message) => ApiResult<T>.Fail("ValidationError", message, 400);

    private static Task<ApiResult<T>> Done<T>(ApiResult<T> r) => Task.FromResult(r);

    private LeagueExtra Extra(string leagueId)
    {
        var e = _s.Extras.FirstOrDefault(x => x.LeagueId == leagueId);
        if (e == null) { e = new LeagueExtra { LeagueId = leagueId }; _s.Extras.Add(e); }
        return e;
    }

    private void Publish(string leagueId, string type, object payload, JsonSerializerOptions? options = null)
    {
        var msg = new RealtimeMessage
        {
            Type = type,
            EventId = NewId(),
            Payload = JsonSerializer.SerializeToElement(payload, options ?? Json.Options),
        };
        Published?.Invoke(leagueId, msg);
    }

    // ---------- Users (local auth) ----------

    /// <summary>A manager signs in: his name and his profile photo (Google's) for the participant lists.</summary>
    public UserSession RegisterUser(string userId, string fullName, string? avatar = null)
    {
        var u = _s.Users.FirstOrDefault(x => x.Id == userId);
        bool changed = u == null || u.FullName != fullName || (avatar != null && u.Avatar != avatar);
        if (u == null) { u = new ParticipantResponse { Id = userId }; _s.Users.Add(u); }
        u.FullName = fullName;
        if (avatar != null) u.Avatar = avatar;
        if (changed) Commit();
        return new UserSession { UserId = userId, FullName = fullName, Avatar = u.Avatar };
    }

    private ParticipantResponse User(string id) =>
        _s.Users.FirstOrDefault(x => x.Id == id) ?? new ParticipantResponse { Id = id, FullName = "Manager" };

    // ---------- Teams ----------

    private static readonly Dictionary<string, (string Code, string Name)> TeamCountry = new()
    {
        ["astonmartin"] = ("GB", "Reino Unido"), ["redbull"] = ("AT", "Austria"), ["ferrari"] = ("IT", "Italia"),
        ["mercedes"] = ("DE", "Alemania"), ["mclaren"] = ("GB", "Reino Unido"), ["alpine"] = ("FR", "Francia"),
        ["williams"] = ("GB", "Reino Unido"), ["racingbulls"] = ("IT", "Italia"), ["haas"] = ("US", "Estados Unidos"),
        ["audi"] = ("DE", "Alemania"), ["cadillac"] = ("US", "Estados Unidos"),
    };

    public static List<TeamResponse> TeamCatalog() => Teams.All.Select(t => new TeamResponse
    {
        Id = t.Id,
        Name = t.Name,
        Country = TeamCountry.TryGetValue(t.Id, out var c) ? new Country { Code = c.Code, Name = c.Name } : new Country(),
        Branding = new TeamBranding { PrimaryColor = t.Color, SecondaryColor = "#15151e", Abbreviation = t.ShortName },
    }).ToList();

    /// <summary>
    /// Starting money: the same for every team (and the same car: the starting parts, see LocalGameApi.Development). What sets
    /// them apart afterwards is the drivers and staff they sign and what their results earn.
    /// </summary>
    public static TeamFinances StartingFinances(string teamId) => new()
    {
        TransferBudget = 45_000_000,
        DriverPayroll = new Payroll { Available = 30_000_000 },
        StaffPayroll = new Payroll { Available = 700_000 },
        DevelopmentBudget = 60_000_000,
        Balance = 15_000_000,
    };

    public Task<ApiResult<List<TeamResponse>>> GetTeams() => Done(ApiResult<List<TeamResponse>>.Ok(TeamCatalog()));

    public Task<ApiResult<List<LeagueTeamResponse>>> GetLeagueTeams(string leagueId)
    {
        Sync(leagueId);
        return Done(_s.Leagues.Any(l => l.Id == leagueId)
            ? ApiResult<List<LeagueTeamResponse>>.Ok(_s.LeagueTeams.Where(t => t.LeagueId == leagueId).ToList())
            : NotFound<List<LeagueTeamResponse>>("Liga"));
    }

    public Task<ApiResult<LeagueTeamResponse>> AssignPlayer(string leagueId, string leagueTeamId, string playerId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<LeagueTeamResponse>("Liga"));
        if (league.Status != LeagueStatus.Waiting) return Done(Conflict<LeagueTeamResponse>("La liga ya ha empezado"));
        if (!league.Players.Contains(playerId)) return Done(Conflict<LeagueTeamResponse>("No participas en esta liga"));
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (team == null) return Done(NotFound<LeagueTeamResponse>("Equipo"));
        if (team.AssignedPlayerId != null && team.AssignedPlayerId != playerId) return Done(Conflict<LeagueTeamResponse>("Ese equipo ya tiene manager"));
        foreach (var other in _s.LeagueTeams.Where(t => t.LeagueId == leagueId && t.AssignedPlayerId == playerId)) other.AssignedPlayerId = null;
        team.AssignedPlayerId = playerId;
        Publish(leagueId, "LeagueTeamAssigned", new { leagueTeamId, playerId });
        TryAutoStart(league);
        Commit();
        return Done(ApiResult<LeagueTeamResponse>.Ok(team));
    }

    // ---------- Leagues ----------

    private static string JoinCode(string seed)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var r = new char[6];
        for (int i = 0; i < 6; i++) r[i] = chars[(int)(Roll(seed + i) * chars.Length)];
        return new string(r);
    }

    public Task<ApiResult<LeagueResponse>> CreateLeague(CreateLeagueRequest request)
    {
        string name = (request.Name ?? "").Trim();
        if (name.Length < 3) return Done(Invalid<LeagueResponse>("El nombre de la liga necesita al menos 3 caracteres"));
        if (request.MaxPlayers is < 2 or > 10) return Done(Invalid<LeagueResponse>("El máximo de jugadores debe estar entre 2 y 10"));
        if (string.IsNullOrEmpty(request.OwnerId)) return Done(Invalid<LeagueResponse>("Falta el propietario"));
        string id = NewId();
        var league = new LeagueResponse
        {
            Id = id,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Status = LeagueStatus.Waiting,
            Type = request.Type == "private" ? "private" : "public",
            JoinCode = JoinCode(id),
            MaxPlayers = request.MaxPlayers,
            FillWithAi = request.FillWithAi,
            Players = new List<string> { request.OwnerId },
            OwnerId = request.OwnerId,
            CurrentSeasonId = NewId(),
            CreatedAt = Now(),
            Calendar = LeagueCalendar.Normalize(request.Calendar),
            RaceWeekdays = request.RaceWeekdays.Where(d => d is >= 0 and <= 6).Distinct().OrderBy(d => d).DefaultIfEmpty(0).ToList(),
            RaceHour = Math.Clamp(request.RaceHour, 0, 23),
            AuctionDays = Math.Clamp(request.AuctionDays, 1, 14),
            StaffDays = Math.Clamp(request.StaffDays, 1, 14),
            // The preseason has a fixed shape (test, launch, board): always five days.
            PreseasonDays = LeagueSchedule.DefaultPreseasonDays,
            ContractDays = Math.Clamp(request.ContractDays, 2, 10),
            TestMode = request.TestMode && Online && AllowTestLeagues,
        };
        _s.Leagues.Add(league);
        foreach (var t in Teams.All)
            _s.LeagueTeams.Add(new LeagueTeamResponse
            {
                Id = NewId(),
                LeagueId = id,
                TeamId = t.Id,
                CarIds = new List<string> { $"{t.Id}-1", $"{t.Id}-2" },
                Finances = StartingFinances(t.Id),
            });
        Commit();
        return Done(ApiResult<LeagueResponse>.Ok(league));
    }

    public Task<ApiResult<List<LeagueResponse>>> GetLeagues(string? playerId)
    {
        CatchUpAll();
        return Done(ApiResult<List<LeagueResponse>>.Ok(_s.Leagues
            .Where(l => playerId == null || l.Players.Contains(playerId))
            .OrderByDescending(l => l.CreatedAt, StringComparer.Ordinal).ToList()));
    }

    public Task<ApiResult<List<LeagueCardResponse>>> GetLeagueCards(string playerId)
    {
        CatchUpAll();
        var cards = new List<LeagueCardResponse>();
        foreach (var league in _s.Leagues.Where(l => l.Players.Contains(playerId)).OrderByDescending(l => l.CreatedAt, StringComparer.Ordinal))
        {
            var team = _s.LeagueTeams.FirstOrDefault(t => t.LeagueId == league.Id && t.AssignedPlayerId == playerId);
            var card = new LeagueCardResponse { League = league, LeagueTeamId = team?.Id, TeamId = team?.TeamId };
            if (team != null)
            {
                card.Messages = _s.Messages.Count(m => m.Message.LeagueTeamId == team.Id && (m.Message.AnsweredOptionId == null || m.Message.Notice && !m.Message.Read));
                if (RacesOf(league.Id).Count > 0)
                    card.Position = BuildSeason(league).Teams.FirstOrDefault(t => t.Id == team.TeamId)?.Position ?? 0;
            }
            (card.Next, card.Urgent) = NextFor(league, team);
            cards.Add(card);
        }
        return Done(ApiResult<List<LeagueCardResponse>>.Ok(cards));
    }

    private static string When(int inDays) => inDays <= 0 ? "hoy" : inDays == 1 ? "mañana" : $"en {inDays} días";

    private static string Hours(DateTime until, DateTime now)
    {
        var left = until - now;
        return left.TotalHours >= 24 ? $"{(int)left.TotalDays} d {left.Hours} h" : left.TotalMinutes >= 60 ? $"{(int)left.TotalHours} h" : $"{Math.Max(1, (int)left.TotalMinutes)} min";
    }

    /// <summary>The line under a league in "Mis ligas".</summary>
    private (string Text, bool Urgent) NextFor(LeagueResponse league, LeagueTeamResponse? team)
    {
        var now = Clock();
        switch (league.Status)
        {
            case LeagueStatus.Waiting:
                return team == null ? ("Sala de espera · elige escudería", true) : ($"Sala de espera · {league.Players.Count} / {league.MaxPlayers} managers", false);
            case LeagueStatus.DriverAuction:
                return (RoundEndsAt(league.Id) is { } ends ? $"Subasta de pilotos · la ronda cierra en {Hours(ends, now)}" : "Subasta de pilotos", true);
            case LeagueStatus.Offseason when league.RaceDays.Count > 0:
                return ($"Ventana de contratos · cierra en {Hours(WindowClosesAt(league), now)}", true);
            case LeagueStatus.Closed:
                return ("Liga finalizada", false);
        }
        var timeline = Timeline(league, team?.Id);
        if (timeline.LiveNow) return ("Gran Premio en directo · ¡entra ya!", true);
        if (timeline.RaceToday)
            return (timeline.LobbyOpen ? $"Sala previa abierta · sale a las {timeline.RaceStartsAt}" : $"GP de hoy · a las {timeline.RaceStartsAt ?? $"{league.RaceHour}:00"}", true);
        var next = timeline.Entries.FirstOrDefault(e => e.InDays >= 0 && e.Kind == TimelineKind.GrandPrix) ?? timeline.Entries.FirstOrDefault(e => e.InDays >= 0);
        if (next == null) return (HomeStatus(league.Status), false);
        return ($"{next.Title} · {When(next.InDays)}{(next.Kind == TimelineKind.GrandPrix ? $" {league.RaceHour}:00" : "")}", next.InDays == 0);
    }

    private static string HomeStatus(string status) => status switch
    {
        LeagueStatus.StaffNegotiations => "Mercado de personal",
        LeagueStatus.Preseason => "Pretemporada",
        LeagueStatus.Season => "Temporada",
        _ => status,
    };

    public Task<ApiResult<LeagueResponse>> GetLeague(string leagueId)
    {
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is not { } l) return Done(NotFound<LeagueResponse>("Liga"));
        CatchUp(l);
        return Done(ApiResult<LeagueResponse>.Ok(l));
    }

    public Task<ApiResult<List<ParticipantResponse>>> GetParticipants(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<List<ParticipantResponse>>("Liga"));
        return Done(ApiResult<List<ParticipantResponse>>.Ok(league.Players.Select(User).ToList()));
    }

    public Task<ApiResult<LeagueResponse>> AddParticipant(string leagueId, AddParticipantRequest req)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<LeagueResponse>("Liga"));
        if (league.Players.Contains(req.PlayerId)) return Done(ApiResult<LeagueResponse>.Ok(league));
        if (league.Status != LeagueStatus.Waiting) return Done(Conflict<LeagueResponse>("La liga ya ha empezado"));
        if (league.Players.Count >= league.MaxPlayers) return Done(Conflict<LeagueResponse>("La liga está completa"));
        if (league.Type == "private" && !string.Equals(req.JoinCode, league.JoinCode, StringComparison.OrdinalIgnoreCase))
            return Done(ApiResult<LeagueResponse>.Fail("Forbidden", "Código de invitación incorrecto", 403));
        league.Players.Add(req.PlayerId);
        Commit();
        Publish(leagueId, "ParticipantJoined", User(req.PlayerId));
        return Done(ApiResult<LeagueResponse>.Ok(league));
    }

    /// <summary>Joins the league whose invitation code this is.</summary>
    public Task<ApiResult<LeagueResponse>> JoinByCode(AddParticipantRequest req)
    {
        var league = FindByJoinCode(req.JoinCode ?? "");
        if (league == null) return Done(ApiResult<LeagueResponse>.Fail("NotFound", "No hay ninguna liga con ese código", 404));
        return AddParticipant(league.Id, req);
    }

    /// <summary>Private leagues found by their invitation code (what the join link carries online).</summary>
    public LeagueResponse? FindByJoinCode(string code) =>
        _s.Leagues.FirstOrDefault(l => string.Equals(l.JoinCode, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Why the league can't start yet (null: it can).</summary>
    private string? StartBlocker(LeagueResponse league)
    {
        if (league.Players.Count < league.MaxPlayers && !league.FillWithAi) return "No se puede iniciar la liga hasta que todos los jugadores se hayan unido";
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        if (league.Players.Any(p => teams.All(t => t.AssignedPlayerId != p))) return "No se puede iniciar la liga hasta que todos los jugadores hayan elegido equipo";
        return null;
    }

    /// <summary>Once every player has joined and picked a team, the league starts by itself with the driver auction.</summary>
    private void TryAutoStart(LeagueResponse league)
    {
        // Only a full league starts by itself; with empty seats the creator decides when (the AI takes them).
        if (league.Status == LeagueStatus.Waiting && league.Players.Count >= league.MaxPlayers && StartBlocker(league) == null) Begin(league);
    }

    /// <summary>
    /// Deletes a league on the device with everything in it: its teams and their cars, parts, projects,
    /// sponsors, staff and messages, the drivers, auctions, races, history, votes, transfers and offers.
    /// </summary>
    public Task<ApiResult<bool>> DeleteLeague(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<bool>("Liga"));
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == leagueId).Select(t => t.Id).ToHashSet();
        _s.Leagues.Remove(league);
        _s.Extras.RemoveAll(x => x.LeagueId == leagueId);
        _s.LeagueTeams.RemoveAll(t => t.LeagueId == leagueId);
        _s.Staff.RemoveAll(x => x.LeagueId == leagueId);
        _s.Negotiations.RemoveAll(x => x.LeagueId == leagueId);
        _s.Drivers.RemoveAll(x => x.LeagueId == leagueId);
        _s.Auctions.RemoveAll(x => x.LeagueId == leagueId);
        _s.Races.RemoveAll(x => x.LeagueId == leagueId);
        _s.Parts.RemoveAll(x => teams.Contains(x.LeagueTeamId));
        _s.Projects.RemoveAll(x => teams.Contains(x.Public.LeagueTeamId));
        _s.EraVotes.RemoveAll(x => x.LeagueId == leagueId);
        _s.RuleVotes.RemoveAll(x => x.LeagueId == leagueId);
        _s.History.RemoveAll(x => x.LeagueId == leagueId);
        _s.SponsorContracts.RemoveAll(x => teams.Contains(x.LeagueTeamId));
        _s.SponsorOffers.RemoveAll(x => teams.Contains(x.LeagueTeamId));
        _s.Transfers.RemoveAll(x => teams.Contains(x.FromLeagueTeamId) || teams.Contains(x.ToLeagueTeamId));
        _s.Messages.RemoveAll(x => x.Message.LeagueId == leagueId);
        _s.DriverOffers.RemoveAll(x => x.LeagueId == leagueId);
        _s.BlindTimers.RemoveAll(x => x.LeagueId == leagueId);
        _s.BlindTimerAttempts.RemoveAll(x => x.LeagueId == leagueId);
        _s.StaffBids.RemoveAll(x => x.LeagueId == leagueId);
        _s.TestLaps.RemoveAll(x => x.LeagueId == leagueId);
        _s.Tests.RemoveAll(x => x.LeagueId == leagueId);
        _s.Analyses.RemoveAll(x => x.LeagueId == leagueId);
        _s.Pushes.RemoveAll(x => x.LeagueId == leagueId);
        _live.Remove(leagueId);
        Commit();
        return Done(ApiResult<bool>.Ok(true));
    }

    public Task<ApiResult<LeagueResponse>> StartLeague(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<LeagueResponse>("Liga"));
        // Already started by itself when the last team was picked.
        if (league.Status == LeagueStatus.DriverAuction) return Done(ApiResult<LeagueResponse>.Ok(league));
        if (league.Status != LeagueStatus.Waiting) return Done(Conflict<LeagueResponse>("La liga ya ha empezado"));
        if (StartBlocker(league) is { } blocker) return Done(Conflict<LeagueResponse>(blocker));
        // The seats nobody took go to the AI (each AI manager picks one of the free teams).
        if (league.FillWithAi) AddBots(league);
        Begin(league);
        Commit();
        return Done(ApiResult<LeagueResponse>.Ok(league));
    }

    /// <summary>The league starts: everyone goes into the driver auction (the only thing open until it ends).</summary>
    private void Begin(LeagueResponse league)
    {
        string leagueId = league.Id;
        league.Status = LeagueStatus.DriverAuction;
        // It starts under the first regulation as it is written today.
        if (Rulebook.Eras.FirstOrDefault(e => e.Id == Eras.StartId) is { } start) league.EraId = Adopt(league, start);
        StartCalendar(league);
        SeedLeagueDrivers(league);
        SeedLeagueStaff(league);
        CreateAuctions(league);
        Publish(leagueId, "LeagueStarted", new { leagueId });
        PushAll(league, PushKind.Decisions, $"Empieza {league.Name}", _ => $"La subasta de pilotos está abierta: {(league.AuctionDays == 1 ? "tienes un día" : $"tienes {league.AuctionDays} días")} para pujar por los tuyos.");
    }

    public Task<ApiResult<List<ParticipantResponse>>> FillWithBots(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<List<ParticipantResponse>>("Liga"));
        if (league.Status != LeagueStatus.Waiting) return Done(Conflict<List<ParticipantResponse>>("La liga ya ha empezado"));
        AddBots(league);
        TryAutoStart(league);
        Commit();
        return Done(ApiResult<List<ParticipantResponse>>.Ok(league.Players.Select(User).ToList()));
    }

    /// <summary>AI managers take the empty seats, each with a free team.</summary>
    private void AddBots(LeagueResponse league)
    {
        string leagueId = league.Id;
        int n = 1;
        while (league.Players.Count < league.MaxPlayers)
        {
            string botId = $"bot-{leagueId}-{n}";
            if (!_s.Users.Any(u => u.Id == botId))
                _s.Users.Add(new ParticipantResponse { Id = botId, FullName = BotName(leagueId, n), IsBot = true });
            if (!league.Players.Contains(botId))
            {
                league.Players.Add(botId);
                // A bot picks a free team at once (rolls by league so each league differs).
                var free = _s.LeagueTeams.Where(t => t.LeagueId == leagueId && t.AssignedPlayerId == null).ToList();
                if (free.Count > 0) free[(int)(Roll(botId) * free.Count)].AssignedPlayerId = botId;
                Publish(leagueId, "ParticipantJoined", User(botId));
            }
            n++;
        }
    }

    private static readonly string[] BotFirst = { "Toto", "Zak", "Fred", "Andrea", "James", "Laurent", "Ayao", "Jonathan", "Mattia", "Oliver", "Graeme", "Lucas" };
    private static readonly string[] BotLast = { "Moreno", "Ruiz", "Lambert", "Becker", "Rossi", "Hall", "Ito", "Dubois", "Novak", "Silva", "Kerr", "Varga" };
    private static string BotName(string leagueId, int n) =>
        $"{BotFirst[(int)(Roll(leagueId + "f" + n) * BotFirst.Length)]} {BotLast[(int)(Roll(leagueId + "l" + n) * BotLast.Length)]} (IA)";

    public Task<ApiResult<LeagueResponse>> AdvanceLeagueStage(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<LeagueResponse>("Liga"));
        switch (league.Status)
        {
            case LeagueStatus.Waiting:
                return Done(Conflict<LeagueResponse>("Inicia la liga desde la sala de espera"));
            case LeagueStatus.DriverAuction:
                while (league.Status == LeagueStatus.DriverAuction) AdvanceRound(league);
                break;
            case LeagueStatus.StaffNegotiations:
                EnterPreseason(league);
                break;
            case LeagueStatus.Preseason:
                EnterSeason(league, TodayOf(league));
                break;
            case LeagueStatus.Offseason:
            case LeagueStatus.Closed:
                NextSeason(league, TodayOf(league));
                break;
            default:
                return Done(Conflict<LeagueResponse>("Termina las carreras de la temporada para pasar a la siguiente"));
        }
        Commit();
        Publish(leagueId, "LeagueStageChanged", new { status = league.Status });
        return Done(ApiResult<LeagueResponse>.Ok(league));
    }

    /// <summary>Whether a league team is run by the computer (no human manager).</summary>
    public bool IsAiTeam(LeagueTeamResponse team) =>
        team.AssignedPlayerId == null || _s.Users.FirstOrDefault(u => u.Id == team.AssignedPlayerId)?.IsBot == true;
}
