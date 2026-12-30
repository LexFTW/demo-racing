using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using static DemoRacing.Simulation.RaceMath;

namespace DemoRacing.Simulation;

/// <summary>Race-wide conditions for one tick.</summary>
public readonly record struct RaceConditions(bool DrsEnabled, bool Caution, bool Vsc = false);

/// <summary>
/// Advances every car's lap/progress/speed each tick. Pace = car x driver x tyres x driving mode, plus
/// aerodynamic effects of the car ahead (dirty air in corners, slipstream on straights, DRS), the driver's
/// strengths (braking zones, finishing passes) and consistency noise. Reshaped within the lap by the
/// track's speed profile. Handles pit stops on request (tyre change) and crashes (see <see cref="IncidentModel"/>).
/// </summary>
public sealed class CarSimulator
{
	private const int Sectors = 3;
	private const double PitDwellSeconds = 2.8;
	/// <summary>Target time lost driving through the pit lane (on top of the stationary time).</summary>
	private const double PitLaneLossSeconds = 17;
	// Aerodynamics of the car ahead (gap in seconds).
	private const double DirtyAirRange = 1.2, DirtyAirLoss = 0.022;
	private const double SlipstreamRange = 1.0, SlipstreamGain = 0.018;
	/// <summary>Race seconds a crashing car takes to slide to a stop.</summary>
	private const double CrashSlideSeconds = 1.6;
	private const double SafetyCarTargetGapSeconds = 1.2;
	private const double SafetyCarCatchupRate = 0.1;
	private const double SafetyCarMaxCatchup = 0.6;
	private const double SafetyCarMinGapLaps = 0.006;
	private const double DisplaySpeedUnit = 300; // arbitrary display unit, not physically calibrated

	private enum PitPhase { Pending, Entering, Dwelling, Exiting, Done }

	private sealed class PitTestState
	{
		public PitPhase Phase = PitPhase.Pending;
		public double DwellRemaining;
		/// <summary>Leaving the garage: tyres were already fitted (warm, from the blankets).</summary>
		public bool FromGarage;
		/// <summary>Had to wait behind its teammate for the box.</summary>
		public bool Queued;
	}

	/// <summary>How far behind the box (track units) the second car of a double stack waits.</summary>
	private const double DoubleStackGap = 27;

	/// <summary>Water on the track (0 dry .. 1 soaked), from the session's weather.</summary>
	public double TrackWetness { get; set; }
	/// <summary>Asphalt temperature (°C).</summary>
	public double TrackTemp { get; set; } = TyreWeekend.ReferenceTrackTemp;
	/// <summary>The weekend's wear on a compound right now (see <see cref="TyreWeekend.WearFactor"/>).</summary>
	public Func<TyreCompound, double>? TyreWearOf { get; set; }
	/// <summary>A car covered this share of a lap on track (rubber, practice data).</summary>
	public Action<RaceCarState, double>? Drove { get; set; }
	/// <summary>Grip of the surface (track evolution), multiplies every car's pace.</summary>
	public double TrackGrip { get; set; } = 1;
	/// <summary>How slowly tyre temperatures move (qualifying: slower, so the out-lap preparation matters).</summary>
	public double TyreRelaxScale { get; set; } = 1;

	/// <summary>Practice / qualifying: no crashes, cars may pit on their out lap.</summary>
	public bool TimedSession { get; set; }

	private readonly TrackDefinition? _track;
	private readonly IReadOnlyDictionary<string, double> _boxByTeam = new Dictionary<string, double>();

	private readonly IReadOnlyList<RaceCarState> _all;

	/// <summary>The teammate is also coming in for a stop and is nearer the box (or as near, and first in the list).</summary>
	private bool TeammateFirst(RaceCarState car, double toBox)
	{
		bool before = true;
		foreach (var other in _all)
		{
			if (other == car) { before = false; continue; }
			if (other.TeamId != car.TeamId || other.Retired || other.ReturnToGarage || _pitStates[other.CarId].Phase != PitPhase.Entering) continue;
			double theirs = ForwardProgressDistance(other.Progress, BoxOf(other));
			if (theirs > 0.5) theirs = 0;
			if (theirs < toBox || theirs == toBox && before) return true;
		}
		return false;
	}

	/// <summary>Where this car's team box is (see <see cref="PitBoxes"/>); the lane's centre without a layout.</summary>
	public double BoxOf(RaceCarState car) => _boxByTeam.TryGetValue(car.TeamId, out var p) ? p : _pitZone?.CenterProgress ?? 0;

	/// <summary>Puts a car in its garage (in the pit lane at the box, stationary, not drawn).</summary>
	public void PlaceInGarage(RaceCarState car)
	{
		if (_pitZone == null) return;
		var state = _pitStates[car.CarId];
		state.Phase = PitPhase.Dwelling;
		state.DwellRemaining = 0;
		car.Progress = BoxOf(car);
		car.Lap = 0;
		car.PitLane = true;
		car.InGarage = true;
		car.Status = CarStatus.Pit;
		car.Speed = 0;
	}

	/// <summary>Sends a car out of the garage on fresh <paramref name="compound"/> tyres (warmed in blankets).</summary>
	public void ReleaseFromGarage(RaceCarState car, TyreCompound compound)
	{
		if (!car.InGarage) return;
		var state = _pitStates[car.CarId];
		car.InGarage = false;
		car.ReturnToGarage = false;
		car.PitRequested = false;
		TyreModel.Fit(car, compound, TyreModel.GridOffset);
		state.Phase = PitPhase.Dwelling;
		state.DwellRemaining = 0.5;
		state.FromGarage = true;
	}

	private sealed class CrashState
	{
		public double SlideElapsed;
		public bool Parked;
	}

