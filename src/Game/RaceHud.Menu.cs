using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The pause menu (the ☰ button): settings on the left, each with all its options in view, and what you can do
/// with the weekend on the right. It pauses the session while it is open (not in live weekends), and anything
/// that throws away the session asks first.
/// </summary>
public partial class RaceHud
{
    /// <summary>The menu opened (true) or closed: the controller pauses and resumes the session.</summary>
    public event Action<bool>? MenuToggled;
    public event Action<GraphicsQuality>? QualitySelected;
    public event Action<int>? FpsSelected;
    public event Action<bool>? SoundSelected;
    public event Action<bool>? DepthOfFieldSelected;
    /// <summary>Another circuit (restarts the weekend there).</summary>
    public event Action<string>? TrackSelected;
    /// <summary>The weekend's weather: the circuit's climate, dry or wet (restarts the weekend).</summary>
    public event Action<RaceController.ClimateMode>? ClimateSelected;

    private const float MenuRowHeight = 92;
    private static readonly Color MenuPanel = new("#14161d");
    private static readonly Color MenuTile = new("#252933");
    private static readonly (GraphicsQuality Value, string Label)[] QualityOptions =
    {
        (GraphicsQuality.Low, "Baja"), (GraphicsQuality.Medium, "Media"), (GraphicsQuality.High, "Alta"),
    };
    private static readonly (RaceController.ClimateMode Value, string Label)[] ClimateOptions =
    {
        (RaceController.ClimateMode.Circuit, "Real"), (RaceController.ClimateMode.Dry, "Seco"), (RaceController.ClimateMode.Wet, "Lluvia"),
    };

    private Control _menu = null!, _menuHome = null!, _menuTracks = null!, _menuConfirm = null!;
    private Label _menuTitle = null!, _menuSubtitle = null!, _confirmText = null!;
    private Button _confirmButton = null!, _menuResume = null!, _simulateButton = null!, _newGpButton = null!, _trackButton = null!;
    private Control _climateRow = null!;
    private Button[] _cameraChoice = null!, _qualityChoice = null!, _fpsChoice = null!, _soundChoice = null!, _panelsChoice = null!, _dofChoice = null!, _climateChoice = null!;
    private readonly Dictionary<string, Button> _trackChoices = new();
    private Action? _confirmed;
    private Control _confirmBack = null!;
    private bool _live;

    private void BuildMenu()
    {
        var layer = new Control { Visible = false, Theme = _root.Theme, MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _menu = layer;

        // The race stays in sight, dimmed; a tap on it closes the menu.
        var shade = new ColorRect { Color = new Color(0, 0, 0, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop };
        shade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        shade.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left }) ToggleMenu(false);
        };
        layer.AddChild(shade);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(1560, 0), MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", Style(MenuPanel, 18, 32, 26));
        center.AddChild(panel);
        var v = Box(new VBoxContainer(), 22);
        panel.AddChild(v);

