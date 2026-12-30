using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Simulation;

namespace DemoRacing.Online;

/// <summary>
/// A live weekend seen from a manager's phone: the server runs the one session every manager sees
/// (<see cref="LocalGameApi.TickLive"/>) and sends its frames a few times a second; this plays them back
/// a fifth of a second behind, smoothly (a snapshot every tick, in between two frames), so the race scene
/// draws them exactly as it draws a race of its own. Orders to the manager's cars go to the server
/// (<see cref="LiveCommand"/>), and show at once here.
/// </summary>
public sealed class RemoteRace : IRaceSession
{
    /// <summary>Ticks the playback runs behind the latest frame (so there is always one ahead to move towards).</summary>
    public const int DelayTicks = 7;
    private const double PingSeconds = 10;

    private readonly IGameApi _api;
    private readonly string _leagueId;
    private readonly string _leagueTeamId;
    private readonly string _teamId;
    private readonly int _totalLaps;
    /// <summary>The league's regulation on track, the same the server races with.</summary>
    private readonly DemoRacing.Domain.RaceRules _rules;

    private sealed record Frame(long Tick, LiveFrame Data);
    private readonly List<Frame> _frames = new();
    private readonly Dictionary<string, RaceCarState> _states = new();
    private readonly Dictionary<string, LiveCarOrders> _orders = new();
    /// <summary>Orders given here, shown until the server's own say the same.</summary>
    private readonly Dictionary<string, LiveCarOrders> _mine = new();
    private WeatherInfo _weather = WeatherInfo.Dry;
    private double _play = -1;
    private double _sincePing = PingSeconds;
    private LiveFrame? _last;

    public RemoteRace(IGameApi api, string leagueId, string leagueTeamId, string teamId, int totalLaps, DemoRacing.Domain.RaceRules? rules = null)
    {
        _rules = rules ?? DemoRacing.Domain.RaceRules.Default;
        _api = api;
        _leagueId = leagueId;
        _leagueTeamId = leagueTeamId;
        _teamId = teamId;
        _totalLaps = totalLaps;
    }

    public event Action<RaceSnapshot>? SnapshotPublished;
    public event Action<RaceEvent>? EventRaised;
    /// <summary>The server moved on to another session (practice → qualifying → race).</summary>
    public event Action<string>? StageChanged;
    /// <summary>His cars are his again (or for the first time: he came late), or the AI has them.</summary>
    public event Action<bool>? DrivingChanged;
    /// <summary>An order the server refused (with why).</summary>
    public event Action<string>? OrderFailed;

    public string? Stage { get; private set; }
    public int Round => _last?.Round ?? 0;
    public string? TrackId => _last?.TrackId;
    /// <summary>A break between sessions (or the strategy window): what comes next, and in how many seconds.</summary>
    public string? Break => _last?.Break;
    public int BreakEndsIn => _last?.BreakEndsIn ?? 0;
    /// <summary>This manager drives his cars now (the AI does after a while without hearing from him, until he is back).</summary>
    public bool Driving => _last?.HumanTeams.Contains(_teamId) == true;
    /// <summary>The weekend is over and its result saved.</summary>
    public bool Done => _last?.Done == true;
    public bool HasFrames => _frames.Count > 0;

    public bool IsLive => true;
    public bool IsRunning => _last is { Running: true } || _frames.Count > 0 && _play < _frames[^1].Tick;
    public bool IsFinished => _last?.Status == RaceStatus.Finished;
    public bool InIntermission => _last?.Session?.Intermission == true;
    public int Speed => _last?.Speed ?? 1;

    /// <summary>Is this about one of my cars?</summary>
    private bool Mine(RaceEvent e) => e.CarIds?.Any(id => _states.TryGetValue(id, out var car) && car.TeamId == _teamId) == true;

