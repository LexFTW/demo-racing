using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;

namespace DemoRacing.Simulation;

/// <summary>A shower in a session's weather: when it starts and ends (session seconds) and how hard it rains (0..1).</summary>
public sealed record Shower(double Start, double End, double Intensity);

/// <summary>A slot of the forecast the teams see: rain chance and expected intensity, <see cref="InSeconds"/> from now.</summary>
public sealed record ForecastSlot(double InSeconds, double RainChance, double Intensity);

/// <summary>Weather published with every snapshot.</summary>
/// <param name="Rain">Rain falling now (0 = dry, 1 = downpour).</param>
/// <param name="Wetness">Water on the track (0 = dry, ~0.2 = intermediates, ~0.7 = full wets).</param>
/// <param name="RainChance">The circuit's chance of rain in a session (its climate).</param>
/// <param name="Radar">The weather radar: showers still to come or falling within the hour, timed from now (s).
/// How much of it a team sees depends on its data centre (the HUD filters it).</param>
/// <param name="WetnessAhead">Expected water on the track every two minutes for the next hour.</param>
public sealed record WeatherInfo(double Rain, double Wetness, double AirTemp, double TrackTemp, double RainChance, IReadOnlyList<ForecastSlot> Forecast,
    IReadOnlyList<Shower>? Radar = null, IReadOnlyList<double>? WetnessAhead = null)
{
    public static readonly WeatherInfo Dry = new(0, 0, 25, 38, 0, Array.Empty<ForecastSlot>());
    /// <summary>The compound the conditions ask for now (dry tyres: null, the team picks).</summary>
    public TyreCompound? Calls => WeatherModel.WetCompoundFor(Wetness);
}

/// <summary>
/// One session's weather. The circuit's climate decides whether it rains; if it does, a few showers are
/// drawn (deterministic per weekend seed and session) and the track gets wet quickly under rain and dries
/// slowly once it stops (faster with cars running and a warm track).
/// </summary>
public sealed class SessionWeather
{
    private readonly List<Shower> _showers;
    private readonly WeatherProfile _profile;
    private readonly double _length;
    private double _time;

    public WeatherProfile Profile => _profile;
    public IReadOnlyList<Shower> Showers => _showers;
    public double Rain { get; private set; }
    public double Wetness { get; private set; }
    /// <summary>Did any rain fall (or the track start wet)? Wet races waive the two-compound rule.</summary>
    public bool EverWet { get; private set; }

    /// <param name="length">Session length in seconds (the race: its expected duration).</param>
    public SessionWeather(WeatherProfile profile, uint seed, SessionType session, double length)
    {
        _profile = profile;
        _length = Math.Max(60, length);
        _showers = Draw(profile, seed, session, _length);
        Rain = RainAt(0);
        // A session that opens under rain (or straight after one) starts on a wet track.
        var opening = _showers.FirstOrDefault(s => s.Start <= 0);
        if (opening != null) Wetness = TargetWetness(opening.Intensity);
        EverWet = Wetness > 0.05;
    }

    /// <summary>Same weather as a list of showers (tests, forced conditions).</summary>
    public SessionWeather(WeatherProfile profile, double length, IEnumerable<Shower> showers)
    {
        _profile = profile;
        _length = length;
        _showers = showers.OrderBy(s => s.Start).ToList();
        Rain = RainAt(0);
        var opening = _showers.FirstOrDefault(s => s.Start <= 0);
        if (opening != null) Wetness = TargetWetness(opening.Intensity);
        EverWet = Wetness > 0.05;
    }

    private static uint Mix(uint h, uint v) { h ^= v; h *= 16777619u; h ^= h >> 13; return h; }

    private static List<Shower> Draw(WeatherProfile p, uint seed, SessionType session, double length)
    {
        uint h = Mix(Mix(2166136261u, seed), (uint)session * 7919u + 17);
        double Roll() { h = Mix(h, 0x9E3779B9u); return (h & 0xFFFFFF) / (double)0x1000000; }
        var showers = new List<Shower>();
        if (Roll() >= p.RainChance) return showers;
        int count = 1 + (int)(Roll() * (1 + 2 * p.Changeability));
        bool wetStart = Roll() < 0.35 + 0.2 * (1 - p.Changeability);
        for (int i = 0; i < count; i++)
        {
            bool heavy = Roll() < p.HeavyShare;
            double intensity = heavy ? 0.7 + Roll() * 0.3 : 0.22 + Roll() * 0.3;
            double duration = length * (0.15 + Roll() * (0.55 - 0.3 * p.Changeability));
            double start = i == 0 && wetStart ? -Roll() * duration * 0.5 : Roll() * length * 0.9;
            showers.Add(new Shower(start, start + duration, intensity));
        }
        return showers.OrderBy(s => s.Start).ToList();
    }

