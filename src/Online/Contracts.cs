using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DemoRacing.Online;

// Wire contracts shared with the web client (MotorsportManagerSimulatorv2/src/models) and the Fastify API.
// Same JSON shape (camelCase, string enums), so the HTTP client can talk to the real server unchanged.

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <summary>The API envelope: <c>{ isSuccess, isFailure, value }</c> or <c>{ ..., error }</c>.</summary>
public sealed class ApiResult<T>
{
    public bool IsSuccess { get; init; }
    public bool IsFailure => !IsSuccess;
    public T? Value { get; init; }
    public ApiError? Error { get; init; }

    public static ApiResult<T> Ok(T value) => new() { IsSuccess = true, Value = value };
    public static ApiResult<T> Fail(string name, string message, int httpStatus = 400) =>
        new() { IsSuccess = false, Error = new ApiError { Name = name, Message = message, HttpStatus = httpStatus } };
}

public sealed class ApiError
{
    public string Name { get; init; } = "";
    public string Message { get; init; } = "";
    public int HttpStatus { get; init; }
}

public static class LeagueStatus
{
    public const string Waiting = "waiting";
    public const string DriverAuction = "driver_auction";
    public const string StaffNegotiations = "staff_negotiations";
    public const string Preseason = "preseason";
    public const string Season = "season";
    /// <summary>Between seasons: final standings, prize money; the next season starts from here.</summary>
    public const string Offseason = "offseason";
    public const string Closed = "closed";

    public static readonly string[] Order = { Waiting, DriverAuction, StaffNegotiations, Preseason, Season, Offseason, Closed };
}

