using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Race HUD in the style of Motorsport Manager Mobile:
/// <list type="bullet">
/// <item>a compact timing tower on the left (tap a row to follow that car, tap the header to switch
/// interval / gap to leader);</item>
/// <item>two pit-wall cards on the right, one per player driver, with portrait, position, lap, tyres,
/// gaps, a driving-mode stepper (− / +) and the box call (tap the card to follow that driver);</item>
/// <item>a control bar at the bottom: menu, camera, pause, lap progress and simulation speed;</item>
/// <item>race-control messages and overtake / pit toasts at the top.</item>
/// </list>
/// Built in code, touch-first, safe-area aware.
/// </summary>
public partial class RaceHud : CanvasLayer
{
    // Palette: F1 broadcast graphics — carbon black panels, F1 red accent, white type.
    private static readonly Color Carbon = new(0.082f, 0.082f, 0.118f, 0.9f);     // #15151E
    private static readonly Color CarbonDeep = new(0.05f, 0.05f, 0.07f, 0.94f);
    private static readonly Color CarbonRow = new(0.13f, 0.13f, 0.17f, 0.88f);
    private static readonly Color CarbonRowAlt = new(0.105f, 0.105f, 0.14f, 0.88f);
    private static readonly Color BlueFlagColor = new("#3d8bff");
    private static readonly Color F1Red = new("#e10600");
    private static readonly Color Cyan = new("#4fd1d9");
    private static readonly Color Muted = new(1, 1, 1, 0.6f);
    private static readonly Color Ink = new("#15151e");
    private static readonly Color Gain = new("#2ecc71");
    private static readonly Color Loss = new("#ff4d4d");
    private static readonly Color Amber = new("#ffc400");
    private static readonly Color TyreSoft = new("#ff3b30");
    private static readonly Color TyreMedium = new("#ffd400");
    private static readonly Color TyreHard = new("#f2f2f2");
    private static readonly Color Drs = new("#2ecc71");

    private const double ToastLifetime = 5.0;
    private const double RaceControlLifetime = 5.5;
    private const double PositionFlashSeconds = 4.0;
    /// <summary>Folder with driver portraits: <c>{rosterId}.png</c> or <c>{surname}.png</c> (lower case, no accents).</summary>
    public const string PortraitFolder = "res://assets/drivers/";
    /// <summary>Art pack with driver portraits (per team suit) and team logos.</summary>
    public const string ArtPack = "res://assets/others/yvuiwcbjkczvamggskvt/";

    private static readonly CameraMode[] CameraCycle = { CameraMode.Chase, CameraMode.Onboard, CameraMode.Tv, CameraMode.Overview };

    private FontFile _regular = null!, _semi = null!, _bold = null!, _black = null!, _wide = null!;

    private MarginContainer _root = null!;
    private Label _sessionLabel = null!;
    private Label _lapSmall = null!;
    private Label _modeLabel = null!;
    private PanelContainer _flagBanner = null!;
    private Label _flagLabel = null!;
    private VBoxContainer _rowsBox = null!;
    private Control _towerList = null!;
    private Button _panelsPill = null!;
    private bool _panelsHidden;
    private PanelContainer _raceControl = null!;
    private Label _raceControlText = null!;
    private VBoxContainer _toasts = null!;
    private VBoxContainer _cardsBox = null!;
    private ScrollContainer _cardsScroll = null!;
    private Label _lapBar = null!;
    private ProgressBar _lapProgress = null!;
    private IconButton _pauseButton = null!;
    private Button _cameraPill = null!;
    private IconButton _speedButton = null!;
    private PanelContainer _menu = null!;
    private Button _dofButton = null!;
    private Button _soundButton = null!;
    private Button _qualityButton = null!;
    private double _lastFill = -1;
    private const double HudRefreshSeconds = 0.1;
    private Button _fpsButton = null!;
    private PanelContainer _podium = null!;
    private VBoxContainer _podiumRows = null!;
    private Label _podiumNote = null!;
    private Label _podiumTitle = null!;
    private Button _podiumButton = null!;
    private PanelContainer _results = null!;
    private Label _resultsTitle = null!;
    private Label _resultsSubtitle = null!;
    private VBoxContainer _resultsRows = null!;
    private Button _resultsButton = null!;
    private string _resultsKey = "";
    private readonly Dictionary<string, TyreCompound> _compoundChoice = new();
    private static readonly TyreCompound[] AllCompounds = { TyreCompound.Soft, TyreCompound.Medium, TyreCompound.Hard, TyreCompound.Intermediate, TyreCompound.Wet };

    private StartLightsView _startLights = null!;
    private double _lightsOutAt = -100;
    private readonly List<Row> _rows = new();
    private readonly List<DriverCard> _cards = new();
    private readonly List<(Control Item, double Born)> _toastItems = new();
    private readonly Dictionary<string, (int Position, int Delta, double At)> _positionChanges = new();
    private readonly Dictionary<string, Texture2D?> _portraits = new();
    private double _time;
    private double _raceControlBorn = -100;
    private double _greenUntil;
    private RaceStatus _lastStatus = RaceStatus.Formation;
    private bool _showLeaderGap;
    private RaceSnapshot? _last;
    private int _speed = 1;
    private CameraMode _cameraMode = CameraMode.Tv;
    private string _trackName = "";

    public event Action<string>? CarSelected;
    public event Action? PauseToggled;
    public event Action<int>? SpeedSelected;
    public event Action<CameraMode>? CameraSelected;
    public event Action? TrackCycled;
    public event Action? DepthOfFieldToggled;
    public event Action? SoundToggled;
    public event Action? QualityCycled;
    public event Action? FpsCycled;
    public event Action? RestartRequested;
    /// <summary>Pit-wall order for one of the player's cars.</summary>
    public event Action<string, DriverMode>? DriverModeSelected;
    public event Action<string>? PitToggled;
    /// <summary>Practice / qualifying: send a car out of the garage on the chosen compound.</summary>
    /// <summary>Send a car out: compound, and whether on a new set (qualifying).</summary>
    public event Action<string, TyreCompound, bool>? SendOutRequested;
    /// <summary>Qualifying: the sets a car has left, and its out-lap preparation.</summary>
    public Func<string, IReadOnlyList<TyreSet>>? TyreSetsProvider;
    public Func<string, OutLapPrep>? PrepProvider;
    public event Action<string, OutLapPrep>? PrepChanged;
    /// <summary>Practice / qualifying: call a car back to the garage.</summary>
    public event Action<string>? CallInRequested;
    /// <summary>Session-end panel: go to the next session (or the next qualifying segment).</summary>
    public event Action? NextRequested;
    /// <summary>Menu: simulate the rest of the current session at once.</summary>
    public event Action? SimulateRequested;
    /// <summary>Back to the menus (league or home).</summary>
    public event Action? MainMenuRequested;
    /// <summary>Cycle the weekend's weather: the circuit's climate, dry, wet (restarts the weekend).</summary>
    public event Action? ClimateCycled;
    private Button _climateButton = null!;

    public void SetClimate(RaceController.ClimateMode mode, Domain.Track.WeatherProfile climate) =>
        _climateButton.Text = mode switch
        {
            RaceController.ClimateMode.Dry => "CLIMA: SECO",
            RaceController.ClimateMode.Wet => "CLIMA: LLUVIA",
            _ => $"CLIMA: CIRCUITO ({climate.RainChance * 100:0}% LLUVIA)",
        };

    public string? FollowedCarId { get; set; }

    /// <summary>Current orders of a player car (mode, box call); null for AI cars. Set by the controller.</summary>
    public Func<string, (DriverMode Mode, bool PitRequested)?>? OrdersProvider { get; set; }
    /// <summary>The energy mode the player has ordered for a car (null = not a player car).</summary>
    public Func<string, EnergyMode?>? EnergyProvider { get; set; }
    /// <summary>The player changed how a car uses its battery.</summary>
    public event Action<string, EnergyMode>? EnergyModeSelected;
    /// <summary>The player orders a car to save fuel (or to stop saving).</summary>
    public event Action<string, bool>? FuelSaveSelected;
    /// <summary>Team orders: priority for this car over its teammate (true) or no orders (false).</summary>
    public event Action<string, bool>? PrioritySelected;

    private sealed class Row
    {
        public required Button Button;
        public required ColorRect Change;
        public required Label Position;
        public required ColorRect TeamBar;
        public required Label Name;
        public required Label Badge;
        public required Label Gap;
        public required Label Tyre;
        public string CarId = "";
    }

    private sealed class DriverCard
    {
        public required PanelContainer Panel;
        public required Button Header;
        public required TextureRect Portrait;
        public required Label Initials;
        public required ColorRect PortraitBg;
        public required Label Position;
        public required ColorRect TeamBar;
        public required Label Name;
        public required Label Lap;
        public required Label ModeValue;
        public required HBoxContainer ModeDots;
        public required Button Minus;
        public required Button Plus;
        public required Label Tyre;
        public required Label TyreState;
        public required Label Ahead;
        public required Label Behind;
        public required Button Box;
        public required TextureRect Logo;
        public required Label Title;
        public required Label AheadCaption;
        public required Label BehindCaption;
        public required Label ModeCaption;
        public required Button SetupButton;
        public required HBoxContainer EnergyRow;
        public required ProgressBar Battery;
        public required Label BatteryText;
        public required Button EnergyButton;
        public HBoxContainer? FuelRow;
        public Label? FuelText;
        public Button? FuelButton;
        public required HBoxContainer QualiRow;
        public required Button SetButton;
        public required Button PrepButton;
        public required HBoxContainer TempRow;
        public required ProgressBar TempBar;
        public required Label TempText;
        public required Label Info;
        public EnergyMode? ShownEnergy;
        public string CarId = "";
        /// <summary>The last time through each sector and the last lap (see RaceHud.Timing).</summary>
        public Label[]? Sectors;
        /// <summary>Team orders (race): give this driver priority over his teammate.</summary>
        public Button? PriorityButton;
        /// <summary>The compact card (RaceHud.Quick); the full card opens on a tap.</summary>
        public Control? Quick;
        public Label? LastLapTime;
        public string PortraitKey = "";
        public bool Followed;
        /// <summary>Main action (send out / call in / box) shown alone when the card is collapsed.</summary>
        public Button CompactBox = null!;
        public bool Collapsed;
        /// <summary>Height of the card when expanded (measured while it is).</summary>
        public float FullHeight;
    }

    public static string Code(Driver d) => d.Code;

    public override void _Ready()
    {
        Layer = 10;
        // The web client's racing fonts, as in the menus: Formula1 Regular/Bold for text and figures,
        // Formula1 Wide for the big titles. Titillium stays as the fallback.
        static FontFile Load(string path, string fallback) => GD.Load<FontFile>(path) ?? GD.Load<FontFile>(fallback);
        _regular = Load("res://assets/fonts/f1/Formula1-Regular.ttf", "res://assets/fonts/TitilliumWeb-Regular.ttf");
        _semi = _regular;
        _bold = Load("res://assets/fonts/f1/Formula1-Bold.ttf", "res://assets/fonts/TitilliumWeb-Bold.ttf");
        _black = _bold;
        _wide = Load("res://assets/fonts/f1/Formula1-Wide.ttf", "res://assets/fonts/TitilliumWeb-Black.ttf");

        _root = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = BuildTheme() };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        ApplySafeArea();
        GetViewport().SizeChanged += ApplySafeArea;

        var columns = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        columns.AddThemeConstantOverride("separation", 18);
        _root.AddChild(columns);
        _towerColumn = BuildTower();
        columns.AddChild(_towerColumn);
        columns.AddChild(BuildCenter());
        columns.AddChild(BuildCards());

