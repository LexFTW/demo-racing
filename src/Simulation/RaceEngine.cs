using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;

namespace DemoRacing.Simulation;

/// <summary>
/// Orchestrates the race: owns the clock, the grid, the flag state machine, the order calculator
/// and the safety car, and publishes <see cref="RaceSnapshot"/>s plus discrete <see cref="RaceEvent"/>s.
/// It has no timer and no Godot dependency: the host calls <see cref="Tick"/> at a fixed rate,
/// so the same engine can run in a test, on a phone or on a server.
/// </summary>
public sealed partial class RaceEngine : IRaceSession
{
	public bool IsLive => false;

	/// <summary>Real-world interval (seconds) at which the host should call <see cref="Tick"/> (30 Hz).</summary>
	public const double TickIntervalSeconds = 1.0 / 30;
	/// <summary>
	/// Race time against real time at 1x. The 3D circuits are drawn smaller than real against the cars, so
	/// the cars run at three times their real lap pace to look right; session clocks are shown in real
	/// seconds (race time / TimeScale), lap times and gaps in race time.
	/// </summary>
	public const double TimeScale = 3;
	/// <summary>Simulated race-seconds advanced per tick at 1x speed.</summary>
	private const double BaseDtSeconds = TickIntervalSeconds * TimeScale;
	private const double YellowDurationSeconds = 6;
	private const double OvertakeCooldownSeconds = 3;
	/// <summary>Grid slot spacing in track units (two columns, so ~5 m between cars in the same column); a circuit can use less (<see cref="TrackLibrary.GridSlotUnits"/>).</summary>
	public const double GridSlotTrackUnits = 26;

	public static readonly int[] Speeds = { 1, 2, 4, 8, 16 };
	/// <summary>Simulated seconds per tick when a session is simulated straight to its end (as quick as ever).</summary>
	private const double SimulateDtSeconds = 0.8;
	private double? _dtOverride;
	private double Dt => _dtOverride ?? BaseDtSeconds * Speed;

	private readonly RaceSimulationConfig _config;
	private readonly RaceStatusMachine _status = new();
	private readonly RaceOrderCalculator _order = new();
	private readonly CarSimulator _carSimulator;
	private readonly SafetyCarController _safetyCar;
	private readonly SeededRandom _rng;
	private readonly List<RaceCarState> _cars;
	private readonly Dictionary<string, int> _previousPositions = new();
	private readonly Dictionary<string, double> _lastOvertakeAt = new();
	private readonly HashSet<string> _retiredCarIds = new();
	private readonly Dictionary<string, IDriverController> _controllers = new();
	private readonly Dictionary<string, PlayerDriverController> _playerControllers = new();
	/// <summary>Team radio of each manager's team (the player's first).</summary>
	private readonly List<TeamRadio> _radios = new();
	private readonly Dictionary<string, int> _previousStops = new();
	/// <summary>Overtake Mode is enabled from this lap on (and after each restart, once racing resumes).</summary>
	public const int DrsFromLap = 3;

	private readonly SessionDirector? _session;
	private readonly SessionWeather _weather;
	private double _elapsed;
	private int _eventSeq;
	/// <summary>Race start: ticks since the light sequence began (-1 = not in the sequence).</summary>
	private int _lightsTick = -1;
	private readonly int _lightsHoldTicks;
	/// <summary>One more red light every second (30 ticks), then a random hold before they go out.</summary>
	public const int LightIntervalTicks = 30;
	private double _yellowRemaining;
	/// <summary>What the current yellow turns into when it runs out (a safety car is called after a short yellow).</summary>
	private IncidentResponse _yellowLeadsTo;
	private double _vscRemaining;
	/// <summary>Race control's own dice (kept apart from the race's RNG stream).</summary>
	private readonly SeededRandom _control;
	private readonly Stewards _stewards;

	public RaceEngine(RaceSimulationConfig config, TrackDefinition track)
	{
		_config = config;
		Track = track;
		_radios.Add(new TeamRadio(config.PlayerTeamId, config.Seed, config.TotalLaps) { Rules = config.Race });
		foreach (var team in config.HumanTeamIds ?? Array.Empty<string>())
			if (team != config.PlayerTeamId) _radios.Add(new TeamRadio(team, config.Seed ^ (uint)StableHash(team), config.TotalLaps) { Rules = config.Race });
		// Lights-out delay: 0.6-3 s after the fifth light, deterministic per race (doesn't touch the RNG stream).
		_lightsHoldTicks = 18 + (int)((config.Seed * 2654435761u >> 8) % 72);
		_rng = new SeededRandom(config.Seed);
		_control = new SeededRandom(config.Seed ^ 0x5afe7c42u);
		var stewardsRng = new SeededRandom(config.Seed ^ 0x57e3a2d1u);
		_stewards = new Stewards(stewardsRng.Next);
		_cars = RaceGrid.Create(_rng, TrackLibrary.GridSlotUnits(track.Id) / track.Length, config.StartingGrid);
		foreach (var c in _cars) c.GridPosition = c.Position;
		var climate = config.Climate ?? track.Weather;
		double length = config.Session switch
		{
			SessionType.Practice => SessionDirector.PracticeSeconds,
			SessionType.Qualifying => SessionDirector.QualifyingSegments.Sum(q => q.Seconds),
			_ => config.TotalLaps * RaceOrderCalculator.BaseLapSeconds * 1.04,
		};
		_weather = config.Showers != null
			? new SessionWeather(climate, length, config.Showers)
			: new SessionWeather(climate, config.Seed, config.Session, length);
		// Practice set-up work pays off from qualifying on.
		if (config.Session != SessionType.Practice)
			foreach (var car in _cars)
			{
				double setup = config.Setup != null && config.Setup.TryGetValue(car.CarId, out var s) ? s
					: config.IsHuman(car.TeamId) ? SessionDirector.DefaultPlayerSetup : SessionDirector.DefaultAiSetup;
				car.SetupProgress = setup;
				car.SetupFactor = SetupModel.PaceFactor(setup);
			}
		Traffic = new TrafficModel(track.Length, track.TrackWidth, track.PitSide, track.Curvature, track.RacingLine)
		{
			OvertakingDifficulty = track.OvertakingDifficulty,
			OvertakeZones = track.DrsZones,
		};
		Traffic.PlaceGrid(_cars);
		Traffic.DefendChanceOf = id =>
		{
			var a = Drivers.Get(id).Abilities;
			return Math.Clamp(0.1 + 0.4 * a.Defending / 100.0 + 0.25 * a.Aggression / 100.0, 0.1, 0.8);
		};
		foreach (var car in _cars)
		{
			if (config.IsHuman(car.TeamId))
			{
				var player = new PlayerDriverController();
				player.SetAuto(config.AbsentTeamIds?.Contains(car.TeamId) == true);
				_playerControllers[car.CarId] = player;
				_controllers[car.CarId] = player;
			}
			else _controllers[car.CarId] = new AiDriverController();
			// A wet start: everyone lines up on the rain tyre the track asks for.
			FitStartingSet(car, WeatherModel.WetCompoundFor(_weather.Wetness) ?? StartingCompound(car));
			car.NextCompound = TyreModel.ChooseFor(config.TotalLaps / 2, config.TotalLaps, _weather.Wetness);
			_previousStops[car.CarId] = 0;
		}
		// The weekend's tyres: a race nobody practised for starts on a fairly rubbered track.
		_tyres = config.Tyres ?? new TyreWeekend(config.Seed, track.TyreEnergy, config.Session == SessionType.Race ? 0.6 : 0);
		_trackTemp = _weather.TrackTemp(track.TimeOfDay);
		bool practice = config.Session == SessionType.Practice;
		_carSimulator = new CarSimulator(_cars, _rng, track.CornerFactor, track.SpeedKmh, track.PitLane, track.EscapeZones, Traffic, track.DrsZones, config.CrewOf, track)
		{
			FitTyres = FitFromPool,
			Street = track.Id == "monaco-circuit",
			TrackWetness = _weather.Wetness,
			TrackTemp = _trackTemp,
			TyreWearOf = c => _tyres.WearFactor(c, _trackTemp) * RulesWear,
			Rules = Rules,
			FuelToTake = FuelToTake,
			Drove = (car, share) => { if (!car.InGarage) _tyres.Drive(car.TeamId, car.TyreCompound, share, practice); },
		};
		if (IsTimed)
		{
			// Nobody fights for position in practice or qualifying: let the faster car by.
			Traffic.DefendChanceOf = _ => 0;
			_carSimulator.TimedSession = true;
			if (config.Session == SessionType.Qualifying) _carSimulator.TyreRelaxScale = QualifyingTyres.RelaxScale;
			_session = new SessionDirector(config.Session, _cars, _carSimulator, config.Seed,
				id => Driven(id), config.Setup, track, config.TyreSets)
			{
				Wetness = _weather.Wetness,
				CrewOf = config.CrewOf,
			};
			_session.Begin();
		}
		if (!IsTimed) LoadFuel(track);
		_order.Recompute(_cars);
		foreach (var car in _cars) _previousPositions[car.CarId] = car.Position;
		_safetyCar = new SafetyCarController(_rng.Fork(), track.PitLane, track.CornerFactor);
	}

