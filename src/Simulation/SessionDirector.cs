using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

/// <summary>
/// Runs a timed session (free practice or knock-out qualifying) on top of the car simulation:
/// garage releases, out / flying / in laps, lap timing, the chequered flag, Q1-Q2-Q3 eliminations and
/// the set-up work that practice laps earn. Every decision is deterministic (hash-based), so the same
/// seed gives the same session.
/// </summary>
public sealed class SessionDirector
{
    /// <summary>Free practice length in sim-seconds (about 26 laps).</summary>
    public const double PracticeSeconds = 40 * 60;
    public static readonly (string Name, double Seconds, int Field)[] QualifyingSegments =
    {
        ("Q1", 9 * 60, int.MaxValue),
        ("Q2", 8 * 60, 16),
        ("Q3", 7 * 60, 10),
    };
    /// <summary>Set-up satisfaction assumed when there was no practice.</summary>
    public const double DefaultAiSetup = 80, DefaultPlayerSetup = 80;

    private sealed class Run
    {
        public double LapStart;
        public bool HasStart;
        public bool Clean;
        public int LapsThisRun;
        public int Target;
        public int RunsDone;
        public double NextRelease = double.PositiveInfinity;
        public bool Manual;
        public bool FlagSeen;
        public TyreCompound Compound = TyreCompound.Soft;
        public readonly double[] SegmentBest = new double[3];
        public int Laps;
        public int RunLaps;
        /// <summary>The player has touched this car's set-up: the team engineer stops adjusting it.</summary>
        public bool ManualSetup;
        public CarSetup Ideal = CarSetup.Neutral;
        /// <summary>Qualifying: the set on the car this run, whether the team wants a new one, how to prepare it.</summary>
        public TyreSet? Set;
        public bool UseNew = true;
        public OutLapPrep Prep = OutLapPrep.Normal;
        /// <summary>Seconds of the current flying lap spent with the tyres below / above their window.</summary>
        public double ColdSeconds, HotSeconds;
    }

    private readonly SessionType _type;
    private readonly List<RaceCarState> _cars;
    private readonly CarSimulator _sim;
    private readonly Func<string, bool> _isPlayer;
    private readonly Dictionary<string, Run> _runs = new();
    private readonly List<string> _eliminatedOrder = new(); // P11 first, then P12... (best of the knocked-out first)
    private readonly List<string> _gridOrder = new();
    private readonly uint _seed;
    private double _segmentElapsed;
    private readonly Domain.Track.TrackDefinition _track;
    private readonly Dictionary<string, List<TyreSet>> _sets = new();

    /// <summary>Each car's race engineer (narrows the set-up zone, gets the AI's set-up right sooner).</summary>
    public Func<string, CarCrew> CrewOf { get; init; } = _ => CarCrew.Average;

    /// <summary>The weekend's sets each car brings to this session (null: the engineer's split, new).</summary>
    private readonly IReadOnlyDictionary<string, IReadOnlyList<TyreSet>>? _givenSets;

    public SessionDirector(SessionType type, List<RaceCarState> cars, CarSimulator sim, uint seed, Func<string, bool> isPlayer,
        IReadOnlyDictionary<string, double>? setup, Domain.Track.TrackDefinition track, IReadOnlyDictionary<string, IReadOnlyList<TyreSet>>? sets = null)
    {
        _givenSets = sets;
        _type = type;
        _track = track;
        _cars = cars;
        _sim = sim;
        _seed = seed;
        _isPlayer = isPlayer;
        foreach (var car in cars)
        {
            var run = new Run();
            _runs[car.CarId] = run;
            if (type == SessionType.Practice)
            {
                // Every team arrives with its simulator baseline; practice is about closing the gap to the ideal.
                run.Ideal = SetupModel.Ideal(track, car.DriverId);
                ApplySetup(car, SetupModel.Baseline(run.Ideal, car.CarId + seed));
            }
            else
            {
                car.SetupProgress = setup != null && setup.TryGetValue(car.CarId, out var s) ? s : DefaultAiSetup;
                car.SetupFactor = SetupModel.PaceFactor(car.SetupProgress);
            }
            _gridOrder.Add(car.CarId);
            // The weekend's sets: what is left from the session before, or the split brought to the circuit.
            _sets[car.CarId] = _givenSets != null && _givenSets.TryGetValue(car.CarId, out var given)
                ? given.Select(s => s.Clone()).ToList()
                : type == SessionType.Qualifying ? QualifyingTyres.Allocation() : TyreAllocation.Build(TyreAllocation.ForAi(car.TeamId, track.TyreEnergy));
        }
    }

