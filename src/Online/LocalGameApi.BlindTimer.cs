using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>
/// «Cronómetro a ciegas»: the mini-game that decides who negotiates first. Every team of the league gets one
/// attempt per negotiation at counting the target time (10 s unless the negotiation sets another) without
/// a clock; the priority goes from the smallest difference to the largest, an earlier attempt first on a tie.
/// The negotiation id is shared by every team: a staff member's <see cref="LeagueStaffMarketItemResponse.ContestId"/>
/// (one contest each time he is free).
/// </summary>
public sealed partial class LocalGameApi
{
    // ---- Exclusive turns (staff contests) ----
    // Negotiating with a free staff member starts with the contest: the first manager who plays opens it, the
    // others have PlayWindowHours to play (it closes as soon as every managed team has). Then the teams that
    // played negotiate alone in priority order, TurnHours each; a turn passes early if that team's
    // negotiation breaks or it has no room for him. After the last turn anyone can negotiate.
    public const double PlayWindowHours = 12, TurnHours = 12;
    /// <summary>Error name when a manager has to play the contest before negotiating (the game opens it).</summary>
    public const string BlindTimerRequired = "BlindTimerRequired";

    private const string IsoFormat = "yyyy-MM-ddTHH:mm:ss.fff";
    private static string Iso(DateTime t) => t.ToString(IsoFormat, CultureInfo.InvariantCulture);
    private static DateTime FromIso(string s) => DateTime.ParseExact(s, IsoFormat, CultureInfo.InvariantCulture);

    private enum ContestPhase { None, Playing, Turns, Open, Closed }

    private sealed record ContestState(ContestPhase Phase, BlindTimerChallenge? Challenge, List<BlindTimerAttemptResponse> Order,
        DateTime? PlayUntil, string? CurrentTeamId, DateTime? TurnEnds, int Waiting);

    /// <summary>Managed teams of the league (the AI doesn't play the contest).</summary>
    private List<LeagueTeamResponse> ManagedTeams(string leagueId) =>
        _s.LeagueTeams.Where(t => t.LeagueId == leagueId && !IsAiTeam(t)).ToList();