	/// <summary>What the regulation allows (refuelling, tyre changes, KERS, DRS).</summary>
	public RaceRules Rules => _config.Race;

	/// <summary>One set for the whole race comes in harder rubber: it wears less than half as fast.</summary>
	private const double OneSetWear = 0.45;
	private double RulesWear => Rules.TyreChanges || IsTimed ? 1 : OneSetWear;

	/// <summary>
	/// Race fuel: each car starts with its team's load (the AI teams choose theirs: most run normal, the bold
	/// ones short, a few safe); the pace is measured at the race's average load.
	/// </summary>
	private void LoadFuel(TrackDefinition track)
	{
		double perLap = FuelModel.PerLap(track.SpeedKmh.Length > 0 ? track.SpeedKmh.Average() : 210);
		double reference = FuelModel.Need(perLap, _config.TotalLaps) / 2;
		foreach (var car in _cars)
		{
			car.FuelPerLap = perLap;
			car.FuelReference = reference;
			car.FuelEfficiency = _config.FuelEfficiency != null && _config.FuelEfficiency.TryGetValue(car.CarId, out var e) ? e : 1;
			if (!Driven(car.CarId))
			{
				int h = 0;
				foreach (char ch in car.TeamId + _config.Seed) h = h * 31 + ch;
				int roll = Math.Abs(h) % 100;
				car.FuelLoad = roll < 22 ? FuelLoad.Short : roll < 34 ? FuelLoad.Safe : FuelLoad.Normal;
			}
			FillTank(car);
		}
	}

	private void FillTank(RaceCarState car)
	{
		if (Rules.Refuelling)
		{
			// Fuel to the first stop.
			int to = NextFuelStop(car, 0, 1);
			car.FuelToLap = to;
			car.Fuel = car.StartFuel = Math.Min(FuelModel.LoadFor(car.FuelLoad, car.FuelPerLap * car.FuelEfficiency, _config.TotalLaps),
				FuelModel.StintLoad(car.FuelLoad, car.FuelPerLap * car.FuelEfficiency, to > 0 ? to : _config.TotalLaps));
			return;
		}
		car.Fuel = car.StartFuel = FuelModel.LoadFor(car.FuelLoad, car.FuelPerLap * car.FuelEfficiency, _config.TotalLaps);
	}

	/// <summary>
	/// With refuelling, the lap at whose end the car will stop next once it has made <paramref name="stops"/> stops
	/// (0 = none: to the flag). A manager's plan says it; a computer-run car goes as far as its tyres.
	/// </summary>
	private int NextFuelStop(RaceCarState car, int stops, int fromLap)
	{
		int total = _config.TotalLaps;
		if (_playerControllers.ContainsKey(car.CarId))
		{
			var plan = Strategy(car.CarId);
			var next = plan != null && plan.Count > stops ? plan[stops] : null;
			return next == null || next.Lap >= total ? 0 : Math.Max(fromLap, next.Lap);
		}
		var tyre = stops == 0 && fromLap <= 1 ? car.TyreCompound : car.NextCompound;
		int left = total - fromLap + 1;
		double roll = Hash01(car.CarId + _config.Seed + stops);
		double life;
		if (!Rules.TyreChanges) life = total * (0.36 + 0.24 * roll);          // one or two refuellings
		else if (TyreWeekend.Index(tyre) is var i and >= 0) life = _tyres.Estimate(car.TeamId, tyre, total, _trackTemp).Laps / Teams.TraitsOf(car.CarId).TyreWear * (0.9 + 0.12 * roll);
		else life = total * 0.5;
		if (left <= life * 1.08 + 1) return 0;
		return Math.Clamp(fromLap + (int)Math.Round(life) - 1, fromLap, total - 2);
	}

	/// <summary>The kilos for the stint after the stop a car is making.</summary>
	private double FuelToTake(RaceCarState car)
	{
		// The box can be past the line: the lap it is on may already be the first of the next stint.
		int fromLap = car.Progress > 0.5 ? car.Lap + 1 : car.Lap;
		double thisLap = car.Progress > 0.5 ? 1 - car.Progress : -car.Progress;
		int to = NextFuelStop(car, car.PitStopCount + 1, fromLap);
		double perLap = car.FuelPerLap * car.FuelEfficiency;
		double laps = (to > 0 ? to : _config.TotalLaps) - fromLap + 1 + thisLap;
		double want = to > 0 ? FuelModel.StintLoad(car.FuelLoad, perLap, laps) : perLap * (laps + 0.6) + FuelModel.Reserve;
		car.FuelToLap = to;
		return Math.Max(0, want - car.Fuel);
	}

	/// <summary>With refuelling, the fuel on board is judged against the manager's plan as it stands now.</summary>
	private void FollowPlan(RaceCarState car)
	{
		if (!Rules.Refuelling || car.PitLane || !_playerControllers.ContainsKey(car.CarId)) return;
		car.FuelToLap = NextFuelStop(car, car.PitStopCount, Math.Max(1, car.Lap));
	}

	private static double Hash01(string s) => ((uint)StableHash(s) * 2654435761u >> 8) % 1000 / 1000.0;

