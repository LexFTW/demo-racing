using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using static DemoRacing.Simulation.RaceMath;

namespace DemoRacing.Simulation;

/// <summary>Race-wide conditions for one tick.</summary>
public readonly record struct RaceConditions(bool DrsEnabled, bool Caution);

/// <summary>
/// Advances every car's lap/progress/speed each tick. Pace = car x driver x tyres x driving mode, plus
/// aerodynamic effects of the car ahead (dirty air in corners, slipstream on straights, DRS), the driver's
/// strengths (braking zones, finishing passes) and consistency noise. Reshaped within the lap by the
/// track's speed profile. Handles pit stops on request (tyre change) and the scripted lap-2 off.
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
	private const int OffTrackTestLap = 2;
	private const double OffTrackSlideSeconds = 1.4;
	private const double SafetyCarTargetGapSeconds = 1.2;
	private const double SafetyCarCatchupRate = 0.1;
	private const double SafetyCarMaxCatchup = 0.6;
	private const double SafetyCarMinGapLaps = 0.006;
	private const double DisplaySpeedUnit = 300; // arbitrary display unit, not physically calibrated

	private enum PitPhase { Pending, Entering, Dwelling, Exiting, Done }
	private enum OffTrackPhase { Pending, Sliding, Parked }

	private sealed class PitTestState
	{
		public PitPhase Phase = PitPhase.Pending;
		public double DwellRemaining;
		/// <summary>Leaving the garage: tyres were already fitted (warm, from the blankets).</summary>
		public bool FromGarage;
	}

	/// <summary>Water on the track (0 dry .. 1 soaked), from the session's weather.</summary>
	public double TrackWetness { get; set; }
	/// <summary>Grip of the surface (track evolution), multiplies every car's pace.</summary>
	public double TrackGrip { get; set; } = 1;
	/// <summary>How slowly tyre temperatures move (qualifying: slower, so the out-lap preparation matters).</summary>
	public double TyreRelaxScale { get; set; } = 1;

	/// <summary>Practice / qualifying: no scripted incident, cars may pit on their out lap.</summary>
	public bool TimedSession { get; set; }

	/// <summary>Puts a car in its garage (in the pit lane at the box, stationary, not drawn).</summary>
	public void PlaceInGarage(RaceCarState car)
	{
		if (_pitZone == null) return;
		var state = _pitStates[car.CarId];
		state.Phase = PitPhase.Dwelling;
		state.DwellRemaining = 0;
		car.Progress = _pitZone.CenterProgress;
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

	private sealed class OffTrackTestState
	{
		public OffTrackPhase Phase = OffTrackPhase.Pending;
		public double SlideElapsed;
	}

	private readonly Dictionary<string, SeededRandom> _rngByCarId = new();
	private readonly Dictionary<string, double> _basePaceByCarId = new();
	private readonly double[] _cornerFactor;
	private readonly double[] _speedKmh;
	private readonly PitLaneDefinition? _pitZone;
	private readonly EscapeZoneDefinition? _escapeZone;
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
	private readonly Dictionary<string, OffTrackTestState> _offTrackTests = new();

	private readonly TrafficModel _traffic;

	public CarSimulator(IReadOnlyList<RaceCarState> cars, SeededRandom rng, double[] cornerFactor, double[] speedKmh, PitLaneDefinition? pitZone, IReadOnlyList<EscapeZoneDefinition> escapeZones, TrafficModel traffic, IReadOnlyList<DrsZone>? drsZones = null)
	{
		_drsZones = drsZones ?? System.Array.Empty<DrsZone>();
		_maxKmh = speedKmh.Length > 0 ? speedKmh.Max() : 300;
		(_straightSeconds, _cornerSeconds) = EnergyModel.PhaseSeconds(speedKmh, RaceOrderCalculator.BaseLapSeconds);
		double pitLength = pitZone != null ? ForwardProgressDistance(pitZone.EntryProgress, pitZone.ExitProgress) : 0.1;
		_pitLanePace = 1 / (1 + PitLaneLossSeconds / (System.Math.Max(0.01, pitLength) * RaceOrderCalculator.BaseLapSeconds));
		_traffic = traffic;
		_speedKmh = speedKmh;
		_cornerFactor = cornerFactor;
		_pitZone = pitZone;
		_escapeZone = escapeZones.Count > 0 ? escapeZones[0] : null;
		foreach (var car in cars)
		{
			_rngByCarId[car.CarId] = rng.Fork();
			_basePaceByCarId[car.CarId] = car.Pace;
			_pitStates[car.CarId] = new PitTestState();
			_abilities[car.CarId] = Drivers.All.FirstOrDefault(d => d.Id == car.DriverId)?.Abilities ?? DriverAbilities.Average;
		}

		if (_escapeZone != null && cars.Count >= 4)
		{
			// The lap-2 off: drawn at random, weighted by the drivers' riskiness (low composure goes off more).
			var weights = cars.Select(c => Drivers.All.FirstOrDefault(d => d.Id == c.DriverId)?.Riskiness ?? 0.5).ToList();
			double pick = rng.Next() * weights.Sum();
			int chosen = 0;
			for (; chosen < cars.Count - 1; chosen++)
			{
				pick -= weights[chosen];
				if (pick <= 0) break;
			}
			_offTrackTests[cars[chosen].CarId] = new OffTrackTestState();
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

	public void Update(IReadOnlyList<RaceCarState> cars, double dt, int totalLaps, SafetyCarControl? safetyCar, RaceConditions conditions = default)
	{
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
			double effectivePace = Clamp(basePace * performance + noise, 0.75, 1.3);
			if (car.Limping) effectivePace *= 0.72; // a broken part: crawling back to the pits
			car.Pace = effectivePace;

			double trackFactor = _cornerFactor.Length > 0 ? SampleLoop(_cornerFactor, car.Progress) : 1;
			double lapSeconds = RaceOrderCalculator.BaseLapSeconds / effectivePace;
			double progressDelta = dt / lapSeconds * trackFactor;
			double speed = effectivePace * trackFactor * DisplaySpeedUnit;
			bool overridden = false;

			if (!car.PitLane)
				TyreModel.Update(car, dt, car.Mode, car.DirtyAir, caution, dt / RaceOrderCalculator.BaseLapSeconds * trackFactor, totalLaps, ability.TyreManagement, TyreRelaxScale, TrackWetness);

			if (UpdatePitTest(car, dt, progressDelta, speed) is { } pit)
			{
				(progressDelta, speed) = pit;
				overridden = true;
			}

			if (!TimedSession && UpdateOffTrackTest(car, dt, progressDelta, speed) is { } off)
			{
				(progressDelta, speed) = off;
				overridden = true;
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
		var applied = _traffic.Apply(cars, desired, dt, safetyCar != null);

		foreach (var car in cars)
		{
			if (!desired.TryGetValue(car.CarId, out double want)) continue;
			double got = applied[car.CarId];
			// Real speed: the profile's reference speed scaled by how far the car actually moved
			// (pace, safety car, being held up, pit limiter...). Corners now really mean braking.
			var (refAdvance, refKmh) = reference[car.CarId];
			car.Speed = refAdvance > 1e-12 ? refKmh * System.Math.Max(0, got) / refAdvance : 0;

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
		f *= car.Mode switch { DriverMode.Push => 1.007, DriverMode.Conserve => 0.991, _ => 1.0 };
		f *= car.SetupFactor * TrackGrip;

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
		UpdateOvertake(car, detectGap, conditions.DrsEnabled && !caution);
		// Power unit: battery deployment / harvesting (and the Overtake Mode boost, paid from the battery).
		if (!car.PitLane) f *= EnergyModel.Update(car, dt, ratio, caution, _straightSeconds, _cornerSeconds);
		// Blue flag: the lapped car lifts a little and moves off the line (TrafficModel) to let the leader by.
		if (car.BlueFlag) f *= 1 - (_blueGap.GetValueOrDefault(car.CarId, 9) < 0.7 ? BlueFlagLift : BlueFlagLift * 0.3);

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
		foreach (var car in cars) { car.BlueFlag = false; car.BlueFlagFor = null; }
		if (caution) return;
		var onTrack = cars.Where(c => !c.Retired && !c.PitLane && c.Status != CarStatus.Finished && (timed || c.Lap >= 1)).ToList();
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

	/// <summary>Overtake Mode: earned on entering a zone within <see cref="EnergyModel.OvertakeGap"/> of the car ahead (with battery to use); ends at the zone end.</summary>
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
			&& gapAhead < EnergyModel.OvertakeGap && car.Battery >= EnergyModel.OvertakeMinBattery)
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
			bool atEntry = ProgressInRange(car.Progress, zone.EntryProgress, zone.CenterProgress)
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
				double toBox = ForwardProgressDistance(car.Progress, zone.CenterProgress);
				bool pastBox = toBox > 0.5 && ProgressInRange(car.Progress, zone.CenterProgress, zone.ExitProgress);
				if (pastBox || toBox < 0.0015 || toBox <= crawl)
				{
					state.Phase = PitPhase.Dwelling;
					state.DwellRemaining = PitDwellSeconds;
					state.FromGarage = false;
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
				return (crawl, 80);
			}

			case PitPhase.Dwelling:
				if (car.InGarage) return (0, 0);
				state.DwellRemaining -= dt;
				if (state.DwellRemaining <= 0)
				{
					state.Phase = PitPhase.Exiting;
					if (!state.FromGarage) TyreModel.Fit(car, car.NextCompound, TyreModel.ColdOffset);
					state.FromGarage = false;
					car.PitRequested = false;
				}
				return (0, 0);

			default: // Exiting
				if (!ProgressInRange(car.Progress, zone.CenterProgress, zone.ExitProgress))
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

	/// <summary>Lap-2 test: lock up, slide into the gravel and park (retired).</summary>
	private (double, double)? UpdateOffTrackTest(RaceCarState car, double dt, double normalDelta, double normalSpeed)
	{
		var zone = _escapeZone;
		if (zone == null || !_offTrackTests.TryGetValue(car.CarId, out var state) || state.Phase == OffTrackPhase.Parked) return null;
		if (car.Lap != OffTrackTestLap) return null;

		if (state.Phase == OffTrackPhase.Pending)
		{
			if (!ProgressInRange(car.Progress, zone.EntryProgress, zone.ApexProgress)) return null;
			state.Phase = OffTrackPhase.Sliding;
			state.SlideElapsed = 0;
		}

		state.SlideElapsed += dt;
		double t = Clamp(state.SlideElapsed / OffTrackSlideSeconds, 0, 1);
		double decel = 1 - t;
		double remaining = ForwardProgressDistance(car.Progress, zone.ApexProgress);

		car.OffTrack = true;

		if (t >= 1 || remaining < 0.0015)
		{
			car.Progress = zone.ApexProgress;
			car.Retired = true;
			car.Status = CarStatus.Retired;
			state.Phase = OffTrackPhase.Parked;
			return (0, 0);
		}

		return (normalDelta * decel, normalSpeed * decel);
	}
}
