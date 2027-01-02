using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Scene entry point. Hosts the pure-C# <see cref="RaceEngine"/> (ticked at a fixed 10 Hz, like
/// the web demo's setInterval), builds the 3D circuit and cars, interpolates them every frame
/// between snapshots, and wires the HUD and camera. The engine never knows Godot exists.
/// </summary>
public partial class RaceController : Node3D
{
    [Export] public string TrackId { get; set; } = TrackLibrary.DefaultTrackId;
    [Export] public uint Seed { get; set; } = 20260101;
    [Export] public int TotalLaps { get; set; } = 30;
    [Export] public string PlayerTeamId { get; set; } = "astonmartin";


    private IRaceSession _engine = null!;
    /// <summary>A live online weekend: the server runs it, this scene shows it and sends the orders.</summary>
    private RemoteRace? _remote;
    private bool Live => _remote != null;
    private TrackLayout? _layout;
    private Node3D _world = null!;
    private Node3D _carsRoot = null!;
    private PitCrews? _pitCrews;
    private RaceCamera _camera = null!;
    private RaceHud _hud = null!;
    private DirectionalLight3D _sun = null!;
    private WeatherEffects _weatherFx = null!;
    private FloodlightPools _pools = null!;

    /// <summary>Weekend weather: the circuit's own climate, always dry, or a wet weekend (to try the rain).</summary>
    public enum ClimateMode { Circuit, Dry, Wet }
    public static ClimateMode Climate { get; set; } = ClimateMode.Circuit;
    /// <summary>Development: force every session's showers (null = drawn from the climate).</summary>
    public static IReadOnlyList<Shower>? ForcedShowers { get; set; }
    private WorldEnvironment _environment = null!;
    private SafetyCarView? _safetyCarView;

    private readonly Dictionary<string, CarView> _views = new();
    private RaceSnapshot? _curr;
    /// <summary>
    /// The last four snapshots (oldest first) with their cars by id. The view renders one tick behind the
    /// latest (33 ms), between the 2nd and 3rd, so it has a point on each side for a smooth cubic curve.
    /// </summary>
    private readonly List<(RaceSnapshot Snapshot, Dictionary<string, RaceCarState> Cars)> _history = new();
    private double _accumulator;
    private string _followedCarId = "";
    private GameAudio _audio = null!;
    private FlagPanels? _flagPanels;
    private int _lightsShown;

    // ---- Race weekend: free practice -> qualifying -> race ----
    private SessionType _stage = SessionType.Practice;
    /// <summary>Qualifying result: the race's starting grid.</summary>
    private IReadOnlyList<string>? _grid;
    /// <summary>Set-up work done in practice, per car.</summary>
    private IReadOnlyDictionary<string, double>? _setup;
    /// <summary>Tyre sets each car has left after qualifying (the race starts on them).</summary>
    private IReadOnlyDictionary<string, IReadOnlyList<TyreSet>>? _tyreSets;
    private bool _pausedForSetup;
    private bool _pausedForMenu;
    private StartLightsGantry? _startLights;
    private MarshalFlags? _marshalFlags;
    private TvCrews? _tvCrews;
    private readonly Dictionary<string, Vector3> _filmed = new();

    /// <summary>An accident being cleared: the marshals around the car, and when they take it away.</summary>
    private readonly Dictionary<string, RecoveryCrew> _incidents = new();
    private readonly HashSet<string> _retiredSeen = new();
    private readonly Dictionary<string, double> _retiredAt = new();
    private Vector3? _lastIncident;
    /// <summary>Real seconds the session has been running (not paused): paces the recovery at any sim speed.</summary>
    private double _raceClock;

    /// <summary>Driver roster bundled with the game (real drivers and ratings): used until the backend's is cached.</summary>
    public const string RosterPath = "res://data/drivers.json";
    /// <summary>The backend's roster, cached (<see cref="RosterSource"/>).</summary>
    public const string RosterCachePath = "user://roster_cache.json";

    private static string? _rosterLoaded;

    /// <summary>
    /// Puts the roster on the grid: the backend's cached one, else the bundled file (with the bundled season
    /// bonuses where the backend has none). Without either, the generated grid. Only reloads when it changed.
    /// </summary>
    public static void LoadRoster()
    {
        try
        {
            string? bundled = FileAccess.FileExists(RosterPath) ? FileAccess.GetFileAsString(RosterPath) : null;
            string? cached = RosterSource.Cached(ProjectSettings.GlobalizePath(RosterCachePath));
            string key = (cached ?? bundled ?? "").GetHashCode().ToString();
            if (_rosterLoaded == key) return;
            if (RosterSource.Apply(cached, bundled))
                GD.Print($"Roster: {(cached != null ? "backend (cached)" : RosterPath)}, {Drivers.Pool.Count} drivers, {Drivers.All.Count(d => d.Overall > 0)} on the grid.");
            _rosterLoaded = key;
        }
        catch (System.Exception e)
        {
            GD.PushWarning($"Could not read the roster: {e.Message}. Using the generated drivers.");
        }
    }