	private readonly Dictionary<string, SeededRandom> _rngByCarId = new();
	private readonly Dictionary<string, double> _basePaceByCarId = new();
	private readonly double[] _cornerFactor;
	private readonly double[] _speedKmh;
	private readonly PitLaneDefinition? _pitZone;
	private readonly IReadOnlyList<EscapeZoneDefinition> _escapeZones;
	private readonly Dictionary<string, PitTestState> _pitStates = new();
	private readonly Dictionary<string, DriverAbilities> _abilities = new();
	private readonly double _pitLanePace;
	private readonly double _maxKmh;
	private readonly IReadOnlyList<DrsZone> _drsZones;
	private double _maxStep;
	private double _elapsed;
	private int _finishCount;
	/// <summary>Race seconds over which a good or bad launch makes a difference.</summary>
	private const double LaunchSeconds = 8;
	private readonly Dictionary<string, CrashState> _crashes = new();
	private readonly Dictionary<string, int> _mistakesSeen = new();
	/// <summary>Contacts between cars since the engine last looked (for the stewards).</summary>
	public List<ContactReport> Contacts { get; } = new();

	/// <summary>Cars that crashed out since the engine last read this (it clears it): race control decides the flags.</summary>
	public List<CrashReport> Crashes { get; } = new();

	private readonly TrafficModel _traffic;

	/// <summary>What the regulation allows.</summary>
	public RaceRules Rules { get; init; } = RaceRules.Default;
	/// <summary>With refuelling: the kilos a car takes at the stop it is starting.</summary>
	public Func<RaceCarState, double>? FuelToTake { get; set; }

	/// <summary>Race stops: fits a set of this compound from the car's weekend sets.</summary>
	public Action<RaceCarState, TyreCompound>? FitTyres { get; set; }

	/// <summary>Pace on an out-lap or in-lap against a lap on the attack (timed sessions).</summary>
	public const double SlowLapPace = 0.7;
	/// <summary>Out-lap with the aggressive preparation (pushing to warm the tyres harder).</summary>
	public const double AggressiveOutLapPace = 0.8;

	/// <summary>Each car's race engineer and pit crew.</summary>
	private readonly Func<string, CarCrew> _crew;
	/// <summary>Team → its pit box is busy until this race time (a car being serviced).</summary>
	private readonly Dictionary<string, double> _boxBusyUntil = new();
	private double _clock;
	/// <summary>Car → seconds stationary at its last race stop (the pit wall reads it out).</summary>
	public Dictionary<string, double> LastStationary { get; } = new();
	/// <summary>Car → kilos of fuel it took at its last stop.</summary>
	public Dictionary<string, double> LastRefuel { get; } = new();

	public CarSimulator(IReadOnlyList<RaceCarState> cars, SeededRandom rng, double[] cornerFactor, double[] speedKmh, PitLaneDefinition? pitZone, IReadOnlyList<EscapeZoneDefinition> escapeZones, TrafficModel traffic, IReadOnlyList<DrsZone>? drsZones = null, Func<string, CarCrew>? crew = null, TrackDefinition? track = null)
	{
		_crew = crew ?? (_ => CarCrew.Average);
		_drsZones = drsZones ?? System.Array.Empty<DrsZone>();
		_maxKmh = speedKmh.Length > 0 ? speedKmh.Max() : 300;
		(_straightSeconds, _cornerSeconds) = EnergyModel.PhaseSeconds(speedKmh, RaceOrderCalculator.BaseLapSeconds);
		double pitLength = pitZone != null ? ForwardProgressDistance(pitZone.EntryProgress, pitZone.ExitProgress) : 0.1;
		_pitLanePace = 1 / (1 + PitLaneLossSeconds / (System.Math.Max(0.01, pitLength) * RaceOrderCalculator.BaseLapSeconds));
		_traffic = traffic;
		_speedKmh = speedKmh;
		_cornerFactor = cornerFactor;
		_pitZone = pitZone;
		_escapeZones = escapeZones;
		_track = track;
		_all = cars;
		if (track != null && pitZone != null) _boxByTeam = PitBoxes.Layout(track, cars.Select(c => c.TeamId));
		foreach (var car in cars)
		{
			_rngByCarId[car.CarId] = rng.Fork();
			_basePaceByCarId[car.CarId] = car.Pace;
			_pitStates[car.CarId] = new PitTestState();
			_abilities[car.CarId] = Drivers.All.FirstOrDefault(d => d.Id == car.DriverId)?.Abilities ?? DriverAbilities.Average;
		}

	}

	/// <summary>
	/// Traction-limited acceleration (m/s²) at <paramref name="kmh"/>: ~15 m/s² off the line (0-100 km/h in
	/// about 2 s), fading to ~2 m/s² near top speed (0-300 km/h in about 10 s). A little above the speed
	/// profile's own figure, so it only bites from a standstill or the pit limiter, never on a normal lap.
	/// </summary>
	public static double AccelerationLimit(double kmh) => 1.15 * (1.5 + 12 * Math.Max(0, 1 - kmh / 330.0)) + 0.6;

	/// <summary>Lap fraction covered by the pit-lane speed limiter relative to racing pace.</summary>
	public double PitLanePace => _pitLanePace;

	/// <summary>A number in [0, 1) for a stop (its own, so the race's random stream stays as it was).</summary>
	private static double PitRoll(RaceCarState car, int k)
	{
		unchecked
		{
			uint h = 2166136261;
			foreach (char ch in car.CarId) h = (h ^ ch) * 16777619;
			h = (h ^ (uint)car.PitStopCount) * 16777619;
			h = (h ^ (uint)k) * 16777619;
			h = (h ^ (uint)car.Lap) * 16777619;
			h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
			return (h & 0xFFFFFF) / 16777216.0;
		}
	}

