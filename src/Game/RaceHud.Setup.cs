using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Practice set-up screen (Motorsport Manager style): five sliders on the left, the driver's comments
/// after his last run on the right. Changes are only allowed while the car is in the garage; how good the
/// set-up is only becomes known by running laps and listening to the driver.
/// </summary>
public partial class RaceHud
{
    /// <summary>The player moved a set-up slider.</summary>
    public event Action<string, CarSetup>? SetupChanged;
    /// <summary>The set-up screen was opened (true) or closed (false).</summary>
    public event Action<bool>? SetupPanelToggled;

    private PanelContainer _setupPanel = null!;
    private Label _setupTitle = null!;
    private Label _setupNote = null!;
    private Label _setupSatisfaction = null!;
    private ProgressBar _setupSatisfactionBar = null!;
    private Label _setupDriverLine = null!;
    private Button _setupGo = null!;
    private readonly Dictionary<SetupParam, (HSlider Slider, Label Value, Label Tested)> _sliders = new();
    private readonly Dictionary<SetupArea, (Label Rating, HBoxContainer Bars, Label Comment, AreaBar Zone)> _areaViews = new();
    private string _setupCarId = "";
    private bool _fillingSliders;
    private string _feedbackKey = "";

    public bool SetupPanelOpen => _setupPanel.Visible;

