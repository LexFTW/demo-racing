using System.Collections.Generic;

namespace DemoRacing.Online;

/// <summary>
/// The car of each team against the grid in one race, as the engineers saw it (stored when the result comes
/// in, before the factories move on): the team's average stats, the grid's average and spread, and what the
/// circuit asked for.
/// </summary>
public sealed class RaceAnalysis
{
    public string LeagueId { get; set; } = "";
    public int Season { get; set; }
    public int Round { get; set; }
    public string TrackId { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    /// <summary>CarStat name → the team's average points (its two cars).</summary>
    public Dictionary<string, double> Stats { get; set; } = new();
    public Dictionary<string, double> GridAverage { get; set; } = new();
    public Dictionary<string, double> GridSpread { get; set; } = new();
    /// <summary>CarStat name → how much the circuit (and the era) weighed it (they add up to 1).</summary>
    public Dictionary<string, double> Weights { get; set; } = new();
    /// <summary>The team's car on that circuit among the teams (1 = the best car there).</summary>
    public int CarPlace { get; set; }
}

/// <summary>One of our cars in the race.</summary>
public sealed class ReportCarResponse
{
    public int Slot { get; set; }
    public string DriverId { get; set; } = "";
    public string DriverName { get; set; } = "";
    /// <summary>Where it started (0 = not recorded).</summary>
    public int Grid { get; set; }
    public int Position { get; set; }
    public bool Retired { get; set; }
    public string? FailedPart { get; set; }
    public int Points { get; set; }
    public long BestLapMs { get; set; }
    /// <summary>Its fastest lap among the whole field's (1 = the race's fastest lap; 0 = none).</summary>
    public int BestLapPlace { get; set; }
    /// <summary>Its fastest lap against the race's fastest (%; 0 = it was the fastest).</summary>
    public double GapToFastestPct { get; set; }
    public int Overtakes { get; set; }
    public int Mistakes { get; set; }
    public int Penalties { get; set; }
    public int PitStops { get; set; }
}

/// <summary>A car characteristic against the grid's average.</summary>
public sealed class ReportStatResponse
{
    public string Stat { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>How much this circuit weighed it (0–1).</summary>
    public double Weight { get; set; }
    /// <summary>−2 (well below the grid) .. +2 (well above).</summary>
    public int Level { get; set; }
    public string LevelName { get; set; } = "";
}

/// <summary>GET /league-teams/{id}/{teamId}/race-report?round=: the engineers' report after a Grand Prix.</summary>
public sealed class RaceReportViewResponse
{
    public int Season { get; set; }
    public int Round { get; set; }
    public string TrackId { get; set; } = "";
    public string TrackName { get; set; } = "";
    /// <summary>The rounds of this season with a report (to move between them).</summary>
    public List<int> Rounds { get; set; } = new();
    /// <summary>GOOD, NORMAL or BAD: how the result compares with what the car could do.</summary>
    public string Verdict { get; set; } = "NORMAL";
    public string VerdictName { get; set; } = "";
    public List<ReportCarResponse> Cars { get; set; } = new();
    public int Points { get; set; }
    /// <summary>Our best race lap among the teams' (1 = quickest team), and how many teams.</summary>
    public int PacePlace { get; set; }
    public int Teams { get; set; }
    /// <summary>Our car among the teams' on this circuit (from the analysis; 0 = not analysed).</summary>
    public int CarPlace { get; set; }
    public List<ReportStatResponse> Stats { get; set; } = new();
    /// <summary>What the engineers found, most important first.</summary>
    public List<string> Findings { get; set; } = new();
    public string Conclusion { get; set; } = "";
    /// <summary>The next Grand Prix and what it asks for most, against our car as it stood here.</summary>
    public string? NextTrackName { get; set; }
    public string? NextAdvice { get; set; }
}