    /// <summary>A frame from the server (realtime, or the first one fetched when joining).</summary>
    public void Receive(LiveFrame f)
    {
        if (f.LeagueId != _leagueId) return;
        bool newStage = f.Stage != Stage;
        if (newStage)
        {
            // Only a full frame can start a session here (it brings every car).
            if (!f.Full) return;
            Stage = f.Stage;
            _frames.Clear();
            _states.Clear();
            _orders.Clear();
            _mine.Clear();
            _play = -1;
        }
        else if (_frames.Count > 0 && f.Tick <= _frames[^1].Tick) return;
        if (f.Full && f.States != null)
        {
            foreach (var s in f.States) _states[s.CarId] = s;
            _orders.Clear();
            foreach (var c in f.Teams?.FirstOrDefault(t => t.TeamId == _teamId)?.Cars ?? new())
            {
                _orders[c.CarId] = c;
                // What the server says now wins over what was asked here.
                _mine.Remove(c.CarId);
            }
        }
        if (f.Weather != null) _weather = f.Weather;
        if (_states.Count == 0) return;
        bool drove = Driving;
        _last = f;
        _frames.Add(new Frame(f.Tick, f));
        while (_frames.Count > 2 && _frames[^1].Tick - _frames[0].Tick > LocalGameApi.LiveTicksPerSecond * 3) _frames.RemoveAt(0);
        // Everyone gets the same frame: another manager's radio (his calls, his questions) isn't for these ears.
        if (f.Events != null) foreach (var e in f.Events) if (e.Type != RaceEventType.TeamRadio || Mine(e)) EventRaised?.Invoke(e);
        if (newStage)
        {
            _play = f.Tick;
            StageChanged?.Invoke(f.Stage);
        }
        else if (Driving != drove) DrivingChanged?.Invoke(Driving);
        // The AI has my cars and here I am (the signal is back, the phone woke up): say so now, not at the next ping.
        if (!Driving && !Done && _sincePing >= 1) Ping();
    }

    private void Ping()
    {
        _sincePing = 0;
        _ = _api.SendLiveCommand(_leagueId, new LiveCommand { LeagueTeamId = _leagueTeamId, Kind = "ping" });
    }

    /// <summary>Every frame of the scene: keeps this manager's place in the weekend (a ping every few seconds).</summary>
    public void Update(double delta)
    {
        if ((_sincePing += delta) < PingSeconds || Done) return;
        Ping();
    }

    /// <summary>One tick of playback (30 a second): a snapshot between the two frames around it.</summary>
    public void Tick()
    {
        if (_frames.Count == 0) return;
        long latest = _frames[^1].Tick;
        double target = latest - DelayTicks;
        // Far off (joined, stalled, the phone slept): jump; a little off: catch up or wait a tick.
        if (_play < 0 || Math.Abs(_play - target) > LocalGameApi.LiveTicksPerSecond) _play = target;
        else _play += _play < target - 3 ? 1.5 : _play > target + 3 ? 0.5 : 1;
        _play = Math.Min(_play, latest);
        PublishAt(_play);
    }