    private void BuildSetupPanel()
    {
        // Full screen: while it is open the timing tower and driver cards are hidden (see ShowSetup).
        _setupPanel = new PanelContainer { Visible = false, Theme = _root.Theme };
        _setupPanel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _setupPanel.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.99f }, 0, 0, 0));
        var box = Box(new VBoxContainer(), 0);
        box.AddChild(new ColorRect { Color = F1Red, CustomMinimumSize = new Vector2(0, 6) });

        var pad = new MarginContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _setupPad = pad;
        var inner = Box(new VBoxContainer(), 12);

        var head = Box(new HBoxContainer(), 12);
        _setupTitle = Text("REGLAJE", _black, 34, Colors.White);
        _setupTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(_setupTitle);
        var satBox = Box(new VBoxContainer { CustomMinimumSize = new Vector2(300, 0) }, 2);
        _setupSatisfaction = Text("SATISFACCIÓN DEL PILOTO: --", _bold, 16, Muted);
        _setupSatisfaction.HorizontalAlignment = HorizontalAlignment.Right;
        satBox.AddChild(_setupSatisfaction);
        _setupSatisfactionBar = new ProgressBar { MinValue = 0, MaxValue = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(300, 10), MouseFilter = Control.MouseFilterEnum.Ignore };
        _setupSatisfactionBar.AddThemeStyleboxOverride("background", Style(new Color(1, 1, 1, 0.15f), 4, 0, 0));
        _setupSatisfactionBar.AddThemeStyleboxOverride("fill", Style(Gain, 4, 0, 0));
        satBox.AddChild(_setupSatisfactionBar);
        head.AddChild(satBox);
        inner.AddChild(head);

        _setupNote = Text("", _semi, 16, Amber);
        inner.AddChild(_setupNote);

        var columns = Box(new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill }, 48);

        // Left: the five adjustments.
        var left = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.25f, CustomMinimumSize = new Vector2(560, 0) }, 10);
        left.AddChild(Text("AJUSTES", _black, 18, Colors.White));
        // Touch-sized controls: a thick track with a big grabber, and - / + buttons for single steps
        // (hold them to keep stepping), so a value can be set exactly without dragging on a phone.
        var grabber = Grabber(46, Colors.White);
        var grabberHot = Grabber(52, F1Red);
        foreach (var p in SetupModel.Params)
        {
            var param = p;
            var block = Box(new VBoxContainer(), 2);
            var top = Box(new HBoxContainer(), 8);
            var name = Text(SetupModel.ParamName(p), _bold, 18, Colors.White);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            top.AddChild(name);
            var tested = Text("", _semi, 15, Muted);
            tested.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            top.AddChild(tested);
            var value = Text("50", _black, 24, Colors.White);
            value.CustomMinimumSize = new Vector2(52, 0);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            top.AddChild(value);
            block.AddChild(top);

            var line = Box(new HBoxContainer(), 10);
            var slider = new HSlider { MinValue = 0, MaxValue = 100, Step = 1, CustomMinimumSize = new Vector2(0, 66), FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            slider.AddThemeStyleboxOverride("slider", Style(new Color(1, 1, 1, 0.16f), 7, 0, 7));
            slider.AddThemeStyleboxOverride("grabber_area", Style(F1Red, 7, 0, 7));
            slider.AddThemeStyleboxOverride("grabber_area_highlight", Style(F1Red.Lightened(0.15f), 7, 0, 7));
            slider.AddThemeIconOverride("grabber", grabber);
            slider.AddThemeIconOverride("grabber_highlight", grabberHot);
            slider.AddThemeIconOverride("grabber_disabled", Grabber(40, new Color(1, 1, 1, 0.3f)));
            slider.ValueChanged += v => OnSlider(param, v);
            var minus = StepButton("−", () => slider.Value -= 1);
            var plus = StepButton("+", () => slider.Value += 1);
            line.AddChild(minus);
            line.AddChild(slider);
            line.AddChild(plus);
            block.AddChild(line);

            var ends = Box(new HBoxContainer(), 0);
            ends.AddChild(new Control { CustomMinimumSize = new Vector2(StepButtonSize + 10, 0) });
            var (low, high) = SetupModel.ParamEnds(p);
            var l = Text("◀ " + low, _semi, 14, Muted);
            l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            ends.AddChild(l);
            ends.AddChild(Text(high + " ▶", _semi, 14, Muted));
            ends.AddChild(new Control { CustomMinimumSize = new Vector2(StepButtonSize + 10, 0) });
            block.AddChild(ends);
            left.AddChild(block);
            _sliders[p] = (slider, value, tested);
            _stepButtons[p] = (minus, plus);
        }
        columns.AddChild(left);

        // Right: what the driver said.
        var right = Box(new VBoxContainer { CustomMinimumSize = new Vector2(500, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 10);
        right.AddChild(Text("COMENTARIOS DEL PILOTO", _black, 18, Colors.White));
        _setupDriverLine = Text("", _semi, 15, Muted);
        _setupDriverLine.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _setupDriverLine.CustomMinimumSize = new Vector2(500, 0);
        right.AddChild(_setupDriverLine);
        foreach (var area in SetupModel.Areas)
        {
            var panel = new PanelContainer();
            panel.AddThemeStyleboxOverride("panel", Style(CarbonRow, 6, 14, 10));
            var v = Box(new VBoxContainer(), 4);
            var row = Box(new HBoxContainer(), 10);
            var areaName = Text(SetupModel.AreaName(area), _black, 17, Colors.White);
            row.AddChild(areaName);
            var hint = Text(SetupModel.AreaHint(area), _semi, 13, Muted);
            hint.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            hint.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(hint);
            var bars = Box(new HBoxContainer(), 4);
            for (int i = 0; i < 5; i++) bars.AddChild(new ColorRect { CustomMinimumSize = new Vector2(22, 12), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore });
            row.AddChild(bars);
            var rating = Text("--", _black, 16, Muted);
            rating.CustomMinimumSize = new Vector2(104, 0);
            rating.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(rating);
            v.AddChild(row);
            var zone = new AreaBar { CustomMinimumSize = new Vector2(0, 30), MouseFilter = Control.MouseFilterEnum.Ignore };
            v.AddChild(zone);
            var comment = Text("", _semi, 16, new Color(1, 1, 1, 0.85f));
            comment.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            comment.CustomMinimumSize = new Vector2(470, 0);
            v.AddChild(comment);
            panel.AddChild(v);
            right.AddChild(panel);
            _areaViews[area] = (rating, bars, comment, zone);
        }
        // The driver's comments scroll (drag with a finger) so the panel fits a phone screen.
        var rightScroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(520, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        rightScroll.AddChild(right);
        columns.AddChild(rightScroll);
        inner.AddChild(columns);

        var buttons = Box(new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter }, 14);
        buttons.AddChild(Pill("CERRAR", () => ShowSetup(""), 220));
        _setupGo = Pill("SALIR A PISTA", () =>
        {
            string id = _setupCarId;
            ShowSetup("");
            SendOutRequested?.Invoke(id, ChosenCompound(id), WantsNew(id));
        }, 300);
        _setupGo.AddThemeStyleboxOverride("normal", Style(F1Red, 6, 14, 8));
        buttons.AddChild(_setupGo);
        inner.AddChild(buttons);

        pad.AddChild(inner);
        box.AddChild(pad);
        _setupPanel.AddChild(box);
        AddChild(_setupPanel);
    }

    private MarginContainer _setupPad = null!;

    /// <summary>Same margins as the HUD (safe area: notch, rounded corners), plus a little room.</summary>
    private void ApplySetupMargins(int left, int top, int right, int bottom)
    {
        if (_setupPad == null) return;
        _setupPad.AddThemeConstantOverride("margin_left", left + 16);
        _setupPad.AddThemeConstantOverride("margin_top", Math.Max(12, top - 4));
        _setupPad.AddThemeConstantOverride("margin_right", right + 16);
        _setupPad.AddThemeConstantOverride("margin_bottom", bottom + 4);
    }

    private const float StepButtonSize = 66;
    private readonly Dictionary<SetupParam, (Button Minus, Button Plus)> _stepButtons = new();
    private Timer? _stepRepeat;
    private Action? _stepAction;

    /// <summary>Square - / + button: one step per tap, and repeating steps while held down.</summary>
    private Button StepButton(string text, Action step)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(StepButtonSize, StepButtonSize) };
        b.AddThemeFontSizeOverride("font_size", 34);
        b.AddThemeStyleboxOverride("normal", Style(CarbonRow, 8, 0, 0, new Color(1, 1, 1, 0.18f)));
        b.AddThemeStyleboxOverride("hover", Style(CarbonRow.Lightened(0.08f), 8, 0, 0, new Color(1, 1, 1, 0.3f)));
        b.AddThemeStyleboxOverride("pressed", Style(F1Red, 8, 0, 0));
        b.AddThemeStyleboxOverride("disabled", Style(CarbonRow with { A = 0.4f }, 8, 0, 0));
        if (_stepRepeat == null)
        {
            _stepRepeat = new Timer { OneShot = false };
            _stepRepeat.Timeout += () =>
            {
                _stepAction?.Invoke();
                _stepRepeat.WaitTime = 0.06; // after the first pause, fast steps
            };
            AddChild(_stepRepeat);
        }
        b.ButtonDown += () =>
        {
            if (b.Disabled) return;
            step();
            _stepAction = step;
            _stepRepeat.WaitTime = 0.4;
            _stepRepeat.Start();
        };
        b.ButtonUp += StopStepRepeat;
        b.MouseExited += StopStepRepeat;
        return b;
    }

    private void StopStepRepeat()
    {
        _stepRepeat?.Stop();
        _stepAction = null;
    }

    private static ImageTexture Grabber(int size, Color color)
    {
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        float r = size / 2f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - r, y + 0.5f - r).Length();
                float a = Mathf.Clamp(r - d, 0, 1);
                image.SetPixel(x, y, d < r - 3 ? color with { A = a } : d < r ? new Color(0.08f, 0.08f, 0.1f, a) : Colors.Transparent);
            }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>Opens the set-up screen for a car ("" closes it).</summary>
    public void ShowSetup(string carId)
    {
        bool open = carId != "";
        bool was = _setupPanel.Visible;
        _setupCarId = carId;
        _setupPanel.Visible = open;
        // Full-screen panel: hide the tower, cards and control bar underneath so nothing overlaps or
        // catches touches meant for the sliders.
        _root.Visible = !open;
        if (!open) StopStepRepeat();
        _feedbackKey = "";
        if (open && _last?.Cars.FirstOrDefault(c => c.CarId == carId) is { } car)
        {
            _fillingSliders = true;
            foreach (var p in SetupModel.Params) _sliders[p].Slider.Value = Math.Round(car.Setup[p] * 100);
            _fillingSliders = false;
            FillSetupPanel(car);
        }
        if (open != was) SetupPanelToggled?.Invoke(open);
    }

    /// <summary>Live markers: where the sliders put each area right now (one slider moves several bars).</summary>
    private void RefreshAreaMarkers()
    {
        var setup = CarSetup.Neutral;
        foreach (var q in SetupModel.Params) setup = setup.With(q, _sliders[q].Slider.Value / 100.0);
        foreach (var (area, view) in _areaViews)
        {
            view.Zone.Value = (float)SetupModel.AreaValue(setup, area);
            view.Zone.QueueRedraw();
        }
    }

    private void OnSlider(SetupParam p, double value)
    {
        _sliders[p].Value.Text = $"{value:0}";
        RefreshAreaMarkers();
        if (_fillingSliders || _setupCarId == "") return;
        var car = _last?.Cars.FirstOrDefault(c => c.CarId == _setupCarId);
        if (car == null || !car.InGarage) return;
        var setup = CarSetup.Neutral;
        foreach (var q in SetupModel.Params) setup = setup.With(q, _sliders[q].Slider.Value / 100.0);
        SetupChanged?.Invoke(_setupCarId, setup);
    }

    private void UpdateSetupPanel(RaceSnapshot s)
    {
        if (!_setupPanel.Visible) return;
        var car = s.Cars.FirstOrDefault(c => c.CarId == _setupCarId);
        if (car == null || s.Session is not { Type: SessionType.Practice } || s.Status == RaceStatus.Finished) { ShowSetup(""); return; }
        FillSetupPanel(car);
    }

    private void FillSetupPanel(RaceCarState car)
    {
        var driver = Drivers.Get(car.DriverId);
        _setupTitle.Text = $"REGLAJE · {driver.Name.ToUpperInvariant()}";
        bool garage = car.InGarage;
        _setupNote.Text = garage
            ? "Ajusta el coche y sal a pista: el piloto te dirá qué tal va cuando vuelva al garaje."
            : "El coche está en pista: los ajustes solo se pueden cambiar en el garaje.";
        _setupNote.AddThemeColorOverride("font_color", garage ? Muted : Amber);
        foreach (var (_, (slider, _, _)) in _sliders) slider.Editable = garage;
        foreach (var (_, (minus, plus)) in _stepButtons) minus.Disabled = plus.Disabled = !garage;
        if (!garage) StopStepRepeat();
        if (!garage)
        {
            // On track the engineer may not touch it, but show what the car is running.
            _fillingSliders = true;
            foreach (var p in SetupModel.Params) _sliders[p].Slider.Value = Math.Round(car.Setup[p] * 100);
            _fillingSliders = false;
        }
        RefreshAreaMarkers();
        _setupGo.Disabled = !garage || _last?.Session is not { TimeRemaining: > 0 };

        var fb = car.Feedback;
        var best = car.BestFeedback;
        string key = fb == null ? "none" : $"{fb.Satisfaction:0.000}{fb.Laps}{fb.Tested}{best?.Satisfaction}";
        if (key == _feedbackKey) return;
        _feedbackKey = key;

        foreach (var p in SetupModel.Params)
            _sliders[p].Tested.Text = best == null ? "" : $"mejor reglaje: {best.Tested[p] * 100:0}";
        // Grey marks: where the best set-up so far ({best.Satisfaction}%) put each area.
        foreach (var (area, view) in _areaViews)
        {
            view.Zone.Best = best == null ? -1 : (float)SetupModel.AreaValue(best.Tested, area);
            view.Zone.QueueRedraw();
        }
        if (fb == null)
        {
            _setupSatisfaction.Text = "SATISFACCIÓN DEL PILOTO: SIN DATOS";
            _setupSatisfactionBar.Value = 0;
            _setupDriverLine.Text = $"{Surname(driver)} todavía no ha rodado. Haz una tanda de al menos una vuelta completa para que te cuente cómo va el coche.";
            foreach (var (_, (rating, bars, comment, zone)) in _areaViews)
            {
                zone.HasWindow = false;
                zone.QueueRedraw();
                rating.Text = "--";
                rating.AddThemeColorOverride("font_color", Muted);
                comment.Text = "";
                foreach (var bar in bars.GetChildren().OfType<ColorRect>()) bar.Color = new Color(1, 1, 1, 0.12f);
            }
            return;
        }

        _setupSatisfaction.Text = $"SATISFACCIÓN DEL PILOTO: {fb.Satisfaction:0}%";
        _setupSatisfactionBar.Value = fb.Satisfaction;
        _setupSatisfactionBar.AddThemeStyleboxOverride("fill", Style(QualityColor(fb.Satisfaction / 100), 4, 0, 0));
        _setupDriverLine.Text = $"Tras {fb.Laps} {(fb.Laps == 1 ? "vuelta" : "vueltas")} con este reglaje ({fb.Knowledge} en la sesión). " +
            "Lleva cada marcador blanco a su zona verde: se estrecha cuantas más vueltas da. " +
            (best != null ? $"La marca gris es tu mejor reglaje hasta ahora ({best.Satisfaction:0}%)." : "");
        foreach (var area in fb.Areas)
        {
            var (rating, bars, comment, zone) = _areaViews[area.Area];
            zone.HasWindow = true;
            zone.Low = (float)area.WindowLow;
            zone.High = (float)area.WindowHigh;
            zone.QueueRedraw();
            var color = QualityColor(area.Quality);
            rating.Text = area.Rating;
            rating.AddThemeColorOverride("font_color", color);
            comment.Text = $"«{area.Comment}»";
            int lit = (int)Math.Ceiling(area.Quality * 5 - 0.001);
            int i = 0;
            foreach (var bar in bars.GetChildren().OfType<ColorRect>())
                bar.Color = i++ < lit ? color : new Color(1, 1, 1, 0.12f);
        }
    }

    private static Color QualityColor(double q) => q switch
    {
        >= 0.9 => new Color("#b36bff"), >= 0.75 => Gain, >= 0.5 => Amber, _ => Loss,
    };
}