	public void Update(IReadOnlyList<RaceCarState> cars, double dt, int totalLaps, SafetyCarControl? safetyCar, RaceConditions conditions = default)
	{
		_clock += dt;
		bool caution = conditions.Caution || safetyCar != null;
		// Largest lap fraction a car can cover this tick: detection windows must be at least this wide
		// so a fast-forwarded tick (x8) can't jump over them.
		_maxStep = dt / RaceOrderCalculator.BaseLapSeconds * 1.6;
		_elapsed += dt;
		foreach (var c in cars) c.CrossedLine = false;
		var byPosition = cars.OrderBy(c => c.Position).ToList();
		var aheadByCarId = new Dictionary<string, RaceCarState>();
		if (safetyCar != null)
		{
			var order = cars
				.Where(c => !c.Retired && !c.PitLane && c.Status != CarStatus.Finished)
				.OrderBy(c => c.Position)
				.ToList();
			for (int i = 1; i < order.Count; i++) aheadByCarId[order[i].CarId] = order[i - 1];
		}

		UpdateBlueFlags(cars, caution, TimedSession);
		_roadGap = RoadGaps(cars);
		// Battles: pressure from the car behind, and the lock-ups / running wide it causes.
		BattleModel.Update(byPosition, _abilities, HeavyBraking, dt, caution || TimedSession, TrackWetness, !caution);
		if (!TimedSession) UpdateIncidents(byPosition, caution);

		var desired = new Dictionary<string, double>(cars.Count);
		var reference = new Dictionary<string, (double Advance, double Kmh)>(cars.Count);

		foreach (var car in cars)
		{
			if (car.Retired || car.Status == CarStatus.Finished)
			{
				car.Speed = 0;
				continue;
			}

			var carRng = _rngByCarId[car.CarId];
			var ability = _abilities[car.CarId];
			double basePace = _basePaceByCarId[car.CarId];
			double noise = carRng.Noise(0.02 * (1.4 - ability.Consistency / 100.0)) * Teams.TraitsOf(car.CarId).Noise;
			double refKmhHere = _speedKmh.Length > 0 ? SampleLoop(_speedKmh, car.Progress) : _maxKmh;
			double performance = PerformanceFactor(car, ability, byPosition, refKmhHere, conditions, caution, dt);
			// Race fuel: the weight on board, and lifting to save it.
			double effectivePace = Clamp(basePace * performance * FuelModel.PaceFactor(car) + noise, 0.75, 1.3);
			if (car.Limping) effectivePace *= 0.72; // a broken part: crawling back to the pits
			car.Pace = effectivePace;

			double trackFactor = _cornerFactor.Length > 0 ? SampleLoop(_cornerFactor, car.Progress) : 1;
			double lapSeconds = RaceOrderCalculator.BaseLapSeconds / effectivePace;
			double progressDelta = dt / lapSeconds * trackFactor;
			double speed = effectivePace * trackFactor * DisplaySpeedUnit;
			bool overridden = false;

			if (!car.PitLane)
			{
				double share = dt / RaceOrderCalculator.BaseLapSeconds * trackFactor;
				TyreModel.Update(car, dt, car.Mode, car.DirtyAir, caution, share, totalLaps, ability.TyreManagement, TyreRelaxScale, TrackWetness,
					(TyreWearOf?.Invoke(car.TyreCompound) ?? 1) * FuelModel.WearFactor(car), TrackTemp);
				Drove?.Invoke(car, share);
			}

			if (UpdatePitTest(car, dt, progressDelta, speed) is { } pit)
			{
				(progressDelta, speed) = pit;
				overridden = true;
			}

			if (!TimedSession && UpdateCrash(car, dt, progressDelta, speed) is { } off)
			{
				(progressDelta, speed) = off;
				overridden = true;
			}

			// Virtual safety car: everyone holds the delta (no overtaking: caution).
			if (!overridden && conditions.Vsc)
			{
				progressDelta *= IncidentModel.VscPace;
				speed *= IncidentModel.VscPace;
			}

			if (!overridden && safetyCar is { } sc)
			{
				double raceDist = RaceDistance(car);
				static double CatchUp(double gapSeconds) =>
					Clamp((gapSeconds - SafetyCarTargetGapSeconds) * SafetyCarCatchupRate, 0, SafetyCarMaxCatchup);

				double paceFactor;
				double maxDist = double.PositiveInfinity; // physical limit: never pass the car ahead

				if (aheadByCarId.TryGetValue(car.CarId, out var ahead))
				{
					double aheadDist = RaceDistance(ahead);
					paceFactor = SafetyCarController.SafetyCarPaceFactor + CatchUp((aheadDist - raceDist) * RaceOrderCalculator.BaseLapSeconds);
					maxDist = aheadDist - SafetyCarMinGapLaps;
				}
				else
				{
					// Leader
					paceFactor = sc.LeaderPace
						?? SafetyCarController.SafetyCarPaceFactor + CatchUp((sc.Distance - raceDist) * RaceOrderCalculator.BaseLapSeconds);
					if (sc.Blocking) maxDist = sc.Distance - SafetyCarMinGapLaps;
				}

				double wanted = dt / (RaceOrderCalculator.BaseLapSeconds / paceFactor) * trackFactor;
				progressDelta = Clamp(maxDist - raceDist, 0, wanted);
				speed = paceFactor * trackFactor * DisplaySpeedUnit * (wanted > 0 ? progressDelta / wanted : 0);
			}

			// What a pace-1.0 car would cover here this tick, and how fast it would be going.
			double refKmh = _speedKmh.Length > 0 ? SampleLoop(_speedKmh, car.Progress) : speed;
			double refAdvance = dt / RaceOrderCalculator.BaseLapSeconds * trackFactor;
			reference[car.CarId] = (refAdvance, refKmh);

			// Real acceleration: from a standstill (grid, pit box, garage) or the pit-lane limiter the car
			// picks up speed progressively instead of jumping to the speed of the profile.
			if (refKmh > 1 && refAdvance > 1e-12 && progressDelta > 0)
			{
				double vMax = car.Speed + AccelerationLimit(car.Speed) * 3.6 * dt;
				progressDelta = Math.Min(progressDelta, refAdvance * vMax / refKmh);
			}
			desired[car.CarId] = progressDelta;
		}

		// Resolve traffic: no car may drive through another; held-up cars look for a lane to pass.
		var applied = _traffic.Apply(cars, desired, dt, safetyCar != null || conditions.Vsc);

		foreach (var car in cars)
		{
			if (!desired.TryGetValue(car.CarId, out double want)) continue;
			double got = applied[car.CarId];
			if (!TimedSession && !car.InGarage && got > 0) FuelModel.Burn(car, got, safetyCar != null || conditions.Vsc);
			// Real speed: the profile's reference speed scaled by how far the car actually moved
			// (pace, safety car, being held up, pit limiter...). Corners now really mean braking.
			var (refAdvance, refKmh) = reference[car.CarId];
			car.Speed = refAdvance > 1e-12 ? refKmh * System.Math.Max(0, got) / refAdvance : 0;

			// Sector times: the moment the car crosses a third of the lap (interpolated inside the tick).
			if (car.InGarage) { car.SectorStartAt = -1; car.LapStartAt = -1; }
			else if (got > 1e-12)
			{
				double before = car.Progress - got;
				for (int k = 1; k <= Sectors; k++)
				{
					double b = (double)k / Sectors;
					if (before >= b || car.Progress < b) continue;
					double at = _elapsed - dt + Clamp((b - before) / got, 0, 1) * dt;
					if (car.SectorStartAt >= 0)
					{
						double t = at - car.SectorStartAt;
						switch (k)
						{
							case 1: car.Sector1 = t; if (car.BestSector1 <= 0 || t < car.BestSector1) car.BestSector1 = t; break;
							case 2: car.Sector2 = t; if (car.BestSector2 <= 0 || t < car.BestSector2) car.BestSector2 = t; break;
							default: car.Sector3 = t; if (car.BestSector3 <= 0 || t < car.BestSector3) car.BestSector3 = t; break;
						}
					}
					car.SectorStartAt = at;
					if (k == Sectors)
					{
						// A whole lap (the race's laps; timed sessions keep their own valid-lap rules).
						if (car.LapStartAt >= 0 && !TimedSession)
						{
							double lap = at - car.LapStartAt;
							car.LastLap = lap;
							if (car.BestLap <= 0 || lap < car.BestLap) car.BestLap = lap;
						}
						car.LapStartAt = at;
					}
				}
			}

			bool crossedLine = false;
			if (car.Progress >= 1)
			{
				// Exact moment the car crossed the line within this tick (lap timing to the millisecond).
				double before = car.Progress - got;
				double fraction = got > 1e-12 ? Clamp((1 - before) / got, 0, 1) : 1;
				car.LapCrossedAt = _elapsed - dt + fraction * dt;
				car.CrossedLine = true;
				car.Progress -= 1;
				car.Lap += 1;
				crossedLine = true;
			}
			else if (car.Progress < 0)
			{
				car.Progress += 1;
				car.Lap -= 1;
			}
			car.CurrentSector = System.Math.Min(Sectors - 1, (int)System.Math.Floor(car.Progress * Sectors));

			// The leader finishes after the last lap; everyone else at their next crossing of the line
			// (lapped cars don't run extra laps). The order of crossing is the classification: the
			// progress past the line is zeroed, since at x8 a single tick can overshoot it by a lot.
			if (!TimedSession && (car.Lap > totalLaps || (crossedLine && _finishCount > 0)))
			{
				car.Status = CarStatus.Finished;
				car.FinishOrder = ++_finishCount;
				car.FinishTime = _clock;
				car.Progress = 0;
				car.Speed = 0;
			}
		}
	}

