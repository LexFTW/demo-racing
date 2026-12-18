using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;

namespace DemoRacing.Simulation;

/// <summary>The five set-up adjustments (all 0..1; 0.5 = neutral).</summary>
public enum SetupParam { FrontWing, RearWing, Suspension, Camber, Gearbox }

/// <summary>What the driver reports on, Motorsport Manager style.</summary>
public enum SetupArea { Aero, Handling, Speed }

/// <summary>A car's set-up. Immutable: every change is a new value.</summary>
public sealed record CarSetup(double FrontWing, double RearWing, double Suspension, double Camber, double Gearbox)
{
    public static readonly CarSetup Neutral = new(0.5, 0.5, 0.5, 0.5, 0.5);

    public double this[SetupParam p] => p switch
    {
        SetupParam.FrontWing => FrontWing,
        SetupParam.RearWing => RearWing,
        SetupParam.Suspension => Suspension,
        SetupParam.Camber => Camber,
        _ => Gearbox,
    };

    public CarSetup With(SetupParam p, double value)
    {
        double v = Math.Clamp(value, 0, 1);
        return p switch
        {
            SetupParam.FrontWing => this with { FrontWing = v },
            SetupParam.RearWing => this with { RearWing = v },
            SetupParam.Suspension => this with { Suspension = v },
            SetupParam.Camber => this with { Camber = v },
            _ => this with { Gearbox = v },
        };
    }
}

/// <summary>One area of the driver's feedback after a run.</summary>
/// <param name="Quality">0..1 (1 = perfect for this driver on this circuit).</param>
/// <param name="WindowLow">Lower mark of the zone where the driver thinks the ideal is (narrows with laps).</param>
/// <param name="WindowHigh">Upper mark of that zone.</param>
/// <param name="Direction">+1 the driver wants more of this area, -1 less, 0 happy.</param>
public sealed record AreaFeedback(SetupArea Area, double Quality, string Rating, string Comment, double WindowLow, double WindowHigh, int Direction);

/// <summary>What the driver says when he comes back to the garage after a run.</summary>
/// <param name="Tested">The set-up he drove on that run.</param>
/// <param name="Satisfaction">0-100: how happy he is with that set-up overall.</param>
/// <param name="Knowledge">Laps he has done this session: the more, the more precise his comments.</param>
public sealed record SetupFeedback(IReadOnlyList<AreaFeedback> Areas, double Satisfaction, int Laps, int Knowledge, CarSetup Tested);

/// <summary>
/// The set-up game: every driver has a hidden ideal set-up for each circuit (from the circuit's character
/// plus his own taste). Running laps in practice makes him report how each area feels and what he would
/// change; the closer the set-up gets to his ideal, the faster he goes in qualifying and the race.
/// </summary>
public static class SetupModel
{
    public static readonly SetupParam[] Params = Enum.GetValues<SetupParam>();
    public static readonly SetupArea[] Areas = Enum.GetValues<SetupArea>();

    /// <summary>
    /// How each adjustment moves each area (Motorsport Manager style: one slider moves several bars).
    /// Area value = 0.5 + sum(weight * (slider - 0.5)); the absolute weights of an area add up to 1.
    /// </summary>
    public static readonly IReadOnlyDictionary<SetupArea, (SetupParam Param, double Weight)[]> AreaParams =
        new Dictionary<SetupArea, (SetupParam, double)[]>
        {
            [SetupArea.Aero] = new[] { (SetupParam.FrontWing, 0.4), (SetupParam.RearWing, 0.4), (SetupParam.Suspension, 0.2) },
            [SetupArea.Handling] = new[] { (SetupParam.Suspension, 0.4), (SetupParam.Camber, 0.35), (SetupParam.FrontWing, 0.25) },
            [SetupArea.Speed] = new[] { (SetupParam.Gearbox, 0.5), (SetupParam.RearWing, -0.3), (SetupParam.Camber, -0.2) },
        };

    /// <summary>Distance (in bar units) from the ideal at which an area is rated 0.</summary>
    public const double Tolerance = 0.16;

    /// <summary>Half-width of the driver's "ideal zone" before he knows the car, and how it shrinks per lap.</summary>
    public const double WindowStart = 0.30, WindowShrinkPerLap = 0.85, WindowMin = 0.02;

