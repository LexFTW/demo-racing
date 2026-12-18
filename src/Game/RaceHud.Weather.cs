using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Weather on the HUD: a badge next to the session header (conditions icon, air and track temperature,
/// rain or wetness) that opens the half-hour forecast in five-minute slots.
/// </summary>
public partial class RaceHud
{
    private WeatherIcon _weatherIcon = null!;
    private Label _weatherTemp = null!, _weatherState = null!;
    private PanelContainer _forecastPanel = null!;
    private Label _forecastNote = null!;
    private WeatherInfo _weather = WeatherInfo.Dry;

    private Control BuildWeatherBadge()
    {
        var badge = new Button { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(164, 72) };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
            badge.AddThemeStyleboxOverride(state, Style(state == "pressed" ? Carbon.Lightened(0.1f) : CarbonDeep, 6, 10, 6));
        badge.Pressed += () => ToggleRadar();
        var h = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 6);
        _weatherIcon = new WeatherIcon { CustomMinimumSize = new Vector2(46, 46), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        h.AddChild(_weatherIcon);
        var v = Box(new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter }, 0);
        _weatherTemp = Text("25°", _bold, 19, Colors.White);
        _weatherState = Text("SECO", _bold, 11, Muted);
        v.AddChild(_weatherTemp);
        v.AddChild(_weatherState);
        h.AddChild(v);
        badge.AddChild(h);
        h.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        h.OffsetLeft = 8; h.OffsetRight = -6;
        return badge;
    }

    /// <summary>The team's data centre level (1-5): how far ahead and how precisely it sees the water on the track.</summary>
    public int RadarLevel { get; set; } = 3;
    private WaterLevelChart _chart = null!;
    private Label _radarTitle = null!, _radarLevel = null!, _waterNow = null!, _waterBand = null!;

    /// <summary>How far ahead the forecast sees (minutes) at each data centre level (0 = only what falls now).</summary>
    public static int RadarMinutes(int level) => Domain.Eras.RadarMinutes(level);

    /// <summary>The weather window (as in Motorsport Manager): the water on the track now and, as far as the data
    /// centre sees, how it will rise and fall; full screen over the race, see-through.</summary>
    private Control BuildForecastPanel()
    {
        _forecastPanel = new PanelContainer { Visible = false, Theme = _root.Theme, MouseFilter = Control.MouseFilterEnum.Stop };
        FullScreenWindow(_forecastPanel);
        var outer = Box(new VBoxContainer(), 10);
        var head = Box(new HBoxContainer(), 10);
        _radarTitle = Text("NIVEL DE AGUA EN PISTA", _wide, 22, Colors.White);
        _radarTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(_radarTitle);
        _radarLevel = Text("", _bold, 15, Cyan);
        _radarLevel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        head.AddChild(_radarLevel);
        head.AddChild(CloseButton(() => ToggleRadar(false)));
        outer.AddChild(head);

        _chart = new WaterLevelChart { SizeFlagsVertical = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 260), MouseFilter = Control.MouseFilterEnum.Ignore };
        outer.AddChild(_chart);

        var foot = Box(new HBoxContainer(), 20);
        var nowBox = new PanelContainer { CustomMinimumSize = new Vector2(250, 0) };
        nowBox.AddThemeStyleboxOverride("panel", Style(new Color(1, 1, 1, 0.07f), 8, 14, 8));
        var nv = Box(new VBoxContainer(), 0);
        nv.AddChild(Text("AGUA EN PISTA AHORA", _bold, 13, Muted));
        _waterNow = Text("0 %", _wide, 30, Colors.White);
        nv.AddChild(_waterNow);
        _waterBand = Text("SECO", _bold, 15, Colors.White);
        nv.AddChild(_waterBand);
        nowBox.AddChild(nv);
        foot.AddChild(nowBox);
        _forecastNote = Text("", _semi, 18, Colors.White);
        _forecastNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _forecastNote.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _forecastNote.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        foot.AddChild(_forecastNote);
        outer.AddChild(foot);
        _forecastPanel.AddChild(outer);
        return _forecastPanel;
    }

    private void ToggleRadar(bool? show = null)
    {
        bool open = show ?? !_forecastPanel.Visible;
        if (open) _timing.Visible = false;
        _forecastPanel.Visible = open;
        UpdateOverlays();
        if (open) UpdateWeather(_weather);
    }

    /// <summary>How much a data centre of this level gets the timing wrong (share of how far ahead it looks).</summary>
    private static double ForecastError(int level) => level switch { <= 2 => 0.3, 3 => 0.18, 4 => 0.07, _ => 0 };

    private static string Band(double wet) => wet >= WeatherModel.WetLimit ? "LLUVIA EXTREMA" : wet >= WeatherModel.InterLimit ? "INTERMEDIOS" : "SECO";

    /// <summary>
    /// The forecast as the team sees it: the water expected on the track (every two minutes) up to the data
    /// centre's horizon, shifted in time by its error (the same all weekend, so it doesn't jump about), and,
    /// at the top level, the showers themselves.
    /// </summary>
    private (List<(double T, double Wet)> Curve, List<Shower> Rain, double Horizon) SeenForecast(WeatherInfo w, int level)
    {
        double horizon = RadarMinutes(level) * 60;
        var curve = new List<(double, double)> { (0, w.Wetness) };
        var rain = new List<Shower>();
        if (horizon <= 0 || w.WetnessAhead is not { Count: > 0 } ahead) return (curve, rain, horizon);
        double step = Domain.Eras.RadarMinutes(5) * 60.0 / ahead.Count;
        // A fixed bias for the weekend: from the circuit's climate (stays put between snapshots).
        double bias = ((int)(w.RainChance * 1000) * 7919 % 200 - 100) / 100.0 * ForecastError(level);
        for (int i = 0; i < ahead.Count; i++)
        {
            double t = (i + 1) * step;
            double seenAt = t * (1 + bias);
            if (seenAt > horizon) break;
            double wet = ahead[i];
            // Up to the third level only the band is known (dry, intermediates, full wets).
            if (level <= 3) wet = wet >= WeatherModel.WetLimit ? 0.8 : wet >= WeatherModel.InterLimit ? 0.4 : 0.04;
            curve.Add((seenAt, wet));
        }
        if (level >= 4 && w.Radar != null)
            foreach (var sh in w.Radar.Where(x => x.Start < horizon))
                rain.Add(new Shower(Math.Max(0, sh.Start * (1 + bias)), Math.Min(horizon, sh.End * (1 + bias)), level >= 5 ? sh.Intensity : 0.5));
        return (curve, rain, horizon);
    }

    private void UpdateWeather(WeatherInfo w)
    {
        _weather = w;
        double nextChance = w.Forecast.Count > 0 ? w.Forecast.Max(f => f.RainChance) : w.RainChance;
        _weatherIcon.Set(KindOf(w.Rain, w.Wetness, w.Forecast.Count > 0 ? w.Forecast[0].RainChance : 0), Night);
        _weatherTemp.Text = $"{w.AirTemp:0}° · {w.TrackTemp:0}°";
        (string state, Color color) = w.Rain >= 0.6 ? ("LLUVIA FUERTE", new Color("#3d8bff"))
            : w.Rain >= 0.05 ? ("LLUVIA", new Color("#6fb1ff"))
            : w.Wetness >= 0.05 ? ($"MOJADA {w.Wetness * 100:0}%", Cyan)
            : ($"LLUVIA {nextChance * 100:0}%", nextChance >= 0.5 ? new Color("#6fb1ff") : Muted);
        _weatherState.Text = state;
        _weatherState.AddThemeColorOverride("font_color", color);
        if (!_forecastPanel.Visible) return;

        int level = Math.Clamp(RadarLevel, 1, 5);
        var (curve, rain, horizon) = SeenForecast(w, level);
        _chart.Set(curve, rain, horizon, w.Wetness, w.Rain, level);
        _radarLevel.Text = horizon > 0 ? $"CENTRO DE DATOS NV. {level} · VE {RadarMinutes(level)} MIN" : $"CENTRO DE DATOS NV. {level} · SIN PREVISIÓN";
        _waterNow.Text = $"{w.Wetness * 100:0} %";
        _waterBand.Text = (w.Wetness >= 0.05 && w.Wetness < WeatherModel.InterLimit ? "HÚMEDA, PARA SECO" : Band(w.Wetness)) + (w.Rain >= 0.05 ? " · LLUEVE" : "");
        _waterBand.AddThemeColorOverride("font_color", w.Wetness >= WeatherModel.WetLimit ? new Color("#3d8bff") : w.Wetness >= WeatherModel.InterLimit ? Gain : Colors.White);

        var notes = new List<string>();
        if (horizon <= 0) notes.Add("Sin previsión: no sabrás que llueve hasta que caiga en la pista.");
        else
        {
            // When the band changes next: the call the pit wall has to make.
            string now = Band(w.Wetness);
            var change = curve.Skip(1).FirstOrDefault(p => Band(p.Wet) != now);
            if (change.T > 0)
            {
                string what = change.Wet >= WeatherModel.WetLimit ? "lluvia extrema" : change.Wet >= WeatherModel.InterLimit ? "intermedios" : "neumáticos de seco";
                notes.Add($"Pista para {what} en {(level >= 5 ? "" : "~")}{Laps(change.T)}.");
            }
            else notes.Add($"Sin cambios en la pista en los próximos {RadarMinutes(level)} min.");
            if (level >= 4)
            {
                var next = rain.Where(r => r.Start > 0).OrderBy(r => r.Start).FirstOrDefault();
                var falling = rain.FirstOrDefault(r => r.Start <= 0);
                if (falling != null) notes.Add($"Deja de llover en {(level >= 5 ? "" : "~")}{Laps(falling.End)}.");
                if (next != null) notes.Add($"Empieza a llover{(level >= 5 ? (next.Intensity >= 0.6 ? " con fuerza" : " flojo") : "")} en {(level >= 5 ? "" : "~")}{Laps(next.Start)}.");
            }
            if (level >= 5 && curve.Any(p => p.Wet >= WeatherModel.InterLimit))
            {
                // The first time it dries enough for slicks after being wet.
                int firstWet = curve.FindIndex(p => p.Wet >= WeatherModel.InterLimit);
                int dry = firstWet >= 0 ? curve.FindIndex(firstWet, p => p.Wet < WeatherModel.InterLimit) : -1;
                if (dry > 0) notes.Add($"La pista se seca para neumáticos de seco en {Laps(curve[dry].T)}.");
            }
        }
        if (level < 5) notes.Add(level <= 3
            ? "Mejora el Centro de datos en la Sede: a más nivel, ves más lejos y con más detalle (cuándo llueve y cuándo se seca)."
            : "Con el Centro de datos al máximo sabrás exactamente cuándo llueve y cuándo se seca.");
        _forecastNote.Text = string.Join(" ", notes);
    }

    /// <summary>Race seconds as laps ("3 vueltas").</summary>
    private static string Laps(double seconds)
    {
        int n = Math.Max(1, (int)Math.Round(seconds / RaceOrderCalculator.BaseLapSeconds));
        return n == 1 ? "1 vuelta" : $"{n} vueltas";
    }

    private bool Night => _timeOfDay == Domain.Track.TimeOfDay.Night;
    private Domain.Track.TimeOfDay _timeOfDay = Domain.Track.TimeOfDay.Day;

    /// <summary>The circuit's time of day (moon instead of sun at night).</summary>
    public void SetTimeOfDay(Domain.Track.TimeOfDay timeOfDay) => _timeOfDay = timeOfDay;

    private static WeatherIcon.Kind KindOf(double rain, double wetness, double chance) =>
        rain >= 0.6 ? WeatherIcon.Kind.HeavyRain
        : rain >= 0.05 ? WeatherIcon.Kind.Rain
        : wetness >= 0.08 || chance >= 0.5 ? WeatherIcon.Kind.Cloud
        : chance >= 0.2 ? WeatherIcon.Kind.SunCloud
        : WeatherIcon.Kind.Sun;
}

