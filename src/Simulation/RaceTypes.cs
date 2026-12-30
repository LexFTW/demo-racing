using System.Collections.Generic;
using DemoRacing.Domain.Track;

namespace DemoRacing.Simulation;

public enum TyreCompound { Soft, Medium, Hard, Intermediate, Wet }

public enum CarStatus { Racing, Pit, Retired, Finished }

/// <summary>Sessions of a race weekend.</summary>
public enum SessionType { Practice, Qualifying, Race }

/// <summary>A car's run in practice / qualifying.</summary>
/// <summary>A pit stop planned by the player: box at the end of <see cref="Lap"/> for <see cref="Compound"/>.</summary>
public sealed record PlannedStop(int Lap, TyreCompound Compound);

/// <summary>Driving errors under pressure in a battle.</summary>
public enum MistakeKind { None, LockUp, RunWide, OffTrack, Spin }

public enum RunPhase { Garage, OutLap, Flying, InLap }

/// <summary>Session-level info published with every snapshot.</summary>
/// <param name="Segment">"Q1", "Q2", "Q3" in qualifying; empty otherwise.</param>
/// <param name="TimeRemaining">Seconds left (timed sessions); 0 in the race.</param>
/// <param name="CutOff">Positions below this are in the knock-out zone (qualifying); 0 = none.</param>
public sealed record SessionInfo(SessionType Type, string Segment, double TimeRemaining, double BestLap, string? BestLapCarId, int CutOff)
{
    /// <summary>Qualifying: the segment is over, waiting for the next one to start.</summary>
    public bool Intermission { get; init; }
    /// <summary>Qualifying: lap time (s) the track will still gain by the end of the segment (rubbering in).</summary>
    public double TrackGainLeft { get; init; }
    /// <summary>Length of the current segment (s).</summary>
    public double SegmentLength { get; init; }
    public bool IsTimed => Type != SessionType.Race;
}

/// <summary>Race-wide flag state, driven by <see cref="RaceStatusMachine"/>.</summary>
public enum RaceStatus { Formation, Racing, Yellow, SafetyCar, Vsc, RedFlag, Finished }

public enum RaceEventType { RaceStarted, LapCompleted, Overtake, RaceFinished, StatusChanged, PitStop, TeamRadio }

public enum SafetyCarPhase { InPit, LeavingPit, Leading, Returning, Gone }

public enum SafetyCarOutcome { None, LightsOff, Green }

/// <summary>
/// Per-car simulation state. Fields not yet exercised (tyres, fuel, damage) keep stable
/// defaults so later phases can start mutating them without reshaping consumers.
/// </summary>
public sealed class RaceCarState
{
    public required string CarId { get; init; }
    public required string TeamId { get; init; }
    public required string DriverId { get; init; }

    /// <summary>Race only: where the car started (1 = pole).</summary>
    public int GridPosition { get; set; }
    /// <summary>Race only: overtakes made on track (not pit-stop shuffles).</summary>
    public int Overtakes { get; set; }
    public int Position { get; set; }
    public int Lap { get; set; } = 1;
    /// <summary>Fraction (0..1) of the current lap completed.</summary>
    public double Progress { get; set; }
    /// <summary>Arbitrary speed unit for telemetry, not physically calibrated.</summary>
    public double Speed { get; set; }
    public int CurrentSector { get; set; }

