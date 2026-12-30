using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Driver cards with tabs (F1 Manager style): PILOTO (the race orders: mode, battery, box), ESTRATEGIA (the
/// pit-stop plan as a stint timeline, editable stop by stop) and COCHE (state of the car: tyres, battery,
/// set-up, pressure, mistakes).
/// </summary>
public partial class RaceHud
{
    private enum CardTab { Driver, Strategy, Car }

    /// <summary>The strategy of a player car (null for AI cars / outside the race).</summary>
    public Func<string, IReadOnlyList<PlannedStop>?>? StrategyProvider { get; set; }
    /// <summary>The player edited a car's strategy.</summary>
    public event Action<string, List<PlannedStop>>? StrategyChanged;

    private sealed class CardTabs
    {
        public required HBoxContainer Strip;
        public required Button[] Buttons;
        public required Control[] Pages;
        public CardTab Current = CardTab.Driver;
        // Strategy page.
        public required StintBar Stints;
        public required Label StrategyInfo;
        public required VBoxContainer StopRows;
        public required Button AddStop;
        public string StopsKey = "";
        // Car page.
        public required Dictionary<string, (Label Value, ProgressBar? Bar)> CarRows;
    }

    private readonly Dictionary<DriverCard, CardTabs> _tabs = new();

    /// <summary>Tab strip and the two extra pages; <paramref name="driverPage"/> is the existing card body.</summary>
    private void BuildTabs(DriverCard card, VBoxContainer cardBox, Control driverPage)
    {
        var strip = Box(new HBoxContainer(), 0);
        string[] names = { "PILOTO", "ESTRATEGIA", "COCHE" };
        var buttons = new Button[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var b = new Button { Text = names[i], FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 38), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            b.AddThemeFontOverride("font", _black);
            b.AddThemeFontSizeOverride("font_size", 14);
            b.Pressed += () => SelectTab(card, (CardTab)index);
            buttons[i] = b;
            strip.AddChild(b);
        }
        cardBox.AddChild(strip);
        cardBox.MoveChild(strip, driverPage.GetIndex());

        var strategy = BuildStrategyPage(card, out var stints, out var info, out var rows, out var add);
        var carPage = BuildCarPage(out var carRows);
        cardBox.AddChild(strategy);
        cardBox.AddChild(carPage);
        var tabs = new CardTabs
        {
            Strip = strip, Buttons = buttons, Pages = new[] { driverPage, strategy, carPage },
            Stints = stints, StrategyInfo = info, StopRows = rows, AddStop = add, CarRows = carRows,
        };
        _tabs[card] = tabs;
        ShowTab(tabs);
    }

    private void SelectTab(DriverCard card, CardTab tab)
    {
        var tabs = _tabs[card];
        tabs.Current = tab;
        tabs.StopsKey = "";
        ShowTab(tabs);
        if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
    }

    private void ShowTab(CardTabs tabs)
    {
        for (int i = 0; i < tabs.Pages.Length; i++)
        {
            bool on = (int)tabs.Current == i;
            if (tabs.Pages[i].Visible != on) tabs.Pages[i].Visible = on;
            var b = tabs.Buttons[i];
            var bg = on ? CarbonRow : CarbonDeep;
            b.AddThemeStyleboxOverride("normal", TabStyle(bg, on));
            b.AddThemeStyleboxOverride("hover", TabStyle(bg.Lightened(0.06f), on));
            b.AddThemeStyleboxOverride("pressed", TabStyle(bg, on));
            b.AddThemeColorOverride("font_color", on ? Colors.White : Muted);
        }
    }

    private static StyleBoxFlat TabStyle(Color bg, bool selected)
    {
        var s = new StyleBoxFlat { BgColor = bg, ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 6, ContentMarginBottom = 6 };
        if (selected) { s.BorderWidthBottom = 3; s.BorderColor = F1Red; }
        return s;
    }

    // ---------------------------------------------------------------- strategy

    private Control BuildStrategyPage(DriverCard card, out StintBar stints, out Label info, out VBoxContainer rows, out Button add)
    {
        var page = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        page.AddThemeStyleboxOverride("panel", Style(CarbonRow, 0, 14, 10));
        var v = Box(new VBoxContainer(), 8);
        stints = new StintBar { CustomMinimumSize = new Vector2(0, 46), Font = _bold };
        v.AddChild(stints);
        info = Text("", _semi, 14, Muted);
        info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(info);
        rows = Box(new VBoxContainer(), 6);
        v.AddChild(rows);
        add = new Button { Text = "+ AÑADIR PARADA", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 42) };
        add.AddThemeFontSizeOverride("font_size", 15);
        add.Pressed += () => EditStrategy(card.CarId, plan =>
        {
            int total = _last?.TotalLaps ?? 30;
            int lastLap = plan.Count > 0 ? plan[^1].Lap : CurrentLap(card.CarId);
            int lap = Math.Min(total - 2, lastLap + Math.Max(3, (total - lastLap) / 2));
            // One set for the race: the stop is only for fuel.
            var tyre = Rules.TyreChanges ? TyreCompound.Medium : _last?.Cars.FirstOrDefault(c => c.CarId == card.CarId)?.TyreCompound ?? TyreCompound.Medium;
            plan.Add(new PlannedStop(Math.Max(lap, CurrentLap(card.CarId) + 1), tyre));
        });
        v.AddChild(add);
        page.AddChild(v);
        return page;
    }

    private int CurrentLap(string carId) => _last?.Cars.FirstOrDefault(c => c.CarId == carId)?.Lap ?? 1;

    private void EditStrategy(string carId, Action<List<PlannedStop>> edit)
    {
        var plan = StrategyProvider?.Invoke(carId)?.ToList();
        if (plan == null) return;
        edit(plan);
        int total = _last?.TotalLaps ?? 99;
        plan = plan.Select(s => s with { Lap = Math.Clamp(s.Lap, 1, Math.Max(1, total - 1)) }).OrderBy(s => s.Lap).ToList();
        StrategyChanged?.Invoke(carId, plan);
        foreach (var t in _tabs.Values) t.StopsKey = "";
        if (_last != null) UpdateCards(_last, _last.Cars.OrderBy(c => c.Position).ToList());
    }

    /// <summary>Compounds a planned stop cycles through (rain tyres included, for a wet race).</summary>
    private static readonly TyreCompound[] DryOrder = { TyreCompound.Soft, TyreCompound.Medium, TyreCompound.Hard, TyreCompound.Intermediate, TyreCompound.Wet };

    private void FillStrategy(CardTabs tabs, RaceCarState car)
    {
        var plan = StrategyProvider?.Invoke(car.CarId);
        int total = _last?.TotalLaps ?? 1;
        int lap = Math.Clamp(car.Lap, 1, total);
        tabs.Stints.Set(total, lap, StartCompound(car), plan ?? Array.Empty<PlannedStop>(), car.PitStopCount, car.TyreCompound);

        // Tyre outlook: how many laps the current set has left at this rate.
        double perLap = car.TyreAge > 0.5 ? car.TyreWear / car.TyreAge : 0;
        string life = perLap > 0 ? $"unas {Math.Max(0, (TyreModel.StopThreshold - car.TyreWear) / perLap):0} vueltas hasta el límite" : "";
        tabs.StrategyInfo.Text = $"{TyreName(car.TyreCompound)} · {car.TyreAge:0} vueltas · {car.TyreWear * 100:0}% desgaste{(life == "" ? "" : " · " + life)}";

        if (plan == null) return;
        string key = string.Join(",", plan.Select(p => $"{p.Lap}{p.Compound}")) + $"|{car.PitStopCount}|{lap}";
        if (key == tabs.StopsKey) return;
        tabs.StopsKey = key;
        foreach (var child in tabs.StopRows.GetChildren()) child.QueueFree();
        for (int i = 0; i < plan.Count; i++)
        {
            int index = i;
            var stop = plan[i];
            bool done = i < car.PitStopCount;
            var row = Box(new HBoxContainer(), 6);
            var caption = Text($"PARADA {i + 1}", _bold, 14, Muted);
            caption.CustomMinimumSize = new Vector2(78, 0);
            caption.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(caption);
            if (done)
            {
                var doneLabel = Text("HECHA", _black, 15, Gain);
                doneLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                doneLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                row.AddChild(doneLabel);
                tabs.StopRows.AddChild(row);
                continue;
            }
            var minus = SmallButton("−", 40);
            minus.Disabled = stop.Lap <= lap;
            minus.Pressed += () => EditStrategy(car.CarId, p => p[index] = p[index] with { Lap = Math.Max(lap, p[index].Lap - 1) });
            row.AddChild(minus);
            var lapLabel = Text($"V. {stop.Lap}", _black, 17, Colors.White);
            lapLabel.HorizontalAlignment = HorizontalAlignment.Center;
            lapLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            lapLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(lapLabel);
            var plus = SmallButton("+", 40);
            plus.Disabled = stop.Lap >= total - 1;
            plus.Pressed += () => EditStrategy(car.CarId, p => p[index] = p[index] with { Lap = p[index].Lap + 1 });
            row.AddChild(plus);
            if (Rules.Refuelling)
            {
                // What the hose will put in for the stint after it.
                double kg = FuelModel.StintLoad(car.FuelLoad, car.FuelPerLap * car.FuelEfficiency, (i + 1 < plan.Count ? plan[i + 1].Lap : total) - stop.Lap) - FuelModel.Reserve;
                var fuel = Text($"{kg:0} kg", _bold, 14, Muted);
                fuel.CustomMinimumSize = new Vector2(48, 0);
                fuel.HorizontalAlignment = HorizontalAlignment.Right;
                fuel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                row.AddChild(fuel);
            }
            var tyre = SmallButton(TyreLetter(stop.Compound), 44);
            tyre.AddThemeColorOverride("font_color", Colors.Black);
            tyre.AddThemeStyleboxOverride("normal", Style(TyreColor(stop.Compound), 22, 0, 0));
            tyre.AddThemeStyleboxOverride("hover", Style(TyreColor(stop.Compound).Lightened(0.15f), 22, 0, 0));
            tyre.AddThemeStyleboxOverride("pressed", Style(TyreColor(stop.Compound).Darkened(0.1f), 22, 0, 0));
            tyre.Pressed += () => EditStrategy(car.CarId, p =>
            {
                int k = Array.IndexOf(DryOrder, p[index].Compound);
                p[index] = p[index] with { Compound = DryOrder[(k + 1 + DryOrder.Length) % DryOrder.Length] };
            });
            if (Rules.TyreChanges) row.AddChild(tyre);
            else tyre.QueueFree();
            var remove = SmallButton("×", 40);
            remove.Pressed += () => EditStrategy(car.CarId, p => p.RemoveAt(index));
            row.AddChild(remove);
            tabs.StopRows.AddChild(row);
        }
        tabs.AddStop.Visible = plan.Count < 3 && lap < total - 3 && (Rules.TyreChanges || Rules.Refuelling);
        tabs.AddStop.Text = Rules.TyreChanges ? "+ AÑADIR PARADA" : "+ AÑADIR REPOSTAJE";
    }

    private Button SmallButton(string text, int width)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(width, 38) };
        b.AddThemeFontOverride("font", _black);
        b.AddThemeFontSizeOverride("font_size", 18);
        return b;
    }

    private readonly Dictionary<string, TyreCompound> _startCompound = new();

    private TyreCompound StartCompound(RaceCarState car)
    {
        if (car.StartTyre is { } start) return start;
        if (car.PitStopCount == 0) _startCompound[car.CarId] = car.TyreCompound;
        return _startCompound.TryGetValue(car.CarId, out var c) ? c : car.TyreCompound;
    }

    // ---------------------------------------------------------------- car

    private Control BuildCarPage(out Dictionary<string, (Label Value, ProgressBar? Bar)> rows)
    {
        var page = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        page.AddThemeStyleboxOverride("panel", Style(CarbonRow, 0, 14, 10));
        var v = Box(new VBoxContainer(), 6);
        rows = new Dictionary<string, (Label, ProgressBar?)>();
        foreach (var (key, caption, bar) in new[]
        {
            ("tyre", "NEUMÁTICO", false), ("wear", "VIDA NEUMÁTICO", true), ("temp", "TEMPERATURA", false),
            ("battery", "BATERÍA", true), ("energy", "MODO ENERGÍA", false), ("setup", "REGLAJE", false),
            ("pressure", "PRESIÓN RIVAL", true), ("mistakes", "ERRORES", false), ("stops", "PARADAS", false),
        })
        {
            var row = Box(new HBoxContainer(), 8);
            var c = Text(caption, _bold, 14, Muted);
            c.CustomMinimumSize = new Vector2(120, 0);
            c.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(c);
            ProgressBar? pb = null;
            if (bar)
            {
                pb = new ProgressBar { MinValue = 0, MaxValue = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 10), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
                pb.AddThemeStyleboxOverride("background", Style(new Color(1, 1, 1, 0.14f), 4, 0, 0));
                pb.AddThemeStyleboxOverride("fill", Style(Cyan, 4, 0, 0));
                row.AddChild(pb);
            }
            var value = Text("-", _bold, 16, Colors.White);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            value.SizeFlagsHorizontal = bar ? Control.SizeFlags.Fill : Control.SizeFlags.ExpandFill;
            value.CustomMinimumSize = new Vector2(bar ? 56 : 0, 0);
            value.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            row.AddChild(value);
            rows[key] = (value, pb);
            v.AddChild(row);
        }
        page.AddChild(v);
        return page;
    }

    private void FillCarPage(CardTabs tabs, RaceCarState car)
    {
        var r = tabs.CarRows;
        void Set(string key, string text, Color? color = null, double? bar = null, Color? barColor = null)
        {
            var (label, pb) = r[key];
            label.Text = text;
            label.AddThemeColorOverride("font_color", color ?? Colors.White);
            if (pb != null && bar is { } b)
            {
                pb.Value = Math.Clamp(b * 100, 0, 100);
                if (barColor is { } bc) pb.AddThemeStyleboxOverride("fill", Style(bc, 4, 0, 0));
            }
        }
        var spec = TyreModel.Spec(car.TyreCompound);
        Set("tyre", $"{TyreName(car.TyreCompound)} · {car.TyreAge:0} V.", TyreColor(car.TyreCompound));
        double left = 1 - car.TyreWear;
        Set("wear", $"{left * 100:0}%", left < 0.3 ? Loss : Colors.White, left, left < 0.3 ? Loss : left < 0.55 ? TyreMedium : Gain);
        bool cold = car.TyreTemp < spec.WindowLow, hot = car.TyreTemp > spec.WindowHigh;
        Set("temp", $"{car.TyreTemp:0}°  {(cold ? "FRÍOS" : hot ? "CALIENTES" : "ÓPTIMOS")}", cold ? Cyan : hot ? Loss : Gain);
        bool hybrid = Rules.Hybrid != HybridKind.None;
        if (r["battery"].Value.GetParent() is Control charge) charge.Visible = hybrid;
        if (r["energy"].Value.GetParent() is Control order) order.Visible = hybrid;
        Set("battery", $"{car.Battery * 100:0}%", null, car.Battery, car.Battery < 0.2 && Rules.Hybrid == HybridKind.Battery ? Loss : Cyan);
        Set("energy", car.OvertakeActive ? Rules.Overtake == OvertakeAid.Drs ? "DRS" : "OVERTAKE" : Rules.Hybrid == HybridKind.Kers ? EnergyModel.Name(car.Energy, Rules) : EnergyName(car.Energy), car.OvertakeActive ? Gain : Colors.White);
        double sat = car.SetupFactor;
        string setup = sat >= 1.004 ? "MUY BUENO" : sat >= 1.0 ? "BUENO" : sat >= 0.995 ? "CORRECTO" : "MEJORABLE";
        Set("setup", setup, sat >= 1.0 ? Gain : sat >= 0.995 ? Colors.White : TyreMedium);
        Set("pressure", car.Pressure > 0.05 ? $"{car.Pressure * 100:0}%" : "-", car.Pressure > 0.5 ? Loss : null, car.Pressure, car.Pressure > 0.5 ? Loss : TyreMedium);
        Set("mistakes", car.Mistake != MistakeKind.None ? $"{car.Mistakes} · {MistakeName(car.Mistake)}" : $"{car.Mistakes}", car.Mistake != MistakeKind.None ? Loss : null);
        Set("stops", $"{car.PitStopCount}");
    }

    private static string EnergyName(EnergyMode m) => m switch
    {
        EnergyMode.Harvest => "RECARGAR", EnergyMode.Boost => "ATAQUE", _ => "EQUILIBRADO",
    };

    private static string MistakeName(MistakeKind m) => m switch
    {
        MistakeKind.LockUp => "BLOQUEO", MistakeKind.RunWide => "SE ABRE", MistakeKind.OffTrack => "FUERA", MistakeKind.Spin => "TROMPO", _ => "",
    };

    /// <summary>Called from FillCard: tab strip state and the page being shown.</summary>
    private void FillTabs(DriverCard card, RaceCarState car)
    {
        if (!_tabs.TryGetValue(card, out var tabs)) return;
        bool race = _last?.Session is not { IsTimed: true };
        // Strategy only exists in the race.
        if (tabs.Buttons[1].Visible != race) tabs.Buttons[1].Visible = race;
        if (!race && tabs.Current == CardTab.Strategy) { tabs.Current = CardTab.Driver; ShowTab(tabs); }
        if (tabs.Current == CardTab.Strategy) FillStrategy(tabs, car);
        else if (tabs.Current == CardTab.Car) FillCarPage(tabs, car);
    }
}

