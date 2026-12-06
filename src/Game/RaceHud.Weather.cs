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
    private readonly List<(WeatherIcon Icon, Label Chance, Label Time)> _forecastSlots = new();
    private Label _forecastNote = null!;
    private WeatherInfo _weather = WeatherInfo.Dry;

    private Control BuildWeatherBadge()
    {
        var badge = new Button { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(164, 72) };
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
            badge.AddThemeStyleboxOverride(state, Style(state == "pressed" ? Carbon.Lightened(0.1f) : CarbonDeep, 6, 10, 6));
        badge.Pressed += () => _forecastPanel.Visible = !_forecastPanel.Visible;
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

    private Control BuildForecastPanel()
    {
        _forecastPanel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _forecastPanel.AddThemeStyleboxOverride("panel", Style(CarbonDeep, 6, 10, 8));
        var v = Box(new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 4);
        v.AddChild(Text("PRONÓSTICO · PRÓXIMOS 30 MIN", _bold, 12, Muted));
        var row = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 4);
        for (int i = 0; i < 6; i++)
        {
            var slot = Box(new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }, 0);
            var time = Text($"+{(i + 1) * 5}'", _semi, 12, Muted);
            time.HorizontalAlignment = HorizontalAlignment.Center;
            var icon = new WeatherIcon { CustomMinimumSize = new Vector2(30, 28), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
            var chance = Text("0%", _bold, 13, Colors.White);
            chance.HorizontalAlignment = HorizontalAlignment.Center;
            slot.AddChild(time);
            slot.AddChild(icon);
            slot.AddChild(chance);
            row.AddChild(slot);
            _forecastSlots.Add((icon, chance, time));
        }
        v.AddChild(row);
        _forecastNote = Text("", _semi, 12, Muted);
        _forecastNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _forecastNote.CustomMinimumSize = new Vector2(330, 0);
        v.AddChild(_forecastNote);
        _forecastPanel.AddChild(v);
        return _forecastPanel;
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

        for (int i = 0; i < _forecastSlots.Count; i++)
        {
            var (icon, chance, _) = _forecastSlots[i];
            if (i >= w.Forecast.Count) { chance.Text = "-"; continue; }
            var f = w.Forecast[i];
            icon.Set(f.RainChance >= 0.5 ? (f.Intensity >= 0.6 ? WeatherIcon.Kind.HeavyRain : WeatherIcon.Kind.Rain)
                : KindOf(0, 0, f.RainChance), Night);
            chance.Text = $"{f.RainChance * 100:0}%";
            chance.AddThemeColorOverride("font_color", f.RainChance >= 0.5 ? new Color("#6fb1ff") : Colors.White);
        }
        string tyre = w.Calls switch
        {
            TyreCompound.Wet => "Pista para neumáticos de lluvia extrema.",
            TyreCompound.Intermediate => "Pista para intermedios.",
            _ => w.Wetness > 0.05 ? "Casi seca: ya se puede ir con neumáticos de seco." : "Pista seca.",
        };
        _forecastNote.Text = $"{tyre} Probabilidad de lluvia en este circuito: {w.RainChance * 100:0}% por sesión.";
    }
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