    public override void _Ready()
    {
        LoadRoster();
        // A league weekend: the menus pass the player's team and the league's driver lineup.
        if (Menu.GameSession.PlayerTeamId is { } team) PlayerTeamId = team;
        if (Menu.GameSession.Lineup is { } lineup) Drivers.UseLineup(lineup, Menu.GameSession.Trained);
        // League cars: each car's pace from its developed parts (quick races keep the default grid).
        Teams.CarOverride = LeagueCarPace(TrackLibrary.Get(TrackId));
        if (Menu.GameSession.TrackId is { } track) TrackId = track;
        // Each league round gets its own weekend (weather, incidents).
        if (Menu.GameSession.Round is { } round) Seed += (uint)(round * 7919);
        // (A smaller bias would bring the cars' shadows nearer their tyres, but bands the walls: CarShadow fills that in.)
        _sun = new DirectionalLight3D { ShadowEnabled = true, DirectionalShadowMaxDistance = 90, ShadowBlur = 1.5f };
        _weatherFx = new WeatherEffects { Name = "Weather" };
        AddChild(_weatherFx);
        _pools = new FloodlightPools { Name = "FloodlightPools" };
        AddChild(_pools);
        AddChild(_sun);
        GraphicsSettings.Load();
        GraphicsSettings.Apply(GetViewport(), _sun);
        _environment = new WorldEnvironment();
        AddChild(_environment);

        _camera = new RaceCamera();
        AddChild(_camera);
        _audio = new GameAudio { Name = "Audio" };
        AddChild(_audio);

        _hud = new RaceHud();
        AddChild(_hud);
        _hud.CarSelected += id => Follow(id);
        _hud.OrdersProvider = id => _engine?.PlayerOrders(id);
        _hud.EnergyProvider = id => _engine?.PlayerEnergy(id);
        _hud.EnergyModeSelected += (id, mode) => _engine.SetEnergyMode(id, mode);
        _hud.PrioritySelected += (id, on) => _engine.SetPriority(id, on);
        _hud.StrategyProvider = id => _engine?.Strategy(id);
        _hud.StrategyChanged += (id, plan) => _engine.SetStrategy(id, plan);
        _hud.StrategyConfirmed += (picks, fuel) =>
        {
            foreach (var (id, option) in picks)
            {
                _engine.SetStartingTyre(id, option.Start);
                _engine.SetStrategy(id, option.Stops);
            }
            foreach (var (id, load) in fuel) _engine.SetFuelLoad(id, load);
            _engine.Start();
            _hud.SetRunning(true, false);
        };
        _hud.DriverModeSelected += (id, mode) =>
        {
            _engine.SetDriverMode(id, mode);
            _hud.SetOrders(_engine.PlayerOrders(id));
        };
        // Answers to the team radio: orders for that car.
        _hud.RadioReplied += (id, action) =>
        {
            switch (action)
            {
                case RadioAction.BoxThisLap: _engine.RequestPit(id, true); break;
                // The radio calls for a tyre: that one (the engine fits exactly what is asked).
                case RadioAction.BoxForInters: _engine.RequestPit(id, true, TyreCompound.Intermediate); break;
                case RadioAction.BoxForDry: _engine.RequestPit(id, true, NextDryCompound(id)); break;
                case RadioAction.StayOut: _engine.RequestPit(id, false); break;
                case RadioAction.Push: _engine.SetDriverMode(id, DriverMode.Push); break;
                case RadioAction.Normal: _engine.SetDriverMode(id, DriverMode.Normal); break;
                case RadioAction.Conserve: _engine.SetDriverMode(id, DriverMode.Conserve); break;
                case RadioAction.Harvest: _engine.SetEnergyMode(id, EnergyMode.Harvest); break;
                case RadioAction.GiveBack: _engine.GiveBackPosition(id); break;
                case RadioAction.SaveFuel: _engine.SetFuelSave(id, true); break;
                case RadioAction.StopSavingFuel: _engine.SetFuelSave(id, false); break;
            }
            _hud.SetOrders(_engine.PlayerOrders(id));
        };
        _hud.FuelSaveSelected += (id, save) => _engine.SetFuelSave(id, save);
        _hud.PitToggled += id =>
        {
            if (_engine.PlayerOrders(id) is { } o) _engine.RequestPit(id, !o.PitRequested);
            _hud.SetOrders(_engine.PlayerOrders(id));
        };
        _hud.PauseToggled += TogglePause;
        _hud.SpeedSelected += SetSimulationSpeed;
        _hud.CameraSelected += SetCameraMode;
        _hud.TrackSelected += SelectTrack;
        _hud.SoundSelected += on =>
        {
            GameAudio.Muted = !on;
            _hud.SetSound(!GameAudio.Muted);
        };
        _hud.QualitySelected += quality =>
        {
            GraphicsSettings.SetQuality(quality);
            _camera.DepthOfField = GraphicsSettings.DepthOfField;
            _hud.SetDepthOfField(_camera.DepthOfField);
            _hud.SetGraphics(GraphicsSettings.Quality, GraphicsSettings.Fps);
        };
        _hud.FpsSelected += fps =>
        {
            GraphicsSettings.SetFps(fps);
            _hud.SetGraphics(GraphicsSettings.Quality, GraphicsSettings.Fps);
        };
        _hud.SetGraphics(GraphicsSettings.Quality, GraphicsSettings.Fps);
        _hud.SetSound(!GameAudio.Muted);
        _camera.DepthOfField = GraphicsSettings.DepthOfField;
        _hud.SetDepthOfField(_camera.DepthOfField);
        _hud.DepthOfFieldSelected += on =>
        {
            GraphicsSettings.SetDepthOfField(on);
            _camera.DepthOfField = on;
            _hud.SetDepthOfField(_camera.DepthOfField);
        };
        _hud.RestartRequested += () =>
        {
            // A scored league round ends the weekend: back to the league, which shows the report.
            if (_leagueReported || Live) { GetTree().ChangeSceneToFile(Menu.GameSession.MenuScene); return; }
            Seed++;
            StartRace();
        };
        _hud.SendOutRequested += (id, compound, newSet) => _engine.SendOut(id, compound, newSet);
        _hud.TyreSetsProvider = id => _engine.TyreSets(id);
        _hud.PrepProvider = id => _engine.OutLapPrep(id);
        _hud.PrepChanged += (id, prep) => _engine.SetOutLapPrep(id, prep);
        _hud.CallInRequested += id => _engine.CallIn(id);
        _hud.NextRequested += NextSession;
        _hud.SetupChanged += (id, setup) => _engine.SetSetup(id, setup);
        // The set-up screen pauses the session while it is open (and resumes it if it was running).
        _hud.SetupPanelToggled += open =>
        {
            if (Live) return;
            if (open && _engine.IsRunning) { _pausedForSetup = true; _engine.Pause(); _hud.SetRunning(false, false); }
            else if (!open && _pausedForSetup) { _pausedForSetup = false; _engine.Resume(); _hud.SetRunning(_engine.IsRunning, _engine.IsFinished); }
        };
        // So does the menu.
        _hud.MenuToggled += open =>
        {
            if (Live) return;
            if (open && _engine.IsRunning) { _pausedForMenu = true; _engine.Pause(); _hud.SetRunning(false, false); }
            else if (!open && _pausedForMenu) { _pausedForMenu = false; _engine.Resume(); _hud.SetRunning(_engine.IsRunning, _engine.IsFinished); }
        };
        _hud.SimulateRequested += SimulateCurrentSession;
        _hud.ClimateSelected += climate =>
        {
            if (Live) return;
            Climate = climate;
            StartRace();
        };
        _hud.MainMenuRequested += () => GetTree().ChangeSceneToFile(Menu.GameSession.MenuScene);
        _hud.SetCameraMode(_camera.Mode);

        if (Menu.GameSession.Live && Menu.GameSession.LeagueId is { } liveLeague && Menu.GameSession.LeagueTeamId is { } liveTeam)
            StartLive(liveLeague, liveTeam);
        else StartRace();
    }

