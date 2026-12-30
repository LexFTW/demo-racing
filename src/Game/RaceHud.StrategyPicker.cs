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
    public event Action<Dictionary<string, StrategyOption>, Dictionary<string, FuelLoad>>? StrategyConfirmed;
    private readonly Dictionary<string, FuelLoad> _pickedFuel = new();

    private Control? _picker;
    private Label? _pickerNote;
    private readonly Dictionary<string, StrategyOption> _picked = new();

    public bool StrategyPickerOpen => _picker != null;

    public void ShowStrategyPicker(IReadOnlyList<(string CarId, Driver Driver, Team Team)> cars, IReadOnlyDictionary<string, IReadOnlyList<StrategyOption>> optionsByCar,
        IReadOnlyDictionary<string, RaceCarState> states, int totalLaps, RaceRules rules)
    {
        CloseStrategyPicker();
        _picked.Clear();
        _pickedFuel.Clear();
        if (cars.Count == 0 || cars.Any(c => !optionsByCar.TryGetValue(c.CarId, out var o) || o.Count == 0)) return;

        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop, Theme = _root.Theme };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        dim.AddChild(center);

        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.97f }, 10, 0, 0));
        var box = Box(new VBoxContainer(), 0);
        box.AddChild(new ColorRect { Color = F1Red, CustomMinimumSize = new Vector2(0, 5) });
        var pad = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) pad.AddThemeConstantOverride($"margin_{side}", 22);
        foreach (var side in new[] { "top", "bottom" }) pad.AddThemeConstantOverride($"margin_{side}", 16);
        var inner = Box(new VBoxContainer(), 12);
        var titleRow = Box(new HBoxContainer(), 10);
        var title = Text("ESTRATEGIA DE CARRERA", _wide, 22, Colors.White);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        titleRow.AddChild(title);
        var lapsLabel = Text($"{totalLaps} VUELTAS", _black, 18, Muted);
        lapsLabel.VerticalAlignment = VerticalAlignment.Center;
        titleRow.AddChild(lapsLabel);
        inner.AddChild(titleRow);
        // What is special about this regulation (2026's needs no introduction).
        if (rules != RaceRules.Default)
        {
            var tags = Box(new HBoxContainer(), 8);
            foreach (string name in new[] { rules.RefuelName, rules.TyreChanges ? null : rules.TyreName, rules.HybridName, rules.OvertakeName }.OfType<string>())
            {
                var tag = new PanelContainer();
                tag.AddThemeStyleboxOverride("panel", Style(CarbonRow, 4, 10, 3));
                tag.AddChild(Text(name.ToUpperInvariant(), _black, 13, Amber));
                tags.AddChild(tag);
            }
            inner.AddChild(tags);
        }
        _pickerNote = Text("", _bold, 16, Amber);
        _pickerNote.Visible = false;
        inner.AddChild(_pickerNote);

        // The weekend's tyres as the engineer knows them (team data; sets of the first car).
        if (states.TryGetValue(cars[0].CarId, out var first))
        {
            inner.AddChild(Text("NEUMÁTICOS · CUÁNTO DURA UN JUEGO NUEVO", _bold, 12, Muted));
            var tiles = Box(new HBoxContainer(), 8);
            for (int i = 0; i < 3; i++) tiles.AddChild(CompoundTile(first, i));
            inner.AddChild(tiles);
        }

        var columns = Box(new HBoxContainer(), 16);
        foreach (var (carId, driver, team) in cars)
        {
            var options = optionsByCar[carId];
            double best = options.Min(o => o.Seconds);
            var col = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 6);
            var head = Box(new HBoxContainer(), 8);
            head.AddChild(new ColorRect { Color = new Color(team.Color), CustomMinimumSize = new Vector2(5, 26), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });
            head.AddChild(Text(Surname(driver).ToUpperInvariant(), _black, 20, Colors.White));
            col.AddChild(head);
            var group = new ButtonGroup();
            // With refuelling, the kilos on the grid depend on the plan's first stop.
            Action<StrategyOption>? refuel = null;
            for (int i = 0; i < options.Count; i++)
            {
                var option = options[i];
                var button = OptionButton(option, option.Seconds - best, i == 0, group, totalLaps);
                button.ButtonPressed = i == 0;
                button.Toggled += on => { if (on) { _picked[carId] = option; refuel?.Invoke(option); } };
                col.AddChild(button);
            }
            _picked[carId] = options[0];

            // The fuel load: how much it starts with.
            if (states.TryGetValue(carId, out var st) && st.FuelPerLap > 0)
            {
                col.AddChild(Text(rules.Refuelling ? "GASOLINA HASTA LA PRIMERA PARADA" : "GASOLINA DE SALIDA", _bold, 12, Muted));
                var fuelRow = Box(new HBoxContainer(), 6);
                string Describe(FuelLoad l) => rules.Refuelling ? FuelModel.DescribeStint(l) : FuelModel.Describe(l);
                double perLap = st.FuelPerLap * st.FuelEfficiency;
                double Kg(FuelLoad l, StrategyOption o) => !rules.Refuelling ? FuelModel.LoadFor(l, perLap, totalLaps)
                    : Math.Min(FuelModel.LoadFor(l, perLap, totalLaps), FuelModel.StintLoad(l, perLap, o.Stops.Count > 0 ? o.Stops[0].Lap : totalLaps));
                var loads = new List<(FuelLoad Load, Button Button)>();
                var fuelNote = Text(Describe(FuelLoad.Normal), _semi, 13, Muted);
                fuelNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                fuelNote.CustomMinimumSize = new Vector2(400, 0);
                var fuelGroup = new ButtonGroup();
                foreach (var load in new[] { FuelLoad.Short, FuelLoad.Normal, FuelLoad.Safe })
                {
                    double kg = Kg(load, options[0]);
                    var fb = new Button { Text = $"{FuelModel.Name(load).ToUpperInvariant()}\n{kg:0} kg", ToggleMode = true, ButtonGroup = fuelGroup, FocusMode = Control.FocusModeEnum.None,
                        CustomMinimumSize = new Vector2(0, 54), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                    fb.AddThemeFontOverride("font", _black);
                    fb.AddThemeFontSizeOverride("font_size", 14);
                    fb.AddThemeStyleboxOverride("normal", Style(CarbonRow, 6, 0, 0));
                    fb.AddThemeStyleboxOverride("hover", Style(CarbonRow.Lightened(0.06f), 6, 0, 0));
                    fb.AddThemeStyleboxOverride("pressed", Style(CarbonRow.Lightened(0.04f), 6, 0, 0, F1Red));
                    fb.AddThemeStyleboxOverride("hover_pressed", Style(CarbonRow.Lightened(0.08f), 6, 0, 0, F1Red));
                    fb.ButtonPressed = load == FuelLoad.Normal;
                    var l = load;
                    fb.Toggled += on => { if (on) { _pickedFuel[carId] = l; fuelNote.Text = Describe(l); } };
                    loads.Add((load, fb));
                    fuelRow.AddChild(fb);
                }
                _pickedFuel[carId] = FuelLoad.Normal;
                if (rules.Refuelling)
                    refuel = o => { foreach (var (load, button) in loads) button.Text = $"{FuelModel.Name(load).ToUpperInvariant()}\n{Kg(load, o):0} kg"; };
                col.AddChild(fuelRow);
                col.AddChild(Text($"Consumo previsto: {st.FuelPerLap * st.FuelEfficiency:0.00} kg por vuelta", _semi, 13, Muted));
                col.AddChild(fuelNote);
            }
            columns.AddChild(col);
        }
        inner.AddChild(columns);

        var go = Pill("A LA PARRILLA", () =>
        {
            var chosen = new Dictionary<string, StrategyOption>(_picked);
            var fuel = new Dictionary<string, FuelLoad>(_pickedFuel);
            CloseStrategyPicker();
            StrategyConfirmed?.Invoke(chosen, fuel);
        }, 340);
        go.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        inner.AddChild(go);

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
        var fuel = new Dictionary<string, FuelLoad>(_pickedFuel);
        CloseStrategyPicker();
        StrategyConfirmed?.Invoke(chosen, fuel);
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

    /// <summary>A strategy as a flat card: name and time against the best, and the race as stints.</summary>
    private Button OptionButton(StrategyOption option, double delta, bool recommended, ButtonGroup group, int totalLaps)
    {
        var b = new Button { ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(400, 84) };
        b.AddThemeStyleboxOverride("normal", Style(CarbonRow, 6, 0, 0));
        b.AddThemeStyleboxOverride("hover", Style(CarbonRow.Lightened(0.06f), 6, 0, 0));
        b.AddThemeStyleboxOverride("pressed", Style(CarbonRow.Lightened(0.04f), 6, 0, 0, F1Red));
        b.AddThemeStyleboxOverride("hover_pressed", Style(CarbonRow.Lightened(0.08f), 6, 0, 0, F1Red));
        var pad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        pad.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        foreach (var side in new[] { "left", "right" }) pad.AddThemeConstantOverride($"margin_{side}", 12);
        foreach (var side in new[] { "top", "bottom" }) pad.AddThemeConstantOverride($"margin_{side}", 8);
        var v = Box(new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 2);
        var top = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 6);
        string name = option.Stops.Count == 0 && WeatherModel.IsWetTyre(option.Start) ? $"{option.Name} · A SECO AL SECARSE" : option.Name;
        var nameLabel = Text(name, _black, 16, Colors.White);
        nameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        top.AddChild(nameLabel);
        var deltaLabel = recommended ? Text("RECOMENDADA", _black, 14, Gain)
            : delta < 0.05 ? Text("MISMO TIEMPO", _black, 14, Gain)
            : Text($"+{delta:0.0} s", _black, 15, delta < 5 ? TyreMedium : Loss);
        top.AddChild(deltaLabel);
        v.AddChild(top);
        var stints = new StintBar { CustomMinimumSize = new Vector2(0, 46), Font = _bold, HideLap = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        stints.Set(totalLaps, totalLaps + 1, option.Start, option.Stops, 0, option.Start); // drawn as "done": full colour
        v.AddChild(stints);
        pad.AddChild(v);
        b.AddChild(pad);
        return b;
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