    /// <summary>Where a staff member's current contest stands (moving the turns on with the clock).</summary>
    private ContestState Contest(LeagueStaffMarketItemResponse staff)
    {
        string id = staff.ContestId;
        var c = FindBlindTimer(staff.LeagueId, id);
        var order = NegotiationPriority(staff.LeagueId, id);
        if (staff.LeagueTeamId != null) return new(ContestPhase.Closed, c, order, null, null, null, 0);
        if (order.Count == 0 || c?.PlayUntil == null) return new(ContestPhase.None, c, order, null, null, null, ManagedTeams(staff.LeagueId).Count);
        var now = Clock();
        var until = FromIso(c.PlayUntil);
        int waiting = ManagedTeams(staff.LeagueId).Count(t => order.All(o => o.LeagueTeamId != t.Id));
        if (now < until) return new(ContestPhase.Playing, c, order, until, null, null, waiting);
        // The turns: whoever's turn is over (time up, a broken negotiation, no room) passes it on.
        var start = c.TurnStartedAt == null ? until : FromIso(c.TurnStartedAt);
        bool moved = false;
        while (c.TurnIndex < order.Count)
        {
            var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == order[c.TurnIndex].LeagueTeamId);
            var ends = start.AddHours(TurnHours);
            bool gaveUp = team == null
                || _s.Negotiations.Any(n => n.LeagueTeamId == team.Id && n.LeagueStaffId == staff.Id && n.Status == "REJECTED")
                || _s.Staff.Count(x => x.LeagueTeamId == team.Id && x.Role == staff.Role) >= MaxSlots(staff.Role);
            if (!gaveUp && now < ends) break;
            start = gaveUp && now < ends ? now : ends;
            c.TurnIndex++;
            moved = true;
        }
        if (c.TurnStartedAt == null || moved) { c.TurnStartedAt = Iso(start); Commit(); }
        if (c.TurnIndex >= order.Count) return new(ContestPhase.Open, c, order, until, null, null, waiting);
        return new(ContestPhase.Turns, c, order, until, order[c.TurnIndex].LeagueTeamId, start.AddHours(TurnHours), waiting);
    }

    private static string Lasts(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min" : $"{Math.Max(1, (int)Math.Ceiling(t.TotalMinutes))} min";

    /// <summary>
    /// May this team negotiate with this free staff member now? Null if so; otherwise why not (the name
    /// <see cref="BlindTimerRequired"/> when it has to play the contest first).
    /// </summary>
    private ApiError? StaffGate(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff)
    {
        var st = Contest(staff);
        var now = Clock();
        bool played = st.Order.Any(o => o.LeagueTeamId == team.Id);
        switch (st.Phase)
        {
            case ContestPhase.None:
                return new ApiError { Name = BlindTimerRequired, HttpStatus = 409,
                    Message = "Antes de negociar, juega al Cronómetro a ciegas: quien más se acerque negocia primero." };
            case ContestPhase.Playing:
                return played
                    ? new ApiError { Name = "Conflict", HttpStatus = 409, Message = $"Ya has jugado. El orden de negociación se decide en {Lasts(st.PlayUntil!.Value - now)} o cuando jueguen todos ({st.Waiting} por jugar)." }
                    : new ApiError { Name = BlindTimerRequired, HttpStatus = 409, Message = $"Otros equipos lo quieren: juega al Cronómetro a ciegas (quedan {Lasts(st.PlayUntil!.Value - now)})." };
            case ContestPhase.Turns:
                if (st.CurrentTeamId == team.Id) return null;
                var current = _s.LeagueTeams.FirstOrDefault(t => t.Id == st.CurrentTeamId);
                int place = st.Order.FindIndex(o => o.LeagueTeamId == team.Id) + 1;
                return new ApiError { Name = "Conflict", HttpStatus = 409,
                    Message = $"Ahora negocia {(current == null ? "otro equipo" : DemoRacing.Domain.Teams.Get(current.TeamId).Name)} en exclusiva ({Lasts(st.TurnEnds!.Value - now)} más). "
                        + (place > 0 ? $"Tú vas {place}.º." : "No jugaste al cronómetro: podrás negociar cuando acaben los turnos.") };
            default:
                return null;
        }
    }

    public const int DefaultBlindTimerTargetMs = 10_000;
    public const int MinBlindTimerTargetMs = 3_000, MaxBlindTimerTargetMs = 60_000;
    /// <summary>Taps sooner than this after the start are ignored by the game (a double tap), so no attempt is shorter.</summary>
    public const int MinBlindTimerElapsedMs = 300;
    /// <summary>Longest attempt kept (a manager who walked away).</summary>
    public const int MaxBlindTimerElapsedMs = 10 * 60_000;

    /// <summary>
    /// The contest a negotiation id names: a staff member's shared negotiation
    /// (<see cref="StaffContest"/>, his <see cref="LeagueStaffMarketItemResponse.ContestId"/>). Playing needs
    /// it to be the current one (he hasn't signed since) and him to be free.
    /// </summary>
    private string? ContestError(string leagueId, string negotiationId, bool toPlay)
    {
        if (StaffContest.Parse(negotiationId) is not { } c) return "Negociación no encontrada";
        var staff = _s.Staff.FirstOrDefault(x => x.Id == c.LeagueStaffId && x.LeagueId == leagueId);
        if (staff == null) return "Negociación no encontrada";
        if (!toPlay) return null;
        if (c.Signings != staff.Signings || staff.LeagueTeamId != null) return "Esa negociación ya ha terminado: el miembro del personal ha fichado";
        return null;
    }

    private BlindTimerChallenge? FindBlindTimer(string leagueId, string negotiationId) =>
        _s.BlindTimers.FirstOrDefault(c => c.LeagueId == leagueId && c.NegotiationId == negotiationId);

    private int BlindTimerTarget(string leagueId, string negotiationId) =>
        FindBlindTimer(leagueId, negotiationId)?.TargetMs ?? DefaultBlindTimerTargetMs;

    private IEnumerable<BlindTimerAttemptResponse> BlindTimerAttemptsOf(string leagueId, string negotiationId) =>
        _s.BlindTimerAttempts.Where(a => a.LeagueId == leagueId && a.NegotiationId == negotiationId);

    /// <summary>The contest of a negotiation: its target and, with a team, that team's attempt.</summary>
    public Task<ApiResult<BlindTimerChallengeResponse>> GetBlindTimer(string leagueId, string negotiationId, string? leagueTeamId)
    {
        if (!_s.Leagues.Any(l => l.Id == leagueId)) return Done(NotFound<BlindTimerChallengeResponse>("Liga"));
        if (ContestError(leagueId, negotiationId, false) is { } missing) return Done(NotFound<BlindTimerChallengeResponse>("Negociación"));
        var attempts = BlindTimerAttemptsOf(leagueId, negotiationId).ToList();
        var r = new BlindTimerChallengeResponse
        {
            LeagueId = leagueId,
            NegotiationId = negotiationId,
            TargetMs = BlindTimerTarget(leagueId, negotiationId),
            Attempts = attempts.Count,
            YourAttempt = leagueTeamId == null ? null : attempts.FirstOrDefault(a => a.LeagueTeamId == leagueTeamId),
        };
        var parsed = StaffContest.Parse(negotiationId)!.Value;
        var staff = _s.Staff.First(x => x.Id == parsed.LeagueStaffId && x.LeagueId == leagueId);
        if (parsed.Signings != staff.Signings) r.Phase = "CLOSED";
        else
        {
            var st = Contest(staff);
            var now = Clock();
            r.Phase = st.Phase.ToString().ToUpperInvariant();
            r.Waiting = st.Waiting;
            r.PlayEndsInSeconds = st.Phase == ContestPhase.Playing ? (long)(st.PlayUntil!.Value - now).TotalSeconds : null;
            r.CurrentTeamId = st.CurrentTeamId;
            r.TurnEndsInSeconds = st.TurnEnds is { } te ? Math.Max(0, (long)(te - now).TotalSeconds) : null;
        }
        // Nobody sees the others' times while the window is open.
        if (r.Phase is not "NONE" and not "PLAYING")
        {
            r.Order = NegotiationPriority(leagueId, negotiationId);
            if (leagueTeamId != null && r.Order.FindIndex(o => o.LeagueTeamId == leagueTeamId) is var i && i >= 0) r.YourPlace = i + 1;
        }
        return Done(ApiResult<BlindTimerChallengeResponse>.Ok(r));
    }

    /// <summary>Sets the target of a negotiation's contest (before anyone has played).</summary>
    public Task<ApiResult<BlindTimerChallengeResponse>> SetBlindTimerTarget(string leagueId, string negotiationId, int targetMs)
    {
        if (!_s.Leagues.Any(l => l.Id == leagueId)) return Done(NotFound<BlindTimerChallengeResponse>("Liga"));
        if (ContestError(leagueId, negotiationId, true) is { } error) return Done(Conflict<BlindTimerChallengeResponse>(error));
        if (targetMs < MinBlindTimerTargetMs || targetMs > MaxBlindTimerTargetMs)
            return Done(Invalid<BlindTimerChallengeResponse>($"El objetivo tiene que estar entre {MinBlindTimerTargetMs / 1000} y {MaxBlindTimerTargetMs / 1000} segundos"));
        if (BlindTimerAttemptsOf(leagueId, negotiationId).Any())
            return Done(Conflict<BlindTimerChallengeResponse>("Alguien ya ha jugado: el objetivo no se puede cambiar"));
        var c = FindBlindTimer(leagueId, negotiationId);
        if (c == null) _s.BlindTimers.Add(c = new BlindTimerChallenge { LeagueId = leagueId, NegotiationId = negotiationId });
        c.TargetMs = targetMs;
        Commit();
        return GetBlindTimer(leagueId, negotiationId, null);
    }

    /// <summary>
    /// A team's attempt (the time its manager stopped at). One per team and negotiation, and per manager:
    /// a second one is refused. The player is the team's manager.
    /// </summary>
    public Task<ApiResult<BlindTimerAttemptResponse>> SubmitBlindTimer(string leagueId, string leagueTeamId, string negotiationId, BlindTimerAttemptRequest request)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<BlindTimerAttemptResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var team = t.Value.Team;
        if (ContestError(leagueId, negotiationId, true) is { } error) return Done(Conflict<BlindTimerAttemptResponse>(error));
        if (request.ElapsedMs < MinBlindTimerElapsedMs || request.ElapsedMs > MaxBlindTimerElapsedMs)
            return Done(Invalid<BlindTimerAttemptResponse>("Tiempo no válido"));
        var attempts = BlindTimerAttemptsOf(leagueId, negotiationId).ToList();
        var contested = _s.Staff.First(x => x.Id == StaffContest.Parse(negotiationId)!.Value.LeagueStaffId);
        if (Contest(contested).Phase is not (ContestPhase.None or ContestPhase.Playing))
            return Done(Conflict<BlindTimerAttemptResponse>("El plazo para jugar ya ha cerrado: el orden de negociación está decidido"));
        string player = team.AssignedPlayerId ?? "";
        if (attempts.Any(a => a.LeagueTeamId == leagueTeamId || player.Length > 0 && a.PlayerId == player))
            return Done(Conflict<BlindTimerAttemptResponse>("Ya has hecho tu intento en esta negociación"));
        int target = BlindTimerTarget(leagueId, negotiationId);
        var attempt = new BlindTimerAttemptResponse
        {
            Id = NewId(),
            LeagueId = leagueId,
            NegotiationId = negotiationId,
            LeagueTeamId = leagueTeamId,
            PlayerId = player,
            ElapsedMs = request.ElapsedMs,
            TargetMs = target,
            DiffMs = Math.Abs(request.ElapsedMs - target),
            CreatedAt = Clock().ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
            Seq = attempts.Select(a => a.Seq).DefaultIfEmpty(0).Max() + 1,
        };
        _s.BlindTimerAttempts.Add(attempt);
        // The first attempt opens the play window; it closes once every managed team has played.
        var now = Clock();
        var c = FindBlindTimer(leagueId, negotiationId);
        if (c == null) _s.BlindTimers.Add(c = new BlindTimerChallenge { LeagueId = leagueId, NegotiationId = negotiationId, TargetMs = target });
        if (c.PlayUntil == null) { c.OpenedAt = Iso(now); c.PlayUntil = Iso(now.AddHours(PlayWindowHours)); }
        if (ManagedTeams(leagueId).All(t => attempts.Any(a => a.LeagueTeamId == t.Id) || t.Id == leagueTeamId) && FromIso(c.PlayUntil) > now)
            c.PlayUntil = Iso(now);
        Commit();
        Publish(leagueId, "BlindTimerPlayed", new { negotiationId, leagueTeamId });
        return Done(ApiResult<BlindTimerAttemptResponse>.Ok(attempt));
    }

    /// <summary>
    /// The negotiation priority: the teams that played, from the smallest difference to the largest (on a
    /// tie, whoever played first), with their place in <see cref="BlindTimerAttemptResponse.Priority"/>.
    /// </summary>
    public Task<ApiResult<List<BlindTimerAttemptResponse>>> GetNegotiationPriority(string leagueId, string negotiationId)
    {
        if (!_s.Leagues.Any(l => l.Id == leagueId)) return Done(NotFound<List<BlindTimerAttemptResponse>>("Liga"));
        return Done(ApiResult<List<BlindTimerAttemptResponse>>.Ok(NegotiationPriority(leagueId, negotiationId)));
    }

    /// <summary>The priority for a staff member's current negotiation (his shared contest).</summary>
    public List<BlindTimerAttemptResponse> StaffNegotiationPriority(string leagueId, string leagueStaffId) =>
        _s.Staff.FirstOrDefault(x => x.Id == leagueStaffId && x.LeagueId == leagueId) is { } staff
            ? NegotiationPriority(leagueId, staff.ContestId) : new();

    /// <summary>The priority list itself (see <see cref="GetNegotiationPriority"/>), for the server's own rules.</summary>
    public List<BlindTimerAttemptResponse> NegotiationPriority(string leagueId, string negotiationId)
    {
        var list = BlindTimerAttemptsOf(leagueId, negotiationId)
            .OrderBy(a => a.DiffMs).ThenBy(a => a.CreatedAt, StringComparer.Ordinal).ThenBy(a => a.Seq)
            .Select(a => new BlindTimerAttemptResponse
            {
                Id = a.Id, LeagueId = a.LeagueId, NegotiationId = a.NegotiationId, LeagueTeamId = a.LeagueTeamId, PlayerId = a.PlayerId,
                ElapsedMs = a.ElapsedMs, TargetMs = a.TargetMs, DiffMs = a.DiffMs, CreatedAt = a.CreatedAt, Seq = a.Seq,
            })
            .ToList();
        for (int i = 0; i < list.Count; i++) list[i].Priority = i + 1;
        return list;
    }
}