    /// <summary>Rain falling at session time <paramref name="t"/> (showers fade in and out over a minute).</summary>
    public double RainAt(double t)
    {
        double r = 0;
        foreach (var s in _showers)
        {
            if (t < s.Start - 60 || t > s.End + 60) continue;
            double fade = Math.Min(Math.Clamp((t - s.Start) / 60 + 1, 0, 1), Math.Clamp((s.End - t) / 60 + 1, 0, 1));
            r = Math.Max(r, s.Intensity * fade);
        }
        return r;
    }

    /// <summary>Water the track holds under steady rain of this intensity (light rain: damp, downpour: soaked).</summary>
    public static double TargetWetness(double rain) => rain <= 0.02 ? 0 : Math.Min(1, Math.Pow(rain, 0.75) * 1.05);

    /// <summary>Seconds for the track to soak up / shed water (it floods fast and dries slowly).</summary>
    public const double WettingSeconds = 100, DryingSeconds = 520;

    /// <summary>Advances the weather. Returns a radio message when the conditions change noticeably.</summary>
    /// <param name="carsRunning">Cars on track (they sweep a dry line).</param>
    public string? Update(double dt, int carsRunning)
    {
        double wasRain = Rain, wasWet = Wetness;
        _time += dt;
        Rain = RainAt(_time);
        double target = TargetWetness(Rain);
        if (target > Wetness) Wetness += (target - Wetness) * (1 - Math.Exp(-dt / WettingSeconds));
        else
        {
            double sweep = 1 + Math.Min(carsRunning, 20) / 20.0 + Math.Max(0, _profile.AirTemp - 18) / 25.0;
            Wetness += (target - Wetness) * (1 - Math.Exp(-dt * sweep / DryingSeconds));
            if (Wetness < 0.01) Wetness = 0;
        }
        if (Wetness > 0.05) EverWet = true;

        if (wasRain < 0.05 && Rain >= 0.05) return Rain > 0.6 ? "Empieza a llover con fuerza" : "Empiezan a caer las primeras gotas";
        if (wasRain < 0.75 && Rain >= 0.75) return "La lluvia arrecia: pronto hará falta el neumático de lluvia extrema";
        if (wasRain >= 0.05 && Rain < 0.05) return "Deja de llover";
        if (wasWet >= WeatherModel.InterLimit && Wetness < WeatherModel.InterLimit) return "Se forma una línea seca: momento de los neumáticos de seco";
        if (wasWet < WeatherModel.InterLimit && Wetness >= WeatherModel.InterLimit) return "La pista ya está mojada: hacen falta intermedios";
        return null;
    }

    /// <summary>Expected wetness <paramref name="ahead"/> seconds from now (for strategy calls).</summary>
    public double WetnessIn(double ahead)
    {
        double w = Wetness;
        const double step = 10;
        for (double t = 0; t < ahead; t += step)
        {
            double target = TargetWetness(RainAt(_time + t));
            w += (target - w) * (1 - Math.Exp(-step / (target > w ? WettingSeconds : DryingSeconds / 1.6)));
        }
        return w;
    }

    /// <summary>
    /// What the teams' radar shows: the next half hour in five-minute slots. Close slots are reliable, far
    /// ones hedge towards the circuit's climate (so a forecast can still be wrong about late showers).
    /// </summary>
    public IReadOnlyList<ForecastSlot> Forecast(int slots = 6, double slotSeconds = 300)
    {
        var list = new List<ForecastSlot>(slots);
        for (int i = 1; i <= slots; i++)
        {
            double t = _time + i * slotSeconds;
            double peak = 0;
            for (double u = t - slotSeconds; u <= t; u += 30) peak = Math.Max(peak, RainAt(u));
            double trust = Math.Clamp(1 - (i - 1) * 0.12, 0.35, 1);
            double truth = peak > 0.05 ? 0.92 : 0.03;
            double chance = trust * truth + (1 - trust) * _profile.RainChance;
            list.Add(new ForecastSlot(i * slotSeconds, Math.Round(chance, 2), Math.Round(peak, 2)));
        }
        return list;
    }

    /// <summary>Asphalt temperature (°C): the air plus the sun on it, cooled by rain and water.</summary>
    public double TrackTemp(TimeOfDay timeOfDay)
    {
        double air = _profile.AirTemp - 4 * Rain;
        double sun = timeOfDay == TimeOfDay.Night ? 4 : timeOfDay == TimeOfDay.Evening ? 9 : 16;
        return air + sun * (1 - Math.Min(1, Wetness * 1.5)) * (1 - Rain);
    }

