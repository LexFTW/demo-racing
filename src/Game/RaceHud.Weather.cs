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
        if (open) { _timing.Visible = false; _strategyWindow.Visible = false; }
        _forecastPanel.Visible = open;
        UpdateOverlays();
        if (open) UpdateWeather(_weather);
    }

    /// <summary>How many laps ahead the team sees the water on the track at each data centre level.</summary>
    public static int ForecastLaps(int level) => Domain.Eras.ForecastLaps(level);

    /// <summary>How many laps a data centre of this level gets the timing wrong by, per ten laps ahead.</summary>
    private static double ForecastError(int level) => level switch { <= 2 => 3, 3 => 2, 4 => 0.7, _ => 0 };

    private static string Band(double wet) => wet >= WeatherModel.WetLimit ? "LLUVIA EXTREMA" : wet >= WeatherModel.InterLimit ? "INTERMEDIOS" : "SECO";

    /// <summary>One lap of the forecast: the water on the track and the rain on it, if the team can see it.</summary>
    public readonly record struct LapForecast(int Lap, bool Known, double Wet, double Rain, bool Now);

    /// <summary>
    /// The forecast lap by lap as the team sees it: from the lap the cars are on, as many laps as the data
    /// centre sees (the rest unknown). Up to the third level only the band (dry, intermediates, full wets) and
    /// off by a lap or few; from the fourth the real water and the rain; at the fifth, exact.
    /// </summary>
    private List<LapForecast> SeenLaps(WeatherInfo w, int level, int currentLap, double lapFraction, int lastLap, int shown)
    {
        var laps = new List<LapForecast>();
        int see = ForecastLaps(level);
        double lapSeconds = RaceOrderCalculator.BaseLapSeconds;
        // A fixed bias for the weekend (from the circuit's climate), so it doesn't jump about between snapshots.
        double sign = ((int)(w.RainChance * 1000) * 7919 % 200 - 100) / 100.0;
        double WetAt(double t)
        {
            if (t <= 0 || w.WetnessAhead is not { Count: > 0 } ahead) return w.Wetness;
            double step = 3600.0 / ahead.Count;
            double i = t / step - 1;
            if (i < 0) return w.Wetness + (ahead[0] - w.Wetness) * (t / step);
            int k = (int)i;
            if (k >= ahead.Count - 1) return ahead[^1];
            return ahead[k] + (ahead[k + 1] - ahead[k]) * (i - k);
        }
        double RainIn(double from, double to) => w.Radar?.Where(r => r.Start < to && r.End > from).Select(r => r.Intensity).DefaultIfEmpty(0).Max() ?? 0;
        for (int n = 0; n < shown; n++)
        {
            int lap = currentLap + n;
            if (lap > lastLap) break;
            if (n == 0) { laps.Add(new LapForecast(lap, true, w.Wetness, w.Rain, true)); continue; }
            if (n > see) { laps.Add(new LapForecast(lap, false, 0, 0, false)); continue; }
            // The middle of that lap, seen with the data centre's error.
            double shift = sign * ForecastError(level) * n / 10.0;
            double t = (n - lapFraction + 0.5 + shift) * lapSeconds;
            double wet = WetAt(t);
            double rain = level >= 4 ? RainIn(t - lapSeconds / 2, t + lapSeconds / 2) : 0;
            if (level <= 3) wet = wet >= WeatherModel.WetLimit ? 0.85 : wet >= WeatherModel.InterLimit ? 0.42 : 0.06;
            laps.Add(new LapForecast(lap, true, wet, rain, false));
        }
        return laps;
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
        // The race counts real laps; practice and qualifying, laps from now.
        bool race = _last?.Session is not { IsTimed: true };
        var lead = _last?.Cars.Where(c => !c.Retired).OrderBy(c => c.Position).FirstOrDefault();
        int current = race ? Math.Max(1, Math.Min(_last?.CurrentLap ?? 1, _last?.TotalLaps ?? 1)) : 1;
        double fraction = race && lead != null ? Math.Clamp(lead.Progress, 0, 1) : 0;
        int last = race ? _last?.TotalLaps ?? 30 : 1000;
        var laps = SeenLaps(w, level, current, fraction, last, 25);
        _chart.Set(laps, race, level);
        int see = ForecastLaps(level);
        _radarLevel.Text = see > 0 ? $"CENTRO DE DATOS NV. {level} · VE {see} VUELTAS" : $"CENTRO DE DATOS NV. {level} · SIN PREVISIÓN";
        _waterNow.Text = $"{w.Wetness * 100:0} %";
        _waterBand.Text = (w.Wetness >= 0.05 && w.Wetness < WeatherModel.InterLimit ? "HÚMEDA, PARA SECO" : Band(w.Wetness)) + (w.Rain >= 0.05 ? " · LLUEVE" : "");
        _waterBand.AddThemeColorOverride("font_color", w.Wetness >= WeatherModel.WetLimit ? new Color("#3d8bff") : w.Wetness >= WeatherModel.InterLimit ? Gain : Colors.White);

        string LapName(LapForecast l) => race ? $"la vuelta {l.Lap}" : $"{l.Lap - 1} vuelta{(l.Lap - 1 == 1 ? "" : "s")}";
        string When(LapForecast l) => race ? $"desde {LapName(l)}" : $"en {LapName(l)}";
        var notes = new List<string>();
        var known = laps.Where(l => l.Known).ToList();
        if (see <= 0) notes.Add("Sin previsión: no sabrás que llueve hasta que caiga en la pista.");
        else
        {
            string approx = level >= 5 ? "" : "aprox. ";
            if (level >= 4)
            {
                var rainLap = known.Skip(1).FirstOrDefault(l => l.Rain >= 0.05);
                if (w.Rain < 0.05 && rainLap.Known) notes.Add($"Empieza a llover{(level >= 5 ? (rainLap.Rain >= 0.6 ? " con fuerza" : " flojo") : "")} {approx}{When(rainLap)}.");
                var stop = known.Skip(1).FirstOrDefault(l => l.Rain < 0.05);
                if (w.Rain >= 0.05 && stop.Known) notes.Add($"Deja de llover {approx}{When(stop)}.");
            }
            var change = known.Skip(1).FirstOrDefault(l => Band(l.Wet) != Band(w.Wetness));
            if (change.Known)
            {
                string what = change.Wet >= WeatherModel.WetLimit ? "lluvia extrema" : change.Wet >= WeatherModel.InterLimit ? "intermedios" : "neumáticos de seco";
                notes.Add($"Pista para {what} {approx}{When(change)}.");
                if (level >= 5 && change.Wet >= WeatherModel.InterLimit)
                {
                    var dry = known.SkipWhile(l => l.Lap < change.Lap).FirstOrDefault(l => l.Wet < WeatherModel.InterLimit);
                    if (dry.Known) notes.Add($"Se seca para neumáticos de seco {When(dry)}.");
                }
            }
            else notes.Add($"Sin cambios en la pista en las próximas {see} vueltas.");
        }
        if (level < 5) notes.Add(level <= 3
            ? "Mejora el Centro de datos en la Sede para ver más vueltas y con más detalle."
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
/// The water on the track lap by lap (as in Motorsport Manager): a column per lap, as high as the water and
/// coloured by the tyre it asks for (dry, intermediates, full wets), drops on the laps it rains, and the
/// laps the data centre can't see yet greyed out with a question mark.
/// </summary>
public partial class WaterLevelChart : Control
{
    private List<RaceHud.LapForecast> _laps = new();
    private bool _race = true;
    private int _level = 3;

    private static readonly Color Dry = new("#ffc928"), Inter = new("#2ecc71"), Wet = new("#3d8bff");

    public void Set(List<RaceHud.LapForecast> laps, bool race, int level)
    {
        _laps = laps; _race = race; _level = level;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        float left = 170, right = Size.X - 6, top = 34, bottom = Size.Y - 34;
        float H = bottom - top;
        float Y(double wet) => bottom - (float)Math.Clamp(wet, 0, 1) * H;

        // The bands and their tyre, on the left.
        var bands = new (double From, double To, Color Color, string Name)[]
        {
            (0, WeatherModel.InterLimit, Dry, "SECO"),
            (WeatherModel.InterLimit, WeatherModel.WetLimit, Inter, "INTERMEDIOS"),
            (WeatherModel.WetLimit, 1, Wet, "LLUVIA EXTREMA"),
        };
        foreach (var (from, to, color, name) in bands)
        {
            DrawRect(new Rect2(left, Y(to), right - left, Y(from) - Y(to)), color with { A = 0.07f });
            DrawLine(new Vector2(left, Y(from)), new Vector2(right, Y(from)), color with { A = 0.35f }, 1);
            DrawString(font, new Vector2(10, (Y(from) + Y(to)) / 2 + 6), name, HorizontalAlignment.Left, left - 16, 16, color);
        }
        if (_laps.Count == 0) return;

        float slot = (right - left) / _laps.Count;
        float bar = Math.Max(6, slot * 0.72f);
        for (int i = 0; i < _laps.Count; i++)
        {
            var l = _laps[i];
            float cx = left + slot * (i + 0.5f);
            string label = _race ? l.Lap.ToString() : (i == 0 ? "YA" : $"+{i}");
            var labelColor = l.Now ? Colors.White : new Color(1, 1, 1, l.Known ? 0.75f : 0.35f);
            DrawString(font, new Vector2(cx - slot / 2, bottom + 22), label, HorizontalAlignment.Center, slot, l.Now ? 16 : 14, labelColor);
            if (!l.Known)
            {
                DrawRect(new Rect2(cx - bar / 2, top, bar, H), new Color(1, 1, 1, 0.04f));
                DrawString(font, new Vector2(cx - slot / 2, top + H / 2), "?", HorizontalAlignment.Center, slot, 18, new Color(1, 1, 1, 0.3f));
                continue;
            }
            var color = l.Wet >= WeatherModel.WetLimit ? Wet : l.Wet >= WeatherModel.InterLimit ? Inter : Dry;
            float y = Y(Math.Max(0.03, l.Wet));
            DrawRect(new Rect2(cx - bar / 2, y, bar, bottom - y), color with { A = l.Now ? 0.95f : 0.7f });
            if (l.Now) DrawRect(new Rect2(cx - bar / 2 - 3, top - 4, bar + 6, H + 8), Colors.White, false, 2);
            // Rain on this lap: drops above the column (heavier rain, more drops).
            if (l.Rain >= 0.05)
            {
                int drops = l.Rain >= 0.6 ? 3 : l.Rain >= 0.3 ? 2 : 1;
                for (int d = 0; d < drops; d++)
                {
                    float dx = cx + (d - (drops - 1) / 2f) * Math.Min(8, bar / 3);
                    DrawLine(new Vector2(dx + 2, top - 26), new Vector2(dx - 2, top - 14), new Color("#6fb1ff"), 2.5f, true);
                }
            }
        }
        DrawString(font, new Vector2(10, bottom + 22), _race ? "VUELTA" : "VUELTAS", HorizontalAlignment.Left, left - 16, 14, new Color(1, 1, 1, 0.6f));
    }
}
