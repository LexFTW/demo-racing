using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The ESTRATEGIA window (full screen, see-through like TIEMPOS and CLIMA), in flat Motorsport Manager
/// blocks. One column per car of yours: NEUMÁTICO (wear, temperature, the lap of the cliff, a wear bar
/// with the limit), PLAN (the race as stints, with the pit window, and the alternatives from here with
/// USAR) and RIVALES (the cars ahead and behind, with undercut tags). Along the bottom, what the
/// engineer knows of each compound and the track (rubber, asphalt). In practice and qualifying the
/// columns show only the tyre; the bottom strip is the point there.
/// </summary>
public partial class RaceHud
{
    private PanelContainer _strategyWindow = null!;
    private HBoxContainer _strategyColumns = null!;
    private HBoxContainer _strategyFooter = null!;
    private readonly Dictionary<string, StrategyColumn> _strategyCols = new();
    private double _strategyRefreshAt;
    private string _footerKey = "";

    private sealed class StrategyColumn
    {
        public required ColorRect Bar;
        public required Label Position, Name, Lap, Compound, Wear, Temp, Cliff, CliffCaption, Window, Mine, Note;
        public required TyreChip Chip;
        public required MiniBar WearBar;
        public required StintBar Stints;
        public required Control PlanBlock, RivalsBlock;
        public required VBoxContainer Plans, Rivals;
        public string PlansKey = "", RivalsKey = "";
    }