    public TyreCompound TyreCompound { get; set; } = TyreCompound.Medium;
    public double TyreAge { get; set; }
    public double TyreWear { get; set; }
    /// <summary>Times this set has been heated and cooled (used sets lose a little peak grip each cycle).</summary>
    public int TyreHeatCycles { get; set; }
    /// <summary>Has run intermediates or full wets this race (waives the two dry compounds rule).</summary>
    public bool UsedWetTyres { get; set; }
    /// <summary>Extra temperature target (°C) set by the session (qualifying out-lap preparation, flying laps).</summary>
    public double TyreHeatBias { get; set; }
    /// <summary>Tyre surface temperature (°C); grip falls off outside the compound's window.</summary>
    public double TyreTemp { get; set; } = 90;
    /// <summary>Driving mode chosen by the driver controller this tick.</summary>
    public DriverMode Mode { get; set; } = DriverMode.Normal;
    /// <summary>Wants to stop at the next pass of the pit entry.</summary>
    public bool PitRequested { get; set; }
    public TyreCompound NextCompound { get; set; } = TyreCompound.Hard;
    /// <summary>Blue flag: a car a lap ahead is right behind; let it through.</summary>
    public bool BlueFlag { get; set; }
    /// <summary>Race: the dry compounds this car has run (bits, <see cref="TyreAllocation.Bit"/>), for the two-compound rule.</summary>
    public int DryCompoundsUsed { get; set; }
    /// <summary>The compound the car started the race on (null before the grid is set).</summary>
    public TyreCompound? StartTyre { get; set; }
    /// <summary>Race: seconds added to the car's time at the finish (the two-compound rule).</summary>
    public double PenaltySeconds { get; set; }
    /// <summary>Race time at which the car took the chequered flag (0 = not yet).</summary>
    public double FinishTime { get; set; }
    /// <summary>Team orders: this driver has priority over his teammate in the race.</summary>
    public bool Priority { get; set; }
    // ---- Race direction ----
    /// <summary>The stewards are looking at a contact this car caused (with <see cref="InvestigationWith"/>).</summary>
    public bool UnderInvestigation { get; set; }
    public string? InvestigationWith { get; set; }
    /// <summary>Giving the place back to this car (lets it by, like a team order) to settle an investigation.</summary>
    public string? GiveBackTo { get; set; }
    /// <summary>Warnings and time penalties (the seconds are in <see cref="PenaltySeconds"/>) from the stewards this race.</summary>
    public int Warnings { get; set; }
    public int Penalties { get; set; }
    /// <summary>Penalised at the flag for running only one dry compound.</summary>
    public bool BrokeTyreRule { get; set; }

    // ---- The engineer's tyre picture (see TyreWeekend); arrays are soft, medium, hard and replaced, never edited ----
    /// <summary>Laps a fresh set of each dry compound lasts at normal pace before the cliff (the engineer's estimate).</summary>
    public double[] TyreLife { get; set; } = { 0, 0, 0 };
    /// <summary>How unsure that estimate is (± laps).</summary>
    public double[] TyreLifeSpread { get; set; } = { 0, 0, 0 };
    /// <summary>The team's data on each dry compound from practice (0..1).</summary>
    public double[] TyreData { get; set; } = { 0, 0, 0 };
    /// <summary>Sets of each dry compound the car still has this weekend (-1 = no allocation: unlimited).</summary>
    public int[] SetsLeft { get; set; } = { -1, -1, -1 };
    /// <summary>Rubber on the track (0 green .. 1 rubbered in) and asphalt temperature (°C), for the HUD.</summary>
    public double TrackRubber { get; set; }
    public double TrackTemp { get; set; } = TyreWeekend.ReferenceTrackTemp;
    /// <summary>Team orders: the teammate with priority this car is letting by (null = none).</summary>
    public string? YieldTo { get; set; }
    /// <summary>The car about to lap this one (while <see cref="BlueFlag"/>).</summary>
    public string? BlueFlagFor { get; set; }