        BuildPodium();
        BuildResults();
        BuildTiming();
        BuildStrategyWindow();
        AddChild(BuildForecastPanel());
        BuildViewTabs();
        BuildSetupPanel();
        ApplySafeArea();
    }

    public override void _Process(double delta)
    {
        _time += delta;
        UpdateRadio();
        for (int i = _toastItems.Count - 1; i >= 0; i--)
        {
            var (item, born) = _toastItems[i];
            double age = _time - born;
            if (age > ToastLifetime)
            {
                item.QueueFree();
                _toastItems.RemoveAt(i);
                continue;
            }
            item.Modulate = new Color(1, 1, 1, (float)Math.Clamp(Math.Min(age * 5, (ToastLifetime - age) / 0.6), 0, 1));
        }

        double rcAge = _time - _raceControlBorn;
        // (A full-screen window over the race hides the banner and the toasts.)
        bool overlay = _timing.Visible || _forecastPanel.Visible;
        _raceControl.Visible = rcAge < RaceControlLifetime && !overlay;
        _toasts.Visible = !overlay;
        _raceControl.Modulate = new Color(1, 1, 1, (float)Math.Clamp(Math.Min(rcAge * 5, (RaceControlLifetime - rcAge) / 0.6), 0, 1));

        if (_last != null) UpdateFlag(_last.Status);
        // Keep the dark gantry on screen for a moment after the lights go out.
        if (_startLights.Visible && _startLights.Lit < 0 && _time - _lightsOutAt > 1.4) _startLights.Visible = false;
    }

    // ---------- Layout: timing tower ----------

    private Control BuildTower()
    {
        var tower = Box(new VBoxContainer { CustomMinimumSize = new Vector2(360, 0) }, 4);
        tower.MouseFilter = Control.MouseFilterEnum.Ignore;

        // Session header: tap to switch interval / gap to leader.
        var header = new Button { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(150, 0), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
            header.AddThemeStyleboxOverride(state, Style(state == "pressed" ? Carbon.Lightened(0.1f) : CarbonDeep, 6, 16, 6));
        header.Pressed += () =>
        {
            _showLeaderGap = !_showLeaderGap;
            if (_last != null) UpdateSnapshot(_last, true);
        };
        var hv = Fill(new VBoxContainer(), false);
        hv.AddThemeConstantOverride("separation", 0);
        hv.Alignment = BoxContainer.AlignmentMode.Center;
        _sessionLabel = Text("CARRERA", _bold, 24, Colors.White);
        header.AddThemeStyleboxOverride("normal", Style(CarbonDeep, 6, 16, 6, null, F1Red));
        _sessionLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _lapSmall = Text("Vuelta 1/30", _semi, 18, Muted);
        _lapSmall.HorizontalAlignment = HorizontalAlignment.Center;
        hv.AddChild(_sessionLabel);
        hv.AddChild(_lapSmall);
        header.AddChild(hv);
        hv.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        header.CustomMinimumSize = new Vector2(190, 72);
        var headerRow = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 6);
        headerRow.AddChild(header);
        headerRow.AddChild(BuildWeatherBadge());
        tower.AddChild(headerRow);

        _flagBanner = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _flagLabel = Text("", _black, 20, Colors.Black);
        _flagLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _flagBanner.AddChild(_flagLabel);
        tower.AddChild(_flagBanner);

        var list = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        list.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.0f }, 0, 0, 0));
        var v = Box(new VBoxContainer(), 0);
        var caption = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        caption.AddThemeStyleboxOverride("panel", Style(CarbonDeep, 0, 12, 1));
        _modeLabel = Text("INTERVALO", _bold, 13, Muted);
        _modeLabel.HorizontalAlignment = HorizontalAlignment.Right;
        caption.AddChild(_modeLabel);
        v.AddChild(caption);
        var scroll = new TouchScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        // Rows stretch so the tower always fills the full height; it only scrolls if the screen is too short.
        _rowsBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _rowsBox.AddThemeConstantOverride("separation", 1);
        scroll.AddChild(_rowsBox);
        v.AddChild(scroll);
        list.AddChild(v);
        tower.AddChild(list);
        _towerList = list;
        return tower;
    }

    // ---------- Layout: centre (messages + control bar) ----------

    private Control BuildCenter()
    {
        var col = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        col.AddThemeConstantOverride("separation", 8);

        // Race start: the five red lights.
        // Room for the view tabs (CARRERA · TIEMPOS · CLIMA) at the top centre.
        col.AddChild(new Control { CustomMinimumSize = new Vector2(0, ViewTabsHeight), MouseFilter = Control.MouseFilterEnum.Ignore });
        _startLights = new StartLightsView { Visible = false, CustomMinimumSize = new Vector2(430, 112), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        col.AddChild(_startLights);

        // Race control banner (top centre).
        _raceControl = new PanelContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        _raceControl.AddThemeStyleboxOverride("panel", Style(CarbonDeep, 6, 0, 0));
        var rc = new HBoxContainer();
        rc.AddThemeConstantOverride("separation", 0);
        rc.AddChild(new ColorRect { Color = Amber, CustomMinimumSize = new Vector2(6, 0) });
        var rcPad = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) rcPad.AddThemeConstantOverride($"margin_{side}", 18);
        rcPad.AddThemeConstantOverride("margin_top", 4);
        rcPad.AddThemeConstantOverride("margin_bottom", 6);
        var rcText = new VBoxContainer();
        rcText.AddThemeConstantOverride("separation", 0);
        rcText.AddChild(Text("DIRECCIÓN DE CARRERA", _bold, 13, Muted));
        _raceControlText = Text("", _bold, 24, Colors.White);
        rcText.AddChild(_raceControlText);
        rcPad.AddChild(rcText);
        rc.AddChild(rcPad);
        _raceControl.AddChild(rc);
        col.AddChild(_raceControl);

        _toasts = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        _toasts.AddThemeConstantOverride("separation", 6);
        col.AddChild(_toasts);

        col.AddChild(Spacer(vertical: true));
        col.AddChild(BuildRadio());

        _menu = BuildMenu();
        col.AddChild(_menu);
        col.AddChild(BuildControlBar());
        return col;
    }

    /// <summary>Bottom bar: menu, camera (dots = which camera), pause, lap + race progress, speed (dots = which speed).</summary>
    private Control BuildControlBar()
    {
        var bar = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        bar.AddThemeStyleboxOverride("panel", Style(Carbon, 10, 10, 8));
        var h = Box(new HBoxContainer(), 10);

        // Just the essentials: the menu (camera, panels and settings), pause, the lap and the speed. The
        // timing and the water level are the tabs at the top.
        h.AddChild(new IconButton(IconKind.Menu, () => _menu.Visible = !_menu.Visible, 0, F1Red));
        _pauseButton = new IconButton(IconKind.Pause, () => PauseToggled?.Invoke(), 0, F1Red);
        h.AddChild(_pauseButton);

        var lap = Box(new VBoxContainer { CustomMinimumSize = new Vector2(210, 0) }, 2);
        lap.Alignment = BoxContainer.AlignmentMode.Center;
        _lapBar = Text("VUELTA 1/30", _black, 28, Colors.White);
        lap.AddChild(_lapBar);
        _lapProgress = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(190, 6), MouseFilter = Control.MouseFilterEnum.Ignore };
        _lapProgress.AddThemeStyleboxOverride("background", Style(new Color(1, 1, 1, 0.18f), 3, 0, 0));
        _lapProgress.AddThemeStyleboxOverride("fill", Style(Colors.White, 3, 0, 0));
        lap.AddChild(_lapProgress);
        var lapPad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        lapPad.AddThemeConstantOverride("margin_left", 8);
        lapPad.AddChild(lap);
        h.AddChild(lapPad);

        _speedButton = new IconButton(IconKind.Fast, () =>
        {
            int i = Array.IndexOf(RaceEngine.Speeds, _speed);
            SpeedSelected?.Invoke(RaceEngine.Speeds[(i + 1) % RaceEngine.Speeds.Length]);
        }, RaceEngine.Speeds.Length, F1Red);
        h.AddChild(_speedButton);
        bar.AddChild(h);
        return bar;
    }

    private void TogglePanels()
    {
        _panelsHidden = !_panelsHidden;
        _towerList.Visible = !_panelsHidden;
        if (_last != null) _cardsScroll.Visible = _cardsBox.Visible = !_panelsHidden && _last.Status != RaceStatus.Finished;
        else _cardsScroll.Visible = _cardsBox.Visible = !_panelsHidden;
        _panelsPill.Text = _panelsHidden ? "PANELES: OCULTOS" : "PANELES: SÍ";
    }

    /// <summary>Menu opened from the bar: change circuit, depth of field, restart.</summary>
    private PanelContainer BuildMenu()
    {
        var menu = new PanelContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        menu.AddThemeStyleboxOverride("panel", Style(CarbonDeep, 10, 10, 10));
        // Wraps onto a second row on narrower screens instead of running off the edge.
        var h = new HFlowContainer { CustomMinimumSize = new Vector2(860, 0), Alignment = FlowContainer.AlignmentMode.Center };
        h.AddThemeConstantOverride("h_separation", 8);
        h.AddThemeConstantOverride("v_separation", 8);
        // Camera (cycles: car, onboard, TV, map) and the side panels, out of the bottom bar.
        _cameraPill = Pill("CÁMARA: TV", NextCamera, 230);
        h.AddChild(_cameraPill);
        _panelsPill = Pill("PANELES: SÍ", () => { _menu.Visible = false; TogglePanels(); }, 230);
        h.AddChild(_panelsPill);
        _trackPill = Pill("CIRCUITO  ›", () => { _menu.Visible = false; TrackCycled?.Invoke(); }, 200);
        h.AddChild(_trackPill);
        _dofButton = Pill("DESENFOQUE: NO", () => DepthOfFieldToggled?.Invoke(), 230);
        h.AddChild(_dofButton);
        _soundButton = Pill("SONIDO: SÍ", () => SoundToggled?.Invoke(), 190);
        h.AddChild(_soundButton);
        _qualityButton = Pill("GRÁFICOS: ALTA", () => QualityCycled?.Invoke(), 220);
        h.AddChild(_qualityButton);
        _fpsButton = Pill("FPS: 60", () => FpsCycled?.Invoke(), 140);
        h.AddChild(_fpsButton);
        _simulatePill = Pill("SIMULAR SESIÓN", () => { _menu.Visible = false; SimulateRequested?.Invoke(); }, 230);
        h.AddChild(_simulatePill);
        _newGpPill = Pill("NUEVO GP", () => { _menu.Visible = false; RestartRequested?.Invoke(); }, 170);
        h.AddChild(_newGpPill);
        h.AddChild(Pill("MENÚ PRINCIPAL", () => { _menu.Visible = false; MainMenuRequested?.Invoke(); }, 230));
        _climateButton = Pill("CLIMA: SEGÚN CIRCUITO", () => { _menu.Visible = false; ClimateCycled?.Invoke(); }, 300);
        h.AddChild(_climateButton);
        menu.AddChild(h);
        return menu;
    }

    // ---------- Layout: pit-wall driver cards ----------

    private Control BuildCards()
    {
        _cardsBox = Box(new VBoxContainer { CustomMinimumSize = new Vector2(330, 0), MouseFilter = Control.MouseFilterEnum.Ignore }, 12);
        // Two qualifying cards are taller than a landscape phone: scroll them instead of stretching the HUD
        // (an over-tall column pushed the timing tower and the control bar off the bottom of the screen).
        var scroll = new TouchScroll
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            CustomMinimumSize = new Vector2(330, 0),
            MouseFilter = Control.MouseFilterEnum.Pass,
            ScrollDeadzone = 12,
        };
        scroll.AddChild(_cardsBox);
        _cardsScroll = scroll;
        return scroll;
    }

    private DriverCard CreateCard()
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop, ClipContents = true };
        panel.AddThemeStyleboxOverride("panel", Style(new Color(0.07f, 0.075f, 0.1f, 0.94f), 12, 0, 0, new Color(1, 1, 1, 0.08f)));
        var v = Box(new VBoxContainer(), 0);

        // Header (tap to follow): position, team bar, surname, lap — portrait on the right.
        var header = new Button { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 96) };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
            header.AddThemeStyleboxOverride(state, Style(state == "pressed" ? CarbonRow.Lightened(0.1f) : CarbonDeep with { A = 0.0f }, 10, 0, 0));
        var hh = Fill(new HBoxContainer());
        hh.AddThemeConstantOverride("separation", 0);
        var info = Fill(new VBoxContainer(), false);
        info.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        info.Alignment = BoxContainer.AlignmentMode.End;
        var infoPad = Fill(new MarginContainer(), false);
        infoPad.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        infoPad.ClipContents = true;
        foreach (var (side, value) in new[] { ("left", 14), ("bottom", 8), ("top", 8), ("right", 6) }) infoPad.AddThemeConstantOverride($"margin_{side}", value);
        var line = Fill(new HBoxContainer(), false);
        line.AddThemeConstantOverride("separation", 8);
        // The position on a white tile, as on the TV graphics.
        var pos = Text("1º", _black, 22, Ink);
        pos.HorizontalAlignment = HorizontalAlignment.Center;
        var posTile = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(44, 34), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        posTile.AddThemeStyleboxOverride("panel", Style(Colors.White, 6, 4, 0));
        posTile.AddChild(pos);
        var bar = new ColorRect { CustomMinimumSize = new Vector2(4, 26), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        var name = Text("", _black, 24, Colors.White);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        name.CustomMinimumSize = new Vector2(20, 0);
        line.AddChild(posTile);
        line.AddChild(bar);
        line.AddChild(name);
        var lapRow = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 8);
        var chip = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(46, 28) };
        chip.AddThemeStyleboxOverride("panel", Style(new Color(1, 1, 1, 0.95f), 4, 4, 2));
        var logo = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(38, 24), MouseFilter = Control.MouseFilterEnum.Ignore };
        chip.AddChild(logo);
        // Long texts clip instead of widening the header and pushing the portrait out.
        var lap = Text("VUELTA 1", _bold, 14, Muted);
        lap.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        lap.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        lap.CustomMinimumSize = new Vector2(20, 0);
        lapRow.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        chip.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        lapRow.AddChild(chip);
        lapRow.AddChild(lap);
        info.AddChild(line);
        info.AddChild(lapRow);
        infoPad.AddChild(info);
        hh.AddChild(infoPad);

        var frame = new PanelContainer { CustomMinimumSize = new Vector2(84, 84), MouseFilter = Control.MouseFilterEnum.Ignore, ClipContents = true, SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        // The photo sits inside the card on its own rounded tile (clipped to this shape).
        var mask = Style(Colors.White, 8, 0, 0);
        frame.AddThemeStyleboxOverride("panel", mask);
        frame.ClipChildren = CanvasItem.ClipChildrenMode.Only;
        var portraitBg = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddChild(portraitBg);
        var initials = Text("", _black, 40, new Color(1, 1, 1, 0.9f));
        initials.HorizontalAlignment = HorizontalAlignment.Center;
        frame.AddChild(initials);
        var portrait = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddChild(portrait);
        var framePad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (var side in new[] { "top", "right", "bottom" }) framePad.AddThemeConstantOverride($"margin_{side}", 6);
        framePad.AddChild(frame);
        hh.AddChild(framePad);
        header.AddChild(hh);
        v.AddChild(header);

        // Body: strategy.
        var body = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        body.AddThemeStyleboxOverride("panel", Style(CarbonRow, 0, 14, 10));
        var b = Box(new VBoxContainer(), 6);
        var title = Text("ESTRATEGIA", _black, 18, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var titleRow = Box(new HBoxContainer(), 6);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        titleRow.AddChild(title);
        var priority = new Button { Text = "PRIORIDAD", ToggleMode = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(124, 34), Visible = false };
        priority.AddThemeFontSizeOverride("font_size", 13);
        priority.AddThemeStyleboxOverride("normal", Style(new Color("#26303d"), 6, 6, 2));
        priority.AddThemeStyleboxOverride("pressed", Style(Amber, 6, 6, 2));
        priority.AddThemeStyleboxOverride("hover_pressed", Style(Amber, 6, 6, 2));
        priority.AddThemeColorOverride("font_pressed_color", Ink);
        priority.AddThemeColorOverride("font_hover_pressed_color", Ink);
        titleRow.AddChild(priority);
        b.AddChild(titleRow);
        var (sectorRow, sectorLabels, lastLapLabel) = BuildSectorStrip();
        b.AddChild(sectorRow);

        Label lastCaption = null!;
        (Label Value, HBoxContainer Row) StatRow(string caption)
        {
            var row = Box(new HBoxContainer(), 6);
            var c = Text(caption, _bold, 15, Muted);
            lastCaption = c;
            c.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            var value = Text("-", _bold, 17, Colors.White);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(c);
            row.AddChild(value);
            b.AddChild(row);
            return (value, row);
        }
        var (tyre, tyreRow) = StatRow("NEUMÁTICO");
        var tyreState = Text("", _bold, 13, Muted);
        tyreRow.AddChild(tyreState);
        tyreRow.MoveChild(tyreState, 1);
        var (ahead, _) = StatRow("DELANTE");
        var aheadCaption = lastCaption;
        var (behind, _) = StatRow("DETRÁS");
        var behindCaption = lastCaption;
        var (modeValue, _) = StatRow("MODO");
        var modeCaption = lastCaption;

        var dots = Box(new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter }, 10);
        // Three driving modes in the race; five compounds (with the rain tyres) in practice and qualifying.
        for (int i = 0; i < 5; i++)
            dots.AddChild(new ColorRect { CustomMinimumSize = new Vector2(10, 10), MouseFilter = Control.MouseFilterEnum.Ignore });
        b.AddChild(dots);

        var steps = Box(new HBoxContainer(), 10);
        var minus = StepButton("−");
        var plus = StepButton("+");
        // Practice: the set-up screen opens from between the two steppers.
        var setupButton = new Button { Text = "REGLAJE", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 54), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.6f, Visible = false };
        setupButton.AddThemeFontSizeOverride("font_size", 18);
        setupButton.AddThemeStyleboxOverride("normal", Style(new Color("#3a2a6b"), 6, 6, 6));
        setupButton.AddThemeStyleboxOverride("hover", Style(new Color("#4a3788"), 6, 6, 6));
        steps.AddChild(minus);
        steps.AddChild(setupButton);
        steps.AddChild(plus);
        b.AddChild(steps);

        // Power unit: battery level and how it is used (race only; tap to cycle the mode).
        var energyRow = Box(new HBoxContainer(), 8);
        var batteryCaption = Text("BATERÍA", _bold, 15, Muted);
        batteryCaption.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        energyRow.AddChild(batteryCaption);
        var battery = new ProgressBar { MinValue = 0, MaxValue = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 12), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        battery.AddThemeStyleboxOverride("background", Style(new Color(1, 1, 1, 0.14f), 4, 0, 0));
        battery.AddThemeStyleboxOverride("fill", Style(Cyan, 4, 0, 0));
        energyRow.AddChild(battery);
        var batteryText = Text("80%", _bold, 15, Colors.White);
        batteryText.CustomMinimumSize = new Vector2(44, 0);
        batteryText.HorizontalAlignment = HorizontalAlignment.Right;
        batteryText.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        energyRow.AddChild(batteryText);
        var energyButton = new Button { Text = "EQUILIBRADO", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(132, 40) };
        energyButton.AddThemeFontSizeOverride("font_size", 14);
        energyRow.AddChild(energyButton);
        b.AddChild(energyRow);

        // Race fuel: what's left against what the race needs, and the order to save it (lift and coast).
        var fuelRow = Box(new HBoxContainer(), 8);
        var fuelCaption = Text("GASOLINA", _bold, 15, Muted);
        fuelCaption.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        fuelRow.AddChild(fuelCaption);
        var fuelText = Text("", _bold, 15, Colors.White);
        fuelText.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fuelText.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        fuelRow.AddChild(fuelText);
        var fuelButton = new Button { Text = "AHORRAR", ToggleMode = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(132, 40) };
        fuelButton.AddThemeFontSizeOverride("font_size", 14);
        fuelRow.AddChild(fuelButton);
        b.AddChild(fuelRow);

        // Qualifying: which set (new / used) and how to prepare it on the out-lap; tyre temperature on track.
        var qualiRow = Box(new HBoxContainer { Visible = false }, 8);
        Button QualiButton(string text)
        {
            var q = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 46), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            q.AddThemeFontSizeOverride("font_size", 15);
            q.AddThemeStyleboxOverride("normal", Style(new Color("#26303d"), 6, 6, 4));
            q.AddThemeStyleboxOverride("hover", Style(new Color("#303c4c"), 6, 6, 4));
            q.AddThemeStyleboxOverride("pressed", Style(new Color("#1d2530"), 6, 6, 4));
            q.AddThemeStyleboxOverride("disabled", Style(new Color("#20262e"), 6, 6, 4));
            q.AddThemeColorOverride("font_disabled_color", new Color(1, 1, 1, 0.3f));
            return q;
        }
        var setButton = QualiButton("NUEVO ×4");
        var prepButton = QualiButton("SALIDA: NORMAL");
        qualiRow.AddChild(setButton);
        qualiRow.AddChild(prepButton);
        b.AddChild(qualiRow);
        var tempRow = Box(new HBoxContainer { Visible = false }, 8);
        var tempCaption = Text("TEMP.", _bold, 15, Muted);
        tempCaption.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        tempRow.AddChild(tempCaption);
        var tempBar = new ProgressBar { MinValue = 0, MaxValue = 60, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 12), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        tempBar.AddThemeStyleboxOverride("background", Style(new Color(1, 1, 1, 0.14f), 4, 0, 0));
        tempRow.AddChild(tempBar);
        var tempText = Text("--°", _bold, 15, Colors.White);
        tempText.CustomMinimumSize = new Vector2(52, 0);
        tempText.HorizontalAlignment = HorizontalAlignment.Right;
        tempText.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        tempRow.AddChild(tempText);
        b.AddChild(tempRow);
        var qualiInfo = Text("", _semi, 13, Muted);
        qualiInfo.HorizontalAlignment = HorizontalAlignment.Center;
        qualiInfo.Visible = false;
        b.AddChild(qualiInfo);

        var box = new Button { Text = "LLAMAR A BOX", ToggleMode = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 50) };
        box.AddThemeFontSizeOverride("font_size", 18);
        b.AddChild(box);
        body.AddChild(b);
        v.AddChild(body);
        panel.AddChild(v);

        var card = new DriverCard
        {
            Panel = panel, Header = header, Portrait = portrait, Initials = initials, PortraitBg = portraitBg,
            Position = pos, TeamBar = bar, Name = name, Lap = lap, ModeValue = modeValue, ModeDots = dots,
            Minus = minus, Plus = plus, Tyre = tyre, TyreState = tyreState, Ahead = ahead, Behind = behind, Box = box, Logo = logo,
            Title = title, AheadCaption = aheadCaption, BehindCaption = behindCaption, ModeCaption = modeCaption,
            SetupButton = setupButton,
            EnergyRow = energyRow, Battery = battery, BatteryText = batteryText, EnergyButton = energyButton,
            QualiRow = qualiRow, SetButton = setButton, PrepButton = prepButton, TempRow = tempRow, TempBar = tempBar, TempText = tempText, Info = qualiInfo,
        };
        card.FuelRow = fuelRow;
        card.FuelText = fuelText;
        card.FuelButton = fuelButton;
        fuelButton.Toggled += on => FuelSaveSelected?.Invoke(card.CarId, on);
        BuildQuick(card, v);
        card.Sectors = sectorLabels;
        card.PriorityButton = priority;
        priority.Pressed += () => PrioritySelected?.Invoke(card.CarId, priority.ButtonPressed);
        card.LastLapTime = lastLapLabel;
        // Collapsed card (two cards taller than the screen): only the header and the main action.
        var compact = new Button { ToggleMode = true, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 50), Visible = false };
        compact.AddThemeFontSizeOverride("font_size", 18);
        compact.Pressed += () => BoxPressed(card);
        v.AddChild(compact);
        card.CompactBox = compact;
        setButton.Pressed += () => ToggleSet(card);
        prepButton.Pressed += () => CyclePrep(card);
        energyButton.Pressed += () => CycleEnergy(card);
        setupButton.Pressed += () => ShowSetup(card.CarId);
        header.Pressed += () =>
        {
            // A tap opens this driver's full card (and closes it again); the other stays compact.
            _detailCarId = _detailCarId == card.CarId ? null : card.CarId;
            _expandedCarId = card.CarId;
            CarSelected?.Invoke(card.CarId);
            if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
        };
        minus.Pressed += () => Step(card, -1);
        plus.Pressed += () => Step(card, +1);
        box.Pressed += () => BoxPressed(card);
        BuildTabs(card, v, body);
        return card;
    }

    private Button StepButton(string text)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 54), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        b.AddThemeFontOverride("font", _black);
        b.AddThemeFontSizeOverride("font_size", 34);
        b.AddThemeStyleboxOverride("normal", Style(new Color(0.22f, 0.22f, 0.25f, 0.95f), 6, 0, 0));
        b.AddThemeStyleboxOverride("hover", Style(new Color(0.28f, 0.28f, 0.32f, 0.95f), 6, 0, 0));
        b.AddThemeStyleboxOverride("pressed", Style(F1Red, 6, 0, 0));
        b.AddThemeStyleboxOverride("disabled", Style(new Color(0.14f, 0.14f, 0.17f, 0.8f), 6, 0, 0));
        b.AddThemeColorOverride("font_disabled_color", new Color(1, 1, 1, 0.25f));
        return b;
    }

    private static readonly DriverMode[] Modes = { DriverMode.Conserve, DriverMode.Normal, DriverMode.Push };

    private bool Timed => _last?.Session is { IsTimed: true };

    /// <summary>The − / + stepper: driving mode in the race, tyre choice in the garage in practice and qualifying.</summary>
    private void Step(DriverCard card, int step)
    {
        if (Timed)
        {
            var current = ChosenCompound(card.CarId);
            int i = Math.Clamp(Array.IndexOf(AllCompounds, current) + step, 0, AllCompounds.Length - 1);
            _compoundChoice[card.CarId] = AllCompounds[i];
            if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
            return;
        }
        StepMode(card, step);
    }

    private TyreCompound ChosenCompound(string carId) =>
        _compoundChoice.TryGetValue(carId, out var c) ? c
        : _weather.Calls is { } wet ? wet // the conditions' tyre until the player picks one
        : _last?.Session?.Type == SessionType.Practice ? TyreCompound.Medium : TyreCompound.Soft;

    private readonly Dictionary<string, bool> _newSetChoice = new();

    private bool WantsNew(string carId) => !_newSetChoice.TryGetValue(carId, out var n) || n;

    /// <summary>Qualifying: new set or the least worn used one (of the chosen compound).</summary>
    private void ToggleSet(DriverCard card)
    {
        _newSetChoice[card.CarId] = !WantsNew(card.CarId);
        if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
    }

    private static readonly OutLapPrep[] PrepCycle = { OutLapPrep.Gentle, OutLapPrep.Normal, OutLapPrep.Aggressive };

    private void CyclePrep(DriverCard card)
    {
        var current = PrepProvider?.Invoke(card.CarId) ?? OutLapPrep.Normal;
        PrepChanged?.Invoke(card.CarId, PrepCycle[(Array.IndexOf(PrepCycle, current) + 1) % PrepCycle.Length]);
        if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
    }

    /// <summary>
    /// Qualifying controls on a driver card: the set for the next run (new ×N / used with its wear), the
    /// out-lap preparation, the tyre temperature against its window while on track, and what the session
    /// offers right now (track still to gain, cars out there, runs left).
    /// </summary>
    private void FillQualifying(DriverCard card, RaceCarState car, SessionInfo session, bool canAct)
    {
        bool quali = session.Type == SessionType.Qualifying && !car.Eliminated;
        card.QualiRow.Visible = quali;
        card.Info.Visible = quali && car.InGarage;
        card.TempRow.Visible = quali && !car.InGarage;
        if (!quali) return;

        var sets = TyreSetsProvider?.Invoke(car.CarId) ?? Array.Empty<TyreSet>();
        var compound = ChosenCompound(car.CarId);
        int fresh = QualifyingTyres.NewCount(sets, compound);
        var used = QualifyingTyres.BestUsed(sets, compound);
        bool wantNew = WantsNew(car.CarId);
        if (wantNew && fresh == 0 && used != null) wantNew = false;
        if (!wantNew && used == null && fresh > 0) wantNew = true;
        _newSetChoice[car.CarId] = wantNew;
        if (car.InGarage)
        {
            card.SetButton.Text = fresh == 0 && used == null ? "SIN JUEGOS"
                : wantNew ? $"NUEVO ×{fresh}" : $"USADO {used!.Wear * 100:0}%";
            card.SetButton.Disabled = !canAct || fresh == 0 || used == null;
            if (fresh == 0 && used == null) card.Box.Disabled = true;
        }
        else
        {
            card.SetButton.Text = car.TyreHeatCycles == 0 ? "JUEGO NUEVO" : $"USADO {car.TyreWear * 100:0}%";
            card.SetButton.Disabled = true;
        }
        var prep = PrepProvider?.Invoke(car.CarId) ?? OutLapPrep.Normal;
        card.PrepButton.Text = $"SALIDA: {QualifyingTyres.Name(prep)}";
        card.PrepButton.Disabled = !canAct || !(car.InGarage || car.Run == RunPhase.OutLap);

        if (!car.InGarage)
        {
            var spec = TyreModel.Spec(car.TyreCompound);
            double rel = car.TyreTemp - (spec.WindowCentre - 30);
            card.TempBar.Value = Math.Clamp(rel, 0, 60);
            var colour = car.TyreTemp < spec.WindowLow ? Cyan : car.TyreTemp > spec.WindowHigh ? Loss : new Color("#3ddc84");
            card.TempBar.AddThemeStyleboxOverride("fill", Style(colour, 4, 0, 0));
            card.TempText.Text = $"{car.TyreTemp:0}°";
            card.TempText.AddThemeColorOverride("font_color", colour);
        }
        else
        {
            double lap = session.BestLap > 0 ? session.BestLap : RaceOrderCalculator.BaseLapSeconds;
            int onTrack = _last?.Cars.Count(c => !c.InGarage && !c.Eliminated) ?? 0;
            int runs = (int)(session.TimeRemaining / (3.1 * lap));
            card.Info.Text = session.TimeRemaining < 1.05 * lap
                ? "NO DA TIEMPO A OTRA VUELTA"
                : $"PISTA +{session.TrackGainLeft:0.00} s AL FINAL · {onTrack} EN PISTA · {Math.Max(runs, 1)} {(runs > 1 ? "INTENTOS" : "INTENTO")}";
        }
    }

    /// <summary>Big button: box call in the race; out of / back to the garage in timed sessions.</summary>
    private void BoxPressed(DriverCard card)
    {
        if (!Timed) { PitToggled?.Invoke(card.CarId); return; }
        var car = _last?.Cars.FirstOrDefault(c => c.CarId == card.CarId);
        if (car == null) return;
        if (car.InGarage) SendOutRequested?.Invoke(card.CarId, ChosenCompound(card.CarId), WantsNew(card.CarId));
        else CallInRequested?.Invoke(card.CarId);
    }

    private static readonly EnergyMode[] EnergyCycle = { EnergyMode.Harvest, EnergyMode.Balanced, EnergyMode.Boost };

    private void CycleEnergy(DriverCard card)
    {
        if (EnergyProvider?.Invoke(card.CarId) is not { } current) return;
        var next = EnergyCycle[(Array.IndexOf(EnergyCycle, current) + 1) % EnergyCycle.Length];
        EnergyModeSelected?.Invoke(card.CarId, next);
        if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
    }

    private static Color EnergyColor(EnergyMode m) => m switch
    {
        EnergyMode.Harvest => new Color("#2ecc71"), EnergyMode.Boost => new Color("#ff8a00"), _ => new Color("#3a4250"),
    };

    private void StepMode(DriverCard card, int step)
    {
        if (OrdersProvider?.Invoke(card.CarId) is not { } orders) return;
        int i = Math.Clamp(Array.IndexOf(Modes, orders.Mode) + step, 0, Modes.Length - 1);
        DriverModeSelected?.Invoke(card.CarId, Modes[i]);
    }

    private void BuildPodium()
    {
        _podium = new PanelContainer { Visible = false, Theme = _root.Theme, CustomMinimumSize = new Vector2(640, 0) };
        _podium.SetAnchorsPreset(Control.LayoutPreset.Center);
        _podium.GrowHorizontal = Control.GrowDirection.Both;
        _podium.GrowVertical = Control.GrowDirection.Both;
        _podium.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.97f }, 10, 0, 0));
        var box = Box(new VBoxContainer(), 0);

        var checks = Box(new HBoxContainer(), 0);
        for (int i = 0; i < 32; i++)
        {
            var col = Box(new VBoxContainer(), 0);
            col.AddChild(new ColorRect { Color = i % 2 == 0 ? Colors.White : Ink, CustomMinimumSize = new Vector2(20, 10), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            col.AddChild(new ColorRect { Color = i % 2 == 0 ? Ink : Colors.White, CustomMinimumSize = new Vector2(20, 10), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            col.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            checks.AddChild(col);
        }
        box.AddChild(checks);

        var pad = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride($"margin_{side}", 28);
        var inner = Box(new VBoxContainer(), 10);
        var title = Text("BANDERA A CUADROS", _wide, 30, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        _podiumTitle = title;
        inner.AddChild(title);
        _podiumRows = Box(new VBoxContainer(), 6);
        inner.AddChild(_podiumRows);
        _podiumNote = Text("", _semi, 17, Colors.White);
        _podiumNote.HorizontalAlignment = HorizontalAlignment.Center;
        _podiumNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _podiumNote.Visible = false;
        inner.AddChild(_podiumNote);
        var again = Pill("NUEVO GRAN PREMIO", () => RestartRequested?.Invoke(), 320);
        _podiumButton = again;
        again.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        inner.AddChild(again);
        pad.AddChild(inner);
        box.AddChild(pad);
        _podium.AddChild(box);
        AddChild(_podium);
    }

    private void ApplySafeArea()
    {
        var window = DisplayServer.WindowGetSize();
        var safe = DisplayServer.GetDisplaySafeArea();
        var visible = GetViewport().GetVisibleRect().Size;
        float sx = window.X > 0 ? visible.X / window.X : 1, sy = window.Y > 0 ? visible.Y / window.Y : 1;
        // On desktop the safe area is the whole screen, not the window: fall back to plain margins.
        bool valid = OS.HasFeature("mobile") && safe.Size.X > 0 && safe.Size.X <= window.X && safe.Size.Y <= window.Y;
        int left = 24, top = 20, right = 24, bottom = 16;
        if (valid)
        {
            left += (int)(safe.Position.X * sx);
            top += (int)(safe.Position.Y * sy);
            right += (int)((window.X - safe.End.X) * sx);
            bottom += (int)((window.Y - safe.End.Y) * sy);
        }
        if (OS.HasFeature("mobile") && window.Y > 0)
        {
            // Rounded screen corners aren't in the safe area: keep the sides clear of them.
            int corner = Menu.MainMenu.RoundedCornerMargin(window, sx);
            left = Math.Max(left, corner);
            right = Math.Max(right, corner);
        }
        _root.AddThemeConstantOverride("margin_left", left);
        _root.AddThemeConstantOverride("margin_top", top);
        _root.AddThemeConstantOverride("margin_right", right);
        _root.AddThemeConstantOverride("margin_bottom", bottom);
        ApplySetupMargins(left, top, right, bottom);
    }

    // ---------- Updates ----------

    public void SetTrackName(string name) => _trackName = name;

    public void SetGraphics(string quality, string fps)
    {
        _qualityButton.Text = $"GRÁFICOS: {quality}";
        _fpsButton.Text = fps;
    }

    public void SetSound(bool on) => _soundButton.Text = on ? "SONIDO: SÍ" : "SONIDO: NO";
    public void SetDepthOfField(bool on) => _dofButton.Text = on ? "DESENFOQUE: SÍ" : "DESENFOQUE: NO";

    private Button _trackPill = null!, _simulatePill = null!, _newGpPill = null!;
    private bool _live;

    /// <summary>
    /// A live online weekend: the server runs it for every manager, so there is no pause, speed, circuit,
    /// weather, simulate or new GP here; the button after a session says when the next one starts.
    /// </summary>
    public void SetLive(bool live)
    {
        _live = live;
        _pauseButton.Visible = !live;
        _speedButton.Visible = !live;
        _trackPill.Visible = _simulatePill.Visible = _newGpPill.Visible = _climateButton.Visible = !live;
    }

    /// <summary>Live weekends: what the results button says (null = its usual text, enabled).</summary>
    public void SetResultsWait(string? text)
    {
        _resultsButton.Disabled = text != null;
        if (text != null) _resultsButton.Text = text;
    }

    public void SetRunning(bool running, bool finished)
    {
        _pauseButton.Kind = running && !finished ? IconKind.Pause : IconKind.Play;
        _pauseButton.QueueRedraw();
    }

    public void SetSpeed(int speed)
    {
        _speed = speed;
        _speedButton.ActiveDot = Array.IndexOf(RaceEngine.Speeds, speed);
        _speedButton.Caption = $"{speed}x";
        _speedButton.QueueRedraw();
    }

    public void SetCameraMode(CameraMode mode)
    {
        _cameraMode = mode;
        _cameraPill.Text = "CÁMARA: " + mode switch { CameraMode.Chase => "COCHE", CameraMode.Onboard => "ONBOARD", CameraMode.Tv => "TV", _ => "MAPA" };
    }

    /// <summary>Refreshes the pit-wall cards (orders changed). The argument is kept for compatibility.</summary>
    public void SetOrders((DriverMode Mode, bool PitRequested)? orders)
    {
        if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
    }

    public void UpdateSnapshot(RaceSnapshot s, bool forceRefresh = false)
    {
        UpdateWeather(s.Weather);
        var previous = _last;
        _last = s;
        if (s.StartLights >= 0)
        {
            _startLights.Visible = true;
            _startLights.Lit = s.StartLights;
            _startLights.QueueRedraw();
        }
        else if (_startLights.Visible && _startLights.Lit >= 0)
        {
            _startLights.Lit = -1;
            _lightsOutAt = _time;
            _startLights.QueueRedraw();
        }
        // Snapshots come 30 times a second; the tower, cards and panels refresh ten times a second, which
        // looks the same and saves a few thousand label updates per second (CPU, garbage) on phones.
        bool force = forceRefresh || previous == null || ReferenceEquals(previous, s) || previous.Status != s.Status || previous.Session?.Type != s.Session?.Type
            || previous.Session?.Intermission != s.Session?.Intermission || previous.Session?.Segment != s.Session?.Segment;
        if (!force && _time - _lastFill < HudRefreshSeconds) return;
        _lastFill = _time;
        var session = s.Session;
        var ordered = s.Cars.OrderBy(c => c.Position).ToList();
        var leader = ordered.FirstOrDefault(c => !c.Retired);
        if (session is { IsTimed: true })
        {
            string clock = Clock(session.TimeRemaining);
            string name = session.Type == SessionType.Practice ? "LIBRES" : session.Segment;
            _sessionLabel.Text = session.Type == SessionType.Practice ? "LIBRES" : $"CLASIF. {session.Segment}";
            _lapSmall.Text = session.TimeRemaining > 0 ? $"Quedan {clock}" : "Bandera a cuadros";
            _lapBar.Text = $"{name}  {clock}";
            double length = session.Type == SessionType.Practice ? SessionDirector.PracticeSeconds
                : SessionDirector.QualifyingSegments.First(q => q.Name == session.Segment).Seconds;
            _lapProgress.Value = Math.Clamp(1 - session.TimeRemaining / length, 0, 1);
            _modeLabel.Text = _showLeaderGap ? "MEJOR VUELTA" : "DIF. A LA MEJOR";
        }
        else
        {
            _sessionLabel.Text = "CARRERA";
            _lapSmall.Text = $"Vuelta {s.CurrentLap}/{s.TotalLaps}";
            _lapBar.Text = $"VUELTA {s.CurrentLap}/{s.TotalLaps}";
            _modeLabel.Text = _showLeaderGap ? "DIF. AL LÍDER" : "INTERVALO";
            _lapProgress.Value = leader == null ? 0 : Math.Clamp((leader.Lap - 1 + leader.Progress) / Math.Max(1, s.TotalLaps), 0, 1);
        }

        foreach (var car in ordered)
        {
            if (_positionChanges.TryGetValue(car.CarId, out var pc) && pc.Position != car.Position)
                _positionChanges[car.CarId] = (car.Position, pc.Position - car.Position, _time);
            else if (!_positionChanges.ContainsKey(car.CarId))
                _positionChanges[car.CarId] = (car.Position, 0, -100);
        }

        EnsureRows(ordered.Count);
        for (int i = 0; i < ordered.Count; i++) FillRow(_rows[i], ordered[i], s, i);
        if (_timing.Visible) FillTiming(s, ordered);
        if (_strategyWindow.Visible) FillStrategyWindow(s);
        UpdateCards(s, ordered);
        UpdateFlag(s.Status);

        UpdateSetupPanel(s);
        bool timed = session is { IsTimed: true };
        _podium.Visible = s.Status == RaceStatus.Finished && !timed;
        if (_podium.Visible) FillPodium(ordered);
        bool results = timed && (s.Status == RaceStatus.Finished || session!.Intermission);
        _results.Visible = results;
        if (results) FillResults(s, ordered);
        else _resultsKey = "";
    }

    /// <summary>A session clock in real seconds (the session runs <see cref="RaceEngine.TimeScale"/> times faster than real time).</summary>
    private static string Clock(double seconds)
    {
        int total = (int)Math.Ceiling(Math.Max(0, seconds / RaceEngine.TimeScale));
        return $"{total / 60:00}:{total % 60:00}";
    }

    private static string Lap(double seconds) => SessionDirector.FormatLap(seconds);

    public void PushEvent(RaceEvent e)
    {
        if (e.Type == RaceEventType.TeamRadio)
        {
            if (e.Radio != null) QueueRadio(e.Radio);
            return;
        }
        if (e.Type is RaceEventType.StatusChanged or RaceEventType.RaceFinished or RaceEventType.RaceStarted)
        {
            _raceControlText.Text = e.Message.ToUpperInvariant();
            _raceControlBorn = _time;
            return;
        }
        if (e.Type == RaceEventType.PitStop && e.CarIds is { Count: 1 } pitIds && _last?.Cars.FirstOrDefault(c => c.CarId == pitIds[0]) is { } pitCar)
        {
            var d = Drivers.Get(pitIds[0]);
            AddToast(Toast(d.TeamId, ("PARADA", _bold, 13, Muted), (Surname(d), _black, 20, Colors.White), ("→", _semi, 18, Muted),
                (TyreName(pitCar.TyreCompound), _black, 18, TyreColor(pitCar.TyreCompound))));
            return;
        }
        if (e.Type != RaceEventType.Overtake || e.CarIds is not { Count: 2 } ids) return;

        var a = Drivers.Get(ids[0]);
        var b = Drivers.Get(ids[1]);
        string pos = e.Message.Contains("P") ? e.Message[e.Message.LastIndexOf('P')..] : "";
        AddToast(Toast(a.TeamId, ("ADELANTAMIENTO", _bold, 13, Muted), (Surname(a), _black, 20, Colors.White), ("a", _semi, 16, Muted),
            (Surname(b), _bold, 20, new Color(1, 1, 1, 0.8f)), (pos, _black, 18, Amber)));
    }

    private PanelContainer Toast(string teamId, params (string Text, Font Font, int Size, Color Color)[] parts)
    {
        var toast = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        // Formula1 has a tighter line height than Titillium: pad the toast so stacked ones don't touch.
        toast.AddThemeStyleboxOverride("panel", Style(CarbonDeep, 6, 0, 3));
        var h = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 10);
        h.AddChild(new ColorRect { Color = new Color(Teams.Get(teamId).Color), CustomMinimumSize = new Vector2(5, 0) });
        foreach (var (text, font, size, color) in parts) h.AddChild(Text(text, font, size, color));
        h.AddChild(new Control { CustomMinimumSize = new Vector2(6, 0) });
        toast.AddChild(h);
        return toast;
    }

    private void AddToast(Control toast)
    {
        _toasts.AddChild(toast);
        _toasts.MoveChild(toast, 0);
        _toastItems.Add((toast, _time));
        while (_toastItems.Count > 3)
        {
            _toastItems[0].Item.QueueFree();
            _toastItems.RemoveAt(0);
        }
    }

    public void ClearEvents()
    {
        foreach (var (item, _) in _toastItems) item.QueueFree();
        _toastItems.Clear();
        _positionChanges.Clear();
        _raceControlBorn = -100;
        ClearRadio();
    }

    private void UpdateFlag(RaceStatus status)
    {
        if (status == RaceStatus.Racing && _lastStatus is RaceStatus.Yellow or RaceStatus.SafetyCar or RaceStatus.Vsc)
            _greenUntil = _time + 3;
        _lastStatus = status;

        (string Text, Color Bg, Color Fg)? flag = status switch
        {
            RaceStatus.Yellow => ("BANDERA AMARILLA", new Color("#ffd400"), Colors.Black),
            RaceStatus.SafetyCar => ("SAFETY CAR", new Color("#ffb000"), Colors.Black),
            RaceStatus.Vsc => ("VIRTUAL SAFETY CAR", new Color("#ffb000"), Colors.Black),
            RaceStatus.RedFlag => ("BANDERA ROJA", new Color("#e10600"), Colors.White),
            RaceStatus.Racing when _time < _greenUntil => ("BANDERA VERDE", new Color("#1fa84f"), Colors.White),
            _ => null,
        };
        _flagBanner.Visible = flag != null;
        if (flag is { } f)
        {
            _flagLabel.Text = f.Text;
            _flagLabel.AddThemeColorOverride("font_color", f.Fg);
            bool blink = status is RaceStatus.Yellow or RaceStatus.SafetyCar && (int)(_time * 2) % 2 == 0;
            _flagBanner.AddThemeStyleboxOverride("panel", Style(blink ? f.Bg.Lightened(0.15f) : f.Bg, 6, 10, 2));
        }
    }

    // ---------- Timing tower rows ----------

    private static string Surname(Driver d) => d.Name.Split(' ')[^1];

    private void EnsureRows(int count)
    {
        while (_rows.Count < count)
        {
            var button = new Button { CustomMinimumSize = new Vector2(0, 36), FocusMode = Control.FocusModeEnum.None, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            var h = Fill(new HBoxContainer());
            h.AddThemeConstantOverride("separation", 8);
            var change = new ColorRect { CustomMinimumSize = new Vector2(3, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
            // Formula1 runs wider than Titillium: a point smaller so surnames and gaps still fit.
            var pos = Text("", _bold, 17, Colors.White);
            pos.CustomMinimumSize = new Vector2(28, 0);
            pos.HorizontalAlignment = HorizontalAlignment.Center;
            var teamBar = new ColorRect { CustomMinimumSize = new Vector2(4, 22), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
            var name = Text("", _bold, 16, Colors.White);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.ClipText = true;
            var badge = Text("", _black, 11, Colors.White);
            var gap = Text("", _semi, 15, Colors.White);
            gap.CustomMinimumSize = new Vector2(86, 0);
            gap.HorizontalAlignment = HorizontalAlignment.Right;
            var tyre = Text("M", _black, 14, TyreMedium);
            tyre.CustomMinimumSize = new Vector2(18, 0);
            tyre.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var c in new Control[] { change, pos, teamBar, name, badge, gap, tyre, new Control { CustomMinimumSize = new Vector2(2, 0), MouseFilter = Control.MouseFilterEnum.Ignore } })
                h.AddChild(c);
            button.AddChild(h);
            var row = new Row { Button = button, Change = change, Position = pos, TeamBar = teamBar, Name = name, Badge = badge, Gap = gap, Tyre = tyre };
            button.Pressed += () => CarSelected?.Invoke(row.CarId);
            _rowsBox.AddChild(button);
            _rows.Add(row);
        }
    }

    private void FillRow(Row row, RaceCarState car, RaceSnapshot s, int index)
    {
        var driver = Drivers.Get(car.DriverId);
        var team = Teams.Get(car.TeamId);
        row.CarId = car.CarId;
        row.Position.Text = car.Position.ToString();
        row.TeamBar.Color = new Color(team.Color);
        row.Name.Text = Surname(driver);
        row.Badge.Text = car.Retired ? "OUT" : car.PitLane ? "PIT" : car.UnderInvestigation ? "INV" : car.BlueFlag ? "AZUL" : car.YieldTo != null ? "CEDE"
            : car.PenaltySeconds > 0 ? $"+{car.PenaltySeconds:0}s" : car.OvertakeActive ? "OVT" : car.Battery < 0.05 ? "BAT" : "";

        bool timed = s.Session is { IsTimed: true };
        double gap = _showLeaderGap ? car.GapToLeader : car.GapToCarAhead;
        if (timed)
        {
            double best = s.Session!.BestLap;
            row.Badge.Text = car.Eliminated || s.Status == RaceStatus.Finished || s.Session.Intermission ? "" : car.Run switch { RunPhase.Garage => "BOX", RunPhase.OutLap => "OUT", RunPhase.InLap => "IN", _ => "" };
            row.Gap.Text = car.BestLap <= 0 ? "SIN TIEMPO"
                : car.Eliminated ? Lap(car.BestLap)
                : car.Position == 1 || _showLeaderGap ? Lap(car.BestLap)
                : $"+{car.BestLap - best:0.000}";
        }
        else if (s.Status == RaceStatus.Formation) row.Gap.Text = "";
        else row.Gap.Text = car switch
        {
            { Retired: true } => "",
            { Position: 1 } => s.Status == RaceStatus.Finished ? "Ganador" : "Líder",
            // At the flag a lapped car shows its laps down (its distance gap is no time gap any more).
            _ when s.Status == RaceStatus.Finished && LapsDown(s, car) > 0 => $"+{LapsDown(s, car)} V",
            _ when car.GapToLeader >= RaceOrderCalculator.BaseLapSeconds && _showLeaderGap => $"+{(int)(car.GapToLeader / RaceOrderCalculator.BaseLapSeconds)} V",
            _ => $"+{gap:0.000}",
        };

        bool followed = car.CarId == FollowedCarId;
        bool player = car.TeamId == s.PlayerTeamId;
        var bg = followed ? new Color(0.92f, 0.94f, 1f, 0.97f) : player ? new Color(team.Color).Darkened(0.55f) with { A = 0.92f } : index % 2 == 0 ? CarbonRow : CarbonRowAlt;
        var fg = followed ? Ink : Colors.White;
        if (car.Retired && !followed) fg = Muted;
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
            row.Button.AddThemeStyleboxOverride(state, Style(state == "pressed" ? bg.Lightened(0.2f) : bg, 0, 0, 0));
        row.Position.AddThemeColorOverride("font_color", fg);
        row.Name.AddThemeColorOverride("font_color", fg);
        row.Gap.AddThemeColorOverride("font_color", followed ? Ink : car.Position == 1 ? Muted : Colors.White);
        row.Badge.AddThemeColorOverride("font_color", car.Retired ? Loss : car.UnderInvestigation && !car.PitLane ? Amber : car.PenaltySeconds > 0 && !car.PitLane && !car.BlueFlag && car.YieldTo == null ? Loss : car.BlueFlag && !car.PitLane ? BlueFlagColor : car.OvertakeActive && !car.PitLane ? Drs : car.Battery < 0.05 ? Loss : Amber);
        if (timed)
        {
            // Qualifying: knock-out zone in red, eliminated cars greyed out.
            int cut = s.Session!.CutOff;
            bool danger = cut > 0 && !car.Eliminated && car.Position > cut;
            if (car.Eliminated && !followed) { row.Name.AddThemeColorOverride("font_color", Muted); row.Gap.AddThemeColorOverride("font_color", Muted); }
            row.Position.AddThemeColorOverride("font_color", danger ? Loss : car.Eliminated && !followed ? Muted : fg);
            row.Badge.AddThemeColorOverride("font_color", car.Run == RunPhase.Garage ? Muted : Amber);
            row.Tyre.Visible = !car.InGarage && !car.Eliminated;
        }
        row.Tyre.Visible = !car.Retired;
        row.Tyre.Text = TyreLetter(car.TyreCompound);
        row.Tyre.AddThemeColorOverride("font_color", TyreColor(car.TyreCompound));

        var (_, delta, at) = _positionChanges.GetValueOrDefault(car.CarId, (car.Position, 0, -100.0));
        row.Change.Color = _time - at < PositionFlashSeconds ? (delta > 0 ? Gain : delta < 0 ? Loss : Colors.Transparent) : Colors.Transparent;
    }

    private static int LapsDown(RaceSnapshot s, RaceCarState car)
    {
        var leader = s.Cars.Where(c => !c.Retired).OrderBy(c => c.Position).FirstOrDefault();
        return leader == null || car.Status != CarStatus.Finished ? 0 : Math.Max(0, leader.Lap - car.Lap);
    }

    // ---------- Pit-wall cards ----------

    private void UpdateCards(RaceSnapshot s, List<RaceCarState> ordered)
    {
        var mine = s.Cars.Where(c => c.TeamId == s.PlayerTeamId).OrderBy(c => c.CarId, StringComparer.Ordinal).ToList();
        while (_cards.Count < mine.Count)
        {
            var card = CreateCard();
            _cardsBox.AddChild(card.Panel);
            _cards.Add(card);
        }
        _cardsScroll.Visible = _cardsBox.Visible = !_panelsHidden && s.Status != RaceStatus.Finished;
        for (int i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            card.Panel.Visible = i < mine.Count;
            if (i < mine.Count) { FillCard(card, mine[i], ordered); FillQuick(card, mine[i], ordered); }
        }
        FitCards(mine.Count);
    }

    /// <summary>Card the player last opened (by tapping its header), expanded when only one fits.</summary>
    private string _expandedCarId = "";
    private string? _lastFollowed;

    /// <summary>
    /// When both cards don't fit the height of the screen (qualifying cards on a landscape phone), only one
    /// stays open: the followed car's, or the one last tapped. The other collapses to its header and its
    /// main action (send out / call in / box), so every driver can always be sent out without scrolling.
    /// Tapping a collapsed header opens it and collapses the other.
    /// </summary>
    private void FitCards(int count)
    {
        FitCompactCards(count);
        return;
        float available = _cardsScroll.Size.Y;
        if (count == 0 || available <= 0) return;
        foreach (var c in _cards.Take(count))
            if (!c.Collapsed) c.FullHeight = c.Panel.GetCombinedMinimumSize().Y;
        float separation = _cardsBox.GetThemeConstant("separation");
        float needed = _cards.Take(count).Sum(c => c.FullHeight) + separation * (count - 1);
        bool compact = count > 1 && needed > available + 1;
        // Following one of the player's cars (from the tower or the camera) opens its card too.
        if (FollowedCarId != _lastFollowed)
        {
            _lastFollowed = FollowedCarId;
            if (_cards.Take(count).Any(c => c.CarId == FollowedCarId)) _expandedCarId = FollowedCarId!;
        }
        string open = _cards.Take(count).Any(c => c.CarId == _expandedCarId) ? _expandedCarId : _cards[0].CarId;
        foreach (var c in _cards.Take(count))
        {
            bool collapse = compact && c.CarId != open;
            var tabs = _tabs[c];
            if (collapse)
            {
                if (tabs.Strip.Visible) tabs.Strip.Visible = false;
                foreach (var page in tabs.Pages) if (page.Visible) page.Visible = false;
                c.CompactBox.Visible = true;
                c.CompactBox.Text = c.Box.Text;
                c.CompactBox.Disabled = c.Box.Disabled;
                if (c.CompactBox.ButtonPressed != c.Box.ButtonPressed) c.CompactBox.SetPressedNoSignal(c.Box.ButtonPressed);
            }
            else if (c.Collapsed)
            {
                tabs.Strip.Visible = true;
                ShowTab(tabs);
                c.CompactBox.Visible = false;
            }
            c.Collapsed = collapse;
        }
    }

    private void FillCard(DriverCard card, RaceCarState car, List<RaceCarState> ordered)
    {
        var driver = Drivers.Get(car.DriverId);
        var team = Teams.Get(car.TeamId);
        var teamColor = new Color(team.Color);
        card.CarId = car.CarId;
        card.Position.Text = car.Retired ? "OUT" : $"{car.Position}º";
        card.TeamBar.Color = teamColor;
        card.Name.Text = Surname(driver);
        card.Lap.Text = car.Retired ? "ABANDONO" : car.PitLane ? "EN BOXES" : $"VUELTA {Math.Max(1, Math.Min(car.Lap, _last?.TotalLaps ?? car.Lap))}";
        FillSectorStrip(card, car, ordered);
        bool followed = car.CarId == FollowedCarId;
        // Only touch the style when it changes: re-applying it 30 times a second disturbs the buttons inside.
        if (card.Followed != followed || card.Panel.GetThemeStylebox("panel") == null)
        {
            card.Followed = followed;
            card.Panel.AddThemeStyleboxOverride("panel", Style(Carbon, 10, 0, 0, followed ? Colors.White : Colors.Transparent));
        }

        // Portrait (or initials on the team colour until photos are added).
        if (card.PortraitKey != driver.Id + driver.Name)
        {
            card.PortraitKey = driver.Id + driver.Name;
            card.Logo.Texture = Logo(team);
            card.Logo.GetParent<Control>().Visible = card.Logo.Texture != null;
            var tex = Portrait(driver);
            card.Portrait.Texture = tex;
            card.Initials.Visible = tex == null;
            var parts = driver.Name.Split(' ');
            card.Initials.Text = $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant();
        }
        card.PortraitBg.Color = teamColor.Darkened(0.15f);

        var spec = TyreModel.Spec(car.TyreCompound);
        card.Tyre.Text = $"{TyreLetter(car.TyreCompound)}  {car.TyreTemp:0}°  {(1 - car.TyreWear) * 100:0}%";
        card.Tyre.AddThemeColorOverride("font_color", TyreColor(car.TyreCompound));
        bool cold = car.TyreTemp < spec.WindowLow, hot = car.TyreTemp > spec.WindowHigh;
        card.TyreState.Text = cold ? "FRÍO" : hot ? "CALIENTE" : "";
        card.TyreState.AddThemeColorOverride("font_color", hot ? Loss : Cyan);
        // Practice / qualifying fill the rest of the card themselves. Each property is set exactly once per
        // refresh: toggling Disabled / Visible off and on again in the same frame cancels a tap in progress.
        FillTabs(card, car);
        // Team orders: only in the race, with the teammate still running.
        if (card.PriorityButton is { } pb)
        {
            bool race = _last?.Session is not { IsTimed: true };
            bool mate = _last?.Cars.Any(c => c.TeamId == car.TeamId && c.CarId != car.CarId && !c.Retired) ?? false;
            bool show = race && mate && !car.Retired;
            if (pb.Visible != show) pb.Visible = show;
            if (pb.ButtonPressed != car.Priority) pb.SetPressedNoSignal(car.Priority);
            string text = car.Priority ? "★ PRIORIDAD" : car.YieldTo != null ? "CEDE" : "PRIORIDAD";
            if (pb.Text != text) pb.Text = text;
        }
        if (_last?.Session is { IsTimed: true } session) { FillTimedCard(card, car, session); return; }
        card.Title.Text = "ÓRDENES";
        card.AheadCaption.Text = "DELANTE";
        card.BehindCaption.Text = "DETRÁS";
        card.ModeCaption.Text = "MODO";
        card.SetupButton.Visible = false;
        card.EnergyRow.Visible = true;
        if (card.FuelRow != null && card.FuelRow.Visible != car.FuelPerLap > 0) card.FuelRow.Visible = car.FuelPerLap > 0;
        // The qualifying controls (set, out-lap, temperature, "no time for another lap") stay on the card
        // after qualifying when the race follows in the same weekend: hide them (only when shown, so a tap
        // in progress isn't cancelled by toggling them every frame).
        if (card.QualiRow.Visible) card.QualiRow.Visible = false;
        if (card.Info.Visible) card.Info.Visible = false;
        if (card.TempRow.Visible) card.TempRow.Visible = false;
        FillEnergy(card, car);
        FillFuel(card, car);
        card.Ahead.Text = car.Position == 1 || car.Retired ? "-" : $"+{car.GapToCarAhead:0.0}";
        var behind = ordered.FirstOrDefault(c => c.Position == car.Position + 1);
        card.Behind.Text = behind == null || behind.Retired || car.Retired ? "-" : $"-{behind.GapToCarAhead:0.0}";

        var orders = OrdersProvider?.Invoke(car.CarId);
        var mode = orders?.Mode ?? car.Mode;
        int modeIndex = Array.IndexOf(Modes, mode);
        card.ModeValue.Text = car.OvertakeActive ? "OVERTAKE" : mode switch { DriverMode.Push => "ATACAR", DriverMode.Conserve => "CONSERVAR", _ => "NORMAL" };
        card.ModeValue.AddThemeColorOverride("font_color", car.OvertakeActive ? Drs : mode switch { DriverMode.Push => Loss, DriverMode.Conserve => Cyan, _ => Colors.White });
        for (int i = 0; i < card.ModeDots.GetChildCount(); i++)
        {
            var dot = (ColorRect)card.ModeDots.GetChild(i);
            dot.Visible = i < 3;
            dot.Color = i == modeIndex ? F1Red : new Color(1, 1, 1, 0.25f);
        }
        bool active = !car.Retired && orders != null && _last?.Status != RaceStatus.Finished;
        card.Minus.Disabled = !active || modeIndex <= 0;
        card.Plus.Disabled = !active || modeIndex >= Modes.Length - 1;
        bool box = orders?.PitRequested ?? car.PitRequested;
        card.Box.Disabled = !active || car.PitLane;
        card.Box.SetPressedNoSignal(box);
        card.Box.Text = car.PitLane ? "EN BOXES" : box ? "BOX ESTA VUELTA" : "LLAMAR A BOX";
    }

    /// <summary>Battery bar and the energy-mode button (the button shows the order, the bar the charge).</summary>
    private void FillEnergy(DriverCard card, RaceCarState car)
    {
        double pct = car.Battery * 100;
        card.Battery.Value = pct;
        card.BatteryText.Text = $"{pct:0}%";
        card.BatteryText.AddThemeColorOverride("font_color", pct < 15 ? Loss : Colors.White);
        var ordered = EnergyProvider?.Invoke(car.CarId) ?? car.Energy;
        if (card.ShownEnergy != ordered)
        {
            // Restyle only on change (re-applying styles every refresh disturbs a tap in progress).
            card.ShownEnergy = ordered;
            card.EnergyButton.Text = EnergyModel.Name(ordered);
            var c = EnergyColor(ordered);
            card.EnergyButton.AddThemeStyleboxOverride("normal", Style(c, 6, 6, 4));
            card.EnergyButton.AddThemeStyleboxOverride("hover", Style(c.Lightened(0.12f), 6, 6, 4));
            card.EnergyButton.AddThemeStyleboxOverride("pressed", Style(c.Darkened(0.15f), 6, 6, 4));
            card.Battery.AddThemeStyleboxOverride("fill", Style(ordered == EnergyMode.Boost ? new Color("#ff8a00") : Cyan, 4, 0, 0));
        }
        bool active = !car.Retired && car.Status != CarStatus.Finished && _last?.Status != RaceStatus.Finished;
        card.EnergyButton.Disabled = !active;
    }

    /// <summary>Fuel left, the margin in laps at the flag, and the "save fuel" order.</summary>
    private void FillFuel(DriverCard card, RaceCarState car)
    {
        if (card.FuelText == null || card.FuelButton == null || car.FuelPerLap <= 0 || _last == null) return;
        int left = Math.Max(0, _last.TotalLaps - car.Lap + 1);
        double margin = FuelModel.MarginLaps(car, left);
        card.FuelText.Text = $"{car.Fuel:0.0} kg · {(margin >= 0 ? "+" : "−")}{Math.Abs(margin):0.0} v";
        card.FuelText.AddThemeColorOverride("font_color", margin < 0 ? Loss : margin < 0.4 ? Amber : Colors.White);
        card.FuelButton.SetPressedNoSignal(car.FuelSave);
        card.FuelButton.Text = car.FuelSave ? "AHORRANDO" : "AHORRAR";
        bool active = !car.Retired && car.Status != CarStatus.Finished && _last.Status != RaceStatus.Finished;
        card.FuelButton.Disabled = !active;
    }

    /// <summary>Practice / qualifying: lap times, what the car is doing, tyre choice and garage in / out.</summary>
    private void FillTimedCard(DriverCard card, RaceCarState car, SessionInfo session)
    {
        card.EnergyRow.Visible = false;
        if (card.FuelRow != null) card.FuelRow.Visible = false;
        bool practice = session.Type == SessionType.Practice;
        card.Title.Text = practice ? "ENTRENAMIENTOS LIBRES" : $"CLASIFICACIÓN · {session.Segment}";
        card.Position.Text = car.BestLap > 0 || car.Eliminated ? $"{car.Position}º" : "–";
        card.SetupButton.Visible = practice;
        card.SetupButton.Disabled = _last?.Status == RaceStatus.Finished;
        card.Lap.Text = practice ? (car.Feedback is { } fb ? $"REGLAJE {fb.Satisfaction:0}%" : "SIN REGLAJE") : car.Eliminated ? "ELIMINADO" : car.Run switch
        {
            RunPhase.Garage => "EN EL GARAJE",
            RunPhase.OutLap => "V. DE SALIDA",
            RunPhase.InLap => "V. DE ENTRADA",
            _ => "VUELTA LANZADA",
        };
        card.AheadCaption.Text = "ÚLTIMA";
        card.Ahead.Text = car.LastLap > 0 ? Lap(car.LastLap) : "-";
        card.BehindCaption.Text = "MEJOR";
        card.Behind.Text = car.BestLap > 0 ? Lap(car.BestLap) : "-";
        bool cutOk = session.CutOff == 0 || car.Position <= session.CutOff;
        card.Behind.AddThemeColorOverride("font_color", car.BestLap > 0 && car.BestLap <= session.BestLap + 1e-9 ? new Color("#b36bff") : Colors.White);

        card.ModeCaption.Text = car.InGarage ? "NEUMÁTICO A MONTAR" : "ESTADO";
        var choice = ChosenCompound(car.CarId);
        if (car.InGarage)
        {
            card.ModeValue.Text = TyreName(choice);
            card.ModeValue.AddThemeColorOverride("font_color", TyreColor(choice));
        }
        else
        {
            card.ModeValue.Text = car.Run switch { RunPhase.OutLap => "CALENTANDO", RunPhase.InLap => "A BOXES", _ => "ATACANDO" };
            card.ModeValue.AddThemeColorOverride("font_color", car.Run == RunPhase.Flying ? Loss : Cyan);
        }
        if (car.InGarage) { card.Tyre.Text = "EN EL GARAJE"; card.Tyre.AddThemeColorOverride("font_color", Muted); card.TyreState.Text = ""; }
        int choiceIndex = Array.IndexOf(AllCompounds, choice);
        for (int i = 0; i < card.ModeDots.GetChildCount(); i++)
        {
            var dot = (ColorRect)card.ModeDots.GetChild(i);
            dot.Visible = i < AllCompounds.Length;
            dot.Color = i == choiceIndex ? TyreColor(AllCompounds[i]) : new Color(1, 1, 1, 0.2f);
        }

        bool over = session.TimeRemaining <= 0 || session.Intermission || _last?.Status == RaceStatus.Finished;
        bool canAct = !car.Eliminated && !over;
        card.Minus.Disabled = !canAct || !car.InGarage || choiceIndex <= 0;
        card.Plus.Disabled = !canAct || !car.InGarage || choiceIndex >= AllCompounds.Length - 1;
        bool returning = !car.Eliminated && !car.InGarage && (car.ReturnToGarage || car.Run == RunPhase.InLap);
        if (card.Box.ButtonPressed != returning) card.Box.SetPressedNoSignal(returning);
        (string text, bool disabled) = car.Eliminated ? ("ELIMINADO", true)
            : car.InGarage ? ("SALIR A PISTA", !canAct)
            : returning ? ("VOLVIENDO AL GARAJE", true)
            : ("VOLVER AL GARAJE", !canAct || car.PitLane);
        card.Box.Text = text;
        card.Box.Disabled = disabled;
        FillQualifying(card, car, session, canAct);
        if (!cutOk && !car.Eliminated) card.Position.AddThemeColorOverride("font_color", Loss);
        else card.Position.AddThemeColorOverride("font_color", Ink);
    }

    // ---------- Session results (practice, qualifying segments) ----------

    private void BuildResults()
    {
        _results = new PanelContainer { Visible = false, Theme = _root.Theme, CustomMinimumSize = new Vector2(620, 0) };
        _results.SetAnchorsPreset(Control.LayoutPreset.Center);
        _results.GrowHorizontal = Control.GrowDirection.Both;
        _results.GrowVertical = Control.GrowDirection.Both;
        _results.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.97f }, 10, 0, 0));
        var box = Box(new VBoxContainer(), 0);
        box.AddChild(new ColorRect { Color = F1Red, CustomMinimumSize = new Vector2(0, 6) });
        var pad = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) pad.AddThemeConstantOverride($"margin_{side}", 24);
        foreach (var side in new[] { "top", "bottom" }) pad.AddThemeConstantOverride($"margin_{side}", 16);
        var inner = Box(new VBoxContainer(), 8);
        _resultsTitle = Text("", _wide, 26, Colors.White);
        _resultsTitle.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_resultsTitle);
        _resultsSubtitle = Text("", _bold, 16, Muted);
        _resultsSubtitle.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(_resultsSubtitle);
        var scroll = new TouchScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(0, 380) };
        _resultsRows = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 2);
        scroll.AddChild(_resultsRows);
        inner.AddChild(scroll);
        _resultsButton = Pill("SIGUIENTE", () => NextRequested?.Invoke(), 340);
        _resultsButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        inner.AddChild(_resultsButton);
        pad.AddChild(inner);
        box.AddChild(pad);
        _results.AddChild(box);
        AddChild(_results);
    }

    private void FillResults(RaceSnapshot s, List<RaceCarState> ordered)
    {
        var session = s.Session!;
        bool practice = session.Type == SessionType.Practice;
        string key = $"{session.Type}{session.Segment}{s.Status}{session.Intermission}";
        if (key == _resultsKey) return;
        _resultsKey = key;

        bool finished = s.Status == RaceStatus.Finished;
        _resultsTitle.Text = practice ? "RESULTADO DE LOS LIBRES"
            : finished ? "PARRILLA DE SALIDA" : $"FIN DE LA {session.Segment}";
        var mine = ordered.Where(c => c.TeamId == s.PlayerTeamId).ToList();
        _resultsSubtitle.Text = practice
            ? "Reglaje: " + string.Join("  ·  ", mine.Select(c => $"{Surname(Drivers.Get(c.DriverId))} {(c.Feedback is { } f ? $"{f.Satisfaction:0}%" : "sin datos")}"))
            : finished ? $"Pole: {Drivers.Get(ordered[0].DriverId).Name}"
            : "En rojo, los eliminados";
        string next = session.Segment switch { "Q1" => "Q2", "Q2" => "Q3", _ => "" };
        _resultsButton.Text = practice ? "IR A LA CLASIFICACIÓN" : finished ? "IR A LA CARRERA" : $"EMPEZAR LA {next}";

        foreach (var child in _resultsRows.GetChildren()) child.QueueFree();
        double best = ordered.Where(c => c.BestLap > 0 && !c.Eliminated).Select(c => c.BestLap).DefaultIfEmpty(0).Min();
        foreach (var car in ordered)
        {
            var driver = Drivers.Get(car.DriverId);
            var team = Teams.Get(car.TeamId);
            bool player = car.TeamId == s.PlayerTeamId;
            bool out_ = !practice && !finished && car.Eliminated;
            var row = new PanelContainer();
            row.AddThemeStyleboxOverride("panel", Style(player ? new Color(team.Color).Darkened(0.55f) with { A = 0.95f } : car.Position % 2 == 0 ? CarbonRowAlt : CarbonRow, 4, 0, 0));
            var h = Box(new HBoxContainer(), 10);
            var p = Text($"{car.Position}", _black, 20, out_ ? Loss : Colors.White);
            p.CustomMinimumSize = new Vector2(44, 0);
            p.HorizontalAlignment = HorizontalAlignment.Center;
            h.AddChild(p);
            h.AddChild(new ColorRect { Color = new Color(team.Color), CustomMinimumSize = new Vector2(5, 0) });
            var name = Text(driver.Name.ToUpperInvariant(), _bold, 18, out_ ? Muted : Colors.White);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.ClipText = true;
            h.AddChild(name);
            h.AddChild(Text(team.ShortName, _semi, 15, Muted));
            string time = car.BestLap <= 0 ? "SIN TIEMPO" : car.Position == 1 || car.Eliminated ? Lap(car.BestLap) : $"+{car.BestLap - best:0.000}";
            var t = Text(time, _semi, 18, Colors.White);
            t.CustomMinimumSize = new Vector2(100, 0);
            t.HorizontalAlignment = HorizontalAlignment.Right;
            h.AddChild(t);
            h.AddChild(new Control { CustomMinimumSize = new Vector2(6, 0) });
            row.AddChild(h);
            _resultsRows.AddChild(row);
        }
    }

    /// <summary>Race podium button: the weekend is over.</summary>
    public void SetPodiumButton(string text) => _podiumButton.Text = text;

    /// <summary>League weekends: points and race finances under the podium (empty hides it).</summary>
    public void SetPodiumNote(string text)
    {
        _podiumNote.Text = text;
        _podiumNote.Visible = text.Length > 0;
    }

    /// <summary>Driver photo (<see cref="DriverArt.Portrait"/>), cached.</summary>
    private Texture2D? Portrait(Driver driver)
    {
        if (_portraits.TryGetValue(driver.Id + driver.Name, out var cached)) return cached;
        var found = DriverArt.Portrait(driver.RosterId, driver.TeamId, driver.Name);
        _portraits[driver.Id + driver.Name] = found;
        return found;
    }

    /// <summary>Team logo from the art pack (png, webp or svg), cached.</summary>
    private Texture2D? Logo(Team team)
    {
        string key = "logo:" + team.Id;
        if (_portraits.TryGetValue(key, out var cached)) return cached;
        Texture2D? found = null;
        if (team.AssetId != "")
            foreach (string ext in new[] { ".png", ".webp", ".svg" })
            {
                string path = $"{ArtPack}teams/{team.AssetId}{ext}";
                if (!ResourceLoader.Exists(path)) continue;
                found = GD.Load<Texture2D>(path);
                break;
            }
        _portraits[key] = found;
        return found;
    }

    private void FillPodium(List<RaceCarState> ordered)
    {
        foreach (var child in _podiumRows.GetChildren()) child.QueueFree();
        foreach (var car in ordered.Where(c => !c.Retired).Take(3))
        {
            var driver = Drivers.Get(car.DriverId);
            var team = Teams.Get(car.TeamId);
            var row = new PanelContainer();
            row.AddThemeStyleboxOverride("panel", Style(car.Position == 1 ? CarbonRow.Lightened(0.08f) : CarbonRow, 6, 0, 0));
            var h = Box(new HBoxContainer(), 14);
            var p = Text($"{car.Position}º", _black, 30, car.Position == 1 ? Amber : Colors.White);
            p.CustomMinimumSize = new Vector2(70, 0);
            p.HorizontalAlignment = HorizontalAlignment.Center;
            h.AddChild(p);
            h.AddChild(new ColorRect { Color = new Color(team.Color), CustomMinimumSize = new Vector2(6, 0) });
            var name = Text(driver.Name.ToUpperInvariant(), _bold, 24, Colors.White);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            h.AddChild(name);
            h.AddChild(Text(team.ShortName, _bold, 20, Muted));
            h.AddChild(new Control { CustomMinimumSize = new Vector2(8, 0) });
            row.AddChild(h);
            _podiumRows.AddChild(row);
        }
    }

    private static string TyreLetter(TyreCompound c) => c switch
    {
        TyreCompound.Soft => "S", TyreCompound.Hard => "H", TyreCompound.Intermediate => "I", TyreCompound.Wet => "W", _ => "M",
    };

    private static string TyreName(TyreCompound c) => c switch
    {
        TyreCompound.Soft => "BLANDO", TyreCompound.Hard => "DURO", TyreCompound.Intermediate => "INTER", TyreCompound.Wet => "LLUVIA", _ => "MEDIO",
    };

    private static Color TyreColor(TyreCompound c) => c switch
    {
        TyreCompound.Soft => TyreSoft, TyreCompound.Hard => TyreHard, TyreCompound.Intermediate => Gain, TyreCompound.Wet => new Color("#3d8bff"), _ => TyreMedium,
    };

    // ---------- Building blocks ----------

    private Theme BuildTheme()
    {
        var theme = new Theme { DefaultFont = _semi, DefaultFontSize = 20 };
        theme.SetStylebox("panel", "PanelContainer", Style(Carbon, 8, 12, 8));
        theme.SetStylebox("normal", "Button", Style(new Color(0.22f, 0.22f, 0.25f, 0.95f), 6, 14, 8));
        theme.SetStylebox("hover", "Button", Style(new Color(0.28f, 0.28f, 0.32f, 0.95f), 6, 14, 8));
        theme.SetStylebox("pressed", "Button", Style(F1Red, 6, 14, 8));
        theme.SetStylebox("hover_pressed", "Button", Style(F1Red.Lightened(0.1f), 6, 14, 8));
        theme.SetStylebox("disabled", "Button", Style(new Color(0.14f, 0.14f, 0.17f, 0.8f), 6, 14, 8));
        theme.SetStylebox("focus", "Button", new StyleBoxEmpty());
        theme.SetFont("font", "Button", _bold);
        theme.SetColor("font_color", "Label", Colors.White);
        theme.SetColor("font_color", "Button", Colors.White);
        theme.SetColor("font_pressed_color", "Button", Colors.White);
        theme.SetColor("font_hover_pressed_color", "Button", Colors.White);
        theme.SetColor("font_disabled_color", "Button", new Color(1, 1, 1, 0.35f));
        return theme;
    }

    private static StyleBoxFlat Style(Color color, int radius, float padX, float padY, Color? border = null, Color? leftAccent = null)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(radius);
        box.ContentMarginLeft = box.ContentMarginRight = padX;
        box.ContentMarginTop = box.ContentMarginBottom = padY;
        if (border is { A: > 0 } b)
        {
            box.BorderColor = b;
            box.SetBorderWidthAll(2);
        }
        else if (leftAccent is { } accent)
        {
            // F1 TV style: a red bar down the left edge.
            box.BorderColor = accent;
            box.BorderWidthLeft = 6;
        }
        return box;
    }

    private static Label Text(string text, Font font, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static T Fill<T>(T control, bool anchors = true) where T : Control
    {
        control.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (anchors) control.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        return control;
    }

    private static T Box<T>(T box, int separation) where T : BoxContainer
    {
        box.AddThemeConstantOverride("separation", separation);
        return box;
    }

    private static Control Spacer(bool vertical) => new()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore,
        SizeFlagsVertical = vertical ? Control.SizeFlags.ExpandFill : Control.SizeFlags.Fill,
        SizeFlagsHorizontal = vertical ? Control.SizeFlags.Fill : Control.SizeFlags.ExpandFill,
    };

    private Button Pill(string text, Action onPressed, float width = 0)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(width, 60) };
        b.AddThemeFontSizeOverride("font_size", 19);
        b.Pressed += onPressed;
        return b;
    }
}