	/// <summary>A real stop on the brakes just ahead (where lock-ups and running wide happen).</summary>
	private bool HeavyBraking(RaceCarState car)
	{
		if (_speedKmh.Length == 0) return false;
		double here = SampleLoop(_speedKmh, car.Progress);
		return here > 150 && SampleLoop(_speedKmh, WrapProgress(car.Progress + 0.006)) < here - 25;
	}

	/// <summary>
	/// Pace multiplier on top of car x driver: tyres, driving mode, the car ahead's wake (dirty air in
	/// corners, slipstream on straights, DRS) and the driver's braking and racecraft.
	/// </summary>
	private double PerformanceFactor(RaceCarState car, DriverAbilities ability, List<RaceCarState> byPosition, double refKmh, RaceConditions conditions, bool caution, double dt)
	{
		double f = TyreModel.Grip(car, TrackWetness);
		// A damaged car (a broken wing from a contact) until it gets a new nose in the pits.
		f *= 1 - IncidentModel.DamagePace * Math.Min(1, car.Damage);
		// Adaptability: on a wet track a rain master finds up to 1 % more, one who struggles loses it.
		if (TrackWetness > 0.05) f *= 1 + 0.01 * Math.Min(1, TrackWetness) * (ability.Adaptability - 50) / 50.0;
		// The race engineer's chemistry with the driver.
		f *= _crew(car.CarId).ChemistryPace;
		f *= car.Mode switch { DriverMode.Push => 1.007, DriverMode.Conserve => 0.991, _ => 1.0 };
		f *= car.SetupFactor * TrackGrip;
		// Practice and qualifying: the out-lap (warming the tyres) and the in-lap back to the pits are driven
		// about 30 % slower than a lap on the attack; a car on an out-lap still matching the cars around it
		// (aggressive preparation) is a little quicker.
		if (TimedSession && !car.PitLane && car.Run is RunPhase.OutLap or RunPhase.InLap)
			f *= car.Run == RunPhase.OutLap && car.Mode == DriverMode.Normal ? AggressiveOutLapPace : SlowLapPace;

		// The car directly ahead on the road (by position), unless it is in the pits.
		int index = car.Position - 1;
		var ahead = index > 0 && index < byPosition.Count ? byPosition[index - 1] : null;
		double gap = ahead == null || ahead.PitLane || ahead.Retired || car.PitLane ? double.PositiveInfinity : car.GapToCarAhead;
		double ratio = refKmh / _maxKmh;

		car.DirtyAir = !caution && ratio < 0.75 ? Clamp(1 - gap / DirtyAirRange, 0, 1) : 0;
		f *= 1 - DirtyAirLoss * car.DirtyAir;
		if (!caution && ratio > 0.85) f *= 1 + SlipstreamGain * Clamp(1 - gap / SlipstreamRange, 0, 1);

		// Overtake Mode detection uses whichever car is physically within reach ahead, lapped cars
		// included: a leader closing on a backmarker within a second gets it too.
		double detectGap = car.PitLane ? double.PositiveInfinity : Math.Min(gap, _roadGap.GetValueOrDefault(car.CarId, double.PositiveInfinity));
		bool aid = Rules.Overtake != OvertakeAid.None && (Rules.Overtake != OvertakeAid.Drs || TrackWetness < EnergyModel.DrsMaxWetness);
		UpdateOvertake(car, detectGap, aid && conditions.DrsEnabled && !caution);
		// Power unit: battery deployment / harvesting, plus the Overtake Mode boost (its own allowance, not the battery).
		if (!car.PitLane) f *= EnergyModel.Update(car, dt, ratio, caution, _straightSeconds, _cornerSeconds, Rules);
		// Blue flag: the lapped car lifts a little and moves off the line (TrafficModel) to let the leader by.
		if (car.BlueFlag) f *= 1 - (_blueGap.GetValueOrDefault(car.CarId, 9) < 0.7 ? BlueFlagLift : BlueFlagLift * 0.3);
		// Team orders: lifts to let the teammate with priority by.
		// (A clear lift, so the swap takes seconds and doesn't cost the pair a stream of places.)
		else if (car.YieldTo != null) f *= 1 - YieldLift;

		if (_speedKmh.Length > 0 && SampleLoop(_speedKmh, WrapProgress(car.Progress + 0.004)) < refKmh - 5)
			f *= 1 + 0.015 * (ability.Braking - 50) / 50.0;
		if (car.Passing) f *= 1 + 0.01 * (ability.Racecraft - 50) / 50.0;
		f *= BattleModel.PaceFactor(car);
		// The start: a good launch gains a few tenths, a poor one loses them (fades out over the first seconds).
		if (_elapsed < LaunchSeconds) f *= 1 + 0.04 * (ability.Starts - 50) / 50.0 * (1 - _elapsed / LaunchSeconds);
		return f;
	}