	/// <summary>The player's fuel load, before the start.</summary>
	public bool SetFuelLoad(string carId, FuelLoad load)
	{
		if (IsTimed || _status.Status != RaceStatus.Formation || !Driven(carId) || _cars.FirstOrDefault(c => c.CarId == carId) is not { } car) return false;
		car.FuelLoad = load;
		FillTank(car);
		return true;
	}

	/// <summary>The player's order to save fuel (lift and coast) or to stop saving.</summary>
	public void SetFuelSave(string carId, bool save)
	{
		if (_playerControllers.TryGetValue(carId, out var p)) p.FuelSave = save;
	}

	/// <summary>A manager is giving this car its orders (the player, or an online manager who is there).</summary>
	private bool Driven(string carId) => _playerControllers.TryGetValue(carId, out var p) && !p.Auto;

	/// <summary>
	/// Live online weekends: a manager left (his cars go to the AI from this moment) or came back (they are his
	/// again). Works in any session, at any time.
	/// </summary>
	public void SetManagerPresent(string teamId, bool present)
	{
		bool changed = false;
		foreach (var car in _cars.Where(c => c.TeamId == teamId))
		{
			if (!_playerControllers.TryGetValue(car.CarId, out var p) || p.Auto == !present) continue;
			p.SetAuto(!present);
			_session?.SetManual(car, present);
			changed = true;
		}
		if (changed && !IsFinished)
			Emit(RaceEventType.StatusChanged, present ? $"{Teams.Get(teamId).Name}: su mánager toma el mando" : $"{Teams.Get(teamId).Name}: la IA lleva sus coches");
	}

	public event Action<RaceSnapshot>? SnapshotPublished;
	public event Action<RaceEvent>? EventRaised;

	public TrackDefinition Track { get; }
	public TrafficModel Traffic { get; }
	public bool IsRunning { get; private set; }
	public bool IsFinished => _status.Status == RaceStatus.Finished;
	public int Speed { get; private set; } = 1;
	public RaceSnapshot? LastSnapshot { get; private set; }
	public SessionType Session => _config.Session;
	/// <summary>Practice or qualifying (run against the clock, from the garage).</summary>
	public bool IsTimed => _config.Session != SessionType.Race;
	/// <summary>Qualifying: between two segments, waiting for <see cref="ContinueSession"/>.</summary>
	public bool InIntermission => _session?.Intermission == true;
	public SessionDirector? Director => _session;
	/// <summary>This session's weather (rain, wetness, forecast).</summary>
	public SessionWeather Weather => _weather;

	/// <summary>Final (or current) classification: timed sessions by lap time, the race by position.</summary>
	public IReadOnlyList<string> Classification() =>
		_session != null ? _session.Classification() : _cars.OrderBy(c => c.Position).Select(c => c.CarId).ToList();

	/// <summary>Set-up progress per car after this session (practice raises it).</summary>
	public IReadOnlyDictionary<string, double> SetupByCar() => _cars.ToDictionary(c => c.CarId, c => c.SetupProgress);

	/// <summary>Timed sessions: send one of the player's cars out of the garage on <paramref name="compound"/>.</summary>
	public bool SendOut(string carId, TyreCompound compound, bool newSet = true)
	{
		if (_session == null || !Driven(carId)) return false;
		bool ok = _session.SendOut(_cars.First(c => c.CarId == carId), compound, newSet);
		Publish();
		return ok;
	}

	/// <summary>Qualifying: the sets a car has left.</summary>
	public IReadOnlyList<TyreSet> TyreSets(string carId) => _session?.Sets(carId) ?? Array.Empty<TyreSet>();

	/// <summary>After qualifying: every car's sets, to start the race on.</summary>
	public IReadOnlyDictionary<string, IReadOnlyList<TyreSet>>? TyreSetsByCar() => _session?.TyreSetsByCar();

	public OutLapPrep OutLapPrep(string carId) => _session?.Prep(carId) ?? Simulation.OutLapPrep.Normal;

	/// <summary>Qualifying: how one of the player's cars prepares its tyres on the out-lap.</summary>
	public void SetOutLapPrep(string carId, OutLapPrep prep)
	{
		if (_session == null || !Driven(carId)) return;
		_session.SetPrep(carId, prep);
		Publish();
	}

	/// <summary>Timed sessions: call one of the player's cars back to the garage.</summary>
	public bool CallIn(string carId)
	{
		if (_session == null || !Driven(carId)) return false;
		bool ok = _session.CallIn(_cars.First(c => c.CarId == carId));
		Publish();
		return ok;
	}

	/// <summary>Practice: change the set-up of one of the player's cars (only while it is in the garage).</summary>
	public bool SetSetup(string carId, CarSetup setup)
	{
		if (_session == null || !Driven(carId)) return false;
		bool ok = _session.SetSetup(_cars.First(c => c.CarId == carId), setup);
		Publish();
		return ok;
	}

	/// <summary>The driver's ideal set-up (tests and debugging only: the game never shows it).</summary>
	public CarSetup IdealSetup(string carId) => SetupModel.Ideal(Track, _cars.First(c => c.CarId == carId).DriverId);

	/// <summary>Timed sessions: let the team run the player's cars on the AI plan.</summary>
	public void AutoRunPlayerCars() => _session?.AutoRunPlayerCars();

	/// <summary>Qualifying: start the next segment (Q2, Q3) after the break.</summary>
	public void ContinueSession()
	{
		if (_session == null || !_session.Intermission) return;
		_session.BeginNextSegment();
		Emit(RaceEventType.StatusChanged, $"Arranca la {_session.SegmentName}");
		IsRunning = true;
		Publish();
	}

	/// <summary>Simulates the rest of the session (all qualifying segments, or the whole race) at once.</summary>
	public void SimulateToEnd(int maxTicks = 200000)
	{
		if (_status.Status == RaceStatus.Formation) Start();
		_session?.AutoRunPlayerCars();
		int saved = Speed;
		Speed = Speeds[^1];
		_dtOverride = SimulateDtSeconds;
		IsRunning = true;
		for (int i = 0; i < maxTicks && !IsFinished; i++)
		{
			if (InIntermission) ContinueSession();
			Tick();
			IsRunning = !IsFinished;
		}
		_dtOverride = null;
		Speed = saved;
		IsRunning = false;
		Publish();
	}

	/// <summary>Starting tyres: a deterministic spread (about 40% soft, 45% medium, 15% hard) so strategies differ.</summary>
	private TyreCompound StartingCompound(RaceCarState car)
	{
		int h = 0;
		foreach (char ch in car.DriverId) h = h * 31 + ch;
		int bucket = Math.Abs(h) % 20;
		// One set for the race: nobody trusts the soft one.
		if (!Rules.TyreChanges && !IsTimed) return bucket < 13 ? TyreCompound.Medium : TyreCompound.Hard;
		return bucket < 8 ? TyreCompound.Soft : bucket < 17 ? TyreCompound.Medium : TyreCompound.Hard;
	}

	/// <summary>Player's pit wall: driving mode for one of the player's cars.</summary>
	public void SetDriverMode(string carId, DriverMode mode)
	{
		if (_playerControllers.TryGetValue(carId, out var p)) p.Mode = mode;
	}