/// <summary>Start gantry: five pods of two red lights; <see cref="Lit"/> pods on (-1 = lights out).</summary>
public partial class StartLightsView : Control
{
    public int Lit;

    public override void _Draw()
    {
        var size = Size;
        DrawRect(new Rect2(0, 0, size.X, 14), new Color(0.05f, 0.05f, 0.07f, 0.95f));
        float podW = 66, gap = (size.X - 5 * podW) / 6, r = 22;
        for (int i = 0; i < 5; i++)
        {
            float x = gap + i * (podW + gap);
            var pod = new Rect2(x, 6, podW, size.Y - 6);
            DrawStyleBox(new StyleBoxFlat { BgColor = new Color(0.06f, 0.06f, 0.08f, 0.97f), CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10, CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, BorderColor = new Color(1, 1, 1, 0.08f), BorderWidthBottom = 2, BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2 }, pod);
            bool on = Lit > i;
            for (int k = 0; k < 2; k++)
            {
                var c = new Vector2(x + podW / 2, 6 + 30 + k * 50);
                if (on)
                {
                    DrawCircle(c, r + 7, new Color(1, 0.05f, 0.02f, 0.25f));
                    DrawCircle(c, r, new Color("#ff1a10"));
                    DrawCircle(c + new Vector2(-6, -6), r * 0.35f, new Color(1, 0.6f, 0.55f, 0.6f));
                }
                else DrawCircle(c, r, new Color(0.17f, 0.04f, 0.04f));
            }
        }
    }
}