	/// <summary>Pace given up by a lapped car under blue flags while it lets the faster car through.</summary>
	public const double BlueFlagLift = 0.05;
	/// <summary>A car a lap (or more) ahead this close behind (seconds) shows the blue flag.</summary>
	public const double BlueFlagRange = 1.6;

	private Dictionary<string, double> _roadGap = new();
	private readonly double _straightSeconds, _cornerSeconds;
	/// <summary>Seconds between a blue-flagged car and the car lapping it.</summary>
	private readonly Dictionary<string, double> _blueGap = new();

	/// <summary>Time gap (s) from each car to the nearest car physically ahead on the track (any lap).</summary>
	private static Dictionary<string, double> RoadGaps(IReadOnlyList<RaceCarState> cars)
	{
		var onTrack = cars.Where(c => !c.Retired && !c.PitLane && c.Status != CarStatus.Finished).OrderBy(c => c.Progress).ToList();
		var gaps = new Dictionary<string, double>(onTrack.Count);
		for (int i = 0; i < onTrack.Count; i++)
		{
			if (onTrack.Count < 2) break;
			var ahead = onTrack[(i + 1) % onTrack.Count];
			gaps[onTrack[i].CarId] = ForwardProgressDistance(onTrack[i].Progress, ahead.Progress) * RaceOrderCalculator.BaseLapSeconds;
		}
		return gaps;
	}