	/// <summary>Player's pit wall: call the car in at the next pass of the pit entry (toggle).</summary>
	public void RequestPit(string carId, bool request, TyreCompound? compound = null)
	{
		if (!_playerControllers.TryGetValue(carId, out var p)) return;
		p.PitRequested = request;
		p.RequestedCompound = compound;
	}

	/// <summary>Current orders for a player car (null for AI cars).</summary>
	public (DriverMode Mode, bool PitRequested)? PlayerOrders(string carId) =>
		_playerControllers.TryGetValue(carId, out var p) ? (p.Mode, p.PitRequested) : null;

	/// <summary>Player's pit wall: how the driver uses the battery.</summary>
	public void SetEnergyMode(string carId, EnergyMode mode)
	{
		if (_playerControllers.TryGetValue(carId, out var p)) p.Energy = mode;
	}

	public EnergyMode? PlayerEnergy(string carId) => _playerControllers.TryGetValue(carId, out var p) ? p.Energy : null;
	public bool? PlayerFuelSave(string carId) => _playerControllers.TryGetValue(carId, out var p) ? p.FuelSave : null;

	/// <summary>Team orders: this car gets priority over its teammate (who lets it by), or loses it.</summary>
	public void SetPriority(string carId, bool priority)
	{
		if (!Driven(carId) || _cars.FirstOrDefault(c => c.CarId == carId) is not { } car) return;
		foreach (var mate in _cars.Where(c => c.TeamId == car.TeamId)) mate.Priority = false;
		car.Priority = priority;
	}

	/// <summary>Publishes the grid as it stands, before the start (cars shown on the grid behind the strategy screen).</summary>
	public void PublishPreview()
	{
		if (!IsRunning) Publish();
	}

	/// <summary>The player's cars in grid order (available before the start).</summary>
	public IReadOnlyList<RaceCarState> PlayerCars() =>
		_cars.Where(c => _playerControllers.ContainsKey(c.CarId)).OrderBy(c => c.Position).Select(c => c.Clone()).ToList();

	/// <summary>Pre-race strategy choices (quickest first) for this race distance.</summary>
	public List<StrategyOption> StrategyOptions(string carId)
	{
		if (_cars.FirstOrDefault(c => c.CarId == carId) is not { } car) return StrategyPlanner.Options(_config.TotalLaps, _weather.Wetness);
		_tyreInfoAt = double.NegativeInfinity;
		RefreshTyreInfo();
		return StrategyPlanner.ForCar(car, _config.TotalLaps, _weather.Wetness, rules: Rules);
	}

	/// <summary>Before the start lights: put a player car on a different starting tyre.</summary>
	public bool SetStartingTyre(string carId, TyreCompound compound)
	{
		if (_session != null || IsRunning || _lightsTick >= 0 || !Driven(carId)) return false;
		var car = _cars.FirstOrDefault(c => c.CarId == carId);
		if (car == null) return false;
		FitStartingSet(car, compound);
		Publish();
		return true;
	}

	/// <summary>
	/// Race start: the car starts on the best set of that compound it has left after qualifying (a new one if
	/// it saved one, otherwise its least worn used set, wear and heat cycles included).
	/// </summary>
	private void FitStartingSet(RaceCarState car, TyreCompound compound)
	{
		// A choice before the start puts the previous set back on the rack.
		if (_fitted.Remove(car.CarId, out var previous) && Pool(car.CarId) is { } back) back.Add(previous);
		if (Pool(car.CarId) is { } pool && QualifyingTyres.Pick(pool, compound, preferNew: true) is { } set)
		{
			QualifyingTyres.Fit(car, set, TyreModel.GridOffset);
			pool.Remove(set);
			_fitted[car.CarId] = set;
		}
		else TyreModel.Fit(car, compound, TyreModel.GridOffset);
		car.DryCompoundsUsed = TyreAllocation.Bit(car.TyreCompound);
		car.StartTyre = car.TyreCompound;
	}

	private readonly TyreWeekend _tyres;
	private double _trackTemp;
	private double _tyreInfoAt = double.NegativeInfinity;

	/// <summary>The weekend's tyre picture (rubber, practice data), to hand to the next session.</summary>
	public TyreWeekend Tyres => _tyres;

	/// <summary>
	/// The engineer's tyre picture on every car (life estimate per dry compound, data, sets left, the track),
	/// refreshed about once a simulated second; arrays are replaced so published snapshots keep theirs.
	/// </summary>
	private void RefreshTyreInfo()
	{
		if (_elapsed - _tyreInfoAt < 1 && _tyreInfoAt >= 0) return;
		_tyreInfoAt = _elapsed;
		var timedSets = _session?.TyreSetsByCar();
		foreach (var car in _cars)
		{
			var life = new double[3];
			var spread = new double[3];
			var data = new double[3];
			for (int i = 0; i < 3; i++)
			{
				var c = TyreWeekend.Dry[i];
				(life[i], spread[i]) = _tyres.Estimate(car.TeamId, c, _config.TotalLaps, _trackTemp);
				life[i] /= Teams.TraitsOf(car.CarId).TyreWear * RulesWear;
				spread[i] /= RulesWear;
				data[i] = _tyres.Data(car.TeamId, c);
			}
			IReadOnlyList<TyreSet>? sets = timedSets != null && timedSets.TryGetValue(car.CarId, out var ts) ? ts : _session == null ? Pool(car.CarId) : null;
			// Before the start the set on the car is still a choice: it counts as one on the rack.
			if (_session == null && sets != null && !IsRunning && _lightsTick < 0 && _fitted.TryGetValue(car.CarId, out var on)) sets = sets.Append(on).ToList();
			car.TyreLife = life;
			car.TyreLifeSpread = spread;
			car.TyreData = data;
			car.SetsLeft = sets == null ? new[] { -1, -1, -1 } : TyreWeekend.Dry.Select(c => sets.Count(s => s.Compound == c)).ToArray();
			car.TrackRubber = _tyres.Rubber;
			car.TrackTemp = _trackTemp;
		}
	}

	/// <summary>The sets each car has left in the race (the weekend's, from qualifying).</summary>
	private readonly Dictionary<string, List<TyreSet>> _pools = new();
	private readonly Dictionary<string, TyreSet> _fitted = new();

	private List<TyreSet>? Pool(string carId)
	{
		if (_pools.TryGetValue(carId, out var pool)) return pool;
		if (_config.TyreSets == null || !_config.TyreSets.TryGetValue(carId, out var sets)) return null;
		return _pools[carId] = sets.Select(s => s.Clone()).ToList();
	}

	/// <summary>The sets a car has left in the race (with the one it runs on now taken off the rack).</summary>
	public IReadOnlyList<TyreSet> RaceSets(string carId) => (IReadOnlyList<TyreSet>?)Pool(carId) ?? Array.Empty<TyreSet>();

