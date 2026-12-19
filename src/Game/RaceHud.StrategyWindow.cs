using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The ESTRATEGIA window (full screen, see-through like TIEMPOS and CLIMA), one column per car of yours:
/// the tyre it is on (temperature window, wear, laps to the cliff), the pit window, the plans from here
/// (stay out, one or two more stops, timed with the engineer's tyre data and the sets left; USAR applies
/// one) and the cars around it (undercut and overcut). Under them, the track (rubber, asphalt) and the
/// practice data on each compound. In practice and qualifying it shows what the engineer knows of the tyres.
/// </summary>
public partial class RaceHud
{
    private PanelContainer _strategyWindow = null!;
    private HBoxContainer _strategyColumns = null!;
    private Label _strategyTrack = null!;
    private readonly Dictionary<string, StrategyColumn> _strategyCols = new();
    private double _strategyRefreshAt;

    private sealed class StrategyColumn
    {
        public required VBoxContainer Root;
        public required ColorRect Bar;
        public required Label Head, Lap, Tyre, Cliff, Window, Mine, Ahead, Behind;
        public required VBoxContainer Plans, Life;
        public string PlansKey = "", LifeKey = "";
    }

    private void BuildStrategyWindow()
    {
        _strategyWindow = new PanelContainer { Visible = false, Theme = _root.Theme, MouseFilter = Control.MouseFilterEnum.Stop };
        FullScreenWindow(_strategyWindow);
        var v = Box(new VBoxContainer(), 8);
        var head = Box(new HBoxContainer(), 10);
        var title = Text("ESTRATEGIA", _wide, 22, Colors.White);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(CloseButton(() => ToggleStrategyWindow(false)));
        v.AddChild(head);
        var scroll = new TouchScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _strategyColumns = Box(new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 16);
        scroll.AddChild(_strategyColumns);
        v.AddChild(scroll);
        _strategyTrack = Text("", _bold, 15, Muted);
        _strategyTrack.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(_strategyTrack);
        _strategyWindow.AddChild(v);
        AddChild(_strategyWindow);
    }

    private void ToggleStrategyWindow(bool? show = null)
    {
        bool open = show ?? !_strategyWindow.Visible;
        if (open) { _timing.Visible = false; _forecastPanel.Visible = false; }
        _strategyWindow.Visible = open;
        UpdateOverlays();
        _strategyRefreshAt = 0;
        if (open && _last != null) FillStrategyWindow(_last);
    }

    private StrategyColumn StrategyColumnFor(string carId)
    {
        if (_strategyCols.TryGetValue(carId, out var col)) return col;
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", Style(CarbonRow, 10, 16, 12));
        var root = Box(new VBoxContainer(), 6);
        var head = Box(new HBoxContainer(), 8);
        var bar = new ColorRect { CustomMinimumSize = new Vector2(5, 28), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        head.AddChild(bar);
        var name = Text("", _black, 22, Colors.White);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(name);
        var lap = Text("", _bold, 16, Muted);
        head.AddChild(lap);
        root.AddChild(head);
        Label Line(int size = 16, Color? color = null)
        {
            var l = Text("", _bold, size, color ?? Colors.White);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            root.AddChild(l);
            return l;
        }
        var tyre = Line(17);
        var cliff = Line();
        var window = Line(16, Amber);
        var minePlan = Line(15, Cyan);
        root.AddChild(Text("PLANES DESDE AQUÍ", _bold, 13, Muted));
        var plans = Box(new VBoxContainer(), 4);
        root.AddChild(plans);
        root.AddChild(Text("NEUMÁTICOS · LO QUE SABE EL INGENIERO", _bold, 13, Muted));
        var life = Box(new VBoxContainer(), 3);
        root.AddChild(life);
        root.AddChild(Text("RIVALES", _bold, 13, Muted));
        var ahead = Line(15);
        var behind = Line(15);
        panel.AddChild(root);
        _strategyColumns.AddChild(panel);
        col = new StrategyColumn { Root = root, Bar = bar, Head = name, Lap = lap, Tyre = tyre, Cliff = cliff, Window = window, Mine = minePlan, Plans = plans, Life = life, Ahead = ahead, Behind = behind };
        _strategyCols[carId] = col;
        return col;
    }

    private void FillStrategyWindow(RaceSnapshot s)
    {
        if (!_strategyWindow.Visible) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _strategyRefreshAt) return;
        _strategyRefreshAt = now + 0.5;
        bool race = s.Session.Type == SessionType.Race;
        var mine = s.Cars.Where(c => c.TeamId == s.PlayerTeamId).OrderBy(c => c.CarId, StringComparer.Ordinal).ToList();
        foreach (var car in mine) FillStrategyColumn(StrategyColumnFor(car.CarId), car, s, race);

        var any = mine.FirstOrDefault();
        if (any != null)
            _strategyTrack.Text = $"PISTA · goma {any.TrackRubber * 100:0}% ({RubberWord(any.TrackRubber)}) · asfalto {any.TrackTemp:0} °C ({AsphaltWord(any.TrackTemp)})"
                + "   ·   Más datos de cada compuesto: tandas largas en los libres.";
    }