    // ---------- A live online weekend ----------

    /// <summary>Joins the weekend the server is running for the league: the same cars every manager sees.</summary>
    private void StartLive(string leagueId, string leagueTeamId)
    {
        TotalLaps = TrackLibrary.Get(TrackId).RaceLaps;
        _remote = new RemoteRace(Menu.GameServices.Api, leagueId, leagueTeamId, PlayerTeamId, TotalLaps, Eras.Get(Menu.GameSession.EraId).Race);
        _engine = _remote;
        _hud.SetLive(true);
        _remote.SnapshotPublished += OnSnapshot;
        _remote.EventRaised += OnEvent;
        _remote.StageChanged += stage => StartSession(LiveStage.Session(stage));
        _remote.DrivingChanged += driving =>
        {
            // Just in time for the strategy window.
            if (driving && _stage == SessionType.Race && _remote is { Break: not null, BreakEndsIn: > 4 } && !_hud.StrategyPickerOpen) PickStrategy();
        };
        _remote.OrderFailed += message => _hud.PushEvent(new RaceEvent($"live-{Time.GetTicksMsec()}", 0, _curr?.CurrentLap ?? 1, RaceEventType.StatusChanged, message, null));
        Menu.GameServices.RealtimeMessage += OnRealtime;
        Menu.GameServices.Realtime.Connect(leagueId);
        // The circuit while the first frame arrives.
        var track = TrackLibrary.Get(TrackId);
        if (_layout == null || _layout.Def.Id != track.Id) BuildWorld(track);
        _hud.SetTrackName(track.Name + " · CONECTANDO…");
        _hud.SetResultsWait("CONECTANDO…");
        SetCameraMode(CameraMode.Overview);
        JoinLive(leagueId);
    }

    /// <summary>The weekend's latest full frame, to start from (then the WebSocket brings the rest). Retried until it comes.</summary>
    private async void JoinLive(string leagueId)
    {
        for (int attempt = 0; attempt < 40 && IsInsideTree() && _remote is { HasFrames: false }; attempt++)
        {
            var r = await Menu.GameServices.Api.GetLive(leagueId);
            if (!IsInsideTree() || _remote == null) return;
            if (r.IsSuccess && r.Value != null) { _remote.Receive(r.Value); return; }
            if (attempt == 0) _hud.PushEvent(new RaceEvent("live-join", 0, 1, RaceEventType.StatusChanged, "Esperando al Gran Premio en directo…", null));
            await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
        }
    }

    private void OnRealtime(RealtimeMessage m)
    {
        if (_remote == null || !IsInsideTree()) return;
        switch (m.Type)
        {
            case "LiveFrame":
                try
                {
                    if (System.Text.Json.JsonSerializer.Deserialize<LiveFrame>(m.Payload, LiveJson.Options) is { } f) _remote.Receive(f);
                }
                catch (System.Text.Json.JsonException e) { GD.PushWarning("Live frame: " + e.Message); }
                break;
            case "LiveFailed":
                _hud.SetPodiumNote("No se ha podido guardar el resultado en la liga");
                break;
        }
    }

    /// <summary>Live weekends: the breaks between sessions and the strategy window count down here.</summary>
    private void UpdateLive(double delta)
    {
        if (_remote == null) return;
        _remote.Update(delta);
        Menu.GameServices.Realtime.Poll();
        if (!_remote.HasFrames) return;
        string? wait = _remote.Break != null ? $"{_remote.Break.ToUpperInvariant()} {_remote.BreakEndsIn} S" : _remote.Done ? null : "ESPERANDO A LA SIGUIENTE SESIÓN";
        _hud.SetResultsWait(wait);
        if (_hud.StrategyPickerOpen)
        {
            _hud.SetStrategyNote(_remote.Break != null ? $"La salida es en {_remote.BreakEndsIn} s: si no eliges, sales con la primera" : "");
            if (_remote.Break == null || _remote.BreakEndsIn <= 2) _hud.ConfirmStrategyPicker();
        }
        if (_stage == SessionType.Race && _remote.Done && !_leagueReported)
        {
            _leagueReported = true;
            _hud.SetPodiumNote($"Ronda {_remote.Round} · resultado guardado en la liga, el mismo para todos los managers");
            _hud.SetPodiumButton("VOLVER A LA LIGA");
        }
    }

    private void OnEvent(RaceEvent e)
    {
        _hud.PushEvent(e);
        if (e.Type == RaceEventType.TeamRadio) _audio.RadioBeep();
        // The nearest grandstands roar for an overtake and for the start.
        if (e.Type is RaceEventType.Overtake or RaceEventType.RaceStarted && e.CarIds is { Count: > 0 } ids && _views.TryGetValue(ids[0], out var v))
            GameAudio.Cheer(v.Root.GlobalPosition);
    }

    /// <summary>A new Grand Prix weekend on the current circuit: starts with free practice.</summary>
    /// <summary>The weekend's tyres (see <see cref="TyreWeekend"/>); null = each session on its own.</summary>
    private TyreWeekend? _tyreWeekend;

    private void StartRace()
    {
        _grid = null;
        _setup = null;
        TotalLaps = TrackLibrary.Get(TrackId).RaceLaps;
        // The weekend's tyres: the split each league team chose (the computer's for the rest).
        _tyreSets = LeagueRaceSetup.WeekendSets(Menu.GameSession.Cars, TrackLibrary.Get(TrackId).TyreEnergy);
        // The weekend's tyre picture: rubber and the practice data carry over to qualifying and the race.
        _tyreWeekend = new TyreWeekend(Seed, TrackLibrary.Get(TrackId).TyreEnergy);
        StartSession(SessionType.Practice);
    }