    // ---- Practice / qualifying ----
    /// <summary>Parked in the team's garage (not on track, not drawn).</summary>
    public bool InGarage { get; set; }
    /// <summary>On the next pit stop, stay in the garage instead of changing tyres and leaving.</summary>
    public bool ReturnToGarage { get; set; }
    /// <summary>Set by the simulation on the tick the car crossed the line, with the exact (interpolated) time.</summary>
    public bool CrossedLine { get; set; }
    public double LapCrossedAt { get; set; }
    /// <summary>What the car is doing in a timed session.</summary>
    public RunPhase Run { get; set; } = RunPhase.Garage;
    /// <summary>Best valid lap of the session (current qualifying segment in Q2/Q3); 0 = no time.</summary>
    public double BestLap { get; set; }
    /// <summary>Last completed timed lap; 0 = none. In the race, every lap from the first crossing of the line.</summary>
    public double LastLap { get; set; }
    /// <summary>Last time through each sector (thirds of the lap, s); 0 = not yet.</summary>
    public double Sector1 { get; set; }
    public double Sector2 { get; set; }
    public double Sector3 { get; set; }
    /// <summary>The car's best time through each sector this session (0 = none).</summary>
    public double BestSector1 { get; set; }
    public double BestSector2 { get; set; }
    public double BestSector3 { get; set; }
    /// <summary>Session time the car entered the sector it is in, and the lap it is on (-1 = not timed yet).</summary>
    public double SectorStartAt { get; set; } = -1;
    public double LapStartAt { get; set; } = -1;

    public double SectorTime(int i) => i switch { 0 => Sector1, 1 => Sector2, _ => Sector3 };
    public double BestSectorTime(int i) => i switch { 0 => BestSector1, 1 => BestSector2, _ => BestSector3 };
    /// <summary>Knocked out of qualifying.</summary>
    public bool Eliminated { get; set; }
    /// <summary>How happy the driver really is with the set-up (0-100%); decides <see cref="SetupFactor"/>.</summary>
    public double SetupProgress { get; set; }
    /// <summary>Pace multiplier from the set-up (1 = neutral).</summary>
    public double SetupFactor { get; set; } = 1;
    /// <summary>Practice: the car's current set-up.</summary>
    public CarSetup Setup { get; set; } = CarSetup.Neutral;
    /// <summary>Practice: what the driver said after his last run (null until he has done one).</summary>
    public SetupFeedback? Feedback { get; set; }
    /// <summary>Practice: the feedback of the best set-up tried so far (highest satisfaction).</summary>
    public SetupFeedback? BestFeedback { get; set; }

    /// <summary>Order in which the car took the chequered flag (1 = winner); 0 while racing.</summary>
    public int FinishOrder { get; set; }
    /// <summary>Overtake Mode deploying (in a zone, detected within 1 s of the car ahead).</summary>
    public bool OvertakeActive { get; set; }
    /// <summary>Battery charge, 0..1.</summary>
    public double Battery { get; set; } = EnergyModel.StartBattery;
    /// <summary>How the battery is being used.</summary>
    public EnergyMode Energy { get; set; } = EnergyMode.Balanced;
    /// <summary>0..1 how deep in the wake of the car ahead (for HUD / effects).</summary>
    public double DirtyAir { get; set; }
    /// <summary>Race fuel on board (kg; see <see cref="FuelModel"/>).</summary>
    public double Fuel { get; set; }
    /// <summary>What it started the race with, and the load the team chose.</summary>
    public double StartFuel { get; set; }
    public FuelLoad FuelLoad { get; set; } = FuelLoad.Normal;
    /// <summary>Kilos a lap at normal pace on this circuit (0 outside the race: no fuel effects).</summary>
    public double FuelPerLap { get; set; }
    /// <summary>The race's average load: the weight the car's pace is measured at.</summary>
    public double FuelReference { get; set; }
    /// <summary>The supplier's consumption (1 = average; 0.97 burns 3 % less).</summary>
    public double FuelEfficiency { get; set; } = 1;
    /// <summary>With refuelling: the lap at whose end the car is due to take more fuel (0 = it has enough to the flag).</summary>
    public int FuelToLap { get; set; }
    /// <summary>With refuelling: the kilos going in at the stop it is making (0 otherwise).</summary>
    public double RefuelKg { get; set; }
    /// <summary>Lifting and coasting to save fuel.</summary>
    public bool FuelSave { get; set; }