public sealed class LeagueResponse : IJsonOnDeserialized
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Status { get; set; } = LeagueStatus.Waiting;
    /// <summary>The last season whose constructors' prize money has been paid (right after its last Grand Prix).</summary>
    public int PrizesPaidSeason { get; set; }
    /// <summary>"public" or "private".</summary>
    public string Type { get; set; } = "public";
    public string? JoinCode { get; set; }
    public int MaxPlayers { get; set; }
    /// <summary>When the creator starts the league, the seats still empty go to the game's AI.</summary>
    public bool FillWithAi { get; set; } = true;
    public List<string> Players { get; set; } = new();
    public string OwnerId { get; set; } = "";
    public string CurrentSeasonId { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    /// <summary>Track ids of the season's rounds, in order (picked when the league is created).</summary>
    public List<string> Calendar { get; set; } = new();
    /// <summary>1-based season number (seasons follow one another; eras change every few).</summary>
    public int SeasonNumber { get; set; } = 1;
    /// <summary>The regulations in force (<c>Eras</c> id).</summary>
    public string EraId { get; set; } = DemoRacing.Domain.Eras.StartId;
    public int EraStartSeason { get; set; } = 1;
    /// <summary>The era voted for next (from mid-season of the era's last season), or null.</summary>
    public string? NextEraId { get; set; }
    /// <summary>The league's own copies of the regulations it uses (only those that aren't the game's as they are).</summary>
    public List<DemoRacing.Domain.Era> Regulations { get; set; } = new();
    /// <summary>What wears the regulation out: <c>PressureCause</c> id → points so far (100 in all = the FIA changes it).</summary>
    public Dictionary<string, double> Pressure { get; set; } = new();
    /// <summary>The season the FIA announced as this regulation's last (0 = none yet), and what broke it.</summary>
    public int EraLastSeason { get; set; }
    public string? EraCause { get; set; }
    /// <summary>The sporting rules in force, as the season votes have left them.</summary>
    public DemoRacing.Domain.SportingRules Rules { get; set; } = new();
    /// <summary>Today in the game's calendar (yyyy-MM-dd): the season's 1 January plus the real days since it started.</summary>
    public string CurrentDate { get; set; } = "";
    public List<int> RaceWeekdays { get; set; } = new() { 0 };
    public int RaceHour { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultRaceHour;
    public int AuctionDays { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultAuctionDays;
    public int StaffDays { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultStaffDays;
    public int PreseasonDays { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultPreseasonDays;
    /// <summary>Days of the contract window after the last Grand Prix.</summary>
    public int ContractDays { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultContractDays;
    /// <summary>Real date (yyyy-MM-dd) of day 0: the day the league started.</summary>
    public string StartDate { get; set; } = "";
    /// <summary>Day (since the start) the current season began.</summary>
    public int SeasonStartDay { get; set; }
    /// <summary>Last day whose events have been processed.</summary>
    public int ProcessedDay { get; set; }
    /// <summary>The current season's race days (day indices), one per round.</summary>
    public List<int> RaceDays { get; set; } = new();
    /// <summary>Days skipped by hand (local leagues and tests only).</summary>
    public int DayOffset { get; set; }
    /// <summary>
    /// A test league online: its creator can skip days, bring the Grand Prix forward and send its result
    /// from his phone. Everything else works as in a real league.
    /// </summary>
    public bool TestMode { get; set; }
    /// <summary>Test leagues: the round brought forward and when it starts (local time, yyyy-MM-ddTHH:mm:ss).</summary>
    public int TestRaceRound { get; set; }
    public string? TestRaceAt { get; set; }

    /// <summary>Its regulations can be looked up from here on (<c>Eras.Get</c>).</summary>
    public void OnDeserialized() => DemoRacing.Domain.Eras.Learn(Regulations);
}

public sealed class CreateLeagueRequest
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Type { get; set; } = "public";
    public int MaxPlayers { get; set; } = 10;
    /// <summary>Seats nobody took are filled by the AI when the creator starts the league.</summary>
    public bool FillWithAi { get; set; } = true;
    public string OwnerId { get; set; } = "";
    /// <summary>Circuits to race (track ids). Empty = the full calendar; the server keeps the season order.</summary>
    public List<string> Calendar { get; set; } = new();
    /// <summary>Weekdays with a Grand Prix (0 = Sunday … 6 = Saturday). Empty = Sundays.</summary>
    public List<int> RaceWeekdays { get; set; } = new();
    /// <summary>Local hour the Grand Prix starts, live for everyone.</summary>
    public int RaceHour { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultRaceHour;
    public int AuctionDays { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultAuctionDays;
    public int StaffDays { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultStaffDays;
    public int PreseasonDays { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultPreseasonDays;
    /// <summary>Days of the contract window after the last Grand Prix.</summary>
    public int ContractDays { get; set; } = DemoRacing.Domain.LeagueSchedule.DefaultContractDays;
    /// <summary>A test league (online): the creator moves the time and the Grand Prix by hand.</summary>
    public bool TestMode { get; set; }
}

public sealed class AddParticipantRequest
{
    public string PlayerId { get; set; } = "";
    public string? JoinCode { get; set; }
}

public sealed class ParticipantResponse
{
    public string Id { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Avatar { get; set; } = "";
    /// <summary>Game client only: a computer-run manager filling a seat (local server).</summary>
    public bool IsBot { get; set; }
}

public sealed class Country
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class TeamBranding
{
    public string PrimaryColor { get; set; } = "#ffffff";
    public string SecondaryColor { get; set; } = "#15151e";
    public string Abbreviation { get; set; } = "";
}

public sealed class TeamResponse
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public Country Country { get; set; } = new();
    public TeamBranding Branding { get; set; } = new();
}

public sealed class Payroll
{
    public long Available { get; set; }
    public long Committed { get; set; }
    public long Remaining => Available - Committed;
}

public sealed class TeamFinances
{
    public long TransferBudget { get; set; }
    public Payroll DriverPayroll { get; set; } = new();
    public Payroll StaffPayroll { get; set; } = new();
    public long DevelopmentBudget { get; set; }
    /// <summary>Cash: race income minus race expenses through the season.</summary>
    public long Balance { get; set; }
}

public sealed class LeagueTeamResponse
{
    /// <summary>The team's preseason (launch, board objective, car concept, test programmes).</summary>
    public PreseasonPlan? Preseason { get; set; }
    /// <summary>The fuel company the team has signed with (null = the standard fuel, see <see cref="FuelSuppliers"/>).</summary>
    public string? FuelSupplier { get; set; }
    /// <summary>Wind tunnel hours in the bank (granted each Grand Prix by the sliding scale).</summary>
    public double TunnelHours { get; set; } = 16;
    public string Id { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public string TeamId { get; set; } = "";
    public List<string> DriverIds { get; set; } = new();
    public List<string> CarIds { get; set; } = new();
    public List<string> StaffIds { get; set; } = new();
    public TeamFinances Finances { get; set; } = new();
    public string? AssignedPlayerId { get; set; }
    /// <summary>Facility → level (1..5); missing = 1.</summary>
    public Dictionary<string, int> Facilities { get; set; } = new();
    /// <summary>What each building specialises in: "Factory3" → id (<see cref="DemoRacing.Domain.Specialties"/>).</summary>
    public Dictionary<string, string> Specialties { get; set; } = new();
    /// <summary>Where it finished last season in the constructors' (0 = none yet): sets what works cost.</summary>
    public int LastPlace { get; set; }
    /// <summary>The academy's candidates of <see cref="AcademySeason"/> (driver keys).</summary>
    public List<string> AcademyCandidates { get; set; } = new();
    public int AcademySeason { get; set; }
    /// <summary>Facility works in progress, or null.</summary>
    public FacilityWorks? Works { get; set; }
    /// <summary>Spent this season on designs, repairs and transition work (what the budget cap limits).</summary>
    public long SeasonSpent { get; set; }
    /// <summary>Transition work for the next era: department → invested.</summary>
    public Dictionary<string, long> Prep { get; set; } = new();
    /// <summary>The team's custom livery, or null for its real one.</summary>
    public LiveryResponse? Livery { get; set; }
    /// <summary>This weekend's pit crew plan: <see cref="WeekendPlan"/> NORMAL, TRAIN or REST.</summary>
    public string PitPlan { get; set; } = WeekendPlan.Normal;
    /// <summary>The pit crew's tiredness, 0 (fresh) to 1 (exhausted).</summary>
    public double PitFatigue { get; set; }
    /// <summary>What the department chiefs work on: <see cref="WeekendPlan"/> CURRENT or NEXT_ERA.</summary>
    public string ChiefFocus { get; set; } = WeekendPlan.Current;
    /// <summary>Days into the next-era focus (the current designs move every other day).</summary>
    public int FocusDays { get; set; }
    /// <summary>The split of dry sets for the next Grand Prix [soft, medium, hard] (null = the engineer's).</summary>
    public int[]? TyreAllocation { get; set; }
    /// <summary>The sponsor contract whose objective the team races for in the next Grand Prix (null = the easiest one).</summary>
    public string? SponsorTarget { get; set; }
}

/// <summary>The weekend decisions of a team's staff.</summary>
public static class WeekendPlan
{
    public const string Normal = "NORMAL";
    /// <summary>The crew rehearses stops all weekend: quicker on Sunday, more tired afterwards.</summary>
    public const string Train = "TRAIN";
    /// <summary>The crew rests: a little slower on Sunday, recovers.</summary>
    public const string Rest = "REST";
    /// <summary>The chiefs push the current car (designs at full speed).</summary>
    public const string Current = "CURRENT";
    /// <summary>The chiefs work on next era's car: free transition work, the current designs at half speed.</summary>
    public const string NextEra = "NEXT_ERA";
}

/// <summary>Body of PUT /leagues/{id}/teams/{teamId}/tyres: the dry sets for the next Grand Prix.</summary>
public sealed class TyreAllocationRequest
{
    public int Soft { get; set; }
    public int Medium { get; set; }
    public int Hard { get; set; }
}

/// <summary>Body of PUT /leagues/{id}/teams/{teamId}/weekend-plan (null = leave as is).</summary>
public sealed class WeekendPlanRequest
{
    public string? PitPlan { get; set; }
    public string? ChiefFocus { get; set; }
}

/// <summary>A custom livery: a <c>LiveryTemplate</c> name and three colours (#RRGGBB).</summary>
public sealed class LiveryResponse
{
    public string Template { get; set; } = "Classic";
    public string Primary { get; set; } = "#d8001f";
    public string Secondary { get; set; } = "#15151a";
    public string Accent { get; set; } = "#f2f2f2";
}

public sealed class SetLiveryRequest
{
    /// <summary>The new livery, or null to go back to the team's real one.</summary>
    public LiveryResponse? Livery { get; set; }
}

public sealed class FacilityWorks
{
    /// <summary>Changing a specialty instead of going up a level: the tier (3 or 5) and the new one.</summary>
    public int Tier { get; set; }
    public string? Specialty { get; set; }
    public string Facility { get; set; } = "";
    public int TargetLevel { get; set; }
    public int DaysLeft { get; set; }
}

public static class StaffRole
{
    public const string RaceEngineer = "RACE_ENGINEER";
    public const string DepartmentChief = "DEPARTMENT_CHIEF";
    public const string PitCrew = "PIT_CREW";
    public static readonly string[] All = { RaceEngineer, DepartmentChief, PitCrew };
}

public static class Department
{
    public const string Aero = "AERO";
    public const string Chassis = "CHASSIS";
    public const string Powertrain = "POWERTRAIN";
    public static readonly string[] All = { Aero, Chassis, Powertrain };
}

/// <summary><c>{ kind: "driver", driverSlot }</c> or <c>{ kind: "department", department }</c>.</summary>
public sealed class StaffAssignment
{
    public string Kind { get; set; } = "driver";
    public int? DriverSlot { get; set; }
    public string? Department { get; set; }

    public static StaffAssignment ForDriver(int slot) => new() { Kind = "driver", DriverSlot = slot };
    public static StaffAssignment ForDepartment(string department) => new() { Kind = "department", Department = department };
    public bool SameSlot(StaffAssignment? other) =>
        other != null && other.Kind == Kind && other.DriverSlot == DriverSlot && other.Department == Department;
}

public sealed class StaffContract
{
    public long Salary { get; set; }
    public int Seasons { get; set; }
}

public sealed class StaffMemberResponse
{
    public string Id { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public Country Country { get; set; } = new();
    public string DateOfBirth { get; set; } = "";
    public string Role { get; set; } = StaffRole.RaceEngineer;
    public Dictionary<string, int> BaseStats { get; set; } = new();
    public Dictionary<string, int> PotentialBaseStats { get; set; } = new();
    /// <summary>Department chiefs: the departments (<see cref="Department"/>) they know best; empty for other roles.</summary>
    public List<string> Specialties { get; set; } = new();
    /// <summary>A real person of the 2026 grid (<see cref="StaffRoster"/>), not a generated one.</summary>
    public bool Real { get; set; }
}

public sealed class LeagueStaffMarketItemResponse
{
    public string Id { get; set; } = "";
    /// <summary>Times this member has been signed in the league (each time he is free again, a new contest).</summary>
    public int Signings { get; set; }
    /// <summary>
    /// The negotiation shared by every team that wants him while he is free: the id of its «Cronómetro a
    /// ciegas» (who negotiates first). It changes each time he signs for someone.
    /// </summary>
    public string ContestId => StaffContest.Id(Id, Signings);
    public string StaffId { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public string Role { get; set; } = StaffRole.RaceEngineer;
    public Dictionary<string, int> Stats { get; set; } = new();
    public Dictionary<string, int> PotentialStats { get; set; } = new();
    public Dictionary<string, int> Form { get; set; } = new();
    public StaffContract? Contract { get; set; }
    public StaffAssignment? Assignment { get; set; }
    public string? LeagueTeamId { get; set; }
    /// <summary>The member's traits (<see cref="StaffTraits"/> codes; fixed for each person).</summary>
    public List<string> Traits { get; set; } = new();
    /// <summary>Race engineer: the driver he has been working with and their races together (chemistry).</summary>
    public string? ChemistryDriver { get; set; }
    public int ChemistryRaces { get; set; }
}

public sealed class HireStaffRequest
{
    public long Salary { get; set; }
    public int Seasons { get; set; }
    public StaffAssignment Assignment { get; set; } = new();
}

public sealed class StaffChangeResponse
{
    public LeagueStaffMarketItemResponse Staff { get; set; } = new();
    public LeagueTeamResponse LeagueTeam { get; set; } = new();
}

public sealed class StaffExpectation
{
    public long BaseWeeklySalary { get; set; }
    public int PreferredSeasons { get; set; }
    public StaffAssignment? PreferredAssignment { get; set; }
}

public sealed class StaffNegotiationResponse
{
    public string Id { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    public string LeagueStaffId { get; set; } = "";
    /// <summary>The shared negotiation for this member (see <see cref="LeagueStaffMarketItemResponse.ContestId"/>).</summary>
    public string ContestId { get; set; } = "";
    /// <summary>OPEN, ACCEPTED or REJECTED.</summary>
    public string Status { get; set; } = "OPEN";
    public int Patience { get; set; }
    public StaffExpectation Expectation { get; set; } = new();
}

public sealed class ProposalRequest
{
    public long Salary { get; set; }
    public int Seasons { get; set; }
    public StaffAssignment Assignment { get; set; } = new();
}

/// <summary>accepted (score, staff, leagueTeam) · countered (score, expectedWeeklySalary, patienceLeft) · broken.</summary>
public sealed class ProposalOutcome
{
    public string Kind { get; set; } = "countered";
    public int? Score { get; set; }
    public long? ExpectedWeeklySalary { get; set; }
    public int? PatienceLeft { get; set; }
    public LeagueStaffMarketItemResponse? Staff { get; set; }
    public LeagueTeamResponse? LeagueTeam { get; set; }
}

public sealed class ProposalResponse
{
    public StaffNegotiationResponse Negotiation { get; set; } = new();
    public ProposalOutcome Outcome { get; set; } = new();
}

public sealed class DriverIdentity
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public Country Country { get; set; } = new();
    public string DateOfBirth { get; set; } = "";
}

/// <summary>A youngster in an academy: what he works on and his season in the junior categories.</summary>
public sealed class JuniorRecord
{
    /// <summary><see cref="DemoRacing.Domain.Academy.Focuses"/>: ALL, SPEED, RACING or HEAD.</summary>
    public string Focus { get; set; } = "ALL";
    /// <summary>The season he joined.</summary>
    public int Since { get; set; }
    public int Races { get; set; }
    public int Points { get; set; }
    public int Wins { get; set; }
    public int Podiums { get; set; }
    /// <summary>Where he finished the last race (0 = none yet).</summary>
    public int Last { get; set; }
}

public static class AcademyActions
{
    public const string Sign = "SIGN", Focus = "FOCUS", Promote = "PROMOTE", Loan = "LOAN", Sell = "SELL", Release = "RELEASE";
}

public sealed class AcademyActionRequest
{
    public string Action { get; set; } = "";
    public string DriverId { get; set; } = "";
    public string Focus { get; set; } = "ALL";
    /// <summary>Promote with both seats taken: who leaves.</summary>
    public string? ReleaseDriverId { get; set; }
}

/// <summary>A cadet, or a candidate, as his team sees him: his potential is only a range.</summary>
public sealed class CadetView
{
    public string DriverId { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Country { get; set; } = "";
    public int Age { get; set; }
    public int Overall { get; set; }
    public int PotentialLow { get; set; }
    public int PotentialHigh { get; set; }
    public Dictionary<string, int> Stats { get; set; } = new();
    public JuniorRecord? Junior { get; set; }
    /// <summary>Team (id) he is on loan to.</summary>
    public string? LoanedTo { get; set; }
    /// <summary>Team that would buy him now and what it pays; team that would take him on loan (null = nobody).</summary>
    public string? Buyer { get; set; }
    public long Price { get; set; }
    public string? LoanTo { get; set; }
    /// <summary>What it asks for the seat (0 = nothing).</summary>
    public long LoanFee { get; set; }
}

/// <summary>GET/POST /leagues/{id}/teams/{teamId}/academy</summary>
public sealed class AcademyResponse
{
    public int Level { get; set; }
    public int Slots { get; set; }
    public int Season { get; set; }
    public long Balance { get; set; }
    public List<CadetView> Cadets { get; set; } = new();
    public List<CadetView> Candidates { get; set; } = new();
}

public sealed class LeagueDriverResponse
{
    public string Id { get; set; } = "";
    public string DriverId { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public DriverIdentity Identity { get; set; } = new();
    public Dictionary<string, int> Stats { get; set; } = new();
    public Dictionary<string, int> PotentialStats { get; set; } = new();
    public int Overall { get; set; }
    public int Potential { get; set; }
    public Dictionary<string, int> Form { get; set; } = new();
    public long MarketValue { get; set; }
    /// <summary>Overall before any training (Overall = this + the trained points' weight).</summary>
    public int BaseOverall { get; set; }
    /// <summary>Experience towards the next improvement point (0..DriverProgression.XpPerPoint).</summary>
    public int Xp { get; set; }
    /// <summary>His age this season (0 in leagues saved before drivers aged, until the server works it out).</summary>
    public int Age { get; set; }
    /// <summary>He has announced that this season is his last.</summary>
    public bool Retiring { get; set; }
    /// <summary>The last season he raced (0 = still active). Retired drivers stay for the records.</summary>
    public int RetiredSeason { get; set; }
    /// <summary>The league team whose academy he is in (null = none): he isn't on the market.</summary>
    public string? AcademyTeamId { get; set; }
    /// <summary>The league team that has lent him this season: he goes back to its academy.</summary>
    public string? LoanFrom { get; set; }
    /// <summary>His time in an academy (null if he has never been in one).</summary>
    public JuniorRecord? Junior { get; set; }
    /// <summary>Learning rate in % (100 = normal), set by age and the driver.</summary>
    public int XpRate { get; set; }
    /// <summary>Improvement points earned and not yet spent.</summary>
    public int ImprovementPoints { get; set; }
    /// <summary>Points trained into each stat (roster scale), applied to him on race day.</summary>
    public Dictionary<string, int> Trained { get; set; } = new();
    /// <summary>Experience gained in the last Grand Prix (for the screen).</summary>
    public int LastXp { get; set; }
    /// <summary>Season salary while he has a seat (0 for a free agent).</summary>
    public long Salary { get; set; }
    /// <summary>Races done when he last changed team (he can't move again until the next race).</summary>
    public int? MovedAtRound { get; set; }
    /// <summary>Last season of his contract (0 while he has no seat).</summary>
    public int ContractUntil { get; set; }
    /// <summary>1 = the team's number one, 2 = its second driver (0 while he has no seat).</summary>
    public int Role { get; set; }
    /// <summary>He has rescinded: he leaves at the end of the season unless his team signs him again.</summary>
    public bool Leaving { get; set; }
    /// <summary>The season he last asked for a raise (once a season).</summary>
    public int RaiseSeason { get; set; }
    /// <summary>
    /// Points on every stat for this whole season, earned by the last one (champion +2, the rest of the
    /// podium and the best young driver +1); unlike form it doesn't ease after races.
    /// </summary>
    public int SeasonBonus { get; set; }
    /// <summary>Why he has it ("Campeón de la T1"), null without one.</summary>
    public string? SeasonBonusReason { get; set; }
}

public static class DriverOfferStatus
{
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    /// <summary>He said no (it fell short of what he wants).</summary>
    public const string Rejected = "rejected";
    /// <summary>He signed for someone else, or the offer could no longer go through.</summary>
    public const string Lost = "lost";
    public const string Withdrawn = "withdrawn";
}

/// <summary>An offer for a driver in the contract window: he chooses among his offers every midnight.</summary>
public sealed class DriverOfferResponse
{
    public string Id { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    public string DriverId { get; set; } = "";
    /// <summary>Per season.</summary>
    public long Salary { get; set; }
    public int Seasons { get; set; }
    public int Role { get; set; }
    /// <summary>Your driver who makes room, when both seats are taken for next season.</summary>
    public string? ReleaseDriverId { get; set; }
    /// <summary>Release clause paid to his team (a driver still under contract), else 0.</summary>
    public long Clause { get; set; }
    public string Status { get; set; } = DriverOfferStatus.Pending;
    public string? Message { get; set; }
    public int Day { get; set; }
    public int Season { get; set; }
}

public sealed class DriverOfferRequest
{
    public string DriverId { get; set; } = "";
    public long Salary { get; set; }
    public int Seasons { get; set; } = 2;
    public int Role { get; set; } = 2;
    public string? ReleaseDriverId { get; set; }
}

/// <summary>What a driver wants: a salary per season, a contract length and whether he wants to lead.</summary>
public sealed class DriverAsk
{
    public long Salary { get; set; }
    public int Seasons { get; set; }
    public bool WantsLead { get; set; }
}

/// <summary>A driver as the contracts screen shows him to one team.</summary>
public sealed class ContractDriverResponse
{
    public string DriverId { get; set; } = "";
    /// <summary>His team (league team id), null for a free agent.</summary>
    public string? LeagueTeamId { get; set; }
    public long Salary { get; set; }
    public int ContractUntil { get; set; }
    public int Role { get; set; }
    public bool Leaving { get; set; }
    /// <summary>His contract ends this season (or he rescinded): anyone may sign him without a clause.</summary>
    public bool Expiring { get; set; }
    public bool Free { get; set; }
    /// <summary>What signing him costs his team while under contract (0 when expiring or free).</summary>
    public long Clause { get; set; }
    /// <summary>During the season, a free agent's one-off signing fee.</summary>
    public long SigningFee { get; set; }
    /// <summary>What he asks of this team.</summary>
    public DriverAsk Ask { get; set; } = new();
    /// <summary>How much this team appeals to him (0..10 points of the offer score).</summary>
    public int Appeal { get; set; }
    /// <summary>Offers waiting for tonight (any team's).</summary>
    public int Offers { get; set; }
    public string? MyOfferId { get; set; }
}

public sealed class ContractsResponse
{
    /// <summary>The contract window is open (after the last Grand Prix).</summary>
    public bool Window { get; set; }
    public int Season { get; set; }
    public int ContractDays { get; set; }
    public string? ClosesAt { get; set; }
    public long ClosesInSeconds { get; set; }
    /// <summary>Seconds to the next midnight, when drivers choose.</summary>
    public long DecidesInSeconds { get; set; }
    /// <summary>Grands Prix left before the window opens (during the season).</summary>
    public int RacesToWindow { get; set; }
    /// <summary>The score an offer needs (0..100).</summary>
    public int Threshold { get; set; }
    public long Balance { get; set; }
    public List<ContractDriverResponse> Mine { get; set; } = new();
    public List<ContractDriverResponse> Market { get; set; } = new();
    /// <summary>Your offers this window, whatever came of them.</summary>
    public List<DriverOfferResponse> Offers { get; set; } = new();
}

/// <summary>A driver asking for a raise mid-season: the negotiation inside his message.</summary>
public sealed class RaiseNegotiation
{
    public long CurrentSalary { get; set; }
    public int CurrentUntil { get; set; }
    public int CurrentRole { get; set; }
    public long AskSalary { get; set; }
    public int AskUntil { get; set; }
    public bool WantsLead { get; set; }
    /// <summary>Seasons the new contract may run to.</summary>
    public int MinUntil { get; set; }
    public int MaxUntil { get; set; }
    public int Patience { get; set; }
    public int MaxPatience { get; set; }
    /// <summary>His answer to the last proposal.</summary>
    public string? LastReply { get; set; }
    public int? LastScore { get; set; }
}

public sealed class RaiseProposalRequest
{
    public long Salary { get; set; }
    public int Until { get; set; }
    public int Role { get; set; } = 2;
}

/// <summary>A driver without a seat: anyone may sign him straight away.</summary>
public sealed class FreeAgentResponse
{
    public string DriverId { get; set; } = "";
    /// <summary>Paid once on signing.</summary>
    public long SigningFee { get; set; }
    /// <summary>His season salary from then on.</summary>
    public long Salary { get; set; }
}

/// <summary>A driver of another team on the market: what his team would want for him.</summary>
public sealed class ListedDriverResponse
{
    public string DriverId { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    /// <summary>For a computer-run team, the fee it accepts; null for another player (they decide).</summary>
    public long? AskingFee { get; set; }
    public long Salary { get; set; }
    /// <summary>Why he can't be bought now (he just moved), or null.</summary>
    public string? Locked { get; set; }
}

public static class TransferStatus
{
    public const string Pending = "PENDING";
    public const string Accepted = "ACCEPTED";
    public const string Rejected = "REJECTED";
    public const string Withdrawn = "WITHDRAWN";
    public const string Expired = "EXPIRED";
}

/// <summary>An offer from one team (the buyer) for a driver of another, with the fee and who leaves to make room.</summary>
public sealed class DriverTransferResponse
{
    public string Id { get; set; } = "";
    public string DriverId { get; set; } = "";
    public string FromLeagueTeamId { get; set; } = "";
    public string ToLeagueTeamId { get; set; } = "";
    public long Fee { get; set; }
    /// <summary>The buyer's driver who leaves for a free agent (null if the buyer has a free seat).</summary>
    public string? ReleaseDriverId { get; set; }
    public string Status { get; set; } = TransferStatus.Pending;
    /// <summary>Races done when it was made (it lapses at the next race).</summary>
    public int Round { get; set; }
    public string? Message { get; set; }
}

public sealed class DriverMarketResponse
{
    /// <summary>False during the auction (the market opens once it is over).</summary>
    public bool Open { get; set; }
    public List<FreeAgentResponse> FreeAgents { get; set; } = new();
    public List<ListedDriverResponse> Listed { get; set; } = new();
    /// <summary>Offers for your drivers.</summary>
    public List<DriverTransferResponse> Incoming { get; set; } = new();
    /// <summary>Your offers (this round's, whatever came of them).</summary>
    public List<DriverTransferResponse> Outgoing { get; set; } = new();
    /// <summary>What letting a driver go costs (a share of his salary).</summary>
    public double ReleaseShare { get; set; }
}

public sealed class SignFreeAgentRequest
{
    public string DriverId { get; set; } = "";
    /// <summary>Your driver who leaves (required when both seats are taken).</summary>
    public string? ReleaseDriverId { get; set; }
}

public sealed class TransferOfferRequest
{
    public string DriverId { get; set; } = "";
    public long Fee { get; set; }
    public string? ReleaseDriverId { get; set; }
}

public sealed class RespondTransferRequest
{
    public bool Accept { get; set; }
}

public sealed class SponsorOfferResponse
{
    public string Id { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    public string SponsorId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Sector { get; set; } = "";
    public int Prestige { get; set; }
    /// <summary>A <c>SponsorSlot</c> name: Main, FrontWing, RearWing, Nose.</summary>
    public string Slot { get; set; } = "";
    public long Upfront { get; set; }
    public long PerRace { get; set; }
    public long Bonus { get; set; }
    /// <summary>A <c>SponsorObjective</c> name.</summary>
    public string Objective { get; set; } = "";
    public int Races { get; set; }
    /// <summary>Races already done when the offer came (offers last until the next race).</summary>
    public int Round { get; set; }
}

public sealed class SponsorContractResponse
{
    public string Id { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    public string SponsorId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Sector { get; set; } = "";
    public int Prestige { get; set; }
    public string Slot { get; set; } = "";
    public long PerRace { get; set; }
    public long Bonus { get; set; }
    public string Objective { get; set; } = "";
    public int Races { get; set; }
    public int RacesLeft { get; set; }
    public int BonusesWon { get; set; }
    /// <summary>Races its objective was the one the team went for.</summary>
    public int Chosen { get; set; }
    /// <summary>Money received so far (signing included).</summary>
    public long Paid { get; set; }
}

public sealed class SponsorsResponse
{
    public List<SponsorContractResponse> Contracts { get; set; } = new();
    public List<SponsorOfferResponse> Offers { get; set; } = new();
    /// <summary>The team's place in the constructors' table (0 = no race yet): what offers it attracts.</summary>
    public int Standing { get; set; }
    public int MaxPrestige { get; set; }
    public long Balance { get; set; }
    /// <summary>The contract whose objective counts in the next Grand Prix: the only bonus the team can earn (null = no sponsors).</summary>
    public string? TargetId { get; set; }
    /// <summary>The team chose it (otherwise it is the easiest one).</summary>
    public bool TargetChosen { get; set; }
}

/// <summary>Body of PUT /leagues/{id}/teams/{teamId}/sponsor-target: the contract to race for in the next Grand Prix.</summary>
public sealed class SponsorTargetRequest
{
    public string ContractId { get; set; } = "";
}

public sealed class SignSponsorRequest
{
    public string OfferId { get; set; } = "";
    /// <summary>The only deal there is: the offer as it comes. Older versions of the game also ask for "Upfront" or "PerRace", which are refused.</summary>
    public string Deal { get; set; } = AsOffered;
    public const string AsOffered = "Balanced";
}

public sealed class TrainDriverRequest
{
    public string LeagueTeamId { get; set; } = "";
    public string Stat { get; set; } = "";
}

/// <summary>hidden · range (min..max) · exact (value).</summary>
public sealed class StatReveal
{
    public string State { get; set; } = "hidden";
    public int? Min { get; set; }
    public int? Max { get; set; }
    public int? Value { get; set; }
}

public sealed class AuctionPublicInfo
{
    /// <summary>Hidden (null) in the first round; revealed from the second.</summary>
    public Country? Country { get; set; }
    public int? Age { get; set; }
    public StatReveal? OverallState { get; set; }
}

public sealed class AuctionWinner
{
    public string TeamId { get; set; } = "";
    public long Amount { get; set; }
}

public sealed class DriverAuctionResponse
{
    public string Id { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public string DriverId { get; set; } = "";
    /// <summary>OPEN or CLOSED.</summary>
    public string Status { get; set; } = "OPEN";
    public string StartsAt { get; set; } = "";
    public string EndsAt { get; set; } = "";
    public int? CurrentPhase { get; set; }
    public string? PhaseName { get; set; }
    public long? MinBid { get; set; }
    /// <summary>When the current round closes (league time, yyyy-MM-ddTHH:mm:ss); null once the auction is over.</summary>
    public string? PhaseEndsAt { get; set; }
    /// <summary>Seconds left in the current round when this was sent (count down from it on the device).</summary>
    public long? PhaseEndsInSeconds { get; set; }
    public string MaskedCode { get; set; } = "";
    public AuctionPublicInfo PublicInfo { get; set; } = new();
    public bool IdentityRevealed { get; set; }
    public string? DriverName { get; set; }
    public int? Overall { get; set; }
    public Dictionary<string, StatReveal> Stats { get; set; } = new();
    public int BidCount { get; set; }
    /// <summary>NONE, LOW, MEDIUM or HIGH.</summary>
    public string InterestLevel { get; set; } = "NONE";
    public long? YourBid { get; set; }
    public AuctionWinner? Winner { get; set; }
    /// <summary>Two or more teams want him: the top bid is public; it wins at the end of a round nobody beats it.</summary>
    public bool Disputed { get; set; }
    public long? TopBid { get; set; }
    public string? TopTeamId { get; set; }
}

public sealed class PlaceBidRequest
{
    public long Amount { get; set; }
    public string IdempotencyKey { get; set; } = "";
}

/// <summary>A realtime league message (<c>/ws/leagues/{id}</c>): type + raw payload.</summary>
public sealed class RealtimeMessage
{
    public string Type { get; set; } = "";
    public string? EventId { get; set; }
    public JsonElement Payload { get; set; }
}

// ---------- Season: calendar, results, points and race finances ----------

public static class RoundStatus
{
    public const string Done = "done";
    public const string Next = "next";
    public const string Upcoming = "upcoming";
}

public sealed class CalendarRound
{
    /// <summary>1-based round number.</summary>
    public int Round { get; set; }
    public string TrackId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";
    public string Status { get; set; } = RoundStatus.Upcoming;
    public string? WinnerDriverId { get; set; }
    public string? WinnerTeamId { get; set; }
}

/// <summary>One car in a race result, as the client sends it.</summary>
public sealed class RaceEntry
{
    public string CarId { get; set; } = "";
    public string TeamId { get; set; } = "";
    /// <summary>Stable driver key (<c>Drivers.KeyOf</c>), the same id the league drivers use.</summary>
    public string DriverId { get; set; } = "";
    /// <summary>Classified position, 1..22 (retired cars at the back, in the order they stopped).</summary>
    public int Position { get; set; }
    public bool Retired { get; set; }
    public int PitStops { get; set; }
    /// <summary>Mechanical failure: the part that broke (a <c>CarPartType</c> name), or null.</summary>
    public string? FailedPart { get; set; }
    /// <summary>Filled by the server.</summary>
    public int Points { get; set; }
    /// <summary>Where the car started (0 = unknown, races recorded before the post-race report).</summary>
    public int Grid { get; set; }
    /// <summary>Its fastest lap in the race (ms; 0 = none).</summary>
    public long BestLapMs { get; set; }
    /// <summary>Laps completed.</summary>
    public int Laps { get; set; }
    public int Overtakes { get; set; }
    public int Mistakes { get; set; }
    public int Penalties { get; set; }

    /// <summary>The race facts of a car at the flag (the same for the player's, the auto and the live races).</summary>
    public RaceEntry WithStats(DemoRacing.Simulation.RaceCarState c)
    {
        Grid = c.GridPosition;
        BestLapMs = c.BestLap > 0 ? (long)System.Math.Round(c.BestLap * 1000) : 0;
        Laps = System.Math.Max(0, c.Lap - 1);
        Overtakes = c.Overtakes;
        Mistakes = c.Mistakes;
        Penalties = c.Penalties;
        return this;
    }
}

public sealed class RaceResultRequest
{
    /// <summary>1-based round this result is for (must be the next one).</summary>
    public int Round { get; set; }
    public string TrackId { get; set; } = "";
    public List<RaceEntry> Entries { get; set; } = new();
}

/// <summary>An income (positive) or expense (negative) of one race.</summary>
public sealed class MoneyLine
{
    public string Label { get; set; } = "";
    public long Amount { get; set; }
}

public sealed class TeamRaceFinances
{
    public string LeagueTeamId { get; set; } = "";
    public string TeamId { get; set; } = "";
    public List<MoneyLine> Lines { get; set; } = new();
    public long Income { get; set; }
    public long Expenses { get; set; }
    public long Net { get; set; }
    public long BalanceAfter { get; set; }
    public int Points { get; set; }
}

public sealed class RaceReportResponse
{
    public string Id { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public int Season { get; set; } = 1;
    public int Round { get; set; }
    public string TrackId { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public List<RaceEntry> Classification { get; set; } = new();
    public List<TeamRaceFinances> Finances { get; set; } = new();
}

public sealed class StandingRow
{
    public int Position { get; set; }
    /// <summary>Driver key (drivers' table) or team id (constructors').</summary>
    public string Id { get; set; } = "";
    /// <summary>The driver's current team (drivers' table) or the team itself.</summary>
    public string TeamId { get; set; } = "";
    public int Points { get; set; }
    public int Wins { get; set; }
    public int Podiums { get; set; }
    /// <summary>Best finish (99 = none).</summary>
    public int Best { get; set; }
}

public sealed class SeasonSummary
{
    public string LeagueId { get; set; } = "";
    public int Season { get; set; }
    public string EraId { get; set; } = "";
    public string DriverChampionId { get; set; } = "";
    public string DriverChampionTeamId { get; set; } = "";
    public int DriverPoints { get; set; }
    public string TeamChampionId { get; set; } = "";
    public int TeamPoints { get; set; }
}

public sealed class SeasonResponse
{
    public string LeagueId { get; set; } = "";
    public int Season { get; set; } = 1;
    public List<SeasonSummary> History { get; set; } = new();
    public List<CalendarRound> Calendar { get; set; } = new();
    /// <summary>1-based round to race next; Calendar.Count + 1 once the season is over.</summary>
    public int NextRound { get; set; } = 1;
    public List<StandingRow> Drivers { get; set; } = new();
    public List<StandingRow> Teams { get; set; } = new();
    public List<RaceReportResponse> Races { get; set; } = new();
}

// ---------- Car development (Motorsport Manager style) ----------

public sealed class CarPartResponse
{
    public string Id { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    /// <summary>A <c>CarPartType</c> name: FrontWing, RearWing, Engine, Gearbox, Suspension, Brakes.</summary>
    public string Type { get; set; } = "";
    /// <summary>"Motor Mk3": the design's generation.</summary>
    public string Name { get; set; } = "";
    public int Generation { get; set; }
    /// <summary>Stat points the part adds (0 = the common starting part).</summary>
    public int Performance { get; set; }
    public double Reliability { get; set; }
    /// <summary>1 = new; wears every race.</summary>
    public double Condition { get; set; } = 1;
    /// <summary>Car it is fitted to (1 or 2), or null in the parts store.</summary>
    public int? FittedTo { get; set; }
}

public sealed class DesignProjectResponse
{
    public string Id { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    public string Type { get; set; } = "";
    /// <summary>Conservative, Balanced or Aggressive.</summary>
    public string Approach { get; set; } = "";
    public int Units { get; set; }
    /// <summary>Days of manufacturing left (the parts arrive when it reaches 0).</summary>
    public int DaysLeft { get; set; }
    public int MinGain { get; set; }
    public int MaxGain { get; set; }
    public long Cost { get; set; }
    /// <summary>Expected reliability and the odds of a better or worse part than expected.</summary>
    public double Reliability { get; set; }
    public double Better { get; set; }
    public double Worse { get; set; }
    /// <summary>Who led the build.</summary>
    public string? LeadName { get; set; }
    /// <summary>Wind tunnel hours it used.</summary>
    public int TunnelHours { get; set; }
}

/// <summary>One car of the grid as the race needs it: its stats and the parts that can break.</summary>
public sealed class LeagueCarResponse
{
    public string LeagueTeamId { get; set; } = "";
    public string TeamId { get; set; } = "";
    public int Slot { get; set; }
    public int SimulatorLevel { get; set; } = 1;
    /// <summary>The team's facility levels and specialties (the race applies the drivers' centre and the data centre).</summary>
    public Dictionary<string, int> Facilities { get; set; } = new();
    public Dictionary<string, string> Specialties { get; set; } = new();
    /// <summary>Race car id, "{team}-{slot}".</summary>
    public string CarId { get; set; } = "";
    /// <summary>CarStat name → points.</summary>
    public Dictionary<string, double> Stats { get; set; } = new();
    public List<CarPartResponse> Parts { get; set; } = new();
    /// <summary>SponsorSlot name → sponsor id (logo) of the team's contracts.</summary>
    public Dictionary<string, string> Sponsors { get; set; } = new();
    /// <summary>The team's custom livery, or null for its real one.</summary>
    public LiveryResponse? Livery { get; set; }
    /// <summary>The car's race engineer and the team's pit crew on race day (null = the average crew).</summary>
    public Simulation.CarCrew? Crew { get; set; }
    /// <summary>The team's split of dry sets for this Grand Prix [soft, medium, hard] (null = the computer's).</summary>
    public int[]? TyreAllocation { get; set; }
    /// <summary>From the fuel supplier: the consumption, and the engine and gearbox failure chance (1 = standard).</summary>
    public double FuelEfficiency { get; set; } = 1;
    public double PowerUnitCare { get; set; } = 1;
    /// <summary>From the problems the test didn't find: tyre wear and breakdown chance multipliers (1 = none).</summary>
    public double TyreWear { get; set; } = 1;
    public double Breakdowns { get; set; } = 1;
}

public sealed class DevelopmentResponse
{
    public string LeagueTeamId { get; set; } = "";
    /// <summary>Development budget plus cash: what designs and repairs can spend.</summary>
    public long Funds { get; set; }
    public List<CarPartResponse> Parts { get; set; } = new();
    public List<DesignProjectResponse> Projects { get; set; } = new();
    /// <summary>Department → chief's rating (0 = nobody).</summary>
    public Dictionary<string, int> Chiefs { get; set; } = new();
    /// <summary>The department chiefs, who design the parts.</summary>
    public List<DesignerResponse> Designers { get; set; } = new();
    public Dictionary<string, int> Facilities { get; set; } = new();
    public Dictionary<string, string> Specialties { get; set; } = new();
    public int LastPlace { get; set; }
    /// <summary>What the sponsors pay a race now (contracts and half their bonuses), to work out what the commercial centre gives.</summary>
    public long SponsorsPerRace { get; set; }
    public FacilityWorks? Works { get; set; }
    public long SeasonSpent { get; set; }
    /// <summary>The era's budget cap (0 = none).</summary>
    public long BudgetCap { get; set; }
    public int MaxProjects { get; set; } = 2;
    /// <summary>Wind tunnel hours in the bank, and what the next Grand Prix will add by the sliding scale.</summary>
    public double TunnelHours { get; set; }
    public double TunnelNext { get; set; }
    public long Cash { get; set; }
    public Dictionary<string, long> Prep { get; set; } = new();
    public string EraId { get; set; } = "";
    public string? NextEraId { get; set; }
}

public sealed class DesignRequest
{
    public string Type { get; set; } = "";
    public string Approach { get; set; } = "Balanced";
    public int Units { get; set; } = 2;
    /// <summary>Designer (league staff id) → "Performance" or "Reliability". Missing designers work where they are stronger.</summary>
    public Dictionary<string, string>? Focus { get; set; }
    /// <summary>The designer leading the build (league staff id); none = the team's best leader.</summary>
    public string? LeadId { get; set; }
    /// <summary>Wind tunnel hours to validate it (wings only; up to <see cref="Domain.CarDevelopment.TunnelMaxPerDesign"/>).</summary>
    public int TunnelHours { get; set; }
}

/// <summary>A department chief as a designer: the skills a design draws on.</summary>
public sealed class DesignerResponse
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Department { get; set; } = "";
    public int Overall { get; set; }
    public int Design { get; set; }
    public int Reliability { get; set; }
    public int Innovation { get; set; }
    public int Leadership { get; set; }
}

public sealed class FitPartRequest
{
    public int Slot { get; set; } = 1;
}

public sealed class SpecialtyRequest
{
    public int Tier { get; set; }
    public string Id { get; set; } = "";
}

// ---------- Eras and facilities ----------

public sealed class EraVoteResponse
{
    public int Season { get; set; }
    public List<string> Candidates { get; set; } = new();
    /// <summary>Era id → votes cast so far.</summary>
    public Dictionary<string, int> Tally { get; set; } = new();
    public string? YourVote { get; set; }
    public int ClosesAfterRound { get; set; }
    public bool Open { get; set; }
    public string? WinnerId { get; set; }
}

public sealed class EraResponse
{
    public string LeagueId { get; set; } = "";
    public string EraId { get; set; } = "";
    public int Season { get; set; }
    public int EraStartSeason { get; set; }
    /// <summary>The season announced as this era's last (0 = not announced), and what broke it.</summary>
    public int LastSeason { get; set; }
    public string? Cause { get; set; }
    public string? NextEraId { get; set; }
    public EraVoteResponse? Vote { get; set; }
    /// <summary>The pressure on the FIA to change the regulations, by cause (100 in all = they change).</summary>
    public List<PressureResponse> Pressure { get; set; } = new();
    /// <summary>This season's rule vote (from the last Grand Prix to the end of the contract window).</summary>
    public RuleVoteResponse? RuleVote { get; set; }
    /// <summary>The votes of the seasons before, the latest first.</summary>
    public List<RuleVoteResponse> PastRuleVotes { get; set; } = new();
}

public sealed class PressureResponse
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public double Points { get; set; }
}

public static class RuleVote
{
    public const string For = "for", Abstain = "abstain", Against = "against";
    public static readonly string[] All = { For, Abstain, Against };
}

/// <summary>The season's one proposal: every team votes for it, against it or abstains; it passes with more for than against.</summary>
public sealed class RuleVoteResponse
{
    public int Season { get; set; }
    public DemoRacing.Domain.SportingNorm Proposal { get; set; } = new();
    /// <summary>League team id → its vote (<see cref="RuleVote"/>). The computer's teams vote as soon as it opens.</summary>
    public Dictionary<string, string> Votes { get; set; } = new();
    public string? YourVote { get; set; }
    /// <summary>Null while it is open.</summary>
    public bool? Approved { get; set; }
}

public sealed class RuleVoteRequest
{
    public string LeagueTeamId { get; set; } = "";
    /// <summary>One of <see cref="RuleVote.All"/>.</summary>
    public string Vote { get; set; } = "";
}

public sealed class EraVoteRequest
{
    public string LeagueTeamId { get; set; } = "";
    public string EraId { get; set; } = "";
}

public sealed class PrepRequest
{
    /// <summary>AERO, POWERTRAIN or CHASSIS.</summary>
    public string Department { get; set; } = "";
    public long Amount { get; set; }
}

// ---------- League calendar (days) ----------

public static class TimelineKind
{
    public const string GrandPrix = "gp";
    public const string Sponsor = "sponsor";
    public const string Design = "design";
    public const string Works = "works";
    public const string Vote = "vote";
    public const string SeasonEnd = "season-end";
    public const string Payroll = "payroll";
    public const string Phase = "phase";
}

public sealed class TimelineEntry
{
    /// <summary>Game date (yyyy-MM-dd).</summary>
    public string Date { get; set; } = "";
    /// <summary>Real weekday (0 = Sunday).</summary>
    public int Weekday { get; set; }
    /// <summary>Days from today (0 = today).</summary>
    public int InDays { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
}

/// <summary>A league as "Mis ligas" shows it to one manager: his team, what comes next, how he's doing.</summary>
public sealed class LeagueCardResponse
{
    public LeagueResponse League { get; set; } = new();
    /// <summary>His team in the league (null while he has none).</summary>
    public string? LeagueTeamId { get; set; }
    public string? TeamId { get; set; }
    /// <summary>What comes next: "GP de Mónaco · mañana", "Subasta · ronda 2 cierra en 14 h"…</summary>
    public string Next { get; set; } = "";
    /// <summary>True when the next thing asks for him (a round closing, a race today, a team to pick).</summary>
    public bool Urgent { get; set; }
    /// <summary>His place in the constructors' table (0 before any race).</summary>
    public int Position { get; set; }
    /// <summary>Messages to decide plus unread notices.</summary>
    public int Messages { get; set; }
}

public sealed class TimelineResponse
{
    public string LeagueId { get; set; } = "";
    public string Today { get; set; } = "";
    public List<TimelineEntry> Entries { get; set; } = new();
    /// <summary>Real weekday of today (0 = Sunday).</summary>
    public int Weekday { get; set; }
    public int Day { get; set; }
    public string? NextGpDate { get; set; }
    public int? NextGpRound { get; set; }
    public int? NextGpInDays { get; set; }
    public int RaceHour { get; set; }
    /// <summary>Today has a Grand Prix still to race.</summary>
    public bool RaceToday { get; set; }
    /// <summary>The Grand Prix can be raced now (race day, from its hour; any time in local leagues).</summary>
    public bool RaceOpen { get; set; }
    /// <summary>Days can be skipped by hand (local leagues).</summary>
    public bool CanSkip { get; set; }
    /// <summary>The Grand Prix is live for everyone at its hour, with a lobby before (online leagues).</summary>
    public bool LiveRace { get; set; }
    /// <summary>Race day: seconds until the start (negative once it has started).</summary>
    public int? RaceStartsIn { get; set; }
    /// <summary>Race day: when it starts (local time, HH:mm).</summary>
    public string? RaceStartsAt { get; set; }
    /// <summary>The lobby before the Grand Prix is open (its last minutes, and while it runs).</summary>
    public bool LobbyOpen { get; set; }
    /// <summary>The weekend is being run live right now (online): join it.</summary>
    public bool LiveNow { get; set; }
}

/// <summary>The lobby before a live Grand Prix: who is in, who is ready, and when it starts.</summary>
public sealed class RaceLobbyResponse
{
    public string LeagueId { get; set; } = "";
    public int Round { get; set; }
    public string TrackId { get; set; } = "";
    public int StartsIn { get; set; }
    public string StartsAt { get; set; } = "";
    public bool Open { get; set; }
    public List<RaceLobbyManager> Managers { get; set; } = new();
    /// <summary>Teams run by the game's AI.</summary>
    public int AiTeams { get; set; }
}

public sealed class RaceLobbyManager
{
    public string LeagueTeamId { get; set; } = "";
    public string TeamId { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Avatar { get; set; } = "";
    /// <summary>Has the lobby open now.</summary>
    public bool Present { get; set; }
    public bool Ready { get; set; }
}

public sealed class RaceLobbyRequest
{
    public string LeagueTeamId { get; set; } = "";
    public bool Ready { get; set; }
    /// <summary>Leaving the lobby.</summary>
    public bool Leave { get; set; }
}

// ---------- Team messages (MM4-style situations before and after a Grand Prix) ----------

/// <summary>
/// A kind of message: when it can come, who sends it and the choices. Kept in Supabase
/// (<c>public.team_event_templates</c>) so new ones can be added or tuned without a release; the game
/// ships a copy (<see cref="EventTemplates"/>) for offline leagues.
/// </summary>
public sealed class EventTemplate
{
    public string Id { get; set; } = "";
    /// <summary>"pre" (days before the GP, answer before the start) or "post" (the day after).</summary>
    public string Kind { get; set; } = "pre";
    /// <summary>driver (the driver the trigger picks), teammate, engineer, chief, crew, sponsor or press.</summary>
    public string Sender { get; set; } = "driver";
    /// <summary>What makes it possible: see LocalGameApi.Messages (always, behind_teammate, worn_part, …).</summary>
    public string Trigger { get; set; } = "always";
    public double Weight { get; set; } = 1;
    /// <summary>Grands Prix before the same message can come again to that team.</summary>
    public int Cooldown { get; set; } = 3;
    /// <summary>Texts can use {driver}, {teammate}, {track}, {part}, {condition}, {sponsor}, {position}.</summary>
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public List<EventOption> Options { get; set; } = new();
    public bool Enabled { get; set; } = true;
}

public sealed class EventOption
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>The sender's answer once chosen.</summary>
    public string Reply { get; set; } = "";
    /// <summary>What happens if the message runs out unanswered (one per template).</summary>
    public bool Default { get; set; }
    public List<EventEffect> Effects { get; set; } = new();
}

/// <summary>
/// One consequence. Types: <c>form</c> (Target driver/teammate/both, Stat, Amount: form points, capped ±5),
/// <c>money</c> (Amount in $), <c>repair</c> (the part the message is about, as new).
/// </summary>
public sealed class EventEffect
{
    public string Type { get; set; } = "form";
    public string Target { get; set; } = "driver";
    public string Stat { get; set; } = "";
    public double Amount { get; set; }
}

/// <summary>A message as the team sees it.</summary>
/// <summary>A part just out of the factory, for the app's reveal screen.</summary>
public sealed class PartRevealResponse
{
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public int Units { get; set; }
    public int Gain { get; set; }
    public int MinGain { get; set; }
    public int MaxGain { get; set; }
    public int TunnelHours { get; set; }
    /// <summary>How it came out against the forecast ("dentro de lo previsto", "por encima de lo previsto"…).</summary>
    public string Correlation { get; set; } = "";
    /// <summary>A wing: the verdict is the wind tunnel's correlation with the track.</summary>
    public bool Aero { get; set; }
}

public sealed class TeamMessageResponse
{
    /// <summary>A part just built (the app shows it on a screen of its own once).</summary>
    public PartRevealResponse? PartReveal { get; set; }
    public string Id { get; set; } = "";
    public string LeagueId { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    public string TemplateId { get; set; } = "";
    public string Kind { get; set; } = "pre";
    /// <summary>The Grand Prix it's about (pre: the next one; post: the one just raced).</summary>
    public int Round { get; set; }
    public string TrackId { get; set; } = "";
    public string Sender { get; set; } = "";
    public string SenderName { get; set; } = "";
    /// <summary>Driver key of the driver it's about (photos; null if none).</summary>
    public string? DriverId { get; set; }
    public string? TeammateId { get; set; }
    public string? PartId { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public List<TeamMessageOption> Options { get; set; } = new();
    /// <summary>League day it came and the moment it runs out (league time, yyyy-MM-ddTHH:mm:ss).</summary>
    public int Day { get; set; }
    public string ExpiresAt { get; set; } = "";
    /// <summary>Seconds left when this was sent (0 once answered or run out).</summary>
    public long ExpiresInSeconds { get; set; }
    public string? AnsweredOptionId { get; set; }
    /// <summary>True when nobody answered in time and the default option was applied.</summary>
    public bool Expired { get; set; }
    public string? Reply { get; set; }
    /// <summary>
    /// A notice: news with nothing to decide (a part out of the factory, works finished at the base, a
    /// sponsor's contract over). It has no options; it only goes from unread to read.
    /// </summary>
    public bool Notice { get; set; }
    public bool Read { get; set; }
    /// <summary>Where the notice takes you: cars, facilities or sponsors (null for none).</summary>
    public string? Link { get; set; }
    /// <summary>A driver asking for a raise (kind "raise"): negotiated, with no options.</summary>
    public RaiseNegotiation? Raise { get; set; }
}

public sealed class TeamMessageOption
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Default { get; set; }
    /// <summary>What it does, ready to show ("Sainz Ritmo +2", "−250 k $").</summary>
    public List<TeamMessageEffect> Effects { get; set; } = new();
}

public sealed class TeamMessageEffect
{
    public string Text { get; set; } = "";
    /// <summary>good, bad or neutral (green, red, grey).</summary>
    public string Tone { get; set; } = "neutral";
}

public sealed class AnswerMessageRequest
{
    public string OptionId { get; set; } = "";
}

/// <summary>
/// Ids of the shared negotiations (the contests every interested team joins): "staff:{leagueStaffId}:{n}",
/// where n is how many times that staff member has signed before (a new contest each time he is free).
/// </summary>
public static class StaffContest
{
    public const string Prefix = "staff:";

    public static string Id(string leagueStaffId, int signings) => $"{Prefix}{leagueStaffId}:{signings}";

    /// <summary>The staff member and listing a contest id names (null if it is not a staff contest).</summary>
    public static (string LeagueStaffId, int Signings)? Parse(string contestId)
    {
        if (!contestId.StartsWith(Prefix, System.StringComparison.Ordinal)) return null;
        int colon = contestId.LastIndexOf(':');
        if (colon <= Prefix.Length || !int.TryParse(contestId[(colon + 1)..], out int n)) return null;
        return (contestId[Prefix.Length..colon], n);
    }
}
