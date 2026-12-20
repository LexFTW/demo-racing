using System.Collections.Generic;

namespace DemoRacing.Online;

// ---------- «Cronómetro a ciegas» (blind timer): the mini-game that settles equal bids in a staff auction ----------
//
// Each manager counts a target time (10 s by default) without seeing a clock; on equal bids, whoever stopped
// closest to it goes first. One attempt per team and negotiation. The negotiation id is shared by every team: the
// staff member's ContestId (StaffContest.Id), new each time he is free on the market.

/// <summary>A blind-timer contest: its target and, for the team that asked, its own attempt.</summary>
public sealed class BlindTimerChallengeResponse
{
    public string LeagueId { get; set; } = "";
    public string NegotiationId { get; set; } = "";
    /// <summary>Time to count, in milliseconds (default <see cref="LocalGameApi.DefaultBlindTimerTargetMs"/>).</summary>
    public int TargetMs { get; set; }
    public int Attempts { get; set; }
    /// <summary>The asking team's attempt, if it has played.</summary>
    public BlindTimerAttemptResponse? YourAttempt { get; set; }

    // ---- The staff auction this contest belongs to (see StaffAuctionResponse for the bids) ----
    /// <summary>The auction's phase: NONE, BIDDING (until <see cref="PlayEndsInSeconds"/>), TURNS, OPEN or CLOSED.</summary>
    public string Phase { get; set; } = "NONE";
    public long? PlayEndsInSeconds { get; set; }
    public string? CurrentTeamId { get; set; }
    public long? TurnEndsInSeconds { get; set; }
    /// <summary>The asking team's place among the bidders (1 = negotiates first).</summary>
    public int? YourPlace { get; set; }
    /// <summary>The stopwatch results, closest first (once the auction is over; nobody sees them before).</summary>
    public List<BlindTimerAttemptResponse> Order { get; set; } = new();
}

/// <summary>One team's attempt.</summary>
public sealed class BlindTimerAttemptResponse
{
    public string Id { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public string NegotiationId { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    public string PlayerId { get; set; } = "";
    /// <summary>Time the manager stopped at (ms).</summary>
    public int ElapsedMs { get; set; }
    public int TargetMs { get; set; }
    /// <summary>|elapsed − target| (ms): smaller negotiates first.</summary>
    public int DiffMs { get; set; }
    /// <summary>When it was played (yyyy-MM-ddTHH:mm:ss.fff, league clock).</summary>
    public string CreatedAt { get; set; } = "";
    /// <summary>Order the attempts arrived in (breaks ties on the clock).</summary>
    public int Seq { get; set; }
    /// <summary>Place in the negotiation priority (1 = first), filled by the priority list.</summary>
    public int Priority { get; set; }
}

public sealed class BlindTimerAttemptRequest
{
    public int ElapsedMs { get; set; }
}

public sealed class BlindTimerTargetRequest
{
    public int TargetMs { get; set; }
}