	/// <summary>
	/// Blue flags: a car is about to be lapped when a car that is ahead in the race is right behind it on
	/// the road. Not under caution, not in the pit lane, not on the opening lap.
	/// </summary>
	private void UpdateBlueFlags(IReadOnlyList<RaceCarState> cars, bool caution, bool timed)
	{
		_blueGap.Clear();
		_yieldGap.Clear();
		foreach (var car in cars) { car.BlueFlag = false; car.BlueFlagFor = null; car.YieldTo = null; }
		if (caution) return;
		var onTrack = cars.Where(c => !c.Retired && !c.PitLane && c.Status != CarStatus.Finished && (timed || c.Lap >= 1)).ToList();
		// Team orders (race): a driver lets his teammate with priority by when he is right behind on the road
		// and level in the race (not a lap down: that's a blue flag).
		if (!timed)
			foreach (var car in onTrack.Where(c => !c.Priority))
			{
				var mate = onTrack.FirstOrDefault(c => c.Priority && c.TeamId == car.TeamId && c != car);
				if (mate == null) continue;
				double behind = ForwardProgressDistance(mate.Progress, car.Progress) * RaceOrderCalculator.BaseLapSeconds;
				bool level = Math.Abs(RaceDistance(car) - RaceDistance(mate)) < 0.5;
				if (level && RaceDistance(mate) < RaceDistance(car) && behind > 0 && behind < YieldRange)
				{
					car.YieldTo = mate.CarId;
					_yieldGap[car.CarId] = behind;
				}
			}
		// Giving a place back to settle an investigation: lift and let that car by, like a team order.
		if (!timed)
			foreach (var car in onTrack.Where(c => c.GiveBackTo != null && c.YieldTo == null))
			{
				var other = onTrack.FirstOrDefault(c => c.CarId == car.GiveBackTo);
				if (other == null) continue;
				double behind = ForwardProgressDistance(other.Progress, car.Progress) * RaceOrderCalculator.BaseLapSeconds;
				if (behind > 0 && behind < 3)
				{
					car.YieldTo = other.CarId;
					_yieldGap[car.CarId] = behind;
				}
			}
		foreach (var slow in onTrack)
		{
			RaceCarState? lapper = null;
			double closest = double.MaxValue;
			foreach (var fast in onTrack)
			{
				if (fast == slow) continue;
				// Race: the faster car is a lap up. Practice / qualifying: a car on a flying lap closing on
				// one that is warming up or coming in.
				bool lapping = timed ? fast.Run == RunPhase.Flying && slow.Run != RunPhase.Flying
					: RaceDistance(fast) > RaceDistance(slow) + 0.5;
				if (!lapping) continue;
				double behind = ForwardProgressDistance(fast.Progress, slow.Progress) * RaceOrderCalculator.BaseLapSeconds;
				if (behind > 0 && behind < BlueFlagRange && behind < closest) { closest = behind; lapper = fast; }
			}
			if (lapper == null) continue;
			slow.BlueFlag = true;
			slow.BlueFlagFor = lapper.CarId;
			_blueGap[slow.CarId] = closest;
		}
	}

	/// <summary>Overtake Mode: earned on entering a zone within <see cref="EnergyModel.OvertakeGap"/> of the car ahead (whatever the battery: it is an extra allowance); ends at the zone end.</summary>
	/// <summary>How close the teammate with priority must be for the team order to let him by (s).</summary>
	public const double YieldRange = 1.2;
	/// <summary>How much a driver lifts while letting his teammate by.</summary>
	public const double YieldLift = 0.12;
	private readonly Dictionary<string, double> _yieldGap = new();

	private void UpdateOvertake(RaceCarState car, double gapAhead, bool enabled)
	{
		DrsZone? zone = null;
		foreach (var z in _drsZones)
			if (ProgressInRange(car.Progress, z.Start, z.End)) { zone = z; break; }
		if (!enabled || zone == null || car.PitLane)
		{
			car.OvertakeActive = false;
			return;
		}
		// Detection only at the very start of the zone: you can't open it halfway down the straight.
		if (!car.OvertakeActive && ForwardProgressDistance(zone.Start, car.Progress) < Math.Max(0.012, _maxStep)
			&& gapAhead < EnergyModel.OvertakeGap)
			car.OvertakeActive = true;
	}

	/// <summary>
	/// Pit stop on request: crawl in at the limiter, stop in the box (new tyres), crawl out. The box is
	/// detected even when a large tick (x8) would jump over it, so no car can be left stranded in the pit lane.
	/// </summary>
	private (double, double)? UpdatePitTest(RaceCarState car, double dt, double normalDelta, double normalSpeed)
	{
		var zone = _pitZone;
		if (zone == null || !_pitStates.TryGetValue(car.CarId, out var state)) return null;

		if (state.Phase is PitPhase.Pending or PitPhase.Done)
		{
			// Only commit at the start of the pit zone (not when already past the box on this pass).
			bool atEntry = ProgressInRange(car.Progress, zone.EntryProgress, BoxOf(car))
				&& ForwardProgressDistance(zone.EntryProgress, car.Progress) < Math.Max(0.02, _maxStep);
			if (!car.PitRequested || (car.Lap < 1 && !TimedSession) || !atEntry) return null;
			state.Phase = PitPhase.Entering;
		}

		car.PitLane = true;
		car.Status = CarStatus.Pit;
		double crawl = normalDelta * _pitLanePace;

		switch (state.Phase)
		{
			case PitPhase.Entering:
			{
				double box = BoxOf(car);
				double toBox = ForwardProgressDistance(car.Progress, box);
				bool pastBox = toBox > 0.5 && ProgressInRange(car.Progress, box, zone.ExitProgress);
				// Double stack: the teammate is still being serviced, so wait a car's length behind the box.
				if (!pastBox && !car.ReturnToGarage && !TimedSession && (_boxBusyUntil.TryGetValue(car.TeamId, out var until) && until > _clock - dt || TeammateFirst(car, toBox)))
				{
					state.Queued = true;
					double room = toBox - DoubleStackGap / Math.Max(1, _track?.Length ?? 7000);
					return room <= 0 ? (0, 0) : (Math.Min(crawl, room), 80);
				}
				if (pastBox || toBox < 0.0001)
				{
					state.Phase = PitPhase.Dwelling;
					state.DwellRemaining = PitDwellSeconds;
					state.FromGarage = false;
					if (!car.ReturnToGarage && !TimedSession)
					{
						// A race stop: the pit crew's time, the wait if the teammate is still in the box, and the odd slip.
						bool queue = state.Queued;
						state.Queued = false;
						bool pressure = car.GapToCarAhead < 1.5 || car.Defending;
						state.DwellRemaining = _crew(car.CarId).StationarySeconds(PitRoll(car, 1), PitRoll(car, 2), PitRoll(car, 3), pressure, queue);
						// A new nose for a damaged car.
						if (car.Damage > IncidentModel.RepairThreshold) { state.DwellRemaining += IncidentModel.RepairSeconds; car.Damage = 0; }
						// The fuel goes in while the tyres are changed: whichever takes longer.
						car.RefuelKg = Rules.Refuelling ? FuelToTake?.Invoke(car) ?? 0 : 0;
						state.DwellRemaining = Math.Max(state.DwellRemaining, FuelModel.RefuelSeconds(car.RefuelKg));
						_boxBusyUntil[car.TeamId] = _clock + state.DwellRemaining;
						LastStationary[car.CarId] = state.DwellRemaining;
						car.PitStopSeconds = state.DwellRemaining;
					}
					if (car.ReturnToGarage)
					{
						// Practice / qualifying: back into the garage until sent out again.
						car.InGarage = true;
						car.ReturnToGarage = false;
						car.PitRequested = false;
					}
					// Advance exactly onto the box (through the normal update, so crossing the line counts a lap).
					return (pastBox ? 0 : toBox, 0);
				}
				// Never beyond the box, however large the tick: it stops exactly on its marks.
				return (Math.Min(crawl, toBox), 80);
			}

			case PitPhase.Dwelling:
				if (car.InGarage) return (0, 0);
				state.DwellRemaining -= dt;
				if (state.DwellRemaining <= 0)
				{
					state.Phase = PitPhase.Exiting;
					car.PitStopSeconds = 0;
					if (!state.FromGarage)
					{
						// The race takes the set from the car's weekend sets (the engine's), else a fresh one.
						if (FitTyres != null && !TimedSession) FitTyres(car, car.NextCompound);
						else TyreModel.Fit(car, car.NextCompound, TyreModel.ColdOffset);
					}
					state.FromGarage = false;
					car.Fuel += car.RefuelKg;
					LastRefuel[car.CarId] = car.RefuelKg;
					car.RefuelKg = 0;
					car.PitRequested = false;
				}
				return (0, 0);

			default: // Exiting
				if (!ProgressInRange(car.Progress, BoxOf(car), zone.ExitProgress))
				{
					state.Phase = PitPhase.Done;
					car.PitLane = false;
					car.PitStopCount += 1;
					car.Status = CarStatus.Racing;
					return null;
				}
				return (crawl, 80);
		}
	}