    private void PublishAt(double at)
    {
        int i = _frames.FindLastIndex(f => f.Tick <= at);
        var a = _frames[Math.Max(0, i)];
        var b = i >= 0 && i + 1 < _frames.Count ? _frames[i + 1] : a;
        double t = b.Tick > a.Tick ? Math.Clamp((at - a.Tick) / (b.Tick - a.Tick), 0, 1) : 1;
        var cars = new List<RaceCarState>(_states.Count);
        var ia = Index(a.Data);
        for (int k = 0; k < b.Data.CarIds.Count; k++)
        {
            string id = b.Data.CarIds[k];
            if (!_states.TryGetValue(id, out var state)) continue;
            var c = state.Clone();
            var vb = b.Data.Cars[k];
            var va = ia.TryGetValue(id, out int ka) ? a.Data.Cars[ka] : vb;
            var fa = (LiveCarFlags)(int)va[7];
            var fb = (LiveCarFlags)(int)vb[7];
            // Into or out of the garage, or wrapped around: no sliding between the two.
            bool jump = (fa & LiveCarFlags.InGarage) != (fb & LiveCarFlags.InGarage) || vb[1] + vb[2] < va[1] + va[2];
            double s = jump ? 1 : t;
            double distance = Lerp(va[1] + va[2], vb[1] + vb[2], s);
            c.Position = (int)(s < 0.5 ? va[0] : vb[0]);
            c.Lap = Math.Max(1, (int)Math.Floor(distance));
            c.Progress = distance - Math.Floor(distance);
            c.Lateral = Lerp(va[3], vb[3], s);
            c.Speed = Lerp(va[4], vb[4], s);
            c.GapToLeader = vb[5];
            c.GapToCarAhead = vb[6];
            var flags = s < 0.5 ? fa : fb;
            c.PitLane = flags.HasFlag(LiveCarFlags.PitLane);
            c.InGarage = flags.HasFlag(LiveCarFlags.InGarage);
            c.Retired = flags.HasFlag(LiveCarFlags.Retired);
            if (flags.HasFlag(LiveCarFlags.Finished)) c.Status = CarStatus.Finished;
            c.OffTrack = flags.HasFlag(LiveCarFlags.OffTrack);
            c.Limping = flags.HasFlag(LiveCarFlags.Limping);
            c.BlueFlag = flags.HasFlag(LiveCarFlags.BlueFlag);
            c.OvertakeActive = flags.HasFlag(LiveCarFlags.Overtake);
            c.Passing = flags.HasFlag(LiveCarFlags.Passing);
            c.Defending = flags.HasFlag(LiveCarFlags.Defending);
            c.Eliminated = flags.HasFlag(LiveCarFlags.Eliminated);
            c.PitRequested = flags.HasFlag(LiveCarFlags.PitRequested);
            c.Mistake = (MistakeKind)(int)vb[8];
            // (A server from before contacts sends nine values.)
            if (vb.Length > 10) { c.Contacts = (int)vb[9]; c.ContactForce = vb[10]; }
            bool stopped = vb.Length > 13;
            c.PitStopSeconds = stopped ? vb[11] : 0;
            c.RefuelKg = stopped ? vb[12] : 0;
            if (stopped) c.NextCompound = (TyreCompound)(int)vb[13];
            cars.Add(c);
        }
        var d = b.Data;
        var snapshot = new RaceSnapshot(d.Status, d.Lap, d.TotalLaps, Lerp(a.Data.Elapsed, d.Elapsed, t), cars,
            d.SafetyCar ?? SafetyCarState.None, d.Speed, _teamId, d.Session)
        {
            Weather = _weather,
            StartLights = d.StartLights,
            Rules = _rules,
        };
        SnapshotPublished?.Invoke(snapshot);
    }