	/// <summary>
	/// A race stop: the set comes from the car's weekend sets (a new one of that compound if there is one).
	/// Out of that compound, the closest one it has. A computer-run team in the dry that has run only one dry
	/// compound takes another one now, so as not to break the two-compound rule.
	/// </summary>
	private void FitFromPool(RaceCarState car, TyreCompound compound)
	{
		// One set for the race: refuelled and away on the same tyres (unless they are destroyed, or it rains).
		if (!Rules.TyreChanges && TyreAllocation.Bit(compound) != 0 && TyreAllocation.Bit(car.TyreCompound) != 0 && car.TyreWear < 0.93) return;
		var pool = Pool(car.CarId);
		if (pool == null) { TyreModel.Fit(car, compound, TyreModel.ColdOffset); MarkDry(car); return; }
		bool dryRule = Rules.TwoCompounds && !_weather.EverWet && TyreAllocation.Bit(compound) != 0;
		if (dryRule && !Driven(car.CarId) && TyreAllocation.DryCount(car.DryCompoundsUsed) < 2
			&& (car.DryCompoundsUsed & TyreAllocation.Bit(compound)) != 0)
		{
			var other = pool.Where(s => TyreAllocation.Bit(s.Compound) != 0 && (car.DryCompoundsUsed & TyreAllocation.Bit(s.Compound)) == 0)
				.OrderBy(s => s.Compound == TyreCompound.Soft ? 1 : 0).ThenBy(s => s.Wear).FirstOrDefault();
			if (other != null) compound = other.Compound;
		}
		var set = TyreAllocation.PickOrSubstitute(pool, compound, preferNew: true);
		if (set == null) TyreModel.Fit(car, compound, TyreModel.ColdOffset);
		else
		{
			QualifyingTyres.Fit(car, set, TyreModel.ColdOffset);
			pool.Remove(set);
			_fitted[car.CarId] = set;
		}
		MarkDry(car);
	}

	private static void MarkDry(RaceCarState car) => car.DryCompoundsUsed |= TyreAllocation.Bit(car.TyreCompound);

	/// <summary>
	/// Race direction (<see cref="Stewards"/>): contacts reported by the simulation open investigations, and
	/// the cases due are decided (at the flag, all the ones still open).
	/// </summary>
	private void UpdateStewards(bool flag)
	{
		foreach (var contact in _carSimulator.Contacts)
		{
			var a = _cars.First(c => c.CarId == contact.AttackerId);
			var v = _cars.First(c => c.CarId == contact.VictimId);
			if (_stewards.Report(contact, a, v, _elapsed) is { } msg) Emit(RaceEventType.StatusChanged, msg, a.CarId, v.CarId);
		}
		_carSimulator.Contacts.Clear();
		foreach (var (msg, carId) in _stewards.Update(_cars, flag ? double.PositiveInfinity : _elapsed))
			Emit(RaceEventType.StatusChanged, msg, carId);
	}

	/// <summary>Contacts so far that race direction has looked at or noted (tests).</summary>
	public int OpenInvestigations => _stewards.Open;

	/// <summary>One of the player's cars under investigation gives the place back (lets the other car by).</summary>
	public bool GiveBackPosition(string carId)
	{
		if (!Driven(carId) || _cars.FirstOrDefault(c => c.CarId == carId) is not { } car) return false;
		return _stewards.GiveBack(car, _cars);
	}

	/// <summary>
	/// Penalties at the flag: the stewards' seconds, and the two-compound rule (in a dry race, a finisher who
	/// ran only one dry compound gets <see cref="TyreAllocation.TwoCompoundPenalty"/> seconds); the finishing
	/// order is redone on time.
	/// </summary>
	private void ApplyPenalties()
	{
		if (IsTimed) return;
		if (!_weather.EverWet && Rules.TwoCompounds)
			foreach (var car in _cars.Where(c => c.Status == CarStatus.Finished && !c.Retired && TyreAllocation.DryCount(c.DryCompoundsUsed) < 2))
			{
				car.PenaltySeconds += TyreAllocation.TwoCompoundPenalty;
				car.BrokeTyreRule = true;
				Emit(RaceEventType.StatusChanged, $"{ShortName(car)}: +{TyreAllocation.TwoCompoundPenalty:0} s por no usar dos compuestos de seco", car.CarId);
			}
		if (!_cars.Any(c => c.PenaltySeconds > 0 && c.Status == CarStatus.Finished && !c.Retired)) return;
		var finished = _cars.Where(c => c.Status == CarStatus.Finished && !c.Retired)
			.OrderByDescending(c => c.Lap).ThenBy(c => c.FinishTime + c.PenaltySeconds).ToList();
		for (int i = 0; i < finished.Count; i++) finished[i].FinishOrder = i + 1;
		_order.Recompute(_cars);
	}

	/// <summary>Wear of the set a car would start the race on with this compound (0 = new).</summary>
	public double StartingSetWear(string carId, TyreCompound compound)
	{
		var pool = Pool(carId)?.ToList();
		if (pool == null) return 0;
		if (_fitted.TryGetValue(carId, out var on)) pool.Add(on);
		return QualifyingTyres.Pick(pool, compound, preferNew: true) is { } set ? set.Wear : 0;
	}

	/// <summary>Player's pit wall: the strategy for one car (planned stops in order; empty = no more stops).</summary>
	public void SetStrategy(string carId, IReadOnlyList<PlannedStop> stops)
	{
		if (!_playerControllers.TryGetValue(carId, out var p)) return;
		p.Plan = stops.OrderBy(s => s.Lap).ToList();
		// Still on the grid: the fuel for its first stint.
		if (Rules.Refuelling && !IsTimed && _status.Status == RaceStatus.Formation && _lightsTick < 0 && _cars.FirstOrDefault(c => c.CarId == carId) is { FuelPerLap: > 0 } car) FillTank(car);
	}

	/// <summary>
	/// The strategy for a player car: the player's plan, or the engineer's suggestion (one stop, onto the
	/// harder tyre, timed by how long the starting set lasts). Stops already made are included. Null for AI cars.
	/// </summary>
	public IReadOnlyList<PlannedStop>? Strategy(string carId)
	{
		if (!_playerControllers.TryGetValue(carId, out var p)) return null;
		if (p.Plan != null) return p.Plan;
		var car = _cars.FirstOrDefault(c => c.CarId == carId);
		var start = car?.TyreCompound ?? TyreCompound.Medium;
		int laps = _config.TotalLaps;
		if (!Rules.TyreChanges)
		{
			// One set for the race: only fuel, halfway (nothing to stop for without refuelling).
			int half = Math.Max(laps / 2, car is { PitStopCount: 0 } && IsRunning ? car.Lap + 2 : 0);
			p.Plan = Rules.Refuelling && half < laps - 1 ? new List<PlannedStop> { new(half, start) } : new List<PlannedStop>();
			return p.Plan;
		}
		double share = start switch { TyreCompound.Soft => 0.38, TyreCompound.Hard => 0.6, _ => 0.5 };
		var next = start == TyreCompound.Hard ? TyreCompound.Medium : TyreCompound.Hard;
		int lap = (int)Math.Round(laps * share);
		// Taken over halfway through the race: the engineer's stop is still ahead, not overdue.
		if (car is { PitStopCount: 0 } && IsRunning) lap = Math.Max(lap, car.Lap + 2);
		p.Plan = new List<PlannedStop> { new(Math.Clamp(lap, 2, Math.Max(2, laps - 2)), next) };
		return p.Plan;
	}