    /// <summary>Next step of the weekend: Q2/Q3 after a break, practice -> qualifying -> race -> new weekend.</summary>
    private void NextSession()
    {
        // Live: the server moves the weekend on, for everyone.
        if (Live) return;
        if (_engine.InIntermission)
        {
            _engine.ContinueSession();
            _hud.SetRunning(true, false);
            ShowCircuitAtSessionStart();
            return;
        }
        if (!_engine.IsFinished) return;
        switch (_stage)
        {
            case SessionType.Practice:
                _setup = _engine.SetupByCar();
                _tyreSets = _engine.TyreSetsByCar();
                StartSession(SessionType.Qualifying);
                break;
            case SessionType.Qualifying:
                _grid = _engine.Classification();
                _setup = _engine.SetupByCar();
                _tyreSets = _engine.TyreSetsByCar();
                StartSession(SessionType.Race);
                break;
            default:
                if (_leagueReported) { GetTree().ChangeSceneToFile(Menu.GameSession.MenuScene); return; }
                Seed++;
                StartRace();
                break;
        }
    }

    /// <summary>(Re)builds the circuit if needed and starts a session of the weekend.</summary>
    private void StartSession(SessionType session)
    {
        _stage = session;
        var track = TrackLibrary.Get(TrackId);
        var layout = _layout is { } existing && existing.Def.Id == track.Id ? existing : BuildWorld(track);

        // Car views and the safety car all live under _carsRoot, so freeing it clears them.
        _views.Clear();
        foreach (var crew in _incidents.Values) crew.QueueFree();
        _incidents.Clear();
        _retiredSeen.Clear();
        _retiredAt.Clear();
        _lastIncident = null;
        _carsRoot?.QueueFree();
        _carsRoot = new Node3D { Name = "Cars" };
        AddChild(_carsRoot);
        // Rubber laid down by lock-ups and cars running wide (cleared with each session).
        SkidMarks.Active = new SkidMarks();
        _carsRoot.AddChild(SkidMarks.Active);

        var climate = Climate switch
        {
            ClimateMode.Dry => WeatherProfile.Dry,
            ClimateMode.Wet => track.Weather with { RainChance = 1, HeavyShare = System.Math.Max(0.45, track.Weather.HeavyShare) },
            _ => null,
        };
        if (_remote != null) _engine = _remote;
        else
        {
            var engine = new RaceEngine(new RaceSimulationConfig(Seed, track.Id, TotalLaps, PlayerTeamId, session, _grid, _setup,
                _tyreSets, climate, ForcedShowers, session == SessionType.Race ? LeagueFailures(track) : null,
                Crew: LeagueRaceSetup.Crew(Menu.GameSession.Cars), Tyres: _tyreWeekend,
                FuelEfficiency: LeagueRaceSetup.FuelEfficiency(Menu.GameSession.Cars), Rules: Eras.Get(Menu.GameSession.EraId).Race), track);
            engine.SnapshotPublished += OnSnapshot;
            engine.EventRaised += OnEvent;
            _engine = engine;
        }
        _hud.SetTimeOfDay(track.TimeOfDay == TimeOfDay.Twilight ? TimeOfDay.Evening : track.TimeOfDay);
        // The weather radar sees as far as the team's data centre (a quick race: a mid-level one).
        var myCar = Menu.GameSession.Cars?.FirstOrDefault(c => c.TeamId == PlayerTeamId);
        _hud.RadarLevel = myCar != null && myCar.Facilities.TryGetValue(nameof(DemoRacing.Domain.Facility.DataCentre), out var dc)
            ? Mathf.Min(5, dc + (DemoRacing.Domain.Specialties.Has(myCar.Specialties, DemoRacing.Domain.Facility.DataCentre, "RAIN") ? 2 : 0)) : 3;
        _nightShown = false;
        _hud.SetClimate(Climate);

        var rules = Eras.Get(Menu.GameSession.EraId).Race;
        foreach (var driver in Drivers.All)
        {
            // League cars show their parts' development (CarKits); quick races the car as it comes.
            var car = Menu.GameSession.Cars?.FirstOrDefault(c => c.CarId == driver.Id);
            var parts = car != null ? CarKits.Generations(car.Parts) : null;
            _views[driver.Id] = new CarView(_carsRoot, layout, driver, Teams.Get(driver.TeamId), parts) { Drs = rules.Overtake == OvertakeAid.Drs };
        }
        _safetyCarView = new SafetyCarView(_carsRoot, layout);
        _pitCrews = new PitCrews(layout) { Refuelling = rules.Refuelling, TyreChanges = rules.TyreChanges };
        _carsRoot.AddChild(_pitCrews);
        _pools.Clear();
        if (_world != null) _pools.Register(_world);
        _pools.Register(_carsRoot);

        _curr = null;
        _history.Clear();
        _accumulator = 0;
        _hud.ClearEvents();
        _hud.ShowSetup("");
        _pausedForSetup = false;
        _hud.SetTrackName(track.Name);
        _hud.SetPodiumButton("NUEVO GRAN PREMIO");
        _hud.SetPodiumNote("");
        _hud.SetSpeed(_engine.Speed);
        if (session == SessionType.Race)
        {
            // Strategy screen first; the lights start once the player has chosen.
            _engine.PublishPreview();
            // Live: only a manager who drives this race picks (the AI runs the others' cars).
            if (_remote is not { Driving: false }) PickStrategy();
            _hud.SetRunning(false, false);
        }
        else
        {
            _engine.Start();
            _hud.SetRunning(true, false);
        }

        if (_curr == null) _engine.PublishPreview();
        // Follow the player's best-placed car by default.
        Follow(_curr!.Cars.Where(c => c.TeamId == PlayerTeamId).OrderBy(c => c.Position).First().CarId);
        _camera.TrackCenter = layout.MidPoint;
        _camera.TrackSize = layout.Size;
        if (session != SessionType.Race) ShowCircuitAtSessionStart();
    }

    private void PickStrategy()
    {
        var mine = _engine.PlayerCars()
            .Select(c => (c.CarId, Drivers.Get(c.DriverId), Teams.Get(c.TeamId))).ToList();
        _hud.ShowStrategyPicker(mine, mine.ToDictionary(m => m.CarId, m => (IReadOnlyList<StrategyOption>)_engine.StrategyOptions(m.CarId)),
            _engine.PlayerCars().ToDictionary(c => c.CarId), TotalLaps, Eras.Get(Menu.GameSession.EraId).Race);
    }