    private void BuildStrategyWindow()
    {
        _strategyWindow = new PanelContainer { Visible = false, Theme = _root.Theme, MouseFilter = Control.MouseFilterEnum.Stop };
        FullScreenWindow(_strategyWindow);
        var v = Box(new VBoxContainer(), 10);
        var head = Box(new HBoxContainer(), 10);
        var title = Text("ESTRATEGIA", _wide, 22, Colors.White);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(title);
        head.AddChild(CloseButton(() => ToggleStrategyWindow(false)));
        v.AddChild(head);
        var scroll = new TouchScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _strategyColumns = Box(new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 14);
        scroll.AddChild(_strategyColumns);
        v.AddChild(scroll);
        _strategyFooter = Box(new HBoxContainer(), 8);
        v.AddChild(_strategyFooter);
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

    // ---------------------------------------------------------------- blocks

    /// <summary>A flat block: dark panel with a small caps title.</summary>
    private PanelContainer Block(string title, out VBoxContainer body)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.85f }, 6, 12, 10));
        body = Box(new VBoxContainer(), 8);
        body.AddChild(Text(title, _bold, 12, Muted));
        panel.AddChild(body);
        return panel;
    }

    /// <summary>A number with its caption under it (MM-style readout).</summary>
    private Control Readout(string caption, out Label value, out Label captionLabel, int size = 20)
    {
        var box = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 0);
        value = Text("-", _black, size, Colors.White);
        captionLabel = Text(caption, _bold, 11, Muted);
        box.AddChild(value);
        box.AddChild(captionLabel);
        return box;
    }

    private StrategyColumn StrategyColumnFor(string carId)
    {
        if (_strategyCols.TryGetValue(carId, out var col)) return col;
        var column = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 8);

        // Header: team stripe, position tile, name, lap.
        var head = Box(new HBoxContainer(), 10);
        var bar = new ColorRect { CustomMinimumSize = new Vector2(5, 34) };
        head.AddChild(bar);
        var posTile = new PanelContainer { CustomMinimumSize = new Vector2(48, 34) };
        posTile.AddThemeStyleboxOverride("panel", Style(Colors.White, 4, 4, 0));
        var pos = Text("", _black, 20, Ink);
        pos.HorizontalAlignment = HorizontalAlignment.Center;
        pos.VerticalAlignment = VerticalAlignment.Center;
        posTile.AddChild(pos);
        head.AddChild(posTile);
        var name = Text("", _black, 24, Colors.White);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        name.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(name);
        var lap = Text("", _bold, 16, Muted);
        lap.VerticalAlignment = VerticalAlignment.Center;
        head.AddChild(lap);
        column.AddChild(head);

        // NEUMÁTICO.
        var tyreBlock = Block("NEUMÁTICO", out var tb);
        var row = Box(new HBoxContainer(), 14);
        var chip = new TyreChip { CustomMinimumSize = new Vector2(46, 46), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore, LetterFont = _black };
        row.AddChild(chip);
        row.AddChild(Readout("COMPUESTO", out var compound, out _));
        row.AddChild(Readout("DESGASTE", out var wear, out _));
        row.AddChild(Readout("TEMPERATURA", out var temp, out _));
        row.AddChild(Readout("PRECIPICIO", out var cliff, out var cliffCaption));
        tb.AddChild(row);
        var wearBar = new MiniBar { CustomMinimumSize = new Vector2(0, 10), Marker = TyreModel.StopThreshold };
        tb.AddChild(wearBar);
        var note = Text("", _semi, 13, Muted);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        tb.AddChild(note);
        column.AddChild(tyreBlock);

        // PLAN.
        var planBlock = Block("PLAN", out var pb);
        var stints = new StintBar { CustomMinimumSize = new Vector2(0, 46), Font = _bold };
        pb.AddChild(stints);
        var info = Box(new HBoxContainer(), 14);
        var windowBox = Readout("VENTANA DE PARADA", out var window, out _, 18);
        windowBox.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        windowBox.CustomMinimumSize = new Vector2(170, 0);
        info.AddChild(windowBox);
        var mine = Text("", _bold, 14, Colors.White);
        mine.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        mine.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        mine.VerticalAlignment = VerticalAlignment.Center;
        info.AddChild(mine);
        pb.AddChild(info);
        pb.AddChild(Text("ALTERNATIVAS DESDE AQUÍ", _bold, 11, Muted));
        var plans = Box(new VBoxContainer(), 4);
        pb.AddChild(plans);
        column.AddChild(planBlock);

        // RIVALES.
        var rivalsBlock = Block("RIVALES", out var rb);
        var rivals = Box(new VBoxContainer(), 4);
        rb.AddChild(rivals);
        column.AddChild(rivalsBlock);

        _strategyColumns.AddChild(column);
        col = new StrategyColumn
        {
            Bar = bar, Position = pos, Name = name, Lap = lap, Compound = compound, Wear = wear, Temp = temp, Cliff = cliff, CliffCaption = cliffCaption,
            Window = window, Mine = mine, Note = note, Chip = chip, WearBar = wearBar, Stints = stints, PlanBlock = planBlock, RivalsBlock = rivalsBlock,
            Plans = plans, Rivals = rivals,
        };
        _strategyCols[carId] = col;
        return col;
    }

    // ---------------------------------------------------------------- filling

    private void FillStrategyWindow(RaceSnapshot s)
    {
        if (!_strategyWindow.Visible) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _strategyRefreshAt) return;
        _strategyRefreshAt = now + 0.5;
        bool race = s.Session.Type == SessionType.Race;
        var mine = s.Cars.Where(c => c.TeamId == s.PlayerTeamId).OrderBy(c => c.CarId, StringComparer.Ordinal).ToList();
        foreach (var car in mine) FillStrategyColumn(StrategyColumnFor(car.CarId), car, s, race);
        if (mine.Count > 0) FillStrategyFooter(mine[0]);
    }

    private void FillStrategyColumn(StrategyColumn col, RaceCarState car, RaceSnapshot s, bool race)
    {
        col.Bar.Color = new Color(Teams.Get(car.TeamId).Color);
        col.Position.Text = race ? $"{car.Position}" : "-";
        col.Name.Text = Surname(Drivers.Get(car.DriverId)).ToUpperInvariant();
        int total = Math.Max(1, s.TotalLaps);
        col.Lap.Text = race ? $"VUELTA {Math.Clamp(car.Lap, 1, total)}/{total}" : "";

        // NEUMÁTICO.
        bool wet = WeatherModel.IsWetTyre(car.TyreCompound);
        col.Chip.Compound = car.TyreCompound;
        col.Chip.QueueRedraw();
        col.Compound.Text = car.InGarage ? "GARAJE" : TyreName(car.TyreCompound).ToUpperInvariant();
        col.Compound.AddThemeColorOverride("font_color", TyreColor(car.TyreCompound));
        col.Wear.Text = $"{car.TyreWear * 100:0}%";
        int window = TyreModel.Window(car);
        col.Temp.Text = $"{car.TyreTemp:0}°";
        col.Temp.AddThemeColorOverride("font_color", window == 0 ? Gain : window < 0 ? Cyan : Loss);
        bool over = race && TyreModel.OverCliff(car);
        double toCliff = StrategyPlanner.LapsToCliff(car, total);
        col.Cliff.Text = wet || !race ? "-" : over ? "AHORA" : $"V.{car.Lap + (int)toCliff}";
        col.Cliff.AddThemeColorOverride("font_color", over ? Loss : toCliff < 4 ? Amber : Colors.White);
        col.CliffCaption.Text = race && !wet && !over ? $"PRECIPICIO · EN {toCliff:0} V." : "PRECIPICIO";
        col.WearBar.Value = car.TyreWear;
        col.WearBar.Fill = over ? Loss : car.TyreWear > TyreModel.StopThreshold - 0.08 ? Amber : Gain;
        col.WearBar.QueueRedraw();
        col.Note.Text = over ? $"Pasado el límite: pierde {RaceOrderCalculator.BaseLapSeconds * (1 / TyreModel.WearGrip(car.TyreWear, car.TyreCompound) - 1 / TyreModel.WearGrip(TyreModel.StopThreshold, car.TyreCompound)):0.0} s por vuelta."
            : car.InGarage ? ""
            : window < 0 ? "Gomas frías: apretar ahora las granula."
            : window > 0 ? "Gomas por encima de su temperatura: se gastan más rápido."
            : "";
        col.Note.Visible = col.Note.Text.Length > 0;

        // PLAN.
        bool running = race && !car.Retired && car.Status == CarStatus.Racing;
        col.PlanBlock.Visible = race;
        col.RivalsBlock.Visible = race;
        if (!race) return;
        var full = StrategyProvider?.Invoke(car.CarId) ?? Array.Empty<PlannedStop>();
        var current = full.Skip(car.PitStopCount).ToList();
        var plans = running && !wet ? StrategyPlanner.FromHere(car, total, rules: Rules) : new List<StrategyOption>();
        var firstStop = plans.FirstOrDefault(p => p.Stops.Count > 0);
        col.Stints.Window = firstStop == null ? null : (firstStop.WindowFrom, firstStop.WindowTo);
        col.Stints.Set(total, Math.Clamp(car.Lap, 1, total), StartCompound(car), full, car.PitStopCount, car.TyreCompound);
        col.Window.Text = firstStop == null ? "-" : firstStop.WindowFrom == firstStop.WindowTo ? $"V.{firstStop.WindowFrom}" : $"V.{firstStop.WindowFrom}–{firstStop.WindowTo}";
        col.Window.AddThemeColorOverride("font_color", Amber);
        col.Mine.Text = current.Count == 0 ? "Tu plan: sin más paradas."
            : "Tu plan: " + string.Join("  ·  ", current.Select(x => Rules.TyreChanges ? $"V.{x.Lap} → {TyreName(x.Compound).ToLowerInvariant()}" : $"V.{x.Lap}, repostar"));

        string key = string.Join("|", plans.Select(p => $"{p.Sequence}{string.Join(",", p.Stops.Select(x => x.Lap))}{p.Seconds - plans[0].Seconds:0}"))
            + "#" + string.Join(",", current.Select(x => $"{x.Lap}{x.Compound}"));
        if (key != col.PlansKey)
        {
            col.PlansKey = key;
            foreach (var child in col.Plans.GetChildren()) child.QueueFree();
            if (plans.Count == 0) col.Plans.AddChild(Text(wet ? "Con gomas de lluvia el cambio se decide al secarse la pista." : "-", _semi, 13, Muted));
            foreach (var plan in plans)
                col.Plans.AddChild(PlanRow(car, plan, plan.Seconds - plans[0].Seconds, Same(plan.Stops, current)));
        }

        // RIVALES.
        var ahead = s.Cars.FirstOrDefault(c => c.Position == car.Position - 1 && !c.Retired);
        var behind = s.Cars.FirstOrDefault(c => c.Position == car.Position + 1 && !c.Retired);
        string rk = $"{ahead?.CarId}{car.GapToCarAhead:0.0}{ahead?.TyreAge:0}{ahead?.PitLane}|{behind?.CarId}{behind?.GapToCarAhead:0.0}{behind?.TyreAge:0}{behind?.PitLane}|{car.TyreWear:0.00}";
        if (rk != col.RivalsKey)
        {
            col.RivalsKey = rk;
            foreach (var child in col.Rivals.GetChildren()) child.QueueFree();
            col.Rivals.AddChild(RivalRow("DELANTE", ahead, car.GapToCarAhead, car, true));
            col.Rivals.AddChild(RivalRow("DETRÁS", behind, behind?.GapToCarAhead ?? 0, car, false));
        }
    }

    /// <summary>Bottom strip: each dry compound as the engineer knows it, and the track.</summary>
    private void FillStrategyFooter(RaceCarState car)
    {
        string key = string.Join(",", car.TyreLife.Select(x => x.ToString("0"))) + string.Join(",", car.TyreLifeSpread.Select(x => x.ToString("0")))
            + string.Join(",", car.TyreData.Select(x => x.ToString("0.00"))) + string.Join(",", car.SetsLeft) + $"{car.TrackRubber:0.00}{car.TrackTemp:0}";
        if (key == _footerKey) return;
        _footerKey = key;
        foreach (var child in _strategyFooter.GetChildren()) child.QueueFree();
        for (int i = 0; i < 3; i++) _strategyFooter.AddChild(CompoundTile(car, i));
        _strategyFooter.AddChild(TrackTile("GOMA EN PISTA", $"{car.TrackRubber * 100:0}%", car.TrackRubber,
            car.TrackRubber < 0.3 ? "verde, las gomas granulan" : car.TrackRubber < 0.7 ? "cogiendo goma" : "con goma"));
        _strategyFooter.AddChild(TrackTile("ASFALTO", $"{car.TrackTemp:0} °C", Math.Clamp((car.TrackTemp - 15) / 40, 0, 1),
            car.TrackTemp >= 42 ? "muy caliente" : car.TrackTemp >= 32 ? "normal" : "frío"));
    }

    /// <summary>A dry compound: laps a new set lasts (a range without data), the data bar and the sets left.</summary>
    private Control CompoundTile(RaceCarState car, int i)
    {
        var c = TyreWeekend.Dry[i];
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.85f }, 6, 10, 8));
        var v = Box(new VBoxContainer(), 4);
        var top = Box(new HBoxContainer(), 8);
        var chip = TyreChip(c);
        chip.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        top.AddChild(chip);
        var life = Text(LifeRange(car, i), _black, 17, Colors.White);
        life.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        life.VerticalAlignment = VerticalAlignment.Center;
        top.AddChild(life);
        int sets = car.SetsLeft is { Length: 3 } sl ? sl[i] : -1;
        if (sets >= 0)
        {
            var count = Text($"×{sets}", _black, 17, sets == 0 ? Loss : Muted);
            count.VerticalAlignment = VerticalAlignment.Center;
            top.AddChild(count);
        }
        v.AddChild(top);
        double data = car.TyreData is { Length: 3 } d ? d[i] : 0;
        v.AddChild(new MiniBar { CustomMinimumSize = new Vector2(0, 6), Value = data, Fill = data >= 0.999 ? Gain : data <= 0.001 ? Loss : TyreMedium });
        v.AddChild(Text(data >= 0.999 ? "DATOS COMPLETOS" : data <= 0.001 ? "SIN DATOS" : $"DATOS {data * 100:0}%", _bold, 11, Muted));
        panel.AddChild(v);
        return panel;
    }

    private Control TrackTile(string caption, string value, double bar, string note)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.85f }, 6, 10, 8));
        var v = Box(new VBoxContainer(), 4);
        v.AddChild(Text(value, _black, 17, Colors.White));
        v.AddChild(new MiniBar { CustomMinimumSize = new Vector2(0, 6), Value = bar, Fill = Cyan });
        v.AddChild(Text($"{caption} · {note.ToUpperInvariant()}", _bold, 11, Muted));
        panel.AddChild(v);
        return panel;
    }

    private static bool Same(IReadOnlyList<PlannedStop> a, IReadOnlyList<PlannedStop> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Lap == p.Second.Lap && p.First.Compound == p.Second.Compound);

    /// <summary>One rival: who, his tyre and its age, the gap, and the undercut tag.</summary>
    private Control RivalRow(string label, RaceCarState? rival, double gap, RaceCarState car, bool ahead)
    {
        var h = Box(new HBoxContainer(), 10);
        var cap = Text(label, _bold, 12, Muted);
        cap.CustomMinimumSize = new Vector2(70, 0);
        cap.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(cap);
        if (rival == null) { h.AddChild(Text("-", _bold, 15, Muted)); return h; }
        var chip = TyreChip(rival.TyreCompound);
        chip.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        h.AddChild(chip);
        var who = Text(Surname(Drivers.Get(rival.DriverId)), _bold, 16, Colors.White);
        who.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        who.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(who);
        var age = Text($"{rival.TyreAge:0} V.", _bold, 14, Muted);
        age.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(age);
        var g = Text(ahead ? $"+{gap:0.0}" : $"−{gap:0.0}", _black, 16, Colors.White);
        g.CustomMinimumSize = new Vector2(56, 0);
        g.HorizontalAlignment = HorizontalAlignment.Right;
        g.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(g);
        string? tag = null;
        Color tagColor = Gain;
        if (rival.PitLane) { tag = "EN BOXES"; tagColor = Cyan; }
        else if (rival.TeamId == car.TeamId) tag = null;
        else if (!Rules.TyreChanges) tag = null;
        else if (ahead && car.TyreWear > 0.3 && rival.TyreWear >= car.TyreWear - 0.05 && gap < StrategyPlanner.UndercutGain(rival.TyreWear, rival.TyreCompound)) tag = "UNDERCUT";
        else if (!ahead && rival.TyreWear > 0.3 && car.TyreWear >= rival.TyreWear - 0.05 && gap < StrategyPlanner.UndercutGain(car.TyreWear, car.TyreCompound)) { tag = "RIESGO"; tagColor = Amber; }
        var tagBox = new PanelContainer { CustomMinimumSize = new Vector2(96, 0) };
        tagBox.AddThemeStyleboxOverride("panel", Style(tag == null ? Colors.Transparent : tagColor, 4, 6, 2));
        var tl = Text(tag ?? "", _black, 12, Ink);
        tl.HorizontalAlignment = HorizontalAlignment.Center;
        tl.VerticalAlignment = VerticalAlignment.Center;
        tagBox.AddChild(tl);
        h.AddChild(tagBox);
        return h;
    }

    /// <summary>An alternative from here: compounds, stop laps, time against the best, USAR.</summary>
    private Control PlanRow(RaceCarState car, StrategyOption plan, double delta, bool active)
    {
        var row = new PanelContainer();
        row.AddThemeStyleboxOverride("panel", Style(CarbonRow, 6, 10, 6, active ? F1Red : null));
        var h = Box(new HBoxContainer(), 6);
        foreach (var compound in plan.Stops.Select(x => x.Compound).Prepend(plan.Start))
        {
            var chip = TyreChip(compound);
            chip.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            h.AddChild(chip);
        }
        string stops = plan.Stops.Count == 0 ? "Hasta el final" : string.Join("  ·  ", plan.Stops.Select(x => $"V.{x.Lap}"));
        var text = Text(stops, _bold, 15, Colors.White);
        text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        text.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(text);
        var d = Text(delta < 0.5 ? "MEJOR" : $"+{delta:0.0} s", _black, 15, delta < 0.5 ? Gain : delta < 5 ? TyreMedium : Loss);
        d.CustomMinimumSize = new Vector2(70, 0);
        d.HorizontalAlignment = HorizontalAlignment.Right;
        d.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(d);
        var use = new Button { Text = active ? "ACTUAL" : "USAR", Disabled = active, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(92, 40) };
        use.AddThemeFontOverride("font", _black);
        use.AddThemeFontSizeOverride("font_size", 14);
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

/// <summary>A thin flat bar (0..1) with an optional marker (e.g. the tyre's stop threshold).</summary>
public partial class MiniBar : Control
{
    public double Value { get; set; }
    public Color Fill { get; set; } = Colors.White;
    public double? Marker { get; set; }

    public MiniBar() => MouseFilter = MouseFilterEnum.Ignore;

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(1, 1, 1, 0.12f));
        DrawRect(new Rect2(0, 0, (float)Math.Clamp(Value, 0, 1) * Size.X, Size.Y), Fill);
        if (Marker is { } m) DrawRect(new Rect2((float)m * Size.X - 1, -3, 2, Size.Y + 6), Colors.White);
    }
}
