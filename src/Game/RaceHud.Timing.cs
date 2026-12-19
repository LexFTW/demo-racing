using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The timing screen (as in Motorsport Manager): every car with its gaps, last and best lap, the last time
/// through each sector and its pit stops and tyre. Purple = the best of the session, green = the driver's best.
/// The pit-wall cards show the same sectors for your two cars.
/// </summary>
public partial class RaceHud
{
    private static readonly Color SessionBest = new("#b36bff");
    private static readonly Color PersonalBest = new("#2ecc71");
    private static readonly Color Slower = new("#ffd400");

    private PanelContainer _timing = null!;
    private VBoxContainer _timingRows = null!;
    private Label _timingTitle = null!;
    private readonly List<Label[]> _timingCells = new();
    private readonly List<(PanelContainer Row, ColorRect Bar)> _timingRowBoxes = new();
    private const int ViewTabsHeight = 56;
    private readonly Button[] _viewTabs = new Button[4];

    private static readonly (string Title, int Width, bool Right)[] TimingColumns =
    {
        ("P", 34, false), ("PILOTO", 0, false), ("INTERVALO", 98, true), ("LÍDER", 98, true), ("ÚLTIMA", 104, true), ("MEJOR", 104, true),
        ("S1", 78, true), ("S2", 78, true), ("S3", 78, true), ("PAR.", 50, true), ("NEUM.", 74, true),
    };