	public void Start()
	{
		if (IsRunning || _status.Status != RaceStatus.Formation) return;
		if (_session == null)
		{
			// Race: cars wait on the grid while the five red lights come on one by one.
			if (_lightsTick < 0) _lightsTick = 0;
			IsRunning = true;
			Publish();
			return;
		}
		_status.TransitionTo(RaceStatus.Racing);
		IsRunning = true;
		Emit(RaceEventType.RaceStarted, _config.Session switch
		{
			SessionType.Practice => $"Semáforo verde: comienzan los entrenamientos libres ({SessionDirector.PracticeSeconds / 60:0} min)",
			SessionType.Qualifying => "Semáforo verde: arranca la Q1",
			_ => "",
		});
		Publish();
	}

	public void Pause()
	{
		if (!IsRunning) return;
		IsRunning = false;
		Publish();
	}

	public void Resume()
	{
		bool lights = _status.Status == RaceStatus.Formation && _lightsTick >= 0;
		if (!IsRunning && !InIntermission && (lights || _status.Status is not (RaceStatus.Finished or RaceStatus.Formation))) IsRunning = true;
	}

	public void SetSpeed(int speed)
	{
		Speed = Array.IndexOf(Speeds, speed) >= 0 ? speed : 1;
		Publish();
	}

	/// <summary>Advances the simulation by one logical tick. No-op while paused or finished.</summary>
	public void Tick()
	{
		if (!IsRunning) return;
		if (_session != null) { TickTimed(); return; }
		if (_status.Status == RaceStatus.Formation)
		{
			if (++_lightsTick >= 5 * LightIntervalTicks + _lightsHoldTicks) LightsOut();
			else { Publish(); return; }
		}

		bool scActive = _status.Status == RaceStatus.SafetyCar;
		double dt = Dt;

		_elapsed += dt;
		int lapNow = Math.Min(_config.TotalLaps, _cars.Max(c => c.Lap));
		var conditions = new RaceConditions(
			DrsEnabled: _status.Status == RaceStatus.Racing && lapNow >= DrsFromLap,
			Caution: scActive || _status.Status == RaceStatus.Vsc,
			Vsc: _status.Status == RaceStatus.Vsc);
		StepWeather(dt);
		DecideDrivers(conditions.Caution);
		_carSimulator.Update(_cars, dt, _config.TotalLaps, scActive ? _safetyCar.Control : null, conditions);
		_order.Recompute(_cars);
		DetectOvertakes();
		DetectPitStops();
		UpdateFailures();
		UpdateCautionState(dt);
		UpdateStewards(false);
		foreach (var r in _radios) r.Race(_cars, _status.Status, _weather.Wetness, _elapsed, dt);
		EmitRadio();

		int leaderLap = Math.Min(_config.TotalLaps, _cars.Max(c => c.Lap));

		bool allFinished = _cars.All(c => c.Status == CarStatus.Finished || c.Retired);
		if (allFinished && _status.Status != RaceStatus.Finished)
		{
			UpdateStewards(true);
			ApplyPenalties();
			_status.TransitionTo(RaceStatus.Finished);
			Emit(RaceEventType.RaceFinished, "¡Bandera a cuadros!");
			IsRunning = false;
		}

		Publish(leaderLap);
	}

	/// <summary>Advances the session's weather and hands the track's wetness to the cars.</summary>
	private void StepWeather(double dt)
	{
		int running = _cars.Count(c => !c.Retired && !c.InGarage && !c.PitLane && c.Status == CarStatus.Racing);
		if (_weather.Update(dt, running) is { } news) Emit(RaceEventType.StatusChanged, news);
		_carSimulator.TrackWetness = _weather.Wetness;
		_trackTemp = _weather.TrackTemp(Track.TimeOfDay);
		_carSimulator.TrackTemp = _trackTemp;
		_tyres.Wash(dt, _weather.Wetness);
	}

	/// <summary>Red lights on the gantry right now (0-5), or -1 once they are out.</summary>
	public int StartLights => _status.Status != RaceStatus.Formation ? -1 : _lightsTick < 0 ? 0 : Math.Min(5, _lightsTick / LightIntervalTicks);

	private void LightsOut()
	{
		_status.TransitionTo(RaceStatus.Racing);
		_lightsTick = -1;
		foreach (var car in _cars) car.StartTyre = car.TyreCompound;
		Emit(RaceEventType.RaceStarted, $"¡Se apagan los semáforos! {_config.TotalLaps} vueltas");
	}

	/// <summary>Practice / qualifying tick: no flags, no safety car, the director runs the clock.</summary>
	private void TickTimed()
	{
		double dt = Dt;
		_elapsed += dt;
		StepWeather(dt);
		_session!.Wetness = _weather.Wetness;
		_session.BeforeUpdate(dt);
		_carSimulator.TrackGrip = _session.TrackGrip;
		_carSimulator.Update(_cars, dt, _config.TotalLaps, null, new RaceConditions(DrsEnabled: true, Caution: false));
		_order.Recompute(_cars);
		foreach (var (message, carId) in _session.AfterUpdate(dt))
		{
			if (carId != null) Emit(RaceEventType.StatusChanged, message, carId);
			else Emit(RaceEventType.StatusChanged, message);
		}
		foreach (var (carId, topic, text) in _session.Radio)
			if (_cars.FirstOrDefault(c => c.CarId == carId) is { } talking) foreach (var r in _radios) r.Comment(talking, topic, text, _elapsed);
		_session.Radio.Clear();
		foreach (var r in _radios) r.Timed(_cars, _config.Session, _elapsed);
		EmitRadio();
		if (_session.Intermission) IsRunning = false;
		if (_session.Finished && _status.Status != RaceStatus.Finished)
		{
			_status.TransitionTo(RaceStatus.Finished);
			Emit(RaceEventType.RaceFinished, _config.Session == SessionType.Practice ? "Fin de los entrenamientos libres" : "Fin de la clasificación");
			IsRunning = false;
		}
		Publish();
	}

	/// <summary>
	/// Race control (<see cref="IncidentModel"/>): every crash gets a local yellow; depending on where the car
	/// is and what is going on it stays at that while the marshals recover it, or becomes a virtual safety car
	/// or a safety car (after a short yellow). A second crash can only make things more serious.
	/// </summary>
	private void UpdateCautionState(double dt)
	{
		foreach (var car in _cars.Where(c => c.Retired)) _retiredCarIds.Add(car.CarId);
		var crashes = _carSimulator.Crashes.ToList();
		_carSimulator.Crashes.Clear();
		foreach (var crash in crashes) ReactTo(crash);

		switch (_status.Status)
		{
			case RaceStatus.Yellow:
				_yellowRemaining -= dt;
				if (_yellowRemaining > 0) break;
				if (_yellowLeadsTo == IncidentResponse.SafetyCar) DeploySafetyCar();
				else if (_yellowLeadsTo == IncidentResponse.Vsc) DeployVsc();
				else
				{
					_status.TransitionTo(RaceStatus.Racing);
					Emit(RaceEventType.StatusChanged, "Bandera verde: pista despejada");
				}
				break;

			case RaceStatus.Vsc:
				_vscRemaining -= dt;
				if (_vscRemaining <= 0)
				{
					_status.TransitionTo(RaceStatus.Racing);
					Emit(RaceEventType.StatusChanged, "Fin del virtual safety car: bandera verde");
				}
				break;

			case RaceStatus.SafetyCar:
				var leader = _cars.FirstOrDefault(c => c.Position == 1 && !c.Retired);
				if (leader == null) return;
				var outcome = _safetyCar.Update(dt, leader);
				if (outcome == SafetyCarOutcome.LightsOff)
				{
					Emit(RaceEventType.StatusChanged, "El safety car entra en esta vuelta");
				}
				else if (outcome == SafetyCarOutcome.Green)
				{
					_status.TransitionTo(RaceStatus.Racing);
					Emit(RaceEventType.StatusChanged, "Bandera verde: se reanuda la carrera");
				}
				break;
		}
	}

