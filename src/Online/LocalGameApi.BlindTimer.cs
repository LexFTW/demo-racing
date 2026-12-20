using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>
/// «Cronómetro a ciegas»: the mini-game that settles equal bids in a staff auction (see
/// LocalGameApi.StaffAuctions). Every team gets one attempt per negotiation at counting the target time
/// (10 s unless the negotiation sets another) without a clock; the closer, the better, an earlier attempt
/// first on a tie. The negotiation id is shared by every team: a staff member's
/// <see cref="LeagueStaffMarketItemResponse.ContestId"/> (one auction each time he is free).
/// </summary>
public sealed partial class LocalGameApi
{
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
            var a = StaffAuction(staff, leagueTeamId);
            r.Phase = a.Phase;
            r.PlayEndsInSeconds = a.EndsInSeconds;
            r.CurrentTeamId = a.CurrentTeamId;
            r.TurnEndsInSeconds = a.TurnEndsInSeconds;
            r.YourPlace = a.YourPlace;
        }
        // Nobody sees the others' times while the auction runs.
        if (r.Phase is not "NONE" and not "BIDDING") r.Order = NegotiationPriority(leagueId, negotiationId);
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
        if (Contest(contested).Phase is not (ContestPhase.None or ContestPhase.Bidding))
            return Done(Conflict<BlindTimerAttemptResponse>("La subasta ya ha terminado"));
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