    private static Dictionary<string, int> Index(LiveFrame f)
    {
        var map = new Dictionary<string, int>(f.CarIds.Count);
        for (int i = 0; i < f.CarIds.Count; i++) map[f.CarIds[i]] = i;
        return map;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    // ---------- The session's controls: the server's, not this phone's ----------

    public void Start() { }
    public void Pause() { }
    public void Resume() { }
    public void SetSpeed(int speed) { }
    public void SimulateToEnd(int maxTicks = 200000) { }
    public void ContinueSession() { }

    public void PublishPreview()
    {
        if (_frames.Count > 0) PublishAt(_play < 0 ? _frames[^1].Tick : _play);
    }

    public IReadOnlyList<string> Classification() => _states.Values.OrderBy(c => c.Position).Select(c => c.CarId).ToList();
    public IReadOnlyDictionary<string, double> SetupByCar() => _states.Values.ToDictionary(c => c.CarId, c => c.SetupProgress);
    public IReadOnlyDictionary<string, IReadOnlyList<TyreSet>>? TyreSetsByCar() => null;
    public IReadOnlyList<RaceCarState> PlayerCars() => _states.Values.Where(c => c.TeamId == _teamId).OrderBy(c => c.Position).Select(c => c.Clone()).ToList();
    public List<StrategyOption> StrategyOptions(string carId) => _states.TryGetValue(carId, out var car)
        ? StrategyPlanner.ForCar(car, _totalLaps, _weather.Wetness, rules: _rules) : StrategyPlanner.Options(_totalLaps, _weather.Wetness);

    // ---------- This manager's cars ----------

    private bool Mine(string carId) => Driving && _states.TryGetValue(carId, out var c) && c.TeamId == _teamId;

    private LiveCarOrders? Orders(string carId) =>
        !Mine(carId) ? null : _mine.TryGetValue(carId, out var m) ? m : _orders.TryGetValue(carId, out var o) ? o : new LiveCarOrders { CarId = carId };

    /// <summary>The orders as this phone shows them (changed here at once, then confirmed by the next full frame).</summary>
    private LiveCarOrders Edit(string carId)
    {
        var current = Orders(carId)!;
        var copy = new LiveCarOrders
        {
            CarId = carId, Mode = current.Mode, PitRequested = current.PitRequested, Energy = current.Energy,
            Plan = current.Plan?.ToList(), TyreSets = current.TyreSets, Prep = current.Prep,
            FuelLoad = current.FuelLoad, FuelSave = current.FuelSave,
        };
        _mine[carId] = copy;
        return copy;
    }

    public (DriverMode Mode, bool PitRequested)? PlayerOrders(string carId) => Orders(carId) is { } o ? (o.Mode, o.PitRequested) : null;
    public EnergyMode? PlayerEnergy(string carId) => Orders(carId)?.Energy;
    public IReadOnlyList<PlannedStop>? Strategy(string carId) => Orders(carId)?.Plan;
    public IReadOnlyList<TyreSet> TyreSets(string carId) => (IReadOnlyList<TyreSet>?)Orders(carId)?.TyreSets ?? Array.Empty<TyreSet>();
    public OutLapPrep OutLapPrep(string carId) => Orders(carId)?.Prep ?? Simulation.OutLapPrep.Normal;

    private bool Send(LiveCommand cmd)
    {
        if (!Mine(cmd.CarId)) return false;
        cmd.LeagueTeamId = _leagueTeamId;
        Sent(cmd);
        return true;
    }

    private async void Sent(LiveCommand cmd)
    {
        var r = await _api.SendLiveCommand(_leagueId, cmd);
        if (r.IsFailure)
        {
            _mine.Remove(cmd.CarId);
            OrderFailed?.Invoke(r.Error?.Message ?? "No se ha podido dar la orden");
        }
    }

    public void SetDriverMode(string carId, DriverMode mode)
    {
        if (!Mine(carId)) return;
        Edit(carId).Mode = mode;
        Send(new LiveCommand { CarId = carId, Kind = "mode", Mode = mode });
    }

    public void RequestPit(string carId, bool request, TyreCompound? compound = null)
    {
        if (!Mine(carId)) return;
        Edit(carId).PitRequested = request;
        Send(new LiveCommand { CarId = carId, Kind = "pit", Pit = request, Compound = compound });
    }

    public void SetEnergyMode(string carId, EnergyMode mode)
    {
        if (!Mine(carId)) return;
        Edit(carId).Energy = mode;
        Send(new LiveCommand { CarId = carId, Kind = "energy", Energy = mode });
    }

    public bool SetFuelLoad(string carId, FuelLoad load)
    {
        if (!Mine(carId)) return false;
        Edit(carId).FuelLoad = load;
        Send(new LiveCommand { CarId = carId, Kind = "fuel-load", Fuel = load });
        return true;
    }

    public void SetFuelSave(string carId, bool save)
    {
        if (!Mine(carId)) return;
        Edit(carId).FuelSave = save;
        Send(new LiveCommand { CarId = carId, Kind = "fuel-save", Save = save });
    }

    public bool GiveBackPosition(string carId)
    {
        if (!Mine(carId)) return false;
        Send(new LiveCommand { CarId = carId, Kind = "giveback" });
        return true;
    }

    public void SetPriority(string carId, bool priority)
    {
        if (!Mine(carId) || !_states.TryGetValue(carId, out var car)) return;
        foreach (var mate in _states.Values.Where(c => c.TeamId == car.TeamId)) mate.Priority = false;
        car.Priority = priority;
        Send(new LiveCommand { CarId = carId, Kind = "priority", Priority = priority });
    }

    public void SetStrategy(string carId, IReadOnlyList<PlannedStop> stops)
    {
        if (!Mine(carId)) return;
        Edit(carId).Plan = stops.OrderBy(s => s.Lap).ToList();
        Send(new LiveCommand { CarId = carId, Kind = "strategy", Stops = stops.ToList() });
    }

    public bool SetStartingTyre(string carId, TyreCompound compound) =>
        Send(new LiveCommand { CarId = carId, Kind = "start-tyre", Compound = compound });

    public bool SendOut(string carId, TyreCompound compound, bool newSet = true) =>
        Send(new LiveCommand { CarId = carId, Kind = "send-out", Compound = compound, NewSet = newSet });

    public bool CallIn(string carId) => Send(new LiveCommand { CarId = carId, Kind = "call-in" });

    public void SetOutLapPrep(string carId, OutLapPrep prep)
    {
        if (!Mine(carId)) return;
        Edit(carId).Prep = prep;
        Send(new LiveCommand { CarId = carId, Kind = "prep", Prep = prep });
    }

    public bool SetSetup(string carId, CarSetup setup) => Send(new LiveCommand { CarId = carId, Kind = "setup", Setup = setup });
}