        // Header: where we are, and the way back to the race.
        var head = Box(new HBoxContainer(), 16);
        var titles = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center }, 0);
        _menuTitle = Text("", _bold, 38, Colors.White);
        _menuSubtitle = Text("", _regular, 24, new Color("#c3c8d2"));
        titles.AddChild(_menuTitle);
        titles.AddChild(_menuSubtitle);
        head.AddChild(titles);
        _menuResume = MenuButton("Seguir", () => ToggleMenu(false), F1Red, 300);
        head.AddChild(_menuResume);
        v.AddChild(head);

        _menuHome = BuildMenuHome();
        _menuTracks = BuildMenuTracks();
        _menuConfirm = BuildMenuConfirm();
        v.AddChild(_menuHome);
        v.AddChild(_menuTracks);
        v.AddChild(_menuConfirm);
        AddChild(layer);
    }

    private Control BuildMenuHome()
    {
        var columns = Box(new HBoxContainer(), 28);
        var settings = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.75f }, 12);
        _cameraChoice = Choice(settings, "Cámara", new[] { "Coche", "A bordo", "TV", "Mapa" }, i => CameraSelected?.Invoke(CameraCycle[i]));
        _panelsChoice = Choice(settings, "Paneles", new[] { "Ocultos", "Visibles" }, i => { if (_panelsHidden == (i == 1)) TogglePanels(); });
        _soundChoice = Choice(settings, "Sonido", new[] { "No", "Sí" }, i => SoundSelected?.Invoke(i == 1));
        _qualityChoice = Choice(settings, "Gráficos", QualityOptions.Select(q => q.Label).ToArray(), i => QualitySelected?.Invoke(QualityOptions[i].Value));
        _fpsChoice = Choice(settings, "Fps", GraphicsSettings.FpsOptions.Select(f => f.ToString()).ToArray(), i => FpsSelected?.Invoke(GraphicsSettings.FpsOptions[i]));
        _dofChoice = Choice(settings, "Desenfoque", new[] { "No", "Sí" }, i => DepthOfFieldSelected?.Invoke(i == 1));
        Mark(_panelsChoice, 1);
        columns.AddChild(settings);

        var actions = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 12);
        _simulateButton = MenuButton("Simular la sesión", () => Confirm("Simular la sesión", "Se calcula de golpe lo que queda de sesión. No se puede deshacer.", "Simular", () => SimulateRequested?.Invoke()));
        actions.AddChild(_simulateButton);
        _newGpButton = MenuButton("Empezar otro GP", () => Confirm("Empezar otro GP", "Se pierde este fin de semana y empieza otro desde los libres.", "Empezar", () => RestartRequested?.Invoke()));
        actions.AddChild(_newGpButton);
        _trackButton = MenuButton("Cambiar de circuito", () => ShowMenuPage(_menuTracks));
        actions.AddChild(_trackButton);
        // The climate restarts the weekend: the choice only changes once confirmed.
        _climateChoice = Choice(actions, "Clima", ClimateOptions.Select(c => c.Label).ToArray(), i =>
        {
            if (_climateChoice[i].ButtonPressed) return;
            Confirm("Cambiar el clima", "Se pierde este fin de semana y empieza otro con el clima nuevo.", "Cambiar", () => ClimateSelected?.Invoke(ClimateOptions[i].Value));
        }, 110);
        _climateRow = _climateChoice[0].GetParent().GetParent<Control>();
        actions.AddChild(Spacer(vertical: true));
        actions.AddChild(MenuButton("Salir al menú principal", () => Confirm("Salir al menú principal",
            _live ? "El GP sigue en marcha y tus pilotos corren sin tus órdenes." : "Se pierde lo que llevas de esta sesión.", "Salir", () => MainMenuRequested?.Invoke())));
        columns.AddChild(actions);
        return columns;
    }

    private Control BuildMenuTracks()
    {
        var v = Box(new VBoxContainer { Visible = false }, 18);
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 12);
        foreach (var track in LeagueCalendar.DefaultOrder.Where(TrackLibrary.All.ContainsKey).Select(TrackLibrary.Get))
        {
            var (id, name) = (track.Id, track.Name);
            var b = MenuButton(name, () => Confirm(name, "Se pierde este fin de semana y empieza otro en este circuito.", "Cambiar", () => TrackSelected?.Invoke(id), _menuTracks));
            b.CustomMinimumSize = new Vector2(0, 120);
            b.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _trackChoices[id] = b;
            grid.AddChild(b);
        }
        v.AddChild(grid);
        var back = MenuButton("Volver", () => ShowMenuPage(_menuHome), null, 300);
        back.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        v.AddChild(back);
        return v;
    }

    private Control BuildMenuConfirm()
    {
        var v = Box(new VBoxContainer { Visible = false }, 32);
        _confirmText = Text("", _regular, 30, Colors.White);
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _confirmText.CustomMinimumSize = new Vector2(0, 150);
        v.AddChild(_confirmText);
        var row = Box(new HBoxContainer(), 16);
        row.AddChild(MenuButton("Volver", () => ShowMenuPage(_confirmBack)));
        _confirmButton = MenuButton("", () =>
        {
            var action = _confirmed;
            ToggleMenu(false);
            action?.Invoke();
        }, F1Red);
        row.AddChild(_confirmButton);
        v.AddChild(row);
        return v;
    }

    // ---------------------------------------------------------------- pages

    private void ToggleMenu(bool? show = null)
    {
        bool open = show ?? !_menu.Visible;
        if (open == _menu.Visible) return;
        _menu.Visible = open;
        if (open) ShowMenuPage(_menuHome);
        MenuToggled?.Invoke(open);
    }

    private void ShowMenuPage(Control page)
    {
        foreach (var p in new[] { _menuHome, _menuTracks, _menuConfirm }) p.Visible = p == page;
        _menuResume.Visible = page != _menuConfirm;
        if (page == _menuConfirm) return;
        _menuTitle.Text = page == _menuTracks ? "Cambiar de circuito" : _live ? "Menú" : "Pausa";
        _menuSubtitle.Text = _trackName;
    }

    private void Confirm(string title, string text, string button, Action action, Control? back = null)
    {
        _confirmed = action;
        _confirmBack = back ?? _menuHome;
        _confirmText.Text = text;
        _confirmButton.Text = button;
        ShowMenuPage(_menuConfirm);
        _menuTitle.Text = title;
    }

    // ---------------------------------------------------------------- state

    /// <summary>
    /// A live online weekend: the server runs it for every manager, so there is no pause, speed, circuit,
    /// weather, simulate or new GP here; the button after a session says when the next one starts.
    /// </summary>
    public void SetLive(bool live)
    {
        _live = live;
        _pauseButton.Visible = !live;
        _speedButton.Visible = !live;
        _trackButton.Visible = _simulateButton.Visible = _newGpButton.Visible = _climateRow.Visible = !live;
    }

    public void SetTrackName(string name)
    {
        _trackName = name;
        foreach (var (id, b) in _trackChoices)
        {
            bool here = TrackLibrary.Get(id).Name == name;
            PaintMenu(b, here ? Colors.White : MenuTile, here ? Ink : Colors.White);
        }
    }

    public void SetGraphics(GraphicsQuality quality, int fps)
    {
        Mark(_qualityChoice, Array.FindIndex(QualityOptions, q => q.Value == quality));
        Mark(_fpsChoice, Array.IndexOf(GraphicsSettings.FpsOptions, fps));
    }

    public void SetSound(bool on) => Mark(_soundChoice, on ? 1 : 0);
    public void SetDepthOfField(bool on) => Mark(_dofChoice, on ? 1 : 0);
    public void SetClimate(RaceController.ClimateMode mode) => Mark(_climateChoice, Array.FindIndex(ClimateOptions, c => c.Value == mode));

    // ---------------------------------------------------------------- blocks

    private Button MenuButton(string text, Action pressed, Color? color = null, float width = 0)
    {
        var b = new Button
        {
            Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(width, MenuRowHeight),
            SizeFlagsHorizontal = width > 0 ? Control.SizeFlags.ShrinkEnd : Control.SizeFlags.ExpandFill,
        };
        b.AddThemeFontOverride("font", _bold);
        b.AddThemeFontSizeOverride("font_size", 26);
        PaintMenu(b, color ?? MenuTile, Colors.White);
        b.Pressed += pressed;
        return b;
    }

    /// <summary>A setting: its name and every option side by side, the current one in white.</summary>
    private Button[] Choice(VBoxContainer column, string label, string[] options, Action<int> pick, float labelWidth = 210)
    {
        var row = new PanelContainer { CustomMinimumSize = new Vector2(0, MenuRowHeight), MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeStyleboxOverride("panel", Style(MenuTile, 12, 8, 6));
        var h = Box(new HBoxContainer(), 6);
        var caption = Text(label, _bold, 26, Colors.White);
        caption.CustomMinimumSize = new Vector2(labelWidth, 0);
        var pad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        pad.AddThemeConstantOverride("margin_left", 16);
        pad.AddChild(caption);
        h.AddChild(pad);
        var buttons = new Button[options.Length];
        for (int i = 0; i < options.Length; i++)
        {
            int index = i;
            // ToggleMode only to carry which one is current (see Mark): the tap itself never changes it.
            var b = new Button { Text = options[i], FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ToggleMode = true };
            b.AddThemeFontOverride("font", _bold);
            b.AddThemeFontSizeOverride("font_size", 24);
            b.Toggled += on =>
            {
                b.SetPressedNoSignal(!on);
                pick(index);
            };
            buttons[i] = b;
            h.AddChild(b);
        }
        row.AddChild(h);
        column.AddChild(row);
        Mark(buttons, -1);
        return buttons;
    }

    private static void Mark(Button[] options, int current)
    {
        for (int i = 0; i < options.Length; i++)
        {
            options[i].SetPressedNoSignal(i == current);
            PaintMenu(options[i], i == current ? Colors.White : Colors.Transparent, i == current ? Ink : new Color("#c3c8d2"));
        }
    }

    private static void PaintMenu(Button b, Color bg, Color fg)
    {
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
            b.AddThemeStyleboxOverride(st, Style(bg, 12, 8, 6));
        foreach (var c in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
            b.AddThemeColorOverride(c, fg);
    }
}