	private void ReactTo(CrashReport crash)
	{
		var car = _cars.First(c => c.CarId == crash.CarId);
		var call = IncidentModel.Respond(crash, _control.Next(), _carSimulator.Street);
		string who = Drivers.Get(car.DriverId).Name;
		switch (_status.Status)
		{
			case RaceStatus.Racing:
				_status.TransitionTo(RaceStatus.Yellow);
				// A safety car or VSC is called after a few seconds of yellow; a car in the gravel just needs the marshals.
				_yellowRemaining = call == IncidentResponse.LocalYellow ? IncidentModel.YellowSeconds(_control.Next()) : YellowDurationSeconds;
				_yellowLeadsTo = call;
				Emit(RaceEventType.StatusChanged, crash.InRunOff
					? $"Bandera amarilla: {who} se queda en la escapatoria"
					: $"Bandera amarilla: {who} se estrella contra las barreras", car.CarId);
				break;
			case RaceStatus.Yellow:
				if (call > _yellowLeadsTo) { _yellowLeadsTo = call; _yellowRemaining = Math.Min(_yellowRemaining, YellowDurationSeconds); }
				else _yellowRemaining = Math.Max(_yellowRemaining, IncidentModel.YellowSeconds(_control.Next()));
				Emit(RaceEventType.StatusChanged, $"Otro accidente: {who} fuera", car.CarId);
				break;
			case RaceStatus.Vsc:
				if (call == IncidentResponse.SafetyCar) DeploySafetyCar();
				else _vscRemaining = Math.Max(_vscRemaining, IncidentModel.VscSeconds(RaceOrderCalculator.BaseLapSeconds, _control.Next()) * 0.6);
				Emit(RaceEventType.StatusChanged, $"Otro accidente bajo VSC: {who} fuera", car.CarId);
				break;
			default:
				Emit(RaceEventType.StatusChanged, $"{who} se estrella", car.CarId);
				break;
		}
	}

	private void DeployVsc()
	{
		_status.TransitionTo(RaceStatus.Vsc);
		_vscRemaining = IncidentModel.VscSeconds(RaceOrderCalculator.BaseLapSeconds, _control.Next());
		Emit(RaceEventType.StatusChanged, "Virtual safety car");
	}

	private void DeploySafetyCar()
	{
		_status.TransitionTo(RaceStatus.SafetyCar);
		var leader = _cars.FirstOrDefault(c => c.Position == 1 && !c.Retired);
		if (leader != null) _safetyCar.Deploy(leader);
		Emit(RaceEventType.StatusChanged, "Safety car en pista");
	}

	/// <summary>Asks every driver controller (AI or player) for its mode and pit call this tick.</summary>
	private void DecideDrivers(bool caution)
	{
		var byPosition = _cars.OrderBy(c => c.Position).ToList();
		for (int i = 0; i < byPosition.Count; i++)
		{
			var car = byPosition[i];
			if (car.Retired || car.Status == CarStatus.Finished) continue;
			var behind = i + 1 < byPosition.Count && !byPosition[i + 1].Retired ? byPosition[i + 1] : null;
			var context = new DriverContext(
				car,
				Drivers.Get(car.DriverId).Abilities,
				GapAhead: i == 0 ? double.PositiveInfinity : car.GapToCarAhead,
				GapBehind: behind?.GapToCarAhead ?? double.PositiveInfinity,
				LapsRemaining: Math.Max(0, _config.TotalLaps - car.Lap + 1),
				TotalLaps: _config.TotalLaps,
				Caution: caution)
			{
				Wetness = _weather.Wetness,
				WetnessSoon = _weather.WetnessIn(1.5 * RaceOrderCalculator.BaseLapSeconds),
				WetRace = _weather.EverWet,
				Crew = _config.CrewOf(car.CarId),
				Rules = Rules,
			};
			FollowPlan(car);
			var decision = _controllers[car.CarId].Decide(context);
			car.Mode = decision.Mode;
			car.Energy = decision.Energy;
			car.FuelSave = decision.FuelSave;
			if (!car.PitLane)
			{
				car.PitRequested = decision.Pit || car.Limping;
				car.NextCompound = decision.NextCompound;
			}
			if (car.Limping) car.ReturnToGarage = true;
		}
	}

	private static string CompoundName(TyreCompound c) => c switch
	{
		TyreCompound.Soft => "blando",
		TyreCompound.Hard => "duro",
		TyreCompound.Intermediate => "intermedio",
		TyreCompound.Wet => "lluvia",
		_ => "medio",
	};

	/// <summary>Chance that a broken car can't make it back to the pits and stops out on the circuit.</summary>
	private const double StopOnTrackChance = 0.25;

	/// <summary>
	/// League races: a car whose part breaks usually limps to its garage and retires there (no yellow flag);
	/// now and then it stops out on the circuit and race control deals with it like a crash.
	/// </summary>
	private void UpdateFailures()
	{
		if (_config.Session != SessionType.Race) return;
		// Out of fuel: the car stops where it is.
		foreach (var car in _cars)
			if (car.FuelPerLap > 0 && car.Fuel <= 0 && !car.Retired && !car.OffTrack && car.Status == CarStatus.Racing && !car.PitLane)
			{
				Emit(RaceEventType.StatusChanged, $"¡{ShortName(car)} se queda sin gasolina y se para en la pista!", car.CarId);
				_carSimulator.BreakDown(car);
			}
		if (_config.Failures == null) return;
		foreach (var car in _cars)
		{
			if (car.Retired || car.Status == CarStatus.Finished || !_config.Failures.TryGetValue(car.CarId, out var f)) continue;
			if (!car.Limping && !car.OffTrack && RaceMath.RaceDistance(car) >= f.AtDistance)
			{
				car.FailedPart = f.Part;
				// Usually it limps back to the pits; now and then it stops out on the circuit.
				if (!car.PitLane && _control.Next() < StopOnTrackChance)
				{
					Emit(RaceEventType.StatusChanged, $"Avería: {f.PartName.ToLowerInvariant()} de {ShortName(car)}, se para en la pista", car.CarId);
					_carSimulator.BreakDown(car);
					continue;
				}
				car.Limping = true;
				Emit(RaceEventType.StatusChanged, $"Avería: {f.PartName.ToLowerInvariant()} de {ShortName(car)}, vuelve a boxes", car.CarId);
			}
			if (car.Limping && car.InGarage)
			{
				car.Retired = true;
				car.Status = CarStatus.Retired;
				_retiredCarIds.Add(car.CarId); // retired in the garage: nothing on track to wave a yellow for
				Emit(RaceEventType.StatusChanged, $"{ShortName(car)} abandona por avería ({f.PartName.ToLowerInvariant()})", car.CarId);
			}
		}
	}