	/// <summary>Street circuit: walls wherever there is no marked run-off (elsewhere there is at least grass).</summary>
	public bool Street { get; set; }

	/// <summary>For the calculated race: a car's base pace (car, driver, setup) and its driver's abilities.</summary>
	public double BasePaceOf(string carId) => _basePaceByCarId.GetValueOrDefault(carId, 1);
	public DriverAbilities AbilitiesOf(string carId) => _abilities.GetValueOrDefault(carId, DriverAbilities.Average);
	public CarCrew CrewOf(string carId) => _crew(carId);

	/// <summary>A lap at pace 1 takes this many times <see cref="RaceOrderCalculator.BaseLapSeconds"/> (slow corners stretch it).</summary>
	public double LapScale
	{
		get
		{
			if (_cornerFactor.Length == 0) return 1;
			double sum = 0;
			foreach (var f in _cornerFactor) sum += 1 / Math.Max(0.05, f);
			return sum / _cornerFactor.Length;
		}
	}

	/// <summary>Room to go off: a marked run-off, or anywhere on a permanent circuit (grass, asphalt).</summary>
	private bool InRunOff(double progress) =>
		!Street || _escapeZones.Any(z => ProgressInRange(progress, z.EntryProgress - 0.01, z.ExitProgress + 0.01));

	/// <summary>
	/// Crashes come only from what happens on track (<see cref="IncidentModel"/>): an off from a battle or the
	/// rain sometimes ends in the barrier, and two cars that meet on the road may hit each other.
	/// </summary>
	private void UpdateIncidents(List<RaceCarState> byPosition, bool caution)
	{
		for (int i = 0; i < byPosition.Count; i++)
		{
			var car = byPosition[i];
			int seen = _mistakesSeen.GetValueOrDefault(car.CarId);
			_mistakesSeen[car.CarId] = car.Mistakes;
			if (car.Retired || car.PitLane || car.InGarage || car.Status != CarStatus.Racing || _crashes.ContainsKey(car.CarId)) continue;
			var rng = _rngByCarId[car.CarId];
			double kmh = _speedKmh.Length > 0 ? SampleLoop(_speedKmh, car.Progress) : _maxKmh;
			bool runOff = InRunOff(car.Progress);

			// An off: usually rejoins, sometimes into the barrier.
			if (car.Mistakes > seen && (car.Mistake is MistakeKind.OffTrack or MistakeKind.Spin)
				&& rng.Next() < IncidentModel.CrashChance(runOff, kmh, TrackWetness, _abilities[car.CarId].Consistency)
					* BattleModel.ExperienceFactor(_abilities[car.CarId].Experience, car.Lap)
					* (car.Mistake == MistakeKind.Spin ? 0.5 : 1)) // round on the road, mostly
			{
				Crash(car, runOff, kmh, contact: false);
				continue;
			}
		}
		if (caution) return;

		// Contact: cars that met on the road in the last tick.
		foreach (var touch in _traffic.Touches)
		{
			var (a, v) = (touch.Attacker, touch.Victim);
			if (!CanTouch(a) || !CanTouch(v)) continue;
			var rng = _rngByCarId[a.CarId];
			bool opening = a.Lap <= 1, braking = a.InBrakingZone || v.InBrakingZone;
			double aggression = _abilities[a.CarId].Aggression;
			if (rng.Next() >= IncidentModel.ContactChance(aggression, braking, touch.Rear, TrackWetness, opening, a.TeamId == v.TeamId)) continue;
			if (a.TeamId == v.TeamId || rng.Next() >= IncidentModel.HardChance(touch.Closing, braking, touch.Rear, v.Defending, TrackWetness)) Rub(a, v);
			else Contact(a, v, rng, InRunOff(a.Progress), _speedKmh.Length > 0 ? SampleLoop(_speedKmh, a.Progress) : _maxKmh, opening);
		}
	}

