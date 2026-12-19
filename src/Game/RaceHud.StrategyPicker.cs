using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Pre-race strategy screen (like the F1 games): for each of the player's drivers, the quickest strategies
/// for this race distance (starting tyre, stops, compounds and the time each one costs against the best);
/// pick one per driver and go to the grid. The plan can still be changed during the race (ESTRATEGIA tab).
/// </summary>
public partial class RaceHud
{
    /// <summary>The player picked the strategies (car id → option) and wants to start.</summary>
    public event Action<Dictionary<string, StrategyOption>>? StrategyConfirmed;

    private Control? _picker;
    private Label? _pickerNote;
    private readonly Dictionary<string, StrategyOption> _picked = new();

    public bool StrategyPickerOpen => _picker != null;

    public void ShowStrategyPicker(IReadOnlyList<(string CarId, Driver Driver, Team Team)> cars, IReadOnlyDictionary<string, IReadOnlyList<StrategyOption>> optionsByCar,
        IReadOnlyDictionary<string, RaceCarState> states, int totalLaps)
    {
        CloseStrategyPicker();
        _picked.Clear();
        if (cars.Count == 0 || cars.Any(c => !optionsByCar.TryGetValue(c.CarId, out var o) || o.Count == 0)) return;

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop, Theme = _root.Theme };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        dim.AddChild(center);

        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.97f }, 10, 0, 0));
        var box = Box(new VBoxContainer(), 0);
        box.AddChild(new ColorRect { Color = F1Red, CustomMinimumSize = new Vector2(0, 6) });
        var pad = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) pad.AddThemeConstantOverride($"margin_{side}", 26);
        foreach (var side in new[] { "top", "bottom" }) pad.AddThemeConstantOverride($"margin_{side}", 18);
        var inner = Box(new VBoxContainer(), 12);
        var title = Text("ESTRATEGIA DE CARRERA", _wide, 26, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(title);
        var subtitle = Text($"{totalLaps} vueltas · elige neumático de salida y paradas para cada piloto", _bold, 16, Muted);
        subtitle.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(subtitle);
        _pickerNote = Text("", _bold, 18, Amber);
        _pickerNote.HorizontalAlignment = HorizontalAlignment.Center;
        _pickerNote.Visible = false;
        inner.AddChild(_pickerNote);

        var columns = Box(new HBoxContainer(), 22);
        foreach (var (carId, driver, team) in cars)
        {
            var options = optionsByCar[carId];
            double best = options.Min(o => o.Seconds);
            var col = Box(new VBoxContainer(), 8);
            var head = Box(new HBoxContainer(), 8);
            head.AddChild(new ColorRect { Color = new Color(team.Color), CustomMinimumSize = new Vector2(5, 26), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });
            head.AddChild(Text(Surname(driver).ToUpperInvariant(), _black, 22, Colors.White));
            col.AddChild(head);
            if (states.TryGetValue(carId, out var state)) col.AddChild(TyreLifeTable(state));
            var group = new ButtonGroup();
            for (int i = 0; i < options.Count; i++)
            {
                var option = options[i];
                var button = OptionButton(option, option.Seconds - best, i == 0, group);
                button.ButtonPressed = i == 0;
                button.Toggled += on => { if (on) _picked[carId] = option; };
                col.AddChild(button);
            }
            _picked[carId] = options[0];
            columns.AddChild(col);
        }
        inner.AddChild(columns);

        var go = Pill("A LA PARRILLA", () =>
        {
            var chosen = new Dictionary<string, StrategyOption>(_picked);
            CloseStrategyPicker();
            StrategyConfirmed?.Invoke(chosen);
        }, 360);
        go.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        inner.AddChild(go);
        var hint = Text("Podrás ajustar las paradas durante la carrera en la pestaña ESTRATEGIA.", _semi, 14, Muted);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        inner.AddChild(hint);

        pad.AddChild(inner);
        box.AddChild(pad);
        panel.AddChild(box);
        center.AddChild(panel);
        AddChild(dim);
        _picker = dim;
    }

    /// <summary>Confirms the current picks (e.g. when the session is simulated straight away).</summary>
    public void ConfirmStrategyPicker()
    {
        if (_picker == null) return;
        var chosen = new Dictionary<string, StrategyOption>(_picked);
        CloseStrategyPicker();
        StrategyConfirmed?.Invoke(chosen);
    }

    private void CloseStrategyPicker()
    {
        _picker?.QueueFree();
        _picker = null;
        _pickerNote = null;
    }

    /// <summary>A line under the title (a live race: how long is left to choose).</summary>
    public void SetStrategyNote(string text)
    {
        if (_pickerNote == null) return;
        _pickerNote.Text = text;
        _pickerNote.Visible = text.Length > 0;
    }

    private Button OptionButton(StrategyOption option, double delta, bool recommended, ButtonGroup group)
    {
        var b = new Button { ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(380, 92) };
        b.AddThemeStyleboxOverride("normal", Style(CarbonRow, 8, 0, 0));
        b.AddThemeStyleboxOverride("hover", Style(CarbonRow.Lightened(0.08f), 8, 0, 0));
        b.AddThemeStyleboxOverride("pressed", Style(CarbonRow.Lightened(0.05f), 8, 0, 0, F1Red));
        b.AddThemeStyleboxOverride("hover_pressed", Style(CarbonRow.Lightened(0.1f), 8, 0, 0, F1Red));
        var pad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        pad.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        foreach (var side in new[] { "left", "right" }) pad.AddThemeConstantOverride($"margin_{side}", 14);
        foreach (var side in new[] { "top", "bottom" }) pad.AddThemeConstantOverride($"margin_{side}", 10);
        var v = Box(new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 4);

        var top = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 6);
        foreach (var compound in new[] { option.Start }.Concat(option.Stops.Select(s => s.Compound)))
            top.AddChild(TyreChip(compound));
        var name = Text(option.Name, _black, 18, Colors.White);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        name.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        top.AddChild(new Control { CustomMinimumSize = new Vector2(6, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
        top.AddChild(name);
        var deltaLabel = recommended
            ? Text("RECOMENDADA", _black, 15, Gain)
            : delta < 0.05 ? Text("MISMO TIEMPO", _bold, 15, Gain)
            : Text($"+{delta:0.0} s", _bold, 16, delta < 5 ? TyreMedium : Loss);
        deltaLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        top.AddChild(deltaLabel);
        v.AddChild(top);

        string laps = string.Join(" · ", option.Stops.Select(s => $"box V.{s.Lap} → {TyreName(s.Compound).ToLowerInvariant()}"));
        if (option.Stops.Count == 0)
            laps = WeatherModel.IsWetTyre(option.Start) ? "cambio a seco cuando se seque la pista" : "sin paradas";
        var detail = Text($"Sale con {TyreName(option.Start).ToLowerInvariant()} · {laps}", _semi, 14, Muted);
        detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(detail);
        pad.AddChild(v);
        b.AddChild(pad);
        return b;
    }

    /// <summary>
    /// What the engineer knows of each dry compound: how many laps a new set lasts (a range while he lacks
    /// practice data), how much data there is, and the sets left.
    /// </summary>
    private Control TyreLifeTable(RaceCarState car)
    {
        var table = Box(new VBoxContainer(), 3);
        for (int i = 0; i < 3; i++)
        {
            var c = TyreWeekend.Dry[i];
            var row = Box(new HBoxContainer(), 8);
            row.AddChild(TyreChip(c));
            var life = Text(LifeRange(car, i), _bold, 16, Colors.White);
            life.CustomMinimumSize = new Vector2(150, 0);
            life.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(life);
            double data = car.TyreData is { Length: 3 } d ? d[i] : 0;
            var dataLabel = Text(data >= 0.999 ? "DATOS COMPLETOS" : data <= 0.001 ? "SIN DATOS" : $"DATOS {data * 100:0}%", _bold, 13,
                data >= 0.999 ? Gain : data <= 0.001 ? Loss : TyreMedium);
            dataLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            dataLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(dataLabel);
            int sets = car.SetsLeft is { Length: 3 } s ? s[i] : -1;
            if (sets >= 0)
            {
                var setsLabel = Text($"{sets} {(sets == 1 ? "JUEGO" : "JUEGOS")}", _bold, 13, sets == 0 ? Loss : Muted);
                setsLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                row.AddChild(setsLabel);
            }
            table.AddChild(row);
        }
        return table;
    }

    /// <summary>"20–26 vueltas", or "24 vueltas" when the engineer is sure.</summary>
    private static string LifeRange(RaceCarState car, int i)
    {
        if (car.TyreLife is not { Length: 3 } l || l[i] <= 0) return "";
        double spread = car.TyreLifeSpread is { Length: 3 } sp ? sp[i] : 0;
        int lo = (int)Math.Floor(l[i] - spread), hi = (int)Math.Ceiling(l[i] + spread);
        return hi - lo <= 2 ? $"{l[i]:0} vueltas" : $"{Math.Max(1, lo)}–{hi} vueltas";
    }

    private Control TyreChip(TyreCompound c)
    {
        var chip = new PanelContainer { CustomMinimumSize = new Vector2(30, 30), MouseFilter = Control.MouseFilterEnum.Ignore };
        chip.AddThemeStyleboxOverride("panel", Style(Colors.Black, 15, 0, 0, TyreColor(c)));
        var l = Text(StrategyOption.Letter(c), _black, 15, TyreColor(c));
        l.HorizontalAlignment = HorizontalAlignment.Center;
        l.VerticalAlignment = VerticalAlignment.Center;
        chip.AddChild(l);
        return chip;
    }
}
