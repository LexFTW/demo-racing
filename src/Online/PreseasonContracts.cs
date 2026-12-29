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

/// <summary>What a manager may ask the board for at its meeting, one thing a season (it may say no).</summary>
public static class BoardCondition
{
    public const string None = "NONE", Money = "MONEY", Safety = "SAFETY", Stake = "STAKE", Challenge = "CHALLENGE";
    public static readonly string[] All = { Money, Safety, Stake, Challenge };
}

/// <summary>What is agreed with the board (or would be): the objective's money and the extra challenge.</summary>
public sealed class BoardTermsResponse
{
    public int Place { get; set; }
    public long Advance { get; set; }
    public long Bonus { get; set; }
    public long Penalty { get; set; }
    /// <summary>The extra challenge ("" = none), its prize, how it is going and whether it is met (known all season).</summary>
    public string Challenge { get; set; } = "";
    public long ChallengePrize { get; set; }
    public string ChallengeProgress { get; set; } = "";
    public bool ChallengeMet { get; set; }
}

/// <summary>Something to ask the board for: how likely it is to agree and what the deal would be.</summary>
public sealed class BoardConditionResponse
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>Chance of a yes (%), with the objective chosen now.</summary>
    public int Chance { get; set; }
    public bool Refused { get; set; }
    public BoardTermsResponse Terms { get; set; } = new();
}

/// <summary>A team's car once presented: what everyone saw.</summary>
public sealed class CarLaunchResponse
{
    public string TeamId { get; set; } = "";
    public string Launch { get; set; } = "";
    public string Concept { get; set; } = "";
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
    /// <summary>The launch was paid (end of the launch day).</summary>
    public bool Launched { get; set; }
    /// <summary>What the board proposed at its meeting (from the test).</summary>
    public string? Proposed { get; set; }
    /// <summary>What the board agreed to besides the objective (the objective is then fixed), and what it refused.</summary>
    public string Condition { get; set; } = BoardCondition.None;
    public List<string> Refused { get; set; } = new();
    /// <summary>Set when the season starts: the board's objective is fixed and its advance paid.</summary>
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

/// <summary>A problem of the new car as its team knows it: with a symptom only, or found.</summary>
public sealed class CarIssueResponse
{
    /// <summary>Its area always; what it is, only once found.</summary>
    public string Area { get; set; } = "";
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public int Severity { get; set; }
    public bool Found { get; set; }
    /// <summary>During the season: Grands Prix it will still be on the car (0 = solved).</summary>
    public int RacesLeft { get; set; }
}

/// <summary>What the test has looked at in an area (0–100) and what came out.</summary>
public sealed class TestAreaResponse
{
    public string Id { get; set; } = "";
    public double Evidence { get; set; }
    public bool Clean { get; set; }
    public List<CarIssueResponse> Issues { get; set; } = new();
}

public sealed class TestAnswerResponse
{
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public long Cost { get; set; }
}

/// <summary>A line of what a session left: FOUND, SYMPTOM, CLEAN, BREAK, BONUS or INFO.</summary>
public sealed class TestNewsResponse
{
    public const string Found = "FOUND", Symptom = "SYMPTOM", Clean = "CLEAN", Break = "BREAK", Bonus = "BONUS", Info = "INFO";
    public string Kind { get; set; } = Info;
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>A session of the test (two a day): who drove, with what plan, what happened halfway and what it left.</summary>
public sealed class TestSessionResponse
{
    public int Day { get; set; }
    /// <summary>1 = morning, 2 = afternoon.</summary>
    public int Number { get; set; }
    public string Focus { get; set; } = "";
    public int Slot { get; set; } = 1;
    public string DriverId { get; set; } = "";
    public int Laps { get; set; }
    public long LapMs { get; set; }
    /// <summary>Something unforeseen halfway: the session waits for an answer (0 or 1) to go on.</summary>
    public string? EventId { get; set; }
    public string EventTitle { get; set; } = "";
    public string EventText { get; set; } = "";
    public List<TestAnswerResponse> Answers { get; set; } = new();
    public int? Answer { get; set; }
    public bool Done { get; set; }
    /// <summary>Nobody ran it: the engineers did it on their own, with less to show for it.</summary>
    public bool Auto { get; set; }
    /// <summary>The evidence in the session's area before and after it.</summary>
    public double Before { get; set; }
    public double After { get; set; }
    public List<TestNewsResponse> News { get; set; } = new();
}

/// <summary>What the engineers make of a team's real pace: between two laps.</summary>
public sealed class PaceEstimateResponse
{
    public string TeamId { get; set; } = "";
    public long LowMs { get; set; }
    public long HighMs { get; set; }
    /// <summary>Who manages it ("" = the computer).</summary>
    public string Player { get; set; } = "";
}

/// <summary>A team's test: what it has found, its sessions and its idea of the grid.</summary>
public sealed class PreseasonTestResponse
{
    /// <summary>The test day that is on (1–3), or 0 before and after.</summary>
    public int Day { get; set; }
    /// <summary>The next session to run today (1 or 2; 0 = nothing left today).</summary>
    public int NextSession { get; set; }
    public List<TestAreaResponse> Areas { get; set; } = new();
    public List<TestSessionResponse> Sessions { get; set; } = new();
    /// <summary>How well the rivals are known (0–100) and where each team really is.</summary>
    public int Scouting { get; set; }
    public List<PaceEstimateResponse> Estimates { get; set; } = new();
    /// <summary>How much quicker (negative) or slower our car is now than when it set the last sheet (ms): new parts, problems solved.</summary>
    public long SinceSheetMs { get; set; }
    /// <summary>The problems the car took to the season and still has (once a race has shown them).</summary>
    public List<CarIssueResponse> Carried { get; set; } = new();
}

/// <summary>The five days of the preseason: the car launch, three of test, the board meeting.</summary>
public static class PreseasonPhase
{
    public const string Test = "TEST", Launch = "LAUNCH", Board = "BOARD";
}

public sealed class PreseasonResponse
{
    public bool Open { get; set; }
    /// <summary>LAUNCH (day 1), TEST (days 2–4) or BOARD (day 5).</summary>
    public string Phase { get; set; } = PreseasonPhase.Test;
    /// <summary>Day of the preseason (1–5).</summary>
    public int Day { get; set; }
    /// <summary>The board's proposal (from the test), and the objectives it would accept (one bolder, one safer).</summary>
    public string? Proposed { get; set; }
    /// <summary>Where the test put the team (average of its daily places).</summary>
    public double? TestPlace { get; set; }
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
    /// <summary>The test session by session (null: this preseason began with the older, simpler test: days 1–3, launch on day 4).</summary>
    public PreseasonTestResponse? Test { get; set; }
    /// <summary>The cars presented so far (the rivals' and ours).</summary>
    public List<CarLaunchResponse> Launched { get; set; } = new();
    /// <summary>What can be asked of the board at its meeting, how many times more, and the deal as it stands.</summary>
    public List<BoardConditionResponse> Conditions { get; set; } = new();
    public int AsksLeft { get; set; }
    public BoardTermsResponse Agreed { get; set; } = new();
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
    /// <summary>Presents the car now, with the launch chosen (it is paid and can't be changed).</summary>
    public bool? Present { get; set; }
    /// <summary>Asks the board for a condition (it answers at once).</summary>
    public string? Condition { get; set; }
    /// <summary>Runs today's next session with this plan and the driver of this car (1 or 2).</summary>
    public string? RunFocus { get; set; }
    public int? RunSlot { get; set; }
    /// <summary>Answers what came up in the session on track (0 or 1).</summary>
    public int? Answer { get; set; }
}