/// <summary>
/// The race as stints: one bar per tyre set coloured by compound, the laps done darker, pit stops as gaps,
/// and a marker for the current lap.
/// </summary>
public partial class StintBar : Control
{
    public Font? Font { get; set; }
    /// <summary>Laps where the next stop costs little (drawn as an amber band), null = none.</summary>
    public (int From, int To)? Window { get; set; }
    /// <summary>Hide the current-lap marker (before the start).</summary>
    public bool HideLap { get; set; }
    private int _total = 1, _lap = 1, _done;
    private TyreCompound _start;
    private IReadOnlyList<PlannedStop> _plan = Array.Empty<PlannedStop>();

    public StintBar() => MouseFilter = MouseFilterEnum.Ignore;

    public void Set(int total, int lap, TyreCompound start, IReadOnlyList<PlannedStop> plan, int done, TyreCompound current)
    {
        _total = Math.Max(1, total);
        _lap = lap;
        _start = start;
        _plan = plan;
        _done = done;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X, h = 22f, top = 4f;
        float X(float lap) => Mathf.Clamp(lap / _total, 0, 1) * w;
        var bounds = new List<(int From, int To, TyreCompound Tyre)>();
        int from = 0;
        var tyre = _start;
        foreach (var stop in _plan)
        {
            bounds.Add((from, stop.Lap, tyre));
            from = stop.Lap;
            tyre = stop.Compound;
        }
        bounds.Add((from, _total, tyre));
        foreach (var (a, b, t) in bounds)
        {
            var color = t switch
            {
                TyreCompound.Soft => new Color("#ff3b30"), TyreCompound.Hard => new Color("#f2f2f2"),
                TyreCompound.Intermediate => new Color("#43b02a"), TyreCompound.Wet => new Color("#3d8bff"), _ => new Color("#ffd400"),
            };
            float x0 = X(a) + (a > 0 ? 2 : 0), x1 = X(b) - (b < _total ? 2 : 0);
            if (x1 <= x0) continue;
            DrawRect(new Rect2(x0, top, x1 - x0, h), color.Darkened(0.55f));
            float doneTo = Mathf.Min(x1, X(_lap - 1));
            if (doneTo > x0) DrawRect(new Rect2(x0, top, doneTo - x0, h), color.Darkened(0.15f));
            if (Font != null)
            {
                string letter = StrategyOption.Letter(t);
                var size = Font.GetStringSize(letter, HorizontalAlignment.Left, -1, 14);
                if (x1 - x0 > size.X + 4)
                    DrawString(Font, new Vector2((x0 + x1 - size.X) / 2, top + h - 5), letter, HorizontalAlignment.Left, -1, 14, Colors.Black);
            }
        }
        if (Window is { } win && win.To >= win.From)
        {
            float a0 = X(win.From - 1), a1 = Mathf.Max(a0 + 4, X(win.To));
            DrawRect(new Rect2(a0, top - 3, a1 - a0, h + 6), new Color(1, 0.77f, 0, 0.28f));
            DrawRect(new Rect2(a0, top - 3, a1 - a0, h + 6), new Color(1, 0.77f, 0, 0.9f), false, 2);
        }
        // Current lap marker and lap numbers under the bar.
        float xl = X(_lap - 0.5f);
        if (!HideLap) DrawRect(new Rect2(xl - 1.5f, 0, 3, h + 8), Colors.White);
        if (Font != null)
        {
            DrawString(Font, new Vector2(0, top + h + 16), "V1", HorizontalAlignment.Left, -1, 13, new Color(1, 1, 1, 0.6f));
            string end = $"V{_total}";
            var s = Font.GetStringSize(end, HorizontalAlignment.Left, -1, 13);
            DrawString(Font, new Vector2(w - s.X, top + h + 16), end, HorizontalAlignment.Left, -1, 13, new Color(1, 1, 1, 0.6f));
            foreach (var stop in _plan)
            {
                string label = stop.Lap.ToString();
                var ls = Font.GetStringSize(label, HorizontalAlignment.Left, -1, 13);
                float x = X(stop.Lap) - ls.X / 2;
                if (x > 24 && x < w - 40) DrawString(Font, new Vector2(x, top + h + 16), label, HorizontalAlignment.Left, -1, 13, Colors.White);
            }
        }
    }
}