    /// <summary>
    /// Practice and each qualifying segment start with every car in the garage, where the chase/TV cameras
    /// have nothing to follow: open on the circuit view. Picking a car (card or tower) switches back to TV.
    /// </summary>
    private void ShowCircuitAtSessionStart() => SetCameraMode(CameraMode.Overview);

    private TrackLayout BuildWorld(TrackDefinition track)
    {
        _world?.QueueFree();
        GameAudio.ResetCrowd();
        var layout = new TrackLayout(track);
        _layout = layout;
        _world = TrackBuilder.Build(layout);
        _startLights = _world.FindChild("StartLights", true, false) as StartLightsGantry;
        _marshalFlags = _world.FindChild("MarshalFlags", true, false) as MarshalFlags;
        _tvCrews = _world.FindChild("TvCrews", true, false) as TvCrews;
        _flagPanels = _world.FindChild("FlagPanels", true, false) as FlagPanels;
        AddChild(_world);
        ApplyLighting(track.TimeOfDay, track.Biome);
        return layout;
    }

    private void ApplyLighting(TimeOfDay timeOfDay, TrackBiome biome)
    {
        var sky = new ProceduralSkyMaterial();
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
        };

        _sun.SkyMode = DirectionalLight3D.SkyModeEnum.LightAndSky;
        if (timeOfDay == TimeOfDay.Twilight)
        {
            // Sunset into night: WeatherEffects moves the sky, sun, ambient light and floodlights along
            // DayCycle as the session goes on (see UpdateDayPhase); start from the sunset look.
            env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
            DayCycle.Apply(DayCycle.Sample(0), env, sky, _sun);
            env.GlowEnabled = true;
            env.GlowBloom = 0.05f;
            env.GlowHdrThreshold = 1.0f;
        }
        else switch (timeOfDay)
        {
            case TimeOfDay.Night:
                sky.SkyTopColor = new Color("#0b1026");
                sky.SkyHorizonColor = new Color("#1d2a4a");
                sky.GroundHorizonColor = new Color("#1d2a4a");
                sky.GroundBottomColor = new Color("#05070f");
                env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
                env.AmbientLightColor = new Color("#5a6ca6");
                env.AmbientLightEnergy = 0.4f;
                // Floodlit circuit: a cool white key light from high above, the surroundings left darker.
                _sun.LightColor = new Color("#eef2ff");
                _sun.LightEnergy = 1.2f;
                _sun.RotationDegrees = new Vector3(-75, 20, 0);
                // It stands for the floodlights: no sun drawn in the night sky.
                _sun.SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly;
                break;
            case TimeOfDay.Evening:
                sky.SkyTopColor = new Color("#3b4f8a");
                sky.SkyHorizonColor = new Color("#eeac7c");
                sky.GroundHorizonColor = new Color("#eeac7c");
                env.AmbientLightEnergy = 0.8f;
                _sun.LightColor = new Color("#ffc58a");
                _sun.LightEnergy = 1.1f;
                _sun.RotationDegrees = new Vector3(-22, 120, 0);
                break;
            default:
                sky.SkyTopColor = new Color("#4a90d9");
                sky.SkyHorizonColor = biome == TrackBiome.Desert ? new Color("#e8d6b0") : new Color("#bcd8f0");
                // Neutral, slightly warm fill instead of the blue sky ambient, so foliage reads green rather than teal.
                env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
                env.AmbientLightColor = new Color("#d9dccb");
                env.AmbientLightEnergy = 0.55f;
                _sun.LightColor = Colors.White;
                _sun.LightEnergy = 1.25f;
                _sun.RotationDegrees = new Vector3(-55, -35, 0);
                break;
        }
        // Below the horizon the sky is the same colour as the fog, so there is no "edge" to see past the world.
        sky.GroundHorizonColor = sky.SkyHorizonColor;
        sky.GroundBottomColor = sky.SkyHorizonColor;
        sky.SunAngleMax = 30;