    private static string RubberWord(double r) => r < 0.3 ? "pista verde: las gomas granulan" : r < 0.7 ? "cogiendo goma" : "con mucha goma: cuida las gomas";
    private static string AsphaltWord(double t) => t >= 42 ? "muy caliente: más desgaste" : t >= 32 ? "normal" : "frío: cuesta calentar las gomas";

    private void FillStrategyColumn(StrategyColumn col, RaceCarState car, RaceSnapshot s, bool race)
    {
        var driver = Drivers.Get(car.DriverId);
        col.Bar.Color = new Color(Teams.Get(car.TeamId).Color);
        col.Head.Text = (race ? $"P{car.Position} " : "") + Surname(driver).ToUpperInvariant();
        int total = Math.Max(1, s.TotalLaps);
        col.Lap.Text = race ? $"V. {Math.Clamp(car.Lap, 1, total)}/{total}" : "";

        // The tyre it is on.
        bool wet = WeatherModel.IsWetTyre(car.TyreCompound);
        int window = TyreModel.Window(car);
        string temp = window < 0 ? "FRÍAS" : window > 0 ? "CALIENTES" : "EN VENTANA";
        col.Tyre.Text = car.InGarage ? "En el garaje" : $"{TyreName(car.TyreCompound)} · {car.TyreAge:0} v. · {car.TyreWear * 100:0}% · {car.TyreTemp:0} °C {temp}";
        col.Tyre.AddThemeColorOverride("font_color", window == 0 ? Colors.White : window < 0 ? Cyan : Loss);

        col.Cliff.Visible = race && !wet && !car.Retired;
        col.Window.Visible = false;
        if (race && !wet && !car.Retired)
        {
            if (TyreModel.OverCliff(car))
            {
                double loss = RaceOrderCalculator.BaseLapSeconds * (1 / TyreModel.WearGrip(car.TyreWear) - 1 / TyreModel.WearGrip(TyreModel.StopThreshold));
                col.Cliff.Text = $"SOBRE EL PRECIPICIO: pierde {loss:0.0} s por vuelta. Hay que parar.";
                col.Cliff.AddThemeColorOverride("font_color", Loss);
            }
            else
            {
                double laps = StrategyPlanner.LapsToCliff(car, total);
                double spread = car.TyreLifeSpread is { Length: 3 } sp && TyreWeekend.Index(car.TyreCompound) is var i && i >= 0 ? sp[i] * (1 - car.TyreWear / TyreModel.StopThreshold) : 0;
                string range = spread >= 1.5 ? $"{Math.Max(0, laps - spread):0}–{laps + spread:0}" : $"unas {laps:0}";
                col.Cliff.Text = $"Precipicio en {range} vueltas (hacia la V.{car.Lap + (int)laps})";
                col.Cliff.AddThemeColorOverride("font_color", laps < 4 ? Amber : Colors.White);
            }
        }

        // Plans from here (race), or the tyre data only (practice / qualifying).
        var plans = race && !car.Retired && car.Status == CarStatus.Racing ? StrategyPlanner.FromHere(car, total) : new List<StrategyOption>();
        var current = StrategyProvider?.Invoke(car.CarId)?.Skip(car.PitStopCount).ToList() ?? new List<PlannedStop>();
        var firstStop = plans.FirstOrDefault(p => p.Stops.Count > 0);
        if (firstStop != null)
        {
            col.Window.Visible = true;
            col.Window.Text = firstStop.WindowFrom == firstStop.WindowTo ? $"VENTANA DE PARADA: V.{firstStop.WindowFrom}" : $"VENTANA DE PARADA: V.{firstStop.WindowFrom}–{firstStop.WindowTo}";
        }
        col.Mine.Visible = race && !car.Retired;
        col.Mine.Text = current.Count == 0 ? "TU PLAN: sin más paradas" : "TU PLAN: " + string.Join(" · ", current.Select(x => $"box V.{x.Lap} → {TyreName(x.Compound).ToLowerInvariant()}"));
        string key = string.Join("|", plans.Select(p => $"{p.Sequence}{string.Join(",", p.Stops.Select(x => x.Lap))}{p.Seconds - plans[0].Seconds:0}"))
            + "#" + string.Join(",", current.Select(x => $"{x.Lap}{x.Compound}")) + race;
        if (key != col.PlansKey)
        {
            col.PlansKey = key;
            foreach (var child in col.Plans.GetChildren()) child.QueueFree();
            if (plans.Count == 0)
                col.Plans.AddChild(Text(race ? "Sin planes: neumáticos de lluvia o fuera de carrera." : "Los planes aparecen en la carrera.", _semi, 14, Muted));
            foreach (var plan in plans)
                col.Plans.AddChild(PlanRow(car, plan, plan.Seconds - plans[0].Seconds, Same(plan.Stops, current)));
        }

        // What the engineer knows of each compound.
        string lifeKey = string.Join(",", car.TyreLife.Select(x => x.ToString("0"))) + string.Join(",", car.TyreLifeSpread.Select(x => x.ToString("0")))
            + string.Join(",", car.TyreData.Select(x => x.ToString("0.00"))) + string.Join(",", car.SetsLeft);
        if (lifeKey != col.LifeKey)
        {
            col.LifeKey = lifeKey;
            foreach (var child in col.Life.GetChildren()) child.QueueFree();
            col.Life.AddChild(TyreLifeTable(car));
        }

        // The cars around it.
        col.Ahead.Visible = col.Behind.Visible = race;
        if (race)
        {
            var ahead = s.Cars.FirstOrDefault(c => c.Position == car.Position - 1 && !c.Retired);
            var behind = s.Cars.FirstOrDefault(c => c.Position == car.Position + 1 && !c.Retired);
            (col.Ahead.Text, var ac) = RivalLine("DELANTE", ahead, ahead == null ? 0 : car.GapToCarAhead, car, true);
            col.Ahead.AddThemeColorOverride("font_color", ac);
            (col.Behind.Text, var bc) = RivalLine("DETRÁS", behind, behind?.GapToCarAhead ?? 0, car, false);
            col.Behind.AddThemeColorOverride("font_color", bc);
        }
    }