/// <summary>
/// Feedback bar: the zone where the driver thinks the ideal is (green, between two marks), the best set-up
/// tried so far (grey mark) and the live marker (white) of where the current sliders put this area.
/// </summary>
public partial class AreaBar : Control
{
    public float Value = 0.5f;
    /// <summary>Where the best set-up tried so far put this area (grey mark); -1 = none yet.</summary>
    public float Best = -1;
    public bool HasWindow;
    public float Low, High;

    public override void _Draw()
    {
        var size = Size;
        float pad = 8, y = size.Y / 2 + 4, h = 10;
        float x0 = pad, w = size.X - 2 * pad;
        float X(float v) => x0 + Mathf.Clamp(v, 0, 1) * w;
        DrawRect(new Rect2(x0, y - h / 2, w, h), new Color(1, 1, 1, 0.12f));
        if (HasWindow)
        {
            var zone = new Color("#2ecc71");
            DrawRect(new Rect2(X(Low), y - h / 2, X(High) - X(Low), h), zone with { A = 0.55f });
            foreach (float m in new[] { Low, High })
                DrawLine(new Vector2(X(m), y - h / 2 - 6), new Vector2(X(m), y + h / 2 + 6), zone, 3);
        }
        if (Best >= 0)
        {
            var grey = new Color(0.75f, 0.75f, 0.78f, 0.9f);
            float bx = X(Best);
            DrawRect(new Rect2(bx - 3, y - h / 2 - 5, 6, h + 10), grey);
        }
        float vx = X(Value);
        DrawColoredPolygon(new[] { new Vector2(vx - 8, y - h / 2 - 11), new Vector2(vx + 8, y - h / 2 - 11), new Vector2(vx, y - h / 2 + 1) }, Colors.White);
        DrawLine(new Vector2(vx, y - h / 2), new Vector2(vx, y + h / 2 + 4), Colors.White, 3);
    }
}