    private void BuildTiming()
    {
        _timing = new PanelContainer { Visible = false, Theme = _root.Theme, MouseFilter = Control.MouseFilterEnum.Stop };
        FullScreenWindow(_timing);
        var v = Box(new VBoxContainer(), 6);

        var head = Box(new HBoxContainer(), 10);
        _timingTitle = Text("TIEMPOS", _wide, 22, Colors.White);
        _timingTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(_timingTitle);
        foreach (var (label, color) in new[] { ("MEJOR DE LA SESIÓN", SessionBest), ("MEJOR PERSONAL", PersonalBest), ("MÁS LENTO", Slower) })
        {
            head.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(12, 12), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });
            head.AddChild(Text(label, _bold, 12, Muted));
        }
        head.AddChild(CloseButton(() => ToggleTiming(false)));
        v.AddChild(head);

        var header = Box(new HBoxContainer(), 6);
        foreach (var (title, width, right) in TimingColumns)
            header.AddChild(TimingCell(title, width, right, _bold, 12, Muted));
        var headerPad = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) headerPad.AddThemeConstantOverride($"margin_{side}", 10);
        headerPad.AddChild(header);
        v.AddChild(headerPad);

        var scroll = new TouchScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _timingRows = Box(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 2);
        scroll.AddChild(_timingRows);
        v.AddChild(scroll);
        _timing.AddChild(v);
        AddChild(_timing);
    }

    private Label TimingCell(string text, int width, bool right, Font font, int size, Color color)
    {
        var l = Text(text, font, size, color);
        if (width > 0) l.CustomMinimumSize = new Vector2(width, 0);
        else { l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; l.ClipText = true; l.CustomMinimumSize = new Vector2(60, 0); }
        if (right) l.HorizontalAlignment = HorizontalAlignment.Right;
        return l;
    }

    private void ToggleTiming(bool? show = null)
    {
        bool open = show ?? !_timing.Visible;
        if (open) { _forecastPanel.Visible = false; _strategyWindow.Visible = false; }
        _timing.Visible = open;
        UpdateOverlays();
        if (open && _last != null) FillTiming(_last, _last.Cars.OrderBy(c => c.Position).ToList());
    }

    private Control _towerColumn = null!;

    /// <summary>Timing and radar windows: the whole screen above the control bar, see-through, so the race
    /// carries on behind them.</summary>
    private void FullScreenWindow(PanelContainer window)
    {
        window.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        window.AddThemeStyleboxOverride("panel", Style(new Color(0.03f, 0.03f, 0.05f, 0.72f), 10, 20, 14));
        void Fit()
        {
            float side = _root.GetThemeConstant("margin_left");
            float right = _root.GetThemeConstant("margin_right");
            window.OffsetLeft = Math.Max(12, side);
            window.OffsetRight = -Math.Max(12, right);
            window.OffsetTop = Math.Max(10, _root.GetThemeConstant("margin_top")) + ViewTabsHeight + 4;
            window.OffsetBottom = -(Math.Max(10, _root.GetThemeConstant("margin_bottom")) + 96);
        }
        Fit();
        window.VisibilityChanged += Fit;
    }

    private Button CloseButton(Action close)
    {
        var b = new Button { Text = "✕", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(60, 48) };
        b.AddThemeFontSizeOverride("font_size", 22);
        b.Pressed += close;
        return b;
    }

    /// <summary>The three views of the race at the top centre: the race itself, the timing and the water level.</summary>
    private void BuildViewTabs()
    {
        var holder = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        holder.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        holder.GrowHorizontal = Control.GrowDirection.Both;
        holder.AddThemeConstantOverride("separation", 0);
        string[] names = { "CARRERA", "TIEMPOS", "CLIMA", "ESTRATEGIA" };
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var b = new Button { Text = names[i], FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(i == 3 ? 176 : 148, ViewTabsHeight - 8) };
            b.AddThemeFontOverride("font", _black);
            b.AddThemeFontSizeOverride("font_size", 17);
            b.Pressed += () =>
            {
                if (index == 0) { ToggleTiming(false); ToggleRadar(false); ToggleStrategyWindow(false); }
                else if (index == 1) ToggleTiming(true);
                else if (index == 2) ToggleRadar(true);
                else ToggleStrategyWindow(true);
            };
            _viewTabs[i] = b;
            holder.AddChild(b);
        }
        void Fit() => holder.OffsetTop = Math.Max(8, _root.GetThemeConstant("margin_top"));
        Fit();
        GetViewport().SizeChanged += Fit;
        AddChild(holder);
        StyleViewTabs();
    }

    private void StyleViewTabs()
    {
        int active = _timing.Visible ? 1 : _forecastPanel.Visible ? 2 : _strategyWindow?.Visible == true ? 3 : 0;
        for (int i = 0; i < _viewTabs.Length; i++)
        {
            if (_viewTabs[i] == null) return;
            bool on = i == active;
            var bg = on ? F1Red : new Color(0.05f, 0.05f, 0.07f, 0.85f);
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
            {
                var box = Style(st == "pressed" && !on ? bg.Lightened(0.15f) : bg, 0, 12, 4);
                box.CornerRadiusTopLeft = box.CornerRadiusBottomLeft = i == 0 ? 8 : 0;
                box.CornerRadiusTopRight = box.CornerRadiusBottomRight = i == _viewTabs.Length - 1 ? 8 : 0;
                _viewTabs[i].AddThemeStyleboxOverride(st, box);
            }
            _viewTabs[i].AddThemeColorOverride("font_color", on ? Colors.White : Muted);
            _viewTabs[i].AddThemeColorOverride("font_hover_color", Colors.White);
        }
    }

    /// <summary>With a window open, the timing tower and the driver cards step aside.</summary>
    private void UpdateOverlays()
    {
        StyleViewTabs();
        bool overlay = _timing.Visible || _forecastPanel.Visible || _strategyWindow.Visible;
        _towerColumn.Modulate = new Color(1, 1, 1, overlay ? 0 : 1);
        // (The window itself takes the touches over them.)
        _cardsScroll.Modulate = new Color(1, 1, 1, overlay ? 0 : 1);
    }

    private void EnsureTimingRows(int count)
    {
        while (_timingCells.Count < count)
        {
            var row = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, 23) };
            var h = Box(new HBoxContainer(), 6);
            var bar = new ColorRect { CustomMinimumSize = new Vector2(4, 22), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            var cells = TimingColumns.Select(c => TimingCell("", c.Width, c.Right, c.Title is "P" or "PILOTO" ? _bold : _semi, 17, Colors.White)).ToArray();
            h.AddChild(cells[0]);
            h.AddChild(bar);
            for (int i = 1; i < cells.Length; i++) h.AddChild(cells[i]);
            row.AddChild(h);
            _timingRows.AddChild(row);
            _timingCells.Add(cells);
            _timingRowBoxes.Add((row, bar));
        }
    }

    private static string Sector(double t) => t <= 0 ? "-" : $"{t:0.000}";

    /// <summary>Colour of a time: purple if it is the session's best, green if the driver's best, yellow if slower.</summary>
    private static Color TimeColor(double t, double personal, double overall) =>
        t <= 0 ? Muted : t <= overall + 1e-6 ? SessionBest : t <= personal + 1e-6 ? PersonalBest : Slower;

    private static double OverallBest(IEnumerable<RaceCarState> cars, Func<RaceCarState, double> pick) =>
        cars.Select(pick).Where(t => t > 0).DefaultIfEmpty(0).Min();

    private void FillTiming(RaceSnapshot s, List<RaceCarState> ordered)
    {
        bool timed = s.Session is { IsTimed: true };
        _timingTitle.Text = timed ? (s.Session!.Type == SessionType.Practice ? "TIEMPOS · LIBRES" : $"TIEMPOS · CLASIFICACIÓN {s.Session.Segment}") : $"TIEMPOS · VUELTA {Math.Min(s.CurrentLap, s.TotalLaps)}/{s.TotalLaps}";
        double bestLap = OverallBest(ordered, c => c.BestLap);
        var bestSector = Enumerable.Range(0, 3).Select(i => OverallBest(ordered, c => c.BestSectorTime(i))).ToArray();
        var leader = ordered.FirstOrDefault();
        EnsureTimingRows(ordered.Count);
        for (int r = 0; r < _timingCells.Count; r++)
        {
            var (box, bar) = _timingRowBoxes[r];
            box.Visible = r < ordered.Count;
            if (r >= ordered.Count) continue;
            var car = ordered[r];
            var cells = _timingCells[r];
            var driver = Drivers.Get(car.DriverId);
            bool mine = car.TeamId == s.PlayerTeamId;
            box.AddThemeStyleboxOverride("panel", Style(mine ? new Color(0.2f, 0.26f, 0.38f, 0.8f) : new Color(0.1f, 0.1f, 0.14f, r % 2 == 0 ? 0.55f : 0.4f), 4, 10, 3));
            bar.Color = new Color(Teams.Get(car.TeamId).Color);
            cells[0].Text = car.Retired ? "–" : car.Position.ToString();
            cells[1].Text = $"{driver.Name}{(car.PitLane ? "  · BOX" : "")}";
            if (timed)
            {
                cells[2].Text = car.BestLap <= 0 ? "-" : r == 0 ? "" : $"+{car.BestLap - ordered[r - 1].BestLap:0.000}";
                cells[3].Text = car.BestLap <= 0 ? "SIN TIEMPO" : r == 0 || bestLap <= 0 ? "" : $"+{car.BestLap - bestLap:0.000}";
            }
            else
            {
                cells[2].Text = car.Retired ? "OUT" : r == 0 ? "LÍDER" : double.IsInfinity(car.GapToCarAhead) ? "-" : $"+{car.GapToCarAhead:0.000}";
                int lapsDown = leader != null ? leader.Lap - car.Lap : 0;
                cells[3].Text = car.Retired ? "" : r == 0 ? "" : lapsDown >= 1 && car.GapToLeader > RaceOrderCalculator.BaseLapSeconds ? $"+{lapsDown} V" : $"+{car.GapToLeader:0.0}";
            }
            cells[4].Text = car.LastLap > 0 ? Lap(car.LastLap) : "-";
            cells[4].AddThemeColorOverride("font_color", TimeColor(car.LastLap, car.BestLap, bestLap));
            cells[5].Text = car.BestLap > 0 ? Lap(car.BestLap) : "-";
            cells[5].AddThemeColorOverride("font_color", car.BestLap > 0 && car.BestLap <= bestLap + 1e-6 ? SessionBest : Colors.White);
            for (int i = 0; i < 3; i++)
            {
                double t = car.SectorTime(i);
                cells[6 + i].Text = Sector(t);
                cells[6 + i].AddThemeColorOverride("font_color", TimeColor(t, car.BestSectorTime(i), bestSector[i]));
            }
            cells[9].Text = car.PitStopCount.ToString();
            cells[10].Text = $"{TyreLetter(car.TyreCompound)} {car.TyreAge:0}v";
            cells[10].AddThemeColorOverride("font_color", TyreColor(car.TyreCompound));
        }
    }

    /// <summary>The sector strip of a pit-wall card: the car's last three sectors (coloured) and its last lap.</summary>
    private (HBoxContainer Row, Label[] Sectors, Label Lap) BuildSectorStrip()
    {
        var row = Box(new HBoxContainer(), 4);
        var labels = new Label[3];
        for (int i = 0; i < 3; i++)
        {
            var chip = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
            chip.AddThemeStyleboxOverride("panel", Style(new Color(1, 1, 1, 0.06f), 4, 4, 2));
            var l = Text("-", _bold, 14, Muted);
            l.HorizontalAlignment = HorizontalAlignment.Center;
            chip.AddChild(l);
            row.AddChild(chip);
            labels[i] = l;
        }
        var lap = Text("-", _bold, 14, Colors.White);
        lap.CustomMinimumSize = new Vector2(78, 0);
        lap.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(lap);
        return (row, labels, lap);
    }

    private void FillSectorStrip(DriverCard card, RaceCarState car, List<RaceCarState> ordered)
    {
        if (card.Sectors == null || card.LastLapTime == null) return;
        for (int i = 0; i < 3; i++)
        {
            double t = car.SectorTime(i);
            card.Sectors[i].Text = t > 0 ? $"S{i + 1} {t:0.0}" : $"S{i + 1} -";
            card.Sectors[i].AddThemeColorOverride("font_color", TimeColor(t, car.BestSectorTime(i), OverallBest(ordered, c => c.BestSectorTime(i))));
        }
        card.LastLapTime.Text = car.LastLap > 0 ? Lap(car.LastLap) : "-";
        card.LastLapTime.AddThemeColorOverride("font_color", TimeColor(car.LastLap, car.BestLap, OverallBest(ordered, c => c.BestLap)));
    }
}
