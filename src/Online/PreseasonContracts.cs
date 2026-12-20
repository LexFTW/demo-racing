using System.Collections.Generic;

namespace DemoRacing.Online;

/// <summary>The car launch: how big the event is (it costs money and builds hype for the season's sponsors).</summary>
public static class CarLaunch
{
    public const string None = "NONE", Online = "ONLINE", Grand = "GRAND";
    public static readonly string[] All = { None, Online, Grand };
}

/// <summary>The board's objective for the season: a place in the constructors' table, with money riding on it.</summary>
public static class BoardObjective
{
    public const string Title = "TITLE", Podium = "TOP3", Top5 = "TOP5", Top8 = "TOP8";
    public static readonly string[] All = { Title, Podium, Top5, Top8 };
}

/// <summary>The car's philosophy for the season: downforce, low drag or balanced.</summary>
public static class CarConcept
{
    public const string Balanced = "BALANCED", Downforce = "DOWNFORCE", LowDrag = "LOW_DRAG";
    public static readonly string[] All = { Balanced, Downforce, LowDrag };
}

/// <summary>What a car runs on a day of the preseason test.</summary>
public static class TestProgram
{
    public const string Reliability = "RELIABILITY", Performance = "PERFORMANCE", RaceSim = "RACE_SIM";
    public static readonly string[] All = { Reliability, Performance, RaceSim };
}

/// <summary>A team's preseason: its choices for the season and its programme on each test day.</summary>
public sealed class PreseasonPlan
{
    public int Season { get; set; }
    public string Launch { get; set; } = CarLaunch.None;
    public string Objective { get; set; } = BoardObjective.Top8;
    public string Concept { get; set; } = CarConcept.Balanced;
    /// <summary>Test day (1…) → programme.</summary>
    public Dictionary<int, string> Programs { get; set; } = new();
    /// <summary>Lap times shown with fuel in the car: the rivals see a slower car.</summary>
    public bool HidePace { get; set; }
    /// <summary>Set when the season starts: the launch and the board's advance were paid.</summary>
    public bool Settled { get; set; }
    /// <summary>The objective was judged at the end of the season.</summary>
    public bool Judged { get; set; }
}

/// <summary>A team's best lap on a test day, as everyone sees it.</summary>
public sealed class TestLapResponse
{
    public string LeagueId { get; set; } = "";
    public int Season { get; set; }
    public int Day { get; set; }
    public string LeagueTeamId { get; set; } = "";
    public string TeamId { get; set; } = "";
    public string Program { get; set; } = "";
    public long LapMs { get; set; }
    public int Laps { get; set; }
}

public sealed class PreseasonOptionResponse
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public long Cost { get; set; }
    public long Advance { get; set; }
    public long Bonus { get; set; }
    public long Penalty { get; set; }
    public int Place { get; set; }
}

public sealed class PreseasonResponse
{
    public bool Open { get; set; }
    public int Season { get; set; }
    public int DaysLeft { get; set; }
    public int TestDays { get; set; }
    /// <summary>Test days already run (their programmes can't change).</summary>
    public int TestDaysDone { get; set; }
    /// <summary>Days until the first test day (0 = the test is on).</summary>
    public int DaysToTest { get; set; }
    public PreseasonPlan Plan { get; set; } = new();
    public List<PreseasonOptionResponse> Launches { get; set; } = new();
    public List<PreseasonOptionResponse> Objectives { get; set; } = new();
    public List<PreseasonOptionResponse> Concepts { get; set; } = new();
    public List<PreseasonOptionResponse> Programs { get; set; } = new();
    public List<TestLapResponse> Laps { get; set; } = new();
    public string TestTrackId { get; set; } = "";
    /// <summary>The objective of the season in course (shown all season), and whether it is being met.</summary>
    public string? CurrentObjective { get; set; }
    public int? CurrentPlace { get; set; }
}

public sealed class PreseasonRequest
{
    public string? Launch { get; set; }
    public string? Objective { get; set; }
    public string? Concept { get; set; }
    public int? TestDay { get; set; }
    public string? Program { get; set; }
    public bool? HidePace { get; set; }
}