        // Depth fog in the sky's horizon colour hides where the world ends; its range follows the camera (see UpdateFog).
        env.FogEnabled = true;
        env.FogMode = Godot.Environment.FogModeEnum.Depth;
        env.FogLightColor = sky.SkyHorizonColor;
        env.FogLightEnergy = timeOfDay switch
        {
            TimeOfDay.Night => 0.45f,
            TimeOfDay.Evening => 0.8f,      // a warm haze, not an orange wall
            TimeOfDay.Twilight => DayCycle.Sample(0).FogEnergy,
            _ => 1f,
        };
        env.FogDensity = 1f;
        env.FogSkyAffect = 1f;
        env.FogDepthCurve = 1.0f; // linear: thickens steadily instead of all at the end
        if (timeOfDay == TimeOfDay.Night)
        {
            // Floodlights and gantry lamps bloom softly against the night sky.
            env.GlowEnabled = true;
            env.GlowIntensity = 0.9f;
            env.GlowBloom = 0.05f;
            env.GlowHdrThreshold = 1.0f;
        }
        _environment.Environment = env;
        AddHorizonPlane(sky.SkyHorizonColor);
        _weatherFx.Configure(env, _sun, timeOfDay, TrackBuilder.FloodlightMaterial);
    }

    /// <summary>
    /// A huge flat plane in the fog colour just below the lowest ground, so beyond the terrain's edge the
    /// view meets "more land" melting into the fog rather than empty sky.
    /// </summary>
    private StandardMaterial3D? _horizonMaterial;

    private void AddHorizonPlane(Color color)
    {
        if (_world == null || _layout == null) return;
        float y = _layout.TerrainMinHeight - 1.5f;
        var plane = new MeshInstance3D
        {
            Name = "HorizonPlane",
            Mesh = new PlaneMesh { Size = new Vector2(40000, 40000) },
            Position = new Vector3(_layout.MidPoint.X, y, _layout.MidPoint.Z),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = _horizonMaterial = new StandardMaterial3D
            {
                AlbedoColor = color,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
        };
        _world.AddChild(plane);
    }

    /// <summary>Starts the fog just past the circuit for the current camera, so the track stays clear and the horizon fades.</summary>
    private void UpdateFog()
    {
        var env = _environment.Environment;
        if (env == null || _layout == null) return;
        float d = _camera.SubjectDistance;
        if (_camera.Mode == CameraMode.Overview)
        {
            // Clear over the circuit, solid a short way past its edge (the terrain goes on for another 160 m).
            float radius = Mathf.Max(_layout.Size.X, _layout.Size.Z) * 0.5f;
            env.FogDepthBegin = Mathf.Sqrt(d * d + radius * radius) - 10f;
            env.FogDepthEnd = Mathf.Sqrt(d * d + (radius + 70f) * (radius + 70f));
        }
        else if (_camera.Mode == CameraMode.Onboard)
        {
            // From the cockpit the view runs far down the straights: haze from 45 m, solid by 170 m
            // (still inside the 160 m of terrain beyond the track edge plus the track itself).
            env.FogDepthBegin = 45f;
            env.FogDepthEnd = 170f;
        }
        else
        {
            // Close cameras: haze starts just behind the followed car and is solid well before the world ends.
            env.FogDepthBegin = d + 30f;
            env.FogDepthEnd = d + 130f;
        }
    }

    public override void _ExitTree()
    {
        GraphicsSettings.Detach();
        if (_remote != null) Menu.GameServices.RealtimeMessage -= OnRealtime;
    }

    public override void _Process(double delta)
    {
        GraphicsSettings.Update(delta);
        UpdateLive(delta);
        if (_engine.IsRunning)
        {
            _raceClock += delta;
            _accumulator += delta;
            // Cap catch-up after a hitch (e.g. app resumed from background) instead of fast-forwarding.
            if (_accumulator > RaceEngine.TickIntervalSeconds * 5) _accumulator = RaceEngine.TickIntervalSeconds * 5;
            while (_accumulator >= RaceEngine.TickIntervalSeconds && _engine.IsRunning)
            {
                _accumulator -= RaceEngine.TickIntervalSeconds;
                _engine.Tick();
            }
        }

        if (_curr == null || _history.Count == 0) return;
        int count = _history.Count;
        var h3 = _history[count - 1];
        var h2 = count >= 2 ? _history[count - 2] : h3;
        var h1 = count >= 3 ? _history[count - 3] : h2;
        var h0 = count >= 4 ? _history[count - 4] : h1;
        float alpha = _engine.IsRunning ? (float)(_accumulator / RaceEngine.TickIntervalSeconds) : 1f;
        double frameSimSeconds = _engine.IsRunning || _engine.IsFinished ? delta * RaceEngine.TimeScale * _engine.Speed : 0;

        _pitCrews?.Setup(h2.Snapshot.Cars, _views);
        _pitCrews?.Update(h2.Snapshot.Cars, _views, frameSimSeconds);
        foreach (var car in h2.Snapshot.Cars)
        {
            var c1 = h1.Cars.GetValueOrDefault(car.CarId, car);
            _views[car.CarId].Update(
                h0.Cars.GetValueOrDefault(car.CarId, c1), c1, car, h3.Cars.GetValueOrDefault(car.CarId, car),
                alpha, frameSimSeconds, (float)delta);
        }

        AnimateIncidents(_engine.IsRunning || _engine.IsFinished ? (float)delta : 0);
        _safetyCarView?.Update(h1.Snapshot.SafetyCar, h2.Snapshot.SafetyCar, alpha, (float)delta);

        var followed = _views[_followedCarId];
        _audio.Running = _engine.IsRunning;
        // Map view: far from every car, so play the general circuit ambience instead (a little under TV too).
        float ambience = _camera.Mode switch { CameraMode.Overview => 1f, CameraMode.Tv => 0.25f, _ => 0f };
        int carsOut = 0;
        float kmhSum = 0;
        foreach (var c in h2.Snapshot.Cars)
        {
            if (c.Retired || c.InGarage || c.Status != CarStatus.Racing) continue;
            carsOut++;
            kmhSum += (float)c.Speed;
        }
        _audio.SetAmbience(ambience, carsOut > 0 ? kmhSum / carsOut : 0, carsOut, (float)delta);
        GameAudio.Doppler = _engine.Speed <= 1;
        foreach (var (id, view) in _views) view.Followed = id == _followedCarId;
        if (_tvCrews != null)
        {
            _filmed.Clear();
            foreach (var c in h2.Snapshot.Cars)
                if (!c.Retired && !c.InGarage && !c.PitLane) _filmed[c.CarId] = _views[c.CarId].Position;
            _tvCrews.Update(_filmed, _followedCarId, (float)delta);
        }
        if (_camera.Mode == CameraMode.Onboard)
            _camera.FollowOnboard(followed.Root.GlobalTransform, followed.OnboardEye, (float)delta, followed.SpeedKmh, followed.Kerb, followed.Mistake != MistakeKind.None, _engine.IsRunning);
        else
            _camera.Follow(followed.Position, followed.Heading, (float)delta);
        float impact = followed.TakeImpact();
        foreach (var view in _views.Values) view.TakeImpact(); // (the others' hits don't wait for the camera)
        _camera.ShakeImpact(_camera.Mode == CameraMode.Overview ? 0 : impact, (float)delta);
        UpdateFog();
        if (_curr != null) UpdateDayPhase(_curr);
        if (_curr != null) _weatherFx.UpdateWeather(_curr.Weather, _camera, delta);
        if (_environment.Environment is { } lit) CarShadow.SetLight(_sun, lit);
        // Sunset into night: the land beyond the terrain keeps melting into the (changing) fog colour.
        if (_layout?.Def.TimeOfDay == TimeOfDay.Twilight && _horizonMaterial != null && _environment.Environment is { } envNow)
            _horizonMaterial.AlbedoColor = envNow.FogLightColor;
        _pools.UpdateLights(GetViewport().GetCamera3D(), _weatherFx.LightsLevel, _weatherFx.PoolStrength, delta);
        // At night the track shines on its own (the floodlights alone left it too dark).
        TrackBuilder.SetTrackGlow(_weatherFx.TrackGlow);
    }

    private bool _nightShown;
    /// <summary>Debug / screenshots: pins the sunset-to-night phase.</summary>
    public static float? PhaseOverride { get; set; }

    /// <summary>
    /// Circuits raced from sunset into the night (Yas Marina): how far into the evening the session is, from
    /// 0 (the sun on the horizon) to 1 (full night under the floodlights). Practice and the race start at
    /// sunset, like the real 17:00 sessions, and it is dark well before the flag; qualifying (18:00) starts
    /// in the blue hour and ends at night.
    /// </summary>
    private void UpdateDayPhase(RaceSnapshot snapshot)
    {
        if (_layout?.Def.TimeOfDay != TimeOfDay.Twilight) return;
        float phase;
        var session = snapshot.Session;
        if (session == null || session.Type == SessionType.Race)
        {
            float laps = snapshot.TotalLaps > 0 ? (snapshot.CurrentLap - 1 + 0.5f) / snapshot.TotalLaps : 0;
            if (snapshot.Status == RaceStatus.Formation) laps = 0;
            if (snapshot.Status == RaceStatus.Finished) laps = 1;
            phase = Mathf.Clamp(laps / 0.6f, 0, 1);
        }
        else
        {
            double length = session.SegmentLength > 0 ? session.SegmentLength : 3600;
            float within = Mathf.Clamp(1f - (float)(session.TimeRemaining / length), 0, 1);
            if (session.Type == SessionType.Qualifying)
            {
                int segment = session.Segment.Length > 0 && char.IsDigit(session.Segment[^1]) ? session.Segment[^1] - '1' : 0;
                phase = 0.55f + 0.45f * Mathf.Clamp((segment + within) / 3f, 0, 1);
            }
            else phase = 0.8f * within;
        }
        if (PhaseOverride is { } forced) phase = forced;
        _weatherFx.SetDayPhase(phase);
        bool night = phase > 0.6f;
        if (night != _nightShown) { _nightShown = night; _hud.SetTimeOfDay(night ? TimeOfDay.Night : TimeOfDay.Evening); }
    }

    /// <summary>The result of a simulated session, held back until its panel has played.</summary>
    private RaceSnapshot? _heldSnapshot;

    private void OnSnapshot(RaceSnapshot snapshot)
    {
        if (_hud.Simulating) { _heldSnapshot = snapshot; return; }
        _curr = snapshot;
        _history.Add((snapshot, snapshot.Cars.ToDictionary(c => c.CarId)));
        if (_history.Count > 4) _history.RemoveAt(0);
        _hud.UpdateSnapshot(snapshot);
        _startLights?.SetLit(snapshot.StartLights);
        if (snapshot.StartLights > _lightsShown && snapshot.StartLights <= 5) _audio.StartLight();
        _lightsShown = snapshot.StartLights;
        UpdateIncidents(snapshot);
        UpdateFlags(snapshot);
        if (!Live && _stage == SessionType.Race && snapshot.Status == RaceStatus.Finished && !_leagueReported && !_leagueReporting) ReportLeagueRace(snapshot);
        _hud.SetRunning(_engine.IsRunning, _engine.IsFinished);
        _hud.SetOrders(_followedCarId != null ? _engine.PlayerOrders(_followedCarId) : null);
    }

    /// <summary>
    /// A car that has just stopped by the track gets its marshals (<see cref="RecoveryCrew"/>), who push it out of
    /// the way. Once they are gone, so is the car, as soon as nobody is looking.
    /// </summary>
    private void UpdateIncidents(RaceSnapshot snapshot)
    {
        foreach (var car in snapshot.Cars)
        {
            if (!car.Retired || _retiredSeen.Contains(car.CarId) || !_views.TryGetValue(car.CarId, out var view)) continue;
            // Let the car finish sliding to a stop on screen before the marshals run to it.
            if (!_retiredAt.TryGetValue(car.CarId, out double since)) { _retiredAt[car.CarId] = _raceClock; continue; }
            if (_raceClock - since < 1.5) continue;
            _retiredSeen.Add(car.CarId);
            var crew = new RecoveryCrew(_layout!, view, car.CarId.GetHashCode());
            _world.AddChild(crew);
            _incidents[car.CarId] = crew;
            _lastIncident = view.Position;
        }
    }

    private void AnimateIncidents(float delta)
    {
        foreach (var (id, crew) in _incidents.ToList())
        {
            crew.Update(delta);
            if (!crew.Done) continue;
            if (_views.TryGetValue(id, out var view))
            {
                _lastIncident = null;
                var camera = GetViewport().GetCamera3D();
                bool seen = camera != null && camera.GlobalPosition.DistanceTo(view.Position) < 90f && camera.IsPositionInFrustum(view.Position);
                if (seen) continue;
                view.Removed = true;
            }
            crew.QueueFree();
            _incidents.Remove(id);
        }
    }

    /// <summary>Marshals' flags: yellow at the incident (everywhere under SC/VSC), red flag, blue for lapped cars.</summary>
    private void UpdateFlags(RaceSnapshot snapshot)
    {
        var cars = new List<(Vector3, bool)>();
        foreach (var car in snapshot.Cars)
            if (car.BlueFlag && !car.PitLane && _views.TryGetValue(car.CarId, out var view)) cars.Add((view.Position, true));
        _marshalFlags?.Update(snapshot.Status, cars, _lastIncident);
        _flagPanels?.Update(snapshot.Status, cars, _lastIncident);
    }

    private void Follow(string carId)
    {
        if (!_views.ContainsKey(carId)) return;
        _followedCarId = carId;
        _hud.FollowedCarId = carId;
        if (_curr != null) _hud.UpdateSnapshot(_curr, true);
        _hud.SetOrders(_engine.PlayerOrders(carId));
        if (_camera.Mode == CameraMode.Overview)
        {
            _camera.SetMode(CameraMode.Tv);
            _hud.SetCameraMode(_camera.Mode);
        }
    }

    /// <summary>Public controls (for tests, debug tools or a future menu).</summary>
    public void GoToNextSession() => NextSession();

    /// <summary>
    /// "Simular": a race is worked out lap by lap (not run in the background) and played back on a panel in a
    /// few seconds; practice and qualifying run their clock quickly behind a "simulating" panel.
    /// </summary>
    public async void SimulateCurrentSession()
    {
        if (Live || _engine.IsFinished || _hud.Simulating) return;
        _hud.ConfirmStrategyPicker();
        _engine.Pause();
        if (_engine is RaceEngine race && !race.IsTimed)
        {
            var cars = (_curr?.Cars ?? System.Array.Empty<RaceCarState>()).ToDictionary(c => c.CarId, c => (c.DriverId, c.TeamId));
            string team = _curr?.PlayerTeamId ?? "";
            _hud.ShowSimulationBusy("SIMULANDO LA CARRERA");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var laps = race.SimulateCalculated();
            _hud.PlaySimulation(laps, _curr?.TotalLaps ?? laps.Count, cars, team, ReleaseHeldSnapshot);
            return;
        }
        _hud.ShowSimulationBusy(_stage == SessionType.Qualifying ? "SIMULANDO LA CLASIFICACIÓN" : "SIMULANDO LOS LIBRES");
        // One frame for the panel to show before the work.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _engine.SimulateToEnd();
        _hud.HideSimulation(ReleaseHeldSnapshot);
    }

    private void ReleaseHeldSnapshot()
    {
        if (_heldSnapshot is { } s) { _heldSnapshot = null; OnSnapshot(s); }
        _hud.SetRunning(false, true);
    }

    public void SetCameraMode(CameraMode mode)
    {
        _camera.SetMode(mode);
        _hud.SetCameraMode(mode);
    }

    public void SetSimulationSpeed(int speed)
    {
        if (Live) return;
        _engine.SetSpeed(speed);
        _hud.SetSpeed(_engine.Speed);
    }

    public void SelectTrack(string trackId)
    {
        if (Live) return;
        TrackId = trackId;
        StartRace();
    }

    /// <summary>The dry tyre a player car would go onto from the rain: its plan's next dry one, else the medium.</summary>
    private TyreCompound NextDryCompound(string carId)
    {
        int done = _engine.PlayerCars().FirstOrDefault(c => c.CarId == carId)?.PitStopCount ?? 0;
        return _engine.Strategy(carId)?.Skip(done).Select(s => s.Compound).FirstOrDefault(c => !WeatherModel.IsWetTyre(c), TyreCompound.Medium) ?? TyreCompound.Medium;
    }

    private void TogglePause()
    {
        if (Live || _engine.IsFinished || _engine.InIntermission) return;
        if (_hud.StrategyPickerOpen) { _hud.ConfirmStrategyPicker(); return; }
        if (_engine.IsRunning) _engine.Pause();
        else _engine.Resume();
        _hud.SetRunning(_engine.IsRunning, false);
    }

    public override void _Notification(int what)
    {
        // Auto-pause when the app goes to the background on Android/iOS.
        if (what == NotificationApplicationPaused && _engine is { IsRunning: true, IsLive: false })
        {
            _engine.Pause();
            _hud.SetRunning(false, false);
        }
    }
}