	private bool CanTouch(RaceCarState c) =>
		!c.Retired && !c.PitLane && !c.InGarage && c.Status == CarStatus.Racing && !_crashes.ContainsKey(c.CarId);

	/// <summary>Wheels rubbing side by side: both are thrown a little apart and lose a couple of tenths. Racing: nobody looks at it.</summary>
	private static void Rub(RaceCarState a, RaceCarState b)
	{
		foreach (var c in new[] { a, b })
		{
			c.Damage = Math.Min(1, c.Damage + IncidentModel.RubDamage);
			c.ContactTime = IncidentModel.RubSeconds;
		}
		Knock(a, b, 0.3, IncidentModel.RubShove);
	}

	/// <summary>Throws two cars apart sideways (the one hit further than the one hitting) and marks the hit for the view.</summary>
	private static void Knock(RaceCarState attacker, RaceCarState victim, double force, double shove)
	{
		double side = attacker.Lateral >= victim.Lateral ? 1 : -1;
		attacker.Shove = side * shove * 0.5;
		victim.Shove = -side * shove;
		attacker.Contacts++;
		victim.Contacts++;
		attacker.ContactForce = -side * force;
		victim.ContactForce = side * force;
	}

	/// <summary>
	/// Two cars touch (<see cref="IncidentModel.Outcome"/>): the car that hit breaks something on its nose;
	/// the one hit gets a touch, a spin, damage, or is out (on the opening lap the hitter sometimes goes out
	/// instead). Reported for the stewards.
	/// </summary>
	private void Contact(RaceCarState attacker, RaceCarState victim, SeededRandom rng, bool runOff, double kmh, bool opening)
	{
		var outcome = IncidentModel.Outcome(rng.Next());
		double blame = IncidentModel.Blame(_abilities[attacker.CarId].Aggression, victim.Defending, opening, rng.Next());
		double force = outcome switch { ContactOutcome.Touch => 0.5, ContactOutcome.Spin => 0.7, ContactOutcome.Damage => 0.85, _ => 1.0 };
		Knock(attacker, victim, force, IncidentModel.HardShove * force);
		switch (outcome)
		{
			case ContactOutcome.Touch:
				attacker.Damage = Math.Min(1, attacker.Damage + 0.12);
				victim.Damage = Math.Min(1, victim.Damage + 0.05);
				if (victim.Mistake == MistakeKind.None) Spin(victim, MistakeKind.RunWide);
				break;
			case ContactOutcome.Spin:
				attacker.Damage = Math.Min(1, attacker.Damage + 0.15);
				Spin(victim);
				break;
			case ContactOutcome.Damage:
				attacker.Damage = Math.Min(1, attacker.Damage + 0.25);
				victim.Damage = Math.Min(1, victim.Damage + 0.55);
				Spin(victim);
				break;
			default:
				attacker.Damage = Math.Min(1, attacker.Damage + 0.35);
				// The opening lap's mess: now and then it's the one behind who is out.
				if (opening && rng.Next() < 0.4) Crash(attacker, runOff, kmh, contact: true);
				else Crash(victim, runOff, kmh, contact: true);
				break;
		}
		Contacts.Add(new ContactReport(attacker.CarId, victim.CarId, Math.Max(1, attacker.Lap), outcome, blame, opening));
	}

	private static void Spin(RaceCarState car, MistakeKind kind = MistakeKind.Spin)
	{
		var effect = BattleModel.Effect(kind);
		car.Mistake = kind;
		car.MistakeTime = effect.Seconds;
		car.MistakeCooldown = 4;
		car.Mistakes++;
		car.TyreWear = Math.Min(1, car.TyreWear + effect.Wear);
	}

	private void Crash(RaceCarState car, bool runOff, double kmh, bool contact, bool breakdown = false)
	{
		_crashes[car.CarId] = new CrashState();
		Crashes.Add(new CrashReport(car.CarId, car.Progress, runOff, kmh, car.Lap <= 1, TrackWetness, contact, breakdown));
	}

	/// <summary>A broken car that can't make it back: it pulls off where it is and stops.</summary>
	public void BreakDown(RaceCarState car)
	{
		if (_crashes.ContainsKey(car.CarId) || car.Retired || car.PitLane) return;
		Crash(car, InRunOff(car.Progress), _speedKmh.Length > 0 ? SampleLoop(_speedKmh, car.Progress) : _maxKmh, contact: false, breakdown: true);
	}

	/// <summary>A crashing car slides to a stop where it went off (into the run-off, or against the barrier) and retires.</summary>
	private (double, double)? UpdateCrash(RaceCarState car, double dt, double normalDelta, double normalSpeed)
	{
		if (!_crashes.TryGetValue(car.CarId, out var state) || state.Parked) return null;
		state.SlideElapsed += dt;
		double t = Clamp(state.SlideElapsed / CrashSlideSeconds, 0, 1);
		car.OffTrack = true;
		if (t >= 1)
		{
			car.Retired = true;
			car.Status = CarStatus.Retired;
			state.Parked = true;
			return (0, 0);
		}
		double decel = (1 - t) * (1 - t);
		return (normalDelta * decel, normalSpeed * decel);
	}
}