    public bool PitLane { get; set; }
    public int PitStopCount { get; set; }
    /// <summary>Stationary in its box for a race stop: how long the whole stop takes (simulated seconds); 0 otherwise.</summary>
    public double PitStopSeconds { get; set; }
    public CarStatus Status { get; set; } = CarStatus.Racing;

    /// <summary>Seconds behind the leader (infinity when retired).</summary>
    public double GapToLeader { get; set; }
    /// <summary>Seconds behind the car immediately ahead (infinity when retired).</summary>
    public double GapToCarAhead { get; set; }

    /// <summary>Effective pace multiplier for the current tick (1 = reference pace).</summary>
    public double Pace { get; set; }
    public double Damage { get; set; }
    public bool Retired { get; set; }
    /// <summary>A part has broken: the car limps back to its garage, where it retires.</summary>
    public bool Limping { get; set; }
    /// <summary>The part that broke (a CarPartType name), for the league result.</summary>
    public string? FailedPart { get; set; }
    /// <summary>True once the car has slid into a run-off area and parked there.</summary>
    public bool OffTrack { get; set; }

    /// <summary>Sideways offset from the racing line, in track units (positive = the side the heading turns towards).</summary>
    public double Lateral { get; set; }
    /// <summary>Lane the car is steering towards (see <see cref="TrafficModel"/>).</summary>
    public double TargetLateral { get; set; }
    /// <summary>True while the car is off the racing line attempting to pass <see cref="PassTargetId"/>.</summary>
    public bool Passing { get; set; }
    public string? PassTargetId { get; set; }
    /// <summary>True while the car has moved over to cover an attack (one move per attack).</summary>
    public bool Defending { get; set; }
    /// <summary>"attackerId:lap" of the last attack this car decided whether to defend.</summary>
    public string? DefenceKey { get; set; }

    /// <summary>Battle pressure from the car behind, 0..1 (see <see cref="BattleModel"/>).</summary>
    public double Pressure { get; set; }
    /// <summary>Driving error in progress (lock-up, running wide, off the track), see <see cref="BattleModel"/>.</summary>
    public MistakeKind Mistake { get; set; }
    /// <summary>Simulated seconds left of the current mistake.</summary>
    public double MistakeTime { get; set; }
    /// <summary>Mistakes made this session.</summary>
    public int Mistakes { get; set; }
    /// <summary>No new mistake before this runs out (simulated seconds).</summary>
    public double MistakeCooldown { get; set; }
    /// <summary>Was the car in a braking zone last tick (to detect corner entries).</summary>
    public bool InBrakingZone { get; set; }
    /// <summary>Corner entries counted this lap (for deterministic per-corner rolls).</summary>
    public int CornerEntry { get; set; }

    /// <summary>Contacts with other cars this session: the view shows a hit each time it goes up.</summary>
    public int Contacts { get; set; }
    /// <summary>The last contact: its sign is the side it came from (positive = +lateral), its size how hard it was (0..1).</summary>
    public double ContactForce { get; set; }
    /// <summary>Sideways speed left from a contact, in track units per simulated second (see <see cref="TrafficModel"/>).</summary>
    public double Shove { get; set; }
    /// <summary>Simulated seconds left of the time lost getting the car straight after rubbing wheels.</summary>
    public double ContactTime { get; set; }

    public RaceCarState Clone() => (RaceCarState)MemberwiseClone();
}

/// <param name="Radio">Team radio message (for <see cref="RaceEventType.TeamRadio"/>).</param>
public sealed record RaceEvent(string Id, double Timestamp, int Lap, RaceEventType Type, string Message, IReadOnlyList<string>? CarIds, RadioMessage? Radio = null);

public sealed record SafetyCarState(
    bool Active,
    double Progress = 0,
    bool LightsOn = false,
    bool InPitLane = false,
    SafetyCarPhase Phase = SafetyCarPhase.Gone)
{
    public static readonly SafetyCarState None = new(false);
}