/// <summary>A small hand-drawn weather icon: sun (or moon), sun behind a cloud, cloud, rain, downpour.</summary>
public partial class WeatherIcon : Control
{
    public enum Kind { Sun, SunCloud, Cloud, Rain, HeavyRain }

    private Kind _kind = Kind.Sun;
    private bool _night;

    public void Set(Kind kind, bool night)
    {
        if (kind == _kind && night == _night) return;
        _kind = kind;
        _night = night;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float s = Mathf.Min(Size.X, Size.Y);
        var o = new Vector2((Size.X - s) / 2, (Size.Y - s) / 2);
        Vector2 P(float x, float y) => o + new Vector2(x * s, y * s);
        var sunColor = new Color("#ffc928");
        var moonColor = new Color("#dfe6f0");

        void Sun(Vector2 c, float r)
        {
            if (_night)
            {
                DrawCircle(c, r, moonColor);
                DrawCircle(c + new Vector2(r * 0.45f, -r * 0.3f), r * 0.85f, new Color(0.06f, 0.07f, 0.09f));
                return;
            }
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.Pi / 4;
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                DrawLine(c + d * r * 1.3f, c + d * r * 1.75f, sunColor, Mathf.Max(1.5f, s * 0.05f), true);
            }
            DrawCircle(c, r, sunColor);
        }

