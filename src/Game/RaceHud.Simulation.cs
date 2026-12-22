using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// "Simular": a panel over the race while the rest of it is worked out. For a race it plays the calculated
/// laps back in a few seconds (a progress bar, the lap, the weather, the top three and our cars, and the
/// last thing that happened); for practice and qualifying it just says the session is being simulated.
/// It blocks the screen until it's done, then fades out onto the result.
/// </summary>
public partial class RaceHud
{
    private Control? _simOverlay;

    public bool Simulating => _simOverlay != null;

    /// <summary>The panel for a session simulated without laps to show (practice, qualifying).</summary>
    public void ShowSimulationBusy(string title) => BuildSimulation(title, "Calculando la sesión…");

    /// <summary>Plays a calculated race back; <paramref name="done"/> runs when the panel has gone.</summary>
    public void PlaySimulation(IReadOnlyList<SimulatedLap> laps, int totalLaps, IReadOnlyDictionary<string, (string Driver, string Team)> cars, string playerTeamId, Action done)
    {
        if (_simOverlay == null) BuildSimulation("SIMULANDO LA CARRERA", "");
        _simSub!.Text = "Vuelta a vuelta: ritmo, neumáticos, clima, paradas e incidentes";
        if (laps.Count == 0) { HideSimulation(done); return; }
        float seconds = Math.Clamp(laps.Count * 0.045f, 2.2f, 4.2f);
        string? news = null;
        int shown = -1;
        void Show(float t)
        {
            int i = Math.Clamp((int)(t * laps.Count), 0, laps.Count - 1);
            if (i == shown) return;
            shown = i;
            var lap = laps[i];
            if (lap.News != null) news = lap.News;
            _simBar!.Value = (i + 1) * 100.0 / laps.Count;
            _simLap!.Text = $"VUELTA {Math.Min(totalLaps, lap.Lap)}/{totalLaps}";
            _simWeather!.Text = lap.Wetness < 0.05 ? "Pista seca" : lap.Wetness < WeatherModel.InterLimit ? $"Pista húmeda · {lap.Wetness:P0}" : lap.Wetness < WeatherModel.WetLimit ? $"Lluvia · pista {lap.Wetness:P0} mojada" : $"Lluvia fuerte · pista {lap.Wetness:P0} mojada";
            _simWeather.AddThemeColorOverride("font_color", lap.Wetness < 0.05 ? Muted : BlueFlagColor);
            _simNews!.Text = news ?? "";
            foreach (var c in _simRows!.GetChildren()) c.QueueFree();
            var rows = lap.Order.Select((id, k) => (Id: id, Pos: k + 1)).Where(x => x.Pos <= 3 || cars.TryGetValue(x.Id, out var w) && w.Team == playerTeamId).ToList();
            foreach (var (id, pos) in rows)
            {
                if (!cars.TryGetValue(id, out var who)) continue;
                bool mine = who.Team == playerTeamId;
                var row = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                row.AddThemeStyleboxOverride("panel", Style(mine ? new Color(Teams.Get(who.Team).Color).Darkened(0.55f) with { A = 0.95f } : CarbonRow, 6, 12, 4));
                var h = Box(new HBoxContainer(), 12);
                var p = Text($"{pos}", _black, 22, pos == 1 ? Amber : Colors.White);
                p.CustomMinimumSize = new Vector2(44, 0);
                h.AddChild(p);
                h.AddChild(new ColorRect { Color = new Color(Teams.Get(who.Team).Color), CustomMinimumSize = new Vector2(5, 0) });
                var n = Text(Drivers.Get(who.Driver).Name, _bold, 20, Colors.White);
                n.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                h.AddChild(n);
                row.AddChild(h);
                _simRows.AddChild(row);
            }
        }
        var tween = CreateTween();
        tween.TweenMethod(Callable.From<float>(Show), 0f, 1f, seconds);
        tween.TweenInterval(0.35f);
        tween.TweenCallback(Callable.From(() => HideSimulation(done)));
    }

    public void HideSimulation(Action? done = null)
    {
        var overlay = _simOverlay;
        if (overlay == null) { done?.Invoke(); return; }
        var tween = CreateTween();
        tween.TweenProperty(overlay, "modulate:a", 0f, 0.25f);
        tween.TweenCallback(Callable.From(() =>
        {
            overlay.QueueFree();
            if (_simOverlay == overlay) _simOverlay = null;
            done?.Invoke();
        }));
    }

    private ProgressBar? _simBar;
    private Label? _simLap, _simWeather, _simNews, _simSub;
    private VBoxContainer? _simRows;

    private void BuildSimulation(string title, string subtitle)
    {
        _simOverlay?.QueueFree();
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Stop };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(Fill(new ColorRect { Color = new Color(0, 0, 0, 0.72f) }));
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(760, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.98f }, 10, 32, 26, leftAccent: F1Red));
        center.AddChild(panel);
        var v = Box(new VBoxContainer(), 12);
        panel.AddChild(v);
        var head = Box(new HBoxContainer(), 14);
        var spinner = Text("◐", _black, 30, F1Red);
        head.AddChild(spinner);
        head.AddChild(Text(title, _wide, 26, Colors.White));
        v.AddChild(head);
        // Fixed widths: a wrapping label inside a CenterContainer can keep the layout from settling.
        var sub = Text(subtitle, _semi, 17, Muted);
        sub.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        sub.CustomMinimumSize = new Vector2(696, 0);
        _simSub = sub;
        v.AddChild(sub);
        _simBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 14), MouseFilter = Control.MouseFilterEnum.Ignore };
        var bg = Style(CarbonRow, 7, 0, 0);
        var fill = Style(F1Red, 7, 0, 0);
        _simBar.AddThemeStyleboxOverride("background", bg);
        _simBar.AddThemeStyleboxOverride("fill", fill);
        v.AddChild(_simBar);
        var line = Box(new HBoxContainer(), 14);
        _simLap = Text("", _black, 24, Colors.White);
        _simLap.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        line.AddChild(_simLap);
        _simWeather = Text("", _bold, 18, Muted);
        line.AddChild(_simWeather);
        v.AddChild(line);
        _simRows = Box(new VBoxContainer(), 4);
        v.AddChild(_simRows);
        _simNews = Text("", _semi, 17, Amber);
        _simNews.ClipText = true;
        _simNews.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _simNews.CustomMinimumSize = new Vector2(696, 26);
        v.AddChild(_simNews);
        AddChild(root);
        _simOverlay = root;

        // The spinner turns while it works (and the bar breathes when there are no laps to show).
        string[] frames = { "◐", "◓", "◑", "◒" };
        int f = 0;
        var timer = new Timer { WaitTime = 0.12, Autostart = true };
        timer.Timeout += () => { spinner.Text = frames[++f % frames.Length]; if (_simLap!.Text.Length == 0) _simBar!.Value = (_simBar.Value + 7) % 100; };
        root.AddChild(timer);
    }
}