    /// <summary>How wide the driver's zone is against an average one's (1.3 for the worst, 0.7 for the best).</summary>
    public static double FeedbackWidth(int feedback) => 1.3 - 0.6 * Math.Clamp(feedback, 0, 100) / 100.0;

    private static double Window(int knowledgeLaps) => Math.Max(WindowMin, WindowStart * Math.Pow(WindowShrinkPerLap, knowledgeLaps));

    /// <summary>Where a set-up puts an area on its bar (0..1).</summary>
    public static double AreaValue(CarSetup setup, SetupArea area) =>
        Math.Clamp(0.5 + AreaParams[area].Sum(x => x.Weight * (setup[x.Param] - 0.5)), 0, 1);

    /// <summary>The adjustments that move an area, as text ("ALERÓN DEL. +, ALERÓN TRAS. −"...).</summary>
    public static string AreaHint(SetupArea area) => string.Join("  ", AreaParams[area].Select(x => $"{ShortName(x.Param)} {(x.Weight > 0 ? "▲" : "▼")}"));

    public static string ShortName(SetupParam p) => p switch
    {
        SetupParam.FrontWing => "Al. del.", SetupParam.RearWing => "Al. tras.", SetupParam.Suspension => "Susp.",
        SetupParam.Camber => "Caída", _ => "Caja",
    };

    /// <summary>Pace from set-up: 100% = +1.0%, 75% = neutral, 50% = -1.0%, 0% = -3.0%.</summary>
    public static double PaceFactor(double satisfaction) => 1 + 0.04 * (Math.Clamp(satisfaction, 0, 100) / 100 - 0.75);

    public static string AreaName(SetupArea a) => a switch
    {
        SetupArea.Aero => "AERODINÁMICA", SetupArea.Handling => "MANEJO", _ => "VELOCIDAD",
    };

    public static string ParamName(SetupParam p) => p switch
    {
        SetupParam.FrontWing => "ALERÓN DELANTERO",
        SetupParam.RearWing => "ALERÓN TRASERO",
        SetupParam.Suspension => "SUSPENSIÓN",
        SetupParam.Camber => "CAÍDA",
        _ => "DESARROLLO DE LA CAJA",
    };

    /// <summary>What the two ends of each slider mean.</summary>
    public static (string Low, string High) ParamEnds(SetupParam p) => p switch
    {
        SetupParam.FrontWing => ("menos carga", "más carga"),
        SetupParam.RearWing => ("más punta", "más agarre"),
        SetupParam.Suspension => ("blanda", "rígida"),
        SetupParam.Camber => ("poca", "mucha"),
        _ => ("corto", "largo"),
    };

    private static uint Hash(string text)
    {
        uint h = 2166136261u;
        foreach (char c in text) h = (h ^ c) * 16777619u;
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return h;
    }

    /// <summary>-1..1, deterministic.</summary>
    private static double Signed(string key) => Hash(key) / (double)uint.MaxValue * 2 - 1;

    /// <summary>
    /// The driver's ideal set-up on this circuit: fast circuits want less wing, a longer gearbox and a
    /// stiffer car; twisty ones the opposite. Each driver then has his own taste on top (about +-0.1).
    /// </summary>
    public static CarSetup Ideal(TrackDefinition track, string driverId)
    {
        double avg = track.SpeedKmh.Length > 0 ? track.SpeedKmh.Average() : 200;
        double max = track.SpeedKmh.Length > 0 ? track.SpeedKmh.Max() : 300;
        double fast = Math.Clamp((avg - 150) / 110, 0, 1);
        double topEnd = Math.Clamp((max - 270) / 60, 0, 1);
        double T(string what) => 0.07 * Signed(track.Id + "/" + what);       // circuit quirks
        double D(string what) => 0.11 * Signed(driverId + "/" + what);       // driver taste
        double Clamp(double v) => Math.Clamp(v, 0.08, 0.92);
        return new CarSetup(
            FrontWing: Clamp(0.78 - 0.45 * fast + T("fw") + D("fw")),
            RearWing: Clamp(0.74 - 0.48 * fast + T("rw") + D("rw")),
            Suspension: Clamp(0.32 + 0.38 * fast + T("su") + D("su")),
            Camber: Clamp(0.62 - 0.25 * fast + T("ca") + D("ca")),
            Gearbox: Clamp(0.30 + 0.45 * topEnd + T("gb") + D("gb")));
    }