	/// <summary>Seconds the fuel of a car's last stop kept it beyond a normal tyre change.</summary>
	private double Refuel(RaceCarState car) => Math.Max(0, FuelModel.RefuelSeconds(_carSimulator.LastRefuel.GetValueOrDefault(car.CarId)) - 2);

	private void DetectPitStops()
	{
		foreach (var car in _cars)
		{
			if (car.PitStopCount == _previousStops[car.CarId]) continue;
			_previousStops[car.CarId] = car.PitStopCount;
			if (_playerControllers.TryGetValue(car.CarId, out var p)) p.PitDone();
			string time = _carSimulator.LastStationary.TryGetValue(car.CarId, out var s) ? $" ({s:0.0} s{(s > 6 + Refuel(car) ? ", ¡problemas en la parada!" : s > 4 + Refuel(car) ? ", parada lenta" : "")})" : "";
			bool same = !Rules.TyreChanges && car.TyreAge > 1;
			double kg = _carSimulator.LastRefuel.GetValueOrDefault(car.CarId);
			string did = (same ? "" : $"neumático {CompoundName(car.TyreCompound)}") + (kg >= 1 ? $"{(same ? "" : " y ")}{kg:0} kg de gasolina" : "");
			Emit(RaceEventType.PitStop, $"{ShortName(car)} para en boxes{(did.Length > 0 ? ": " + did : "")}{time}", car.CarId);
		}
	}

	/// <summary>Swaps waiting to be confirmed: pair key -> (car now ahead, car behind, when it happened).</summary>
	private readonly Dictionary<string, (string Ahead, string Behind, double At)> _pendingPasses = new();

	/// <summary>Seconds a new order must hold before it counts as an overtake (side-by-side fights don't).</summary>
	private const double OvertakeConfirmSeconds = 2.5;

	private void DetectOvertakes()
	{
		var sorted = _cars.OrderBy(c => c.Position).ToList();
		for (int i = 1; i < sorted.Count; i++)
		{
			var car = sorted[i];
			var ahead = sorted[i - 1];
			if (car.Retired || ahead.Retired) continue;
			// Places won while a rival is in the pit lane are pit-stop shuffles, not overtakes.
			if (car.PitLane || ahead.PitLane) continue;
			if (_previousPositions[car.CarId] < _previousPositions[ahead.CarId])
			{
				string pairKey = string.CompareOrdinal(car.CarId, ahead.CarId) < 0 ? $"{car.CarId}|{ahead.CarId}" : $"{ahead.CarId}|{car.CarId}";
				// A swap back cancels a pending one (still fighting side by side); otherwise wait to confirm.
				if (_pendingPasses.TryGetValue(pairKey, out var pending) && pending.Ahead == car.CarId) _pendingPasses.Remove(pairKey);
				else _pendingPasses[pairKey] = (ahead.CarId, car.CarId, _elapsed);
			}
		}
		foreach (var car in _cars) _previousPositions[car.CarId] = car.Position;

		foreach (var (key, p) in _pendingPasses.ToList())
		{
			if (_elapsed - p.At < OvertakeConfirmSeconds) continue;
			_pendingPasses.Remove(key);
			var winner = _cars.First(c => c.CarId == p.Ahead);
			var loser = _cars.First(c => c.CarId == p.Behind);
			if (winner.Retired || loser.Retired || winner.Position > loser.Position || loser.PitLane) continue;
			double lastAt = _lastOvertakeAt.TryGetValue(key, out var t) ? t : double.NegativeInfinity;
			if (_elapsed - lastAt < OvertakeCooldownSeconds) continue;
			_lastOvertakeAt[key] = _elapsed;
			// Lapping a backmarker isn't an overtake for the report.
			if (winner.Lap <= loser.Lap) winner.Overtakes++;
			Emit(RaceEventType.Overtake,
				$"{ShortName(winner)} adelanta a {ShortName(loser)} por la P{winner.Position}",
				winner.CarId, loser.CarId);
			foreach (var r in _radios) r.Overtake(winner, loser, _elapsed);
		}
	}

	/// <summary>A hash that is the same on every machine (string.GetHashCode isn't).</summary>
	private static int StableHash(string s)
	{
		unchecked
		{
			int h = 23;
			foreach (char ch in s) h = h * 31 + ch;
			return h;
		}
	}

	private static string ShortName(RaceCarState car) => Drivers.Get(car.DriverId).Name.Split(' ')[^1];

	/// <summary>Publishes the team radio messages queued this tick.</summary>
	private void EmitRadio()
	{
		foreach (var m in _radios.SelectMany(r => r.Drain()).ToList())
		{
			var car = _cars.First(c => c.CarId == m.CarId);
			if (!Driven(car.CarId)) continue; // nobody listening
			int lap = _cars.Max(c => Math.Min(c.Lap, _config.TotalLaps));
			string who = m.Speaker == RadioSpeaker.Driver ? ShortName(car) : "Ingeniero";
			EventRaised?.Invoke(new RaceEvent($"evt-{++_eventSeq}", _elapsed, lap, RaceEventType.TeamRadio, $"{who}: {m.Text}", new[] { m.CarId }, m));
		}
	}

	private void Emit(RaceEventType type, string message, params string[] carIds)
	{
		int lap = _cars.Max(c => Math.Min(c.Lap, _config.TotalLaps));
		EventRaised?.Invoke(new RaceEvent($"evt-{++_eventSeq}", _elapsed, lap, type, message, carIds.Length > 0 ? carIds : null));
	}

	private void Publish(int? leaderLap = null)
	{
		RefreshTyreInfo();
		var safetyCar = _status.Status == RaceStatus.SafetyCar ? _safetyCar.ToSnapshot() : SafetyCarState.None;
		var cars = _cars.Select(c => c.Clone()).ToList();
		SessionInfo info;
		if (_session != null)
		{
			// Timed sessions: "position" is the timing-screen position, by lap time.
			var order = _session.Classification();
			var rank = order.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i + 1);
			foreach (var c in cars) c.Position = rank[c.CarId];
			var best = cars.Where(c => c.BestLap > 0 && !c.Eliminated).OrderBy(c => c.BestLap).FirstOrDefault();
			info = new SessionInfo(_config.Session, _session.SegmentName, _session.TimeRemaining, best?.BestLap ?? 0, best?.CarId, _session.CutOff)
			{
				Intermission = _session.Intermission,
				TrackGainLeft = _session.TrackGainLeft,
				SegmentLength = _session.SegmentLength,
			};
		}
		else info = new SessionInfo(SessionType.Race, "", 0, 0, null, 0);
		LastSnapshot = new RaceSnapshot(
			_status.Status,
			leaderLap ?? Math.Min(_config.TotalLaps, _cars.Max(c => c.Lap)),
			_config.TotalLaps,
			_elapsed,
			cars,
			safetyCar,
			Speed,
			_config.PlayerTeamId,
			info)
		{
			Weather = _weather.Info(Track.TimeOfDay),
			StartLights = StartLights,
			Rules = Rules,
		};
		SnapshotPublished?.Invoke(LastSnapshot);
	}
}