    public WeatherInfo Info(TimeOfDay timeOfDay)
    {
        double air = _profile.AirTemp - 4 * Rain;
        double track = TrackTemp(timeOfDay);
        var radar = _showers.Where(s => s.End > _time && s.Start < _time + RadarSeconds)
            .Select(s => new Shower(Math.Round(s.Start - _time), Math.Round(s.End - _time), Math.Round(s.Intensity, 2))).ToList();
        return new WeatherInfo(Rain, Wetness, Math.Round(air, 1), Math.Round(track, 1), _profile.RainChance, Forecast(), radar, WetnessAhead());
    }

    /// <summary>How far ahead the radar can see (the best data centre).</summary>
    public const double RadarSeconds = 3600;

    /// <summary>Expected wetness every two minutes for the next hour, in one pass.</summary>
    public IReadOnlyList<double> WetnessAhead()
    {
        var list = new List<double>(30);
        double w = Wetness;
        const double step = 10;
        double t = 0;
        for (int slot = 1; slot <= 30; slot++)
        {
            for (; t < slot * 120; t += step)
            {
                double target = TargetWetness(RainAt(_time + t));
                w += (target - w) * (1 - Math.Exp(-step / (target > w ? WettingSeconds : DryingSeconds / 1.6)));
            }
            list.Add(Math.Round(w, 2));
        }
        return list;
    }

    /// <summary>Elapsed session time the weather has run (s).</summary>
    public double Time => _time;
    public double Length => _length;
}

/// <summary>
/// What water does to the cars: everyone is slower on a wet track, and each compound has its range
/// (slicks until it is damp, intermediates for a wet track, full wets for standing water). The wrong tyre
/// costs seconds a lap, cools (slicks) or burns (rain tyres on a drying track) and makes mistakes likelier.
/// </summary>
public static class WeatherModel
{
    /// <summary>Wetness where intermediates become quicker than slicks, and full wets quicker than intermediates.</summary>
    public const double InterLimit = 0.17, WetLimit = 0.68;

    public static bool IsWetTyre(TyreCompound c) => c is TyreCompound.Intermediate or TyreCompound.Wet;

    private static double Smooth(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Pace lost by everyone to the water, whatever the tyre (a soaked track is ~10% slower).</summary>
    public static double ConditionLoss(double wetness) => 0.10 * Math.Clamp(wetness, 0, 1);

    /// <summary>Extra pace lost on this compound for this much water (0 when it is the right tyre).</summary>
    public static double CompoundPenalty(TyreCompound c, double w) => c switch
    {
        TyreCompound.Intermediate => 0.055 * (1 - Smooth(0, 0.3, w)) + 0.25 * Smooth(0.65, 1.0, w),
        TyreCompound.Wet => 0.10 * (1 - Smooth(0.2, 0.78, w)),
        _ => 0.32 * Smooth(0.08, 0.55, w),
    };

    /// <summary>Grip multiplier from the weather for this compound (1 = dry track on slicks).</summary>
    public static double Grip(TyreCompound c, double wetness) => (1 - ConditionLoss(wetness)) * (1 - CompoundPenalty(c, wetness));

    /// <summary>The rain tyre for this much water, or null when slicks are the call.</summary>
    public static TyreCompound? WetCompoundFor(double wetness) =>
        wetness >= WetLimit ? TyreCompound.Wet : wetness >= InterLimit ? TyreCompound.Intermediate : null;

    /// <summary>The quickest compound for this water; <paramref name="dry"/> when it is a slick track.</summary>
    public static TyreCompound Best(double wetness, TyreCompound dry) => WetCompoundFor(wetness) ?? dry;

    /// <summary>Seconds a lap gained by switching from <paramref name="from"/> to <paramref name="to"/> in these conditions.</summary>
    public static double GainPerLap(TyreCompound from, TyreCompound to, double wetness) =>
        (CompoundPenalty(from, wetness) - CompoundPenalty(to, wetness)) * RaceOrderCalculator.BaseLapSeconds;

    /// <summary>Tyre temperature target offset: water cools every tyre; rain tyres on a dry track overheat.</summary>
    public static double TemperatureOffset(TyreCompound c, double wetness) =>
        -28 * wetness + (IsWetTyre(c) ? 22 * Math.Max(0, InterLimit + 0.1 - wetness) / (InterLimit + 0.1) : 0);

    /// <summary>Wear multiplier: rain tyres melt on a drying track; slicks last on a damp one.</summary>
    public static double WearFactor(TyreCompound c, double wetness) => c switch
    {
        TyreCompound.Intermediate => 1 + 3.5 * Math.Max(0, 0.15 - wetness) / 0.15,
        TyreCompound.Wet => 1 + 5 * Math.Max(0, 0.45 - wetness) / 0.45,
        _ => 1 - 0.4 * Math.Min(1, wetness / 0.3),
    };

    /// <summary>Mistake likelihood multiplier: water, and more so on the wrong tyre.</summary>
    public static double MistakeFactor(TyreCompound c, double wetness) => 1 + 2.2 * wetness + 12 * CompoundPenalty(c, wetness);
}