    // ---------------------------------------------------------------- qualifying tyres

    /// <summary>The sets a car has left this weekend.</summary>
    public IReadOnlyList<TyreSet> Sets(string carId) => _sets.TryGetValue(carId, out var list) ? list : Array.Empty<TyreSet>();

    /// <summary>Every car's sets after qualifying (copies), for the race start.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<TyreSet>> TyreSetsByCar() =>
        _sets.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TyreSet>)kv.Value.Select(s => s.Clone()).ToList());

    public OutLapPrep Prep(string carId) => _runs[carId].Prep;

    /// <summary>How the driver warms the tyres on the out-lap (can be changed until the flying lap starts).</summary>
    public void SetPrep(string carId, OutLapPrep prep) => _runs[carId].Prep = prep;

    /// <summary>Whether the next run of a car goes out on a new set (if one is left).</summary>
    public bool WantsNew(string carId) => _runs[carId].UseNew;

    /// <summary>The preparation that suits this circuit: slow, cold circuits need the tyres pushed hard on the out-lap.</summary>
    private OutLapPrep IdealPrep => _track.TyreEnergy <= -4 ? OutLapPrep.Aggressive : _track.TyreEnergy >= 5 ? OutLapPrep.Gentle : OutLapPrep.Normal;

    public int SegmentIndex { get; private set; }
    public string SegmentName => _type == SessionType.Qualifying ? QualifyingSegments[SegmentIndex].Name : "";
    public double SegmentLength => _type == SessionType.Qualifying ? QualifyingSegments[SegmentIndex].Seconds : PracticeSeconds;
    public double TimeRemaining => Math.Max(0, SegmentLength - _segmentElapsed);
    public bool FlagOut => _segmentElapsed >= SegmentLength;
    /// <summary>The current segment is over and the session waits for <see cref="BeginNextSegment"/>.</summary>
    public bool Intermission { get; private set; }
    public bool Finished { get; private set; }
    public bool HasNextSegment => _type == SessionType.Qualifying && SegmentIndex + 1 < QualifyingSegments.Length;

    /// <summary>Cars left in the session that can still go through (qualifying cut-off, 0 = none).</summary>
    public int CutOff => _type == SessionType.Qualifying && HasNextSegment
        ? Math.Min(QualifyingSegments[SegmentIndex + 1].Field, ActiveCount) : 0;
    private int ActiveCount => _cars.Count(c => !c.Eliminated);

    /// <summary>Best lap of a car in a qualifying segment (0 = none).</summary>
    public double SegmentBest(string carId, int segment) => _runs[carId].SegmentBest[segment];
    public int LapsCompleted(string carId) => _runs[carId].Laps;

    public void Begin()
    {
        SegmentIndex = 0;
        StartSegment();
    }

    private void StartSegment()
    {
        _segmentElapsed = 0;
        Intermission = false;
        foreach (var car in _cars)
        {
            var run = _runs[car.CarId];
            _sim.PlaceInGarage(car);
            car.Run = RunPhase.Garage;
            if (!car.Eliminated) { car.BestLap = 0; car.LastLap = 0; } // knocked-out cars keep their time
            run.HasStart = false;
            run.FlagSeen = false;
            run.RunsDone = 0;
            // The player's cars stay in the garage until he sends them out (unless the session is simulated).
            run.Manual = _isPlayer(car.CarId) && !AutoPlayers;
            if (car.Eliminated) { run.NextRelease = double.PositiveInfinity; continue; }
            PlanNextRun(car, run, first: true);
        }
    }

    /// <summary>Qualifying: starts Q2 / Q3 after the break.</summary>
    public void BeginNextSegment()
    {
        if (!Intermission || !HasNextSegment) return;
        SegmentIndex++;
        StartSegment();
    }

    // ---------------------------------------------------------------- AI run plans

    private int Hash(string id, int salt)
    {
        uint h = 2166136261u ^ _seed;
        foreach (char c in id) h = (h ^ c) * 16777619u;
        h = (h ^ (uint)salt) * 16777619u;
        h ^= h >> 15;
        return (int)(h & 0x7fffffff);
    }

    private void PlanNextRun(RaceCarState car, Run run, bool first)
    {
        double len = SegmentLength;
        double lap = RaceOrderCalculator.BaseLapSeconds;
        if (_type == SessionType.Practice)
        {
            // Four runs spread over the session: medium, hard, a long run on medium, then a soft "quali sim".
            if (run.RunsDone >= 4) { run.NextRelease = double.PositiveInfinity; return; }
            double window = len / 4;
            run.NextRelease = Math.Max(_segmentElapsed + 15, run.RunsDone * window + Hash(car.CarId, run.RunsDone) % (int)(window * 0.55));
            run.Target = run.RunsDone == 2 ? 6 + Hash(car.CarId, 13) % 3 : 3 + Hash(car.CarId, 10 + run.RunsDone) % 3;
            run.Compound = run.RunsDone switch { 0 => TyreCompound.Medium, 1 => TyreCompound.Hard, 2 => TyreCompound.Medium, _ => TyreCompound.Soft };
            // Practice runs go on used sets where there are any: the new ones are kept for later in the weekend
            // (the "quali sim" on softs takes one new set).
            run.UseNew = run.RunsDone == 3;
        }
        else
        {
            // Out lap + two pushing laps + in lap; a second run if there is time for one.
            double remaining = len - _segmentElapsed;
            if (!first && remaining < 3.4 * lap) { run.NextRelease = double.PositiveInfinity; return; }
            double spread = first ? len * 0.25 : 40;
            run.NextRelease = _segmentElapsed + 4 + Hash(car.CarId, 20 + SegmentIndex * 5 + run.RunsDone) % (int)spread;
            run.Target = 2;
            run.Compound = TyreCompound.Soft;
            // New softs are saved for when they count: Q3, and the last run of Q1 / Q2 (the first one on a used set).
            // A used set only for a first run that leaves time for a second one on new tyres.
            bool secondRunLikely = len - run.NextRelease > 2 * 4.2 * lap;
            run.UseNew = SegmentIndex == QualifyingSegments.Length - 1 || !first || !secondRunLikely
                || QualifyingTyres.BestUsed(Sets(car.CarId), TyreCompound.Soft) == null;
            // Most drivers prepare the tyres the way the circuit asks; a few get it wrong.
            if (!_isPlayer(car.CarId) || AutoPlayers)
                run.Prep = Hash(car.CarId, 70 + SegmentIndex * 3 + run.RunsDone) % 100 < 75 ? IdealPrep : (OutLapPrep)(Hash(car.CarId, 90 + run.RunsDone) % 3);
        }
    }

    // ---------------------------------------------------------------- player orders

    /// <summary>Sends a car out of the garage on <paramref name="compound"/>. The player's car then stays out until called in.</summary>
    public bool SendOut(RaceCarState car, TyreCompound compound, bool newSet = true)
    {
        if (!car.InGarage || car.Eliminated || FlagOut || Finished || Intermission) return false;
        if (QualifyingTyres.Pick(_sets[car.CarId], compound, newSet) == null) return false;
        var run = _runs[car.CarId];
        run.Manual = true;
        run.Compound = compound;
        run.UseNew = newSet;
        Release(car, run);
        return true;
    }

    /// <summary>Calls a car back to the garage at the next pass of the pit entry.</summary>
    public bool CallIn(RaceCarState car)
    {
        if (car.InGarage || car.Eliminated) return false;
        var run = _runs[car.CarId];
        run.Manual = true;
        car.ReturnToGarage = true;
        car.PitRequested = true;
        return true;
    }

    public bool IsManual(string carId) => _runs[carId].Manual;

    /// <summary>
    /// A manager takes his car (it waits for his orders; out on track, it stays out until called in) or leaves
    /// it to the team, which sends it out again soon if there is time.
    /// </summary>
    public void SetManual(RaceCarState car, bool manual)
    {
        var run = _runs[car.CarId];
        run.Manual = manual;
        if (manual || !car.InGarage || car.Eliminated || FlagOut || Finished || Intermission) return;
        PlanNextRun(car, run, first: run.RunsDone == 0);
        // Qualifying doesn't wait: he may have left with the car sitting in the garage and the clock running.
        if (_type == SessionType.Qualifying) run.NextRelease = Math.Min(run.NextRelease, _segmentElapsed + 5 + Hash(car.CarId, 31) % 15);
    }

    /// <summary>The team runs the player's cars on the AI plan (used when the session is simulated).</summary>
    public bool AutoPlayers { get; private set; }

    public void AutoRunPlayerCars()
    {
        if (AutoPlayers) return;
        AutoPlayers = true;
        foreach (var car in _cars)
        {
            var run = _runs[car.CarId];
            if (!_isPlayer(car.CarId) || !run.Manual || car.Eliminated) continue;
            run.Manual = false;
            if (car.InGarage) PlanNextRun(car, run, first: run.RunsDone == 0);
        }
    }

    /// <summary>
    /// Track evolution: a green track in early practice rubbers in as cars lap (-0.8% -> 0); qualifying
    /// runs on a rubbered track with low fuel, faster each segment.
    /// </summary>
    public double TrackGrip => _type == SessionType.Practice
        ? 0.992 + 0.008 * Math.Min(1, _runs.Values.Sum(r => r.Laps) / (12.0 * Math.Max(1, _runs.Count)))
        : 1.006 + 0.002 * SegmentIndex + 0.003 * Math.Min(1, _segmentElapsed / SegmentLength);

    /// <summary>Qualifying: lap time the track still gains by the end of the segment (about 0.3 s over a segment).</summary>
    public double TrackGainLeft => _type == SessionType.Qualifying
        ? RaceOrderCalculator.BaseLapSeconds * 0.003 * Math.Max(0, 1 - _segmentElapsed / SegmentLength)
        : 0;

    /// <summary>Practice: the player changes a car's set-up (parc fermé rules: only in the garage).</summary>
    public bool SetSetup(RaceCarState car, CarSetup setup)
    {
        if (_type != SessionType.Practice || !car.InGarage || Finished) return false;
        _runs[car.CarId].ManualSetup = true;
        ApplySetup(car, setup);
        return true;
    }

    private void ApplySetup(RaceCarState car, CarSetup setup)
    {
        car.Setup = setup;
        car.SetupProgress = SetupModel.Satisfaction(setup, _runs[car.CarId].Ideal);
        car.SetupFactor = SetupModel.PaceFactor(car.SetupProgress);
    }

    /// <summary>Back in the garage after a run: the driver reports, the AI engineer adjusts.</summary>
    private void Debrief(RaceCarState car, Run run, List<(string, string?)> news)
    {
        if (_type != SessionType.Practice || run.RunLaps < 1) return;
        if (_isPlayer(car.CarId))
        {
            // Team radio: the worst-feeling part of the set-up (the full report is in the set-up screen).
            var worst = car.Feedback?.Areas.OrderBy(a => a.Quality).FirstOrDefault();
            string text = worst == null ? "Vuelvo a boxes. Os paso los comentarios del reglaje."
                : worst.Quality > 0.85 ? "Vuelvo a boxes. El coche va muy bien, apenas tocaría nada."
                : $"Vuelvo a boxes. {worst.Comment}";
            Radio.Add((car.CarId, "setup", text));
        }
        if (!run.ManualSetup)
        {
            // The AI's engineer gets there sooner with a driver who explains the car well.
            // ...and with a good race engineer.
            double skill = (Drivers.Get(car.DriverId).Abilities.Feedback + CrewOf(car.CarId).Setup) / 200.0;
            ApplySetup(car, SetupModel.AiAdjust(car.Setup, run.Ideal, skill, car.CarId + run.RunsDone));
        }
    }
    public TyreCompound PlannedCompound(string carId) => _runs[carId].Compound;

    /// <summary>Water on the track (set by the engine every tick from the session's weather).</summary>
    public double Wetness { get; set; }

    private void Release(RaceCarState car, Run run)
    {
        // The team's own runs go out on the tyre the conditions call for (the player picks his).
        if (!run.Manual && WeatherModel.WetCompoundFor(Wetness) is { } wet) run.Compound = wet;
        // A team out of sets of the compound it planned takes the closest one it has.
        if (!run.Manual && QualifyingTyres.Pick(_sets[car.CarId], run.Compound, run.UseNew) == null
            && TyreAllocation.PickOrSubstitute(_sets[car.CarId], run.Compound, run.UseNew) is { } other)
            run.Compound = other.Compound;
        _sim.ReleaseFromGarage(car, run.Compound);
        car.Battery = 1; // charged in the garage
        run.Set = null;
        if (QualifyingTyres.Pick(_sets[car.CarId], run.Compound, run.UseNew) is { } set)
        {
            QualifyingTyres.Fit(car, set, TyreModel.ColdOffset + 10);
            run.Set = set;
        }
        run.LapsThisRun = 0;
        run.RunLaps = 0;
        run.HasStart = false;
        run.Clean = false;
        run.NextRelease = double.PositiveInfinity;
    }

    // ---------------------------------------------------------------- per tick

    /// <summary>Before the car update: garage releases and driving modes.</summary>
    public void BeforeUpdate(double dt)
    {
        if (Intermission || Finished) return;
        // One release per tick at most keeps the pit lane from stacking cars on top of each other.
        bool released = false;
        foreach (var car in _cars.OrderBy(c => _runs[c.CarId].NextRelease))
        {
            var run = _runs[car.CarId];
            if (!released && car.InGarage && !car.Eliminated && !FlagOut && !run.Manual && _segmentElapsed >= run.NextRelease)
            {
                Release(car, run);
                released = true;
            }
            car.Mode = car.Run switch
            {
                RunPhase.Flying => DriverMode.Push,
                RunPhase.Garage => DriverMode.Normal,
                RunPhase.OutLap when _type == SessionType.Qualifying && run.Prep == OutLapPrep.Aggressive => DriverMode.Normal,
                _ => DriverMode.Conserve,
            };
            // Qualifying tyre temperatures: the out-lap preparation, then the flying lap's heat, both shifted by
            // how much energy the circuit puts into the tyres.
            car.TyreHeatBias = _type != SessionType.Qualifying ? 0 : car.Run switch
            {
                RunPhase.OutLap => QualifyingTyres.OutLapBias(run.Prep) + _track.TyreEnergy,
                RunPhase.Flying => QualifyingTyres.FlyingBias + _track.TyreEnergy,
                _ => 0,
            };
            // Battery: charge on the out lap, everything on the flying lap (practice: balanced long runs).
            car.Energy = car.Run switch
            {
                RunPhase.Flying => _type == SessionType.Qualifying || car.Battery > 0.5 ? EnergyMode.Boost : EnergyMode.Balanced,
                RunPhase.Garage => EnergyMode.Balanced,
                _ => EnergyMode.Harvest,
            };
        }
    }

    /// <summary>After the car update: lap timing, run decisions, the flag and the end of the segment.</summary>
    /// <returns>Messages worth announcing (new fastest laps, flag, eliminations).</returns>
    /// <summary>Team radio from the player's drivers queued by the last update (car, topic, text); the engine drains it.</summary>
    public readonly List<(string CarId, string Topic, string Text)> Radio = new();

    public List<(string Message, string? CarId)> AfterUpdate(double dt)
    {
        var news = new List<(string, string?)>();
        if (Intermission || Finished) return news;
        bool flagWasOut = FlagOut;
        _segmentElapsed += dt;
        if (FlagOut && !flagWasOut) news.Add(("Bandera a cuadros: última vuelta lanzada para quien ya la ha empezado", null));

        double sessionBest = _cars.Where(c => c.BestLap > 0).Select(c => c.BestLap).DefaultIfEmpty(0).Min();

        foreach (var car in _cars)
        {
            var run = _runs[car.CarId];
            if (_type == SessionType.Qualifying && car.Run == RunPhase.Flying)
            {
                var spec = TyreModel.Spec(car.TyreCompound);
                if (car.TyreTemp < spec.WindowLow - 2) run.ColdSeconds += dt;
                else if (car.TyreTemp > spec.WindowHigh + 2) run.HotSeconds += dt;
            }
            if (car.CrossedLine && !car.InGarage)
            {
                bool timed = run.HasStart && run.Clean && !car.PitLane;
                if (timed && _type == SessionType.Qualifying && _isPlayer(car.CarId)) Radio.Add((car.CarId, "tyres", TyreRadio(car, run)));
                run.ColdSeconds = run.HotSeconds = 0;
                if (timed)
                {
                    double lap = car.LapCrossedAt - run.LapStart;
                    car.LastLap = lap;
                    run.LapsThisRun++;
                    if (car.BestLap <= 0 || lap < car.BestLap)
                    {
                        car.BestLap = lap;
                        if (_type == SessionType.Qualifying) run.SegmentBest[SegmentIndex] = lap;
                        if (sessionBest <= 0 || lap < sessionBest)
                        {
                            sessionBest = lap;
                            news.Add(($"{Surname(car)} marca la mejor vuelta: {FormatLap(lap)}", car.CarId));
                        }
                    }
                }
                if (run.HasStart || timed)
                {
                    run.Laps++;
                    run.RunLaps++;
                    // Practice: the driver radios in how the set-up feels after every lap.
                    if (_type == SessionType.Practice)
                    {
                        car.Feedback = SetupModel.Feedback(car.Setup, run.Ideal, run.RunLaps, run.Laps, car.CarId + _seed, Drivers.Get(car.DriverId).Abilities.Feedback, CrewOf(car.CarId).SetupWidth);
                        if (car.BestFeedback == null || car.Feedback.Satisfaction > car.BestFeedback.Satisfaction)
                            car.BestFeedback = car.Feedback;
                    }
                }

                // Start a new timed lap from here?
                run.LapStart = car.LapCrossedAt;
                run.HasStart = !car.PitLane;
                run.Clean = !car.PitLane;

                if (FlagOut)
                {
                    // Past the flag: no new lap, back to the garage.
                    run.FlagSeen = true;
                    run.HasStart = false;
                    car.ReturnToGarage = true;
                    car.PitRequested = true;
                }
                else if (!run.Manual && timed && run.LapsThisRun >= run.Target && !car.ReturnToGarage)
                {
                    car.ReturnToGarage = true;
                    car.PitRequested = true;
                    run.HasStart = false;
                }
                else if (car.ReturnToGarage)
                {
                    run.HasStart = false;
                }
            }
            if (car.PitLane) run.Clean = false;

            // Caught out by the weather on the wrong tyre: the team brings the car in (the player decides his own).
            if (!run.Manual && !car.InGarage && !car.ReturnToGarage && !car.PitLane
                && WeatherModel.GainPerLap(car.TyreCompound, WeatherModel.Best(Wetness, TyreCompound.Soft), Wetness) > 3)
            {
                car.ReturnToGarage = true;
                car.PitRequested = true;
                run.HasStart = false;
            }

            // A car that came back in: plan its next run.
            if (car.InGarage && car.Run != RunPhase.Garage)
            {
                if (run.Set != null)
                {
                    // The set goes back on the rack as a used set.
                    run.Set.Wear = car.TyreWear;
                    run.Set.HeatCycles++;
                    run.Set = null;
                }
                run.RunsDone++;
                Debrief(car, run, news);
                if (!run.Manual && !FlagOut) PlanNextRun(car, run, first: false);
            }
            car.Run = car.InGarage ? RunPhase.Garage
                : car.ReturnToGarage || run.FlagSeen ? RunPhase.InLap
                : run.HasStart ? RunPhase.Flying
                : RunPhase.OutLap;
        }

        if (FlagOut && _cars.All(c => c.InGarage || _runs[c.CarId].FlagSeen))
            EndSegment(news);
        return news;
    }

    private void EndSegment(List<(string, string?)> news)
    {
        if (HasNextSegment)
        {
            int keep = Math.Min(QualifyingSegments[SegmentIndex + 1].Field, ActiveCount);
            var order = Classification();
            var active = order.Where(id => !_cars.First(c => c.CarId == id).Eliminated).ToList();
            var dropped = active.Skip(keep).ToList();
            foreach (var id in Enumerable.Reverse(dropped))
            {
                _cars.First(c => c.CarId == id).Eliminated = true;
                _eliminatedOrder.Insert(0, id);
            }
            news.Add(($"Fin de la {SegmentName}. Eliminados: {string.Join(", ", dropped.Select(id => Surname(_cars.First(c => c.CarId == id))))}", null));
            Intermission = true;
        }
        else
        {
            var order = Classification();
            var pole = _cars.First(c => c.CarId == order[0]);
            news.Add((_type == SessionType.Qualifying
                ? $"¡Pole position para {Surname(pole)}!"
                : $"Fin de los libres: {Surname(pole)} el más rápido", pole.CarId));
            Finished = true;
        }
        foreach (var car in _cars) { car.ReturnToGarage = false; car.PitRequested = false; }
    }

    /// <summary>
    /// Current classification (car ids, best first). Practice: by best lap. Qualifying: cars still in
    /// the session by their time in this segment (no time: by the previous segment), then the
    /// eliminated cars in the order they were knocked out.
    /// </summary>
    public List<string> Classification()
    {
        var active = _cars.Where(c => !c.Eliminated).ToList();
        int seg = _type == SessionType.Qualifying ? SegmentIndex : 0;
        double Key(RaceCarState c, int s) => _type == SessionType.Qualifying ? _runs[c.CarId].SegmentBest[s] : c.BestLap;
        var ordered = active
            .OrderBy(c => Key(c, seg) > 0 ? 0 : 1)
            .ThenBy(c => Key(c, seg) > 0 ? Key(c, seg) : 0)
            .ThenBy(c => seg > 0 && Key(c, seg - 1) > 0 ? Key(c, seg - 1) : double.MaxValue)
            .ThenBy(c => _gridOrder.IndexOf(c.CarId))
            .Select(c => c.CarId)
            .ToList();
        ordered.AddRange(_eliminatedOrder);
        return ordered;
    }

    /// <summary>The driver's radio after a qualifying lap: how the tyres felt.</summary>
    private static string TyreRadio(RaceCarState car, Run run)
    {
        double lap = Math.Max(1, RaceOrderCalculator.BaseLapSeconds);
        if (run.ColdSeconds > lap * 0.18) return "Neumáticos fríos, sin agarre en el primer sector.";
        if (run.HotSeconds > lap * 0.18) return "Se me han pasado de temperatura al final de la vuelta.";
        if (car.TyreHeatCycles > 0) return "Buena vuelta, aunque el juego usado no da más.";
        return "Neumáticos en su punto, vuelta limpia.";
    }

    private static string Surname(RaceCarState car) => Drivers.Get(car.DriverId).Name.Split(' ')[^1];

    public static string FormatLap(double seconds)
    {
        if (seconds <= 0) return "--:--.---";
        int m = (int)(seconds / 60);
        double s = seconds - m * 60;
        return $"{m}:{s:00.000}".Replace(',', '.');
    }
}