    /// <summary>Quality (0..1) of one area.</summary>
    public static double AreaQuality(CarSetup setup, CarSetup ideal, SetupArea area) =>
        Math.Clamp(1 - Math.Abs(AreaValue(setup, area) - AreaValue(ideal, area)) / Tolerance, 0, 1);

    /// <summary>Overall satisfaction, 0-100.</summary>
    public static double Satisfaction(CarSetup setup, CarSetup ideal) =>
        100 * Areas.Average(a => AreaQuality(setup, ideal, a));

    public static string Rating(double quality) => quality switch
    {
        >= 0.9 => "EXCELENTE", >= 0.75 => "BUENO", >= 0.5 => "REGULAR", _ => "MALO",
    };

    /// <summary>The driver's words for "this area needs more / less".</summary>
    public static string Complaint(SetupArea area, int direction) => (area, direction) switch
    {
        (SetupArea.Aero, > 0) => "Le falta carga, el coche flota en las curvas rápidas",
        (SetupArea.Aero, _) => "Tiene demasiada carga, va pegado pero arrastra",
        (SetupArea.Handling, > 0) => "Está perezoso en los cambios de dirección",
        (SetupArea.Handling, _) => "Va demasiado nervioso y salta en los pianos",
        (SetupArea.Speed, > 0) => "Nos falta velocidad punta al final de las rectas",
        _ => "Le cuesta mucho acelerar a la salida de las curvas",
    };

    /// <summary>
    /// What the driver says after each lap: a rating and a comment per area. With few laps he can only
    /// tell which way to go; once he knows the car (<paramref name="knowledgeLaps"/>) he also says how much.
    /// </summary>
    /// <param name="feedback">The driver's feedback (0-100, 50 = average): a good one narrows the zone sooner (down to 0.7x as wide), a poor one later (up to 1.3x).</param>
    /// <param name="engineer">The race engineer's share of the width (<see cref="CarCrew.SetupWidth"/>).</param>
    public static SetupFeedback Feedback(CarSetup tested, CarSetup ideal, int runLaps, int knowledgeLaps, string key = "", int feedback = 50, double engineer = 1)
    {
        var areas = new List<AreaFeedback>();
        double half = Window(knowledgeLaps) * FeedbackWidth(feedback) * engineer;
        foreach (var area in Areas)
        {
            double q = AreaQuality(tested, ideal, area);
            double value = AreaValue(tested, area);
            double target = AreaValue(ideal, area);
            double delta = target - value;
            int dir = Math.Abs(delta) < 0.015 ? 0 : Math.Sign(delta);
            string comment;
            if (q >= 0.93 || dir == 0) comment = "Así está perfecto, no lo toquéis";
            else
            {
                comment = Complaint(area, dir);
                double size = Math.Abs(delta);
                comment += knowledgeLaps < 4 ? " (aún no sé decir cuánto)"
                    : size > 0.10 ? " (mucho)" : size > 0.05 ? " (bastante)" : " (un poco)";
            }
            // Zone on the bar where he thinks the ideal is: always contains it, off-centre and wide at first.
            double centre = target + 0.6 * half * Signed($"{key}/{area}/{knowledgeLaps}");
            areas.Add(new AreaFeedback(area, q, Rating(q), comment, Math.Clamp(centre - half, 0, 1), Math.Clamp(centre + half, 0, 1), dir));
        }
        return new SetupFeedback(areas, Satisfaction(tested, ideal), runLaps, knowledgeLaps, tested);
    }

    /// <summary>
    /// The AI's engineer after a run: moves every adjustment part of the way towards what the driver wants
    /// (better drivers give clearer feedback), with a little guesswork.
    /// </summary>
    public static CarSetup AiAdjust(CarSetup current, CarSetup ideal, double feedbackSkill, string key)
    {
        double k = 0.35 + 0.3 * Math.Clamp(feedbackSkill, 0, 1);
        var next = current;
        foreach (var p in Params)
        {
            double v = current[p] + (ideal[p] - current[p]) * k + 0.03 * Signed(key + p);
            next = next.With(p, v);
        }
        return next;
    }

    /// <summary>Where every team starts the weekend: its simulator work gets part of the way there.</summary>
    public static CarSetup Baseline(CarSetup ideal, string key)
    {
        var s = CarSetup.Neutral;
        foreach (var p in Params) s = s.With(p, 0.5 + (ideal[p] - 0.5) * 0.35 + 0.08 * Signed(key + "base" + p));
        return s;
    }
}
