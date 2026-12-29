using System.Collections.Generic;

namespace DemoRacing.Online;

// ---------- Staff auctions (Top Eleven style) ----------
//
// A free staff member is auctioned for 12 h from the first bid (a bid in the last minutes adds time). Bids
// are open: everyone sees the top one and whose it is. At the end the best bidder earns the right to
// negotiate his contract alone for a while; if it fails, the next bidder gets the turn. The signing fee (the
// bid) is paid on signing. Equal bids are settled by the «Cronómetro a ciegas», which every bidder plays once
// before his first bid on that member.

/// <summary>One team's bid on a staff member.</summary>
public sealed class StaffBidResponse
{
    public string Id { get; set; } = "";
    public string LeagueId { get; set; } = "";
    /// <summary>The member's shared negotiation (<see cref="LeagueStaffMarketItemResponse.ContestId"/>).</summary>
    public string ContestId { get; set; } = "";
    public string LeagueStaffId { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    /// <summary>Signing fee offered (paid from the transfer budget on signing).</summary>
    public long Amount { get; set; }
    public string CreatedAt { get; set; } = "";
    public int Seq { get; set; }
    /// <summary>Place in the order (1 = negotiates first), filled in responses.</summary>
    public int Priority { get; set; }
    /// <summary>His «Cronómetro a ciegas» difference (ms), shown once the auction is over (it breaks ties).</summary>
    public int? TimerDiffMs { get; set; }
}

/// <summary>Where a free staff member's auction stands, for one team.</summary>
public sealed class StaffAuctionResponse
{
    public string LeagueStaffId { get; set; } = "";
    public string ContestId { get; set; } = "";
    /// <summary>
    /// NONE (no bids yet), BIDDING (until <see cref="EndsInSeconds"/>), TURNS (<see cref="CurrentTeamId"/>
    /// negotiates alone), OPEN (every bidder's turn has passed: anyone may negotiate) or CLOSED (he signed).
    /// </summary>
    public string Phase { get; set; } = "NONE";
    public long? EndsInSeconds { get; set; }
    public long? TopBid { get; set; }
    public string? TopTeamId { get; set; }
    public int Bidders { get; set; }
    /// <summary>How many of them are players (the rest are the computer's teams).</summary>
    public int Managers { get; set; }
    /// <summary>Opening bid (4 weeks of what he asks).</summary>
    public long MinBid { get; set; }
    /// <summary>Smallest bid the team can make now (the top one can be matched: a tie goes to the stopwatch).</summary>
    public long MinNextBid { get; set; }
    public long? YourBid { get; set; }
    /// <summary>Has the team played this member's «Cronómetro a ciegas» (needed to bid)?</summary>
    public bool YouPlayed { get; set; }
    /// <summary>Is the stopwatch on for the auctions (<see cref="FeatureFlags.BlindTimer"/> on the server)?</summary>
    public bool TimerRequired { get; set; }
    public string? CurrentTeamId { get; set; }
    public long? TurnEndsInSeconds { get; set; }
    public int? YourPlace { get; set; }
    /// <summary>The bidders, best first (each team's best bid).</summary>
    public List<StaffBidResponse> Order { get; set; } = new();
}

public sealed class StaffBidRequest
{
    public long Amount { get; set; }
}