    private static bool Same(IReadOnlyList<PlannedStop> a, IReadOnlyList<PlannedStop> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Lap == p.Second.Lap && p.First.Compound == p.Second.Compound);

    /// <summary>"DELANTE · Leclerc a 1,8 s · Medio 18 v. · UNDERCUT POSIBLE".</summary>
    private (string, Color) RivalLine(string label, RaceCarState? rival, double gap, RaceCarState car, bool ahead)
    {
        if (rival == null) return ($"{label} · nadie", Muted);
        string who = Surname(Drivers.Get(rival.DriverId));
        string text = $"{label} · {who} a {gap:0.0} s · {TyreName(rival.TyreCompound)} {rival.TyreAge:0} v.";
        if (rival.PitLane) return (text + " · EN BOXES", Cyan);
        if (rival.TeamId == car.TeamId) return (text + " · compañero", Muted);
        if (ahead && car.TyreWear > 0.3 && rival.TyreWear >= car.TyreWear - 0.05 && gap < StrategyPlanner.UndercutGain(rival.TyreWear))
            return (text + " · UNDERCUT POSIBLE", Gain);
        if (!ahead && rival.TyreWear > 0.3 && car.TyreWear >= rival.TyreWear - 0.05 && gap < StrategyPlanner.UndercutGain(car.TyreWear))
            return (text + " · RIESGO DE UNDERCUT", Amber);
        return (text, Colors.White);
    }

    private Control PlanRow(RaceCarState car, StrategyOption plan, double delta, bool active)
    {
        var row = new PanelContainer();
        row.AddThemeStyleboxOverride("panel", Style(CarbonDeep, 8, 10, 6, active ? F1Red : null));
        var h = Box(new HBoxContainer(), 6);
        foreach (var compound in plan.Stops.Select(x => x.Compound).Prepend(plan.Start))
        {
            var chip = TyreChip(compound);
            chip.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            h.AddChild(chip);
        }
        string stops = plan.Stops.Count == 0 ? "hasta el final" : string.Join(" · ", plan.Stops.Select(x => $"box V.{x.Lap}"));
        var text = Text($"{plan.Name} · {stops}", _bold, 15, Colors.White);
        text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        text.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        h.AddChild(text);
        var d = Text(delta < 0.5 ? "MEJOR" : $"+{delta:0.0} s", _black, 15, delta < 0.5 ? Gain : delta < 5 ? TyreMedium : Loss);
        d.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        h.AddChild(d);
        var use = new Button { Text = active ? "ACTUAL" : "USAR", Disabled = active, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(96, 44) };
        use.AddThemeFontSizeOverride("font_size", 15);
        use.Pressed += () => ApplyPlanFromHere(car, plan);
        h.AddChild(use);
        row.AddChild(h);
        return row;
    }

    /// <summary>The stops already made stay; the rest of the plan becomes the chosen one.</summary>
    private void ApplyPlanFromHere(RaceCarState car, StrategyOption plan)
    {
        var done = (StrategyProvider?.Invoke(car.CarId) ?? Array.Empty<PlannedStop>()).Take(car.PitStopCount).ToList();
        while (done.Count < car.PitStopCount) done.Add(new PlannedStop(1, car.TyreCompound));
        StrategyChanged?.Invoke(car.CarId, done.Concat(plan.Stops).ToList());
        foreach (var t in _tabs.Values) t.StopsKey = "";
        foreach (var c in _strategyCols.Values) c.PlansKey = "";
        _strategyRefreshAt = 0;
        if (_last != null) FillStrategyWindow(_last);
    }
}