/// <param name="Session">Which session of the weekend this engine runs.</param>
/// <param name="StartingGrid">Race only: car ids in grid order (from qualifying). Null = seeded shuffle.</param>
/// <param name="Setup">Set-up progress per car id (0-100) carried over from practice.</param>
/// <param name="Climate">Overrides the circuit's climate (null = the track's own <see cref="TrackDefinition.Weather"/>).</param>
/// <param name="Tyres">The weekend's tyre picture, kept across the sessions (null = a fresh one for this session).</param>
/// <param name="AbsentTeamIds">Of the managers' teams, those whose manager isn't there at the start: the AI runs them until he comes (<see cref="RaceEngine.SetManagerPresent"/>).</param>
/// <param name="Showers">Forces this session's weather (tests, chosen conditions); null = drawn from the climate.</param>
public sealed record RaceSimulationConfig(uint Seed, string TrackId, int TotalLaps, string PlayerTeamId,
    SessionType Session = SessionType.Race,
    IReadOnlyList<string>? StartingGrid = null,
    IReadOnlyDictionary<string, double>? Setup = null,
    IReadOnlyDictionary<string, IReadOnlyList<TyreSet>>? TyreSets = null,
    WeatherProfile? Climate = null,
    IReadOnlyList<Shower>? Showers = null,
    IReadOnlyDictionary<string, MechanicalFailure>? Failures = null,
    IReadOnlyCollection<string>? HumanTeamIds = null,
    IReadOnlyDictionary<string, CarCrew>? Crew = null,
    TyreWeekend? Tyres = null,
    IReadOnlyDictionary<string, double>? FuelEfficiency = null,
    IReadOnlyCollection<string>? AbsentTeamIds = null,
    DemoRacing.Domain.RaceRules? Rules = null)
{
    /// <summary>What the regulation allows in the race (2026's when it doesn't say).</summary>
    public DemoRacing.Domain.RaceRules Race => Rules ?? DemoRacing.Domain.RaceRules.Default;

    /// <summary>The people behind a car (the average crew when unknown).</summary>
    public CarCrew CrewOf(string carId) => Crew != null && Crew.TryGetValue(carId, out var c) ? c : CarCrew.Average;

    /// <summary>Teams run by a manager: the player's, plus the other managers of a live online weekend.</summary>
    public bool IsHuman(string teamId) => teamId == PlayerTeamId || HumanTeamIds != null && System.Linq.Enumerable.Contains(HumanTeamIds, teamId);
}

/// <summary>League races: a car's part breaks at <paramref name="AtDistance"/> (laps of race distance); it limps back to its garage and retires.</summary>
public sealed record MechanicalFailure(double AtDistance, string Part, string PartName);

/// <summary>
/// Immutable snapshot published by <see cref="RaceEngine"/> on every tick: the single contract
/// between the simulation and everything downstream (HUD, 3D view, a future network layer).
/// </summary>
public sealed record RaceSnapshot(
    RaceStatus Status,
    int CurrentLap,
    int TotalLaps,
    double ElapsedSeconds,
    IReadOnlyList<RaceCarState> Cars,
    SafetyCarState SafetyCar,
    int SimulationSpeed,
    string PlayerTeamId,
    SessionInfo? Session = null)
{
    /// <summary>Race start: red lights lit on the gantry (0-5) while the cars wait on the grid; -1 once they are out.</summary>
    public int StartLights { get; init; } = -1;
    /// <summary>What the regulation allows (refuelling, KERS, DRS…).</summary>
    public DemoRacing.Domain.RaceRules Rules { get; init; } = DemoRacing.Domain.RaceRules.Default;
    /// <summary>Rain, track wetness, temperatures and the forecast.</summary>
    public WeatherInfo Weather { get; init; } = WeatherInfo.Dry;
}