        void Cloud(Color color, float dy = 0)
        {
            DrawCircle(P(0.38f, 0.48f + dy), s * 0.17f, color);
            DrawCircle(P(0.58f, 0.42f + dy), s * 0.21f, color);
            DrawCircle(P(0.76f, 0.52f + dy), s * 0.14f, color);
            DrawRect(new Rect2(P(0.24f, 0.5f + dy), new Vector2(s * 0.62f, s * 0.15f)), color);
            DrawCircle(P(0.24f, 0.57f + dy), s * 0.08f, color);
            DrawCircle(P(0.86f, 0.58f + dy), s * 0.07f, color);
        }

        void Drops(int count, Color color)
        {
            for (int i = 0; i < count; i++)
            {
                float x = 0.3f + i * (0.5f / Math.Max(1, count - 1));
                DrawLine(P(x, 0.78f), P(x - 0.06f, 0.95f), color, Mathf.Max(1.5f, s * 0.06f), true);
            }
        }

        switch (_kind)
        {
            case Kind.Sun:
                Sun(P(0.5f, 0.5f), s * 0.22f);
                break;
            case Kind.SunCloud:
                Sun(P(0.36f, 0.36f), s * 0.17f);
                Cloud(new Color("#d7dde6"), 0.08f);
                break;
            case Kind.Cloud:
                Cloud(new Color("#aab3c0"));
                break;
            case Kind.Rain:
                Cloud(new Color("#9aa4b2"), -0.08f);
                Drops(3, new Color("#6fb1ff"));
                break;
            case Kind.HeavyRain:
                Cloud(new Color("#6f7988"), -0.08f);
                Drops(5, new Color("#3d8bff"));
                break;
        }
    }
}