/// <summary>
/// Safety car visual: the GT coupé made in Blender (tools/blender/make_vehicles.py) with its light bar on the
/// roof, whose lamps flash while the lights are on. Falls back to the Kenney sports car with a bar on top.
/// </summary>
public sealed class SafetyCarView
{
    public const string Model = "res://assets/props/safety_car.glb";
    private readonly TrackLayout _layout;
    private readonly StandardMaterial3D _lightMaterial;
    private readonly WheelRig _rig = new(0.148f, 1.13f);
    private Vector3? _last;
    private double _time;

    public SafetyCarView(Node3D parent, TrackLayout layout)
    {
        _layout = layout;
        _lightMaterial = new StandardMaterial3D
        {
            AlbedoColor = new Color("#ff9d00"),
            EmissionEnabled = true,
            Emission = new Color("#ff9d00"),
            EmissionEnergyMultiplier = 3f,
        };
        string? model = ResourceLoader.Exists(Model) ? Model : null;
        if (model != null)
        {
            // Already in game units: the same scale as the F1 car.
            Root = ModelLibrary.Instance(model, 1f);
            foreach (var mi in Root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                for (int k = 0; mi.Mesh != null && k < mi.Mesh.GetSurfaceCount(); k++)
                    if (mi.Mesh.SurfaceGetMaterial(k)?.ResourceName == "SCLights") mi.SetSurfaceOverrideMaterial(k, _lightMaterial);
        }
        else
        {
            Root = ModelLibrary.Instance(ModelLibrary.CarKit + "sedan-sports.glb", 0.9f);
            Root.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.9f, 0.12f, 0.22f) },
                MaterialOverride = _lightMaterial,
                Position = new Vector3(0, 1.3f, -0.1f),
            });
        }
        Root.Name = "SafetyCar";
        Root.Visible = false;
        parent.AddChild(Root);
        var shadow = CarShadow.Create(CarShadow.SafetyCar, lit: true);
        shadow.Scale = Vector3.One / Root.Scale;
        Root.AddChild(shadow);
        foreach (var wheel in Root.FindChildren("Wheel_*", nameof(Node3D), true, false).OfType<Node3D>())
            _rig.Add(wheel, Root, ((string)wheel.Name).StartsWith("Wheel_F"));
    }

    public Node3D Root { get; }

    public void Update(SafetyCarState prev, SafetyCarState curr, float alpha, float delta)
    {
        Root.Visible = curr.Active;
        if (!curr.Active) { _last = null; return; }

        double from = prev.Active ? prev.Progress : curr.Progress;
        double step = RaceMath.ForwardProgressDistance(from, curr.Progress);
        if (step > 0.5) step = 0; // wrapped backwards: snap
        double progress = RaceMath.WrapProgress(from + step * alpha);

        float lateral = curr.InPitLane ? _layout.PitLateral(progress) : 0;
        var (pos, heading, pitch) = _layout.Pose(progress, lateral, 0.06f);
        Root.Position = pos;
        Root.Rotation = new Vector3(pitch, TrackLayout.YawOf(heading), 0);
        float travelled = _last is { } last ? pos.DistanceTo(last) : 0;
        _last = pos;
        if (travelled is > 0.001f and < 5f) _rig.Update(travelled, WheelRig.Bend(_layout, progress), 0, false, delta);

        _time += delta;
        bool on = curr.LightsOn && (int)(_time * 4) % 2 == 0;
        _lightMaterial.EmissionEnergyMultiplier = on ? 3.5f : 0f;
        _lightMaterial.AlbedoColor = on ? new Color("#ff9d00") : new Color("#5a3a00");
    }
}