/// <summary>
/// The water level chart (as in Motorsport Manager): the hour ahead left to right, how much water there will
/// be on the track against the dry / intermediates / full wets bands, and the rain under it. Past the data
/// centre's horizon there is nothing to see.
/// </summary>
public partial class WaterLevelChart : Control
{
    private List<(double T, double Wet)> _curve = new();
    private List<Shower> _rain = new();
    private double _horizon, _wetNow, _rainNow;
    private int _level = 3;
    private const double Span = 3600;

    public void Set(List<(double T, double Wet)> curve, List<Shower> rain, double horizon, double wetNow, double rainNow, int level)
    {
        _curve = curve; _rain = rain; _horizon = horizon; _wetNow = wetNow; _rainNow = rainNow; _level = level;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        float left = 180, right = Size.X - 10, top = 10, rainH = 34, bottom = Size.Y - 30 - rainH;
        float W = right - left, H = bottom - top;
        float X(double t) => left + (float)(Math.Clamp(t, 0, Span) / Span) * W;
        float Y(double wet) => bottom - (float)Math.Clamp(wet, 0, 1) * H;

        // Bands: dry, intermediates, full wets.
        var bands = new (double From, double To, Color Color, string Name)[]
        {
            (0, WeatherModel.InterLimit, new Color(1f, 0.85f, 0.4f, 0.10f), "SECO"),
            (WeatherModel.InterLimit, WeatherModel.WetLimit, new Color(0.18f, 0.8f, 0.44f, 0.14f), "INTERMEDIOS"),
            (WeatherModel.WetLimit, 1, new Color(0.24f, 0.55f, 1f, 0.18f), "LLUVIA EXTREMA"),
        };
        foreach (var (from, to, color, name) in bands)
        {
            DrawRect(new Rect2(left, Y(to), W, Y(from) - Y(to)), color);
            DrawString(font, new Vector2(8, (Y(from) + Y(to)) / 2 + 6), name, HorizontalAlignment.Left, left - 14, 16, color with { A = 0.95f });
        }
        // Time ticks every ten minutes.
        for (int m = 0; m <= 60; m += 10)
        {
            float x = X(m * 60);
            DrawLine(new Vector2(x, top), new Vector2(x, bottom + rainH), new Color(1, 1, 1, 0.12f), 1);
            DrawString(font, new Vector2(x - 14, Size.Y - 8), m == 0 ? "AHORA" : $"+{m}'", HorizontalAlignment.Left, -1, 14, new Color(1, 1, 1, 0.7f));
        }
        DrawString(font, new Vector2(8, bottom + rainH * 0.65f), "LLUVIA", HorizontalAlignment.Left, left - 14, 15, new Color("#6fb1ff"));

        // Beyond what the data centre sees: hatched.
        float hx = X(_horizon);
        if (_horizon < Span)
        {
            DrawRect(new Rect2(hx, top, right - hx, bottom + rainH - top), new Color(0, 0, 0, 0.45f));
            for (float x = hx - H; x < right; x += 16)
                DrawLine(new Vector2(Math.Max(hx, x), bottom + rainH - Math.Max(0, hx - x)), new Vector2(Math.Min(right, x + H + rainH), top + Math.Max(0, x + H + rainH - right)), new Color(1, 1, 1, 0.06f), 2);
            string msg = _horizon <= 0 ? "SIN PREVISIÓN · MEJORA EL CENTRO DE DATOS" : "SIN DATOS";
            DrawString(font, new Vector2(hx + 16, top + H / 2), msg, HorizontalAlignment.Left, right - hx - 20, 18, new Color(1, 1, 1, 0.6f));
        }

        // Rain under the chart.
        foreach (var r in _rain)
        {
            var col = r.Intensity >= 0.6 ? new Color("#3d5bff") : r.Intensity >= 0.3 ? new Color("#3d8bff") : new Color("#6fd6ff");
            float x0 = X(r.Start), x1 = X(r.End);
            float h = (float)(0.35 + 0.65 * Math.Clamp(r.Intensity, 0, 1)) * (rainH - 6);
            DrawRect(new Rect2(x0, bottom + rainH - 2 - h, Math.Max(2, x1 - x0), h), col with { A = 0.85f });
        }
        if (_rainNow >= 0.05 && _rain.Count == 0) DrawRect(new Rect2(left, bottom + 4, 8, rainH - 8), new Color("#6fb1ff"));

        // The water curve.
        if (_curve.Count > 1)
        {
            var raw = _curve.Select(p => new Vector2(X(p.T), Y(p.Wet))).ToList();
            // Up to the third level only the band is known: steps instead of a curve.
            var pts = new List<Vector2> { raw[0] };
            for (int i = 1; i < raw.Count; i++)
            {
                if (_level <= 3) pts.Add(new Vector2(raw[i].X, pts[^1].Y));
                pts.Add(raw[i]);
            }
            var fill = new List<Vector2>(pts) { new(pts[^1].X, bottom), new(pts[0].X, bottom) };
            DrawColoredPolygon(fill.ToArray(), new Color(0.3f, 0.75f, 1f, 0.22f));
            DrawPolyline(pts.ToArray(), Colors.White, 3, true);
        }
        // Now.
        DrawCircle(new Vector2(X(0), Y(_wetNow)), 7, Colors.White);
        DrawCircle(new Vector2(X(0), Y(_wetNow)), 4, _wetNow >= WeatherModel.InterLimit ? new Color("#3d8bff") : new Color("#ffc928"));
    }
}
