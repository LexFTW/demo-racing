using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>The six parts of a car, each with its own design and its own copy on each car.</summary>
public enum CarPartType { FrontWing, RearWing, Engine, Gearbox, Suspension, Brakes }

/// <summary>What the parts add up to: the car's stats, which each circuit weighs differently.</summary>
public enum CarStat { TopSpeed, Acceleration, Braking, HighSpeedCorners, LowSpeedCorners }

/// <summary>How bold a new design is: more performance costs more, takes longer and breaks more.</summary>
public enum DesignApproach { Conservative, Balanced, Aggressive }

/// <summary>
/// Car development as in Motorsport Manager: every team starts with the same car; the factory designs new
/// parts (one design at a time per part, two projects at once), each design is built in one or two units,
/// and each unit is fitted to one car, so the two cars of a team can run different parts. Parts add to the
/// car's stats; each circuit weighs the stats by its layout; parts wear race by race and can fail.
/// Pure rules (no state): the server keeps the parts and projects.
/// </summary>
public static class CarDevelopment
{
    public static readonly CarPartType[] Parts = Enum.GetValues<CarPartType>();
    public static readonly CarStat[] Stats = Enum.GetValues<CarStat>();

    /// <summary>How a part looks on the car (as in Motorsport Manager): Mk1-2 → 1, Mk3-4 → 2, Mk5 on → 3.</summary>
    public static int VisualTier(int generation) => generation >= 5 ? 3 : generation >= 3 ? 2 : 1;

    public static string Name(CarPartType p) => p switch
    {
        CarPartType.FrontWing => "Alerón delantero",
        CarPartType.RearWing => "Alerón trasero",
        CarPartType.Engine => "Motor",
        CarPartType.Gearbox => "Caja de cambios",
        CarPartType.Suspension => "Suspensión",
        _ => "Frenos",
    };

    public static string Name(CarStat s) => s switch
    {
        CarStat.TopSpeed => "Velocidad punta",
        CarStat.Acceleration => "Aceleración",
        CarStat.Braking => "Frenada",
        CarStat.HighSpeedCorners => "Curvas rápidas",
        _ => "Curvas lentas",
    };

    public static string Name(DesignApproach a) => a switch
    {
        DesignApproach.Conservative => "Conservador",
        DesignApproach.Balanced => "Equilibrado",
        _ => "Arriesgado",
    };

    /// <summary>Which department designs the part (its chief's rating shapes the design).</summary>
    public static string Department(CarPartType p) => p switch
    {
        CarPartType.FrontWing or CarPartType.RearWing => "AERO",
        CarPartType.Engine or CarPartType.Gearbox => "POWERTRAIN",
        _ => "CHASSIS",
    };

    /// <summary>How much of each stat a part gives (every stat is shared by two or three parts, adding to 1).</summary>
    public static IReadOnlyDictionary<CarStat, double> Contribution(CarPartType p) => p switch
    {
        CarPartType.FrontWing => new Dictionary<CarStat, double> { [CarStat.HighSpeedCorners] = 0.5, [CarStat.LowSpeedCorners] = 0.5 },
        CarPartType.RearWing => new Dictionary<CarStat, double> { [CarStat.HighSpeedCorners] = 0.5, [CarStat.TopSpeed] = 0.4 },
        CarPartType.Engine => new Dictionary<CarStat, double> { [CarStat.TopSpeed] = 0.6, [CarStat.Acceleration] = 0.5 },
        CarPartType.Gearbox => new Dictionary<CarStat, double> { [CarStat.Acceleration] = 0.5 },
        CarPartType.Suspension => new Dictionary<CarStat, double> { [CarStat.LowSpeedCorners] = 0.5, [CarStat.Braking] = 0.3 },
        _ => new Dictionary<CarStat, double> { [CarStat.Braking] = 0.7 },
    };

    // ---------- Design ----------

    public sealed record DesignSpec(int MinGain, int MaxGain, double Reliability, int Days, long DesignCost);

    public static DesignSpec Spec(DesignApproach a) => a switch
    {
        DesignApproach.Conservative => new(3, 6, 0.92, 5, 3_000_000),
        DesignApproach.Balanced => new(6, 10, 0.85, 9, 5_000_000),
        _ => new(10, 16, 0.72, 14, 8_000_000),
    };

    /// <summary>Building each unit of a design (one per car).</summary>
    public const long UnitCost = 1_000_000;
    public const double StartingReliability = 0.85;
    public const long RepairCost = 400_000;

    /// <summary>What a design costs: the design plus each unit, cheaper with a better factory and its specialties (<paramref name="factor"/>), times the era's cost factor.</summary>
    public static long Cost(DesignApproach a, int units, Era era, int factoryLevel, double factor = 1) =>
        (long)Math.Round((Spec(a).DesignCost + Math.Clamp(units, 1, 2) * UnitCost) * Eras.DesignCostFactor(factoryLevel, era) * factor * era.CostFactor / 100_000) * 100_000;

    // ---------- The design team (Motorsport Manager style) ----------

    /// <summary>
    /// A designer: one of the team's department chiefs, with their skills (0..100). Each works on a design in
    /// one of two ways (<see cref="DesignFocus"/>), and one of them leads it.
    /// </summary>
    public sealed record Designer(string Id, string Name, string Department, int Design, int Reliability, int Innovation, int Leadership);

    public enum DesignFocus { Performance, Reliability }

    /// <summary>
    /// What a designer can put into a part: performance points from their design skill, or reliability from
    /// their reliability skill. Full value on parts of their own department, a bit under half on the others.
    /// </summary>
    public static (double Performance, double Reliability) Offer(Designer d, CarPartType part)
    {
        bool own = d.Department == Department(part);
        return (d.Design / 100.0 * (own ? 2.6 : 1.1), d.Reliability / 100.0 * (own ? 0.045 : 0.02));
    }

    /// <summary>The lead designer's boost to the part's performance: -2..+2 from leadership (50 = none).</summary>
    public static int LeadBoost(Designer lead) => Math.Clamp((int)Math.Round((lead.Leadership - 50) / 12.0), -2, 2);

    /// <summary>The chance the part comes out better or worse than expected, with this lead (innovation and leadership).</summary>
    public static (double Better, double Worse) LeadOdds(Designer? lead)
    {
        if (lead == null) return (0.15, 0.40);
        double better = Math.Clamp(0.12 + lead.Innovation * 0.004 + (lead.Leadership - 50) * 0.004, 0.05, 0.70);
        double worse = Math.Clamp(0.48 - lead.Innovation * 0.003 - (lead.Leadership - 50) * 0.003, 0.05, 0.60);
        return (better, worse);
    }

    /// <summary>What a design is expected to give, before it is built.</summary>
    public sealed record DesignForecast(int MinGain, int MaxGain, double Reliability, int Boost, double Better, double Worse);

    /// <summary>
    /// The forecast of a design: the approach sets the base range (scaled by the era's rules for the department
    /// and its facility; with nobody on it the part is a fifth weaker), each designer adds their offer to
    /// performance or reliability, and the lead adds their boost and sets the odds of a better or worse part.
    /// </summary>
    public static DesignForecast Forecast(CarPartType part, DesignApproach approach, IReadOnlyList<Designer> team,
        IReadOnlyDictionary<string, DesignFocus> focus, string? leadId, Era era, int facilityLevel)
    {
        var spec = Spec(approach);
        string dept = Department(part);
        double scale = 0.8 * era.Gain(dept) * Eras.DesignBonus(facilityLevel, era, Eras.For(dept));
        double perf = 0, rel = 0;
        foreach (var d in team)
        {
            var (p, r) = Offer(d, part);
            if (focus.GetValueOrDefault(d.Id, DesignFocus.Performance) == DesignFocus.Performance) perf += p * era.Gain(dept);
            else rel += r;
        }
        var lead = team.FirstOrDefault(d => d.Id == leadId);
        int boost = lead != null ? LeadBoost(lead) : 0;
        var (better, worse) = LeadOdds(lead);
        int min = Math.Max(1, (int)Math.Round(spec.MinGain * scale + perf) + boost);
        int max = Math.Max(min, (int)Math.Round(spec.MaxGain * scale + perf) + boost);
        double reliability = Math.Clamp(spec.Reliability - 0.03 + rel + era.ReliabilityShift, 0.5, 0.98);
        return new DesignForecast(min, max, reliability, boost, better, worse);
    }

    /// <summary>
    /// The team's own split, for the AI and as the screen's starting point: each designer works where they are
    /// stronger (their own department's chief always on performance) and the best leader leads.
    /// </summary>
    public static (Dictionary<string, DesignFocus> Focus, string? Lead) AutoPlan(CarPartType part, IReadOnlyList<Designer> team)
    {
        var focus = team.ToDictionary(d => d.Id, d => d.Department == Department(part) || d.Design >= d.Reliability ? DesignFocus.Performance : DesignFocus.Reliability);
        var lead = team.OrderByDescending(d => LeadOdds(d).Better - LeadOdds(d).Worse + LeadBoost(d) * 0.1).FirstOrDefault();
        return (focus, lead?.Id);
    }

    // ---------- Wind tunnel ----------

    /// <summary>The most tunnel hours one design can use, and the most a team can bank.</summary>
    public const int TunnelMaxPerDesign = 30, TunnelBank = 40, TunnelStep = 5;
    /// <summary>Hours the rules give each team per Grand Prix before the sliding scale.</summary>
    public const double TunnelBase = 8;

    /// <summary>Only the aerodynamic parts (the wings) are tested in the wind tunnel.</summary>
    public static bool UsesTunnel(CarPartType p) => Department(p) == "AERO";

    /// <summary>
    /// The sliding scale (as F1's aerodynamic testing restrictions): the leader of the constructors' gets 70 %
    /// of the base hours each Grand Prix, the last 115 %, everyone in between in proportion (100 % with no
    /// standings yet).
    /// </summary>
    public static double TunnelGrant(int place, int teams) =>
        place <= 0 || teams <= 1 ? TunnelBase : TunnelBase * (0.70 + 0.45 * (place - 1) / (teams - 1.0));

    /// <summary>
    /// Tunnel hours on a design: the part is validated before it's built, so the forecast tightens (the bottom
    /// of the range comes up, the odds of a part that doesn't correlate fall, of one that beats it rise). A better
    /// tunnel gets more out of each hour (level 1: 90 %, level 5: 130 %).
    /// </summary>
    public static DesignForecast WithTunnel(DesignForecast f, int hours, int tunnelLevel)
    {
        if (hours <= 0) return f;
        double q = Math.Clamp(hours / (double)TunnelMaxPerDesign, 0, 1) * (0.8 + 0.1 * Math.Clamp(tunnelLevel, 1, 5));
        int min = Math.Min(f.MaxGain, f.MinGain + (int)Math.Round((f.MaxGain - f.MinGain) * 0.5 * q));
        return f with { MinGain = min, Worse = f.Worse * Math.Max(0.2, 1 - 0.6 * q), Better = Math.Min(0.6, f.Better + 0.1 * q) };
    }

    /// <summary>How the built part compares with what was forecast (for the tunnel-to-track correlation).</summary>
    public static string Correlation(int gain, int min, int max) =>
        gain > max ? "por encima de lo previsto" : gain >= max && max > min ? "en lo más alto de lo previsto"
        : gain < min ? "por debajo de lo previsto" : gain == min && max > min ? "en lo más bajo de lo previsto" : "dentro de lo previsto";

    /// <summary>
    /// The design's result, rolled when it starts (<paramref name="roll"/> 0..1) and revealed when it is built:
    /// better than expected (top of the range, maybe one more), as expected, or worse (bottom, maybe one less).
    /// </summary>
    public static (int Gain, double Reliability) Outcome(DesignForecast f, double roll)
    {
        double second = roll * 7919 % 1;
        int span = f.MaxGain - f.MinGain;
        int gain;
        if (roll < f.Better) gain = f.MaxGain - (int)Math.Round(span * 0.3 * second) + (second > 0.6 ? 1 : 0);
        else if (roll > 1 - f.Worse) gain = f.MinGain + (int)Math.Round(span * 0.3 * second) - (second > 0.6 ? 1 : 0);
        else gain = f.MinGain + (int)Math.Round(span * second);
        double rel = Math.Clamp(f.Reliability + (roll < f.Better ? 0.02 : roll > 1 - f.Worse ? -0.03 : 0), 0.5, 0.98);
        return (Math.Max(1, gain), rel);
    }

    // ---------- Wear and failures ----------

    /// <summary>Condition lost per race by a fitted part (less reliable parts wear faster: a 0.70 part lasts about
    /// five races before it starts losing performance, a 0.90 one about seven).</summary>
    public static double WearPerRace(double reliability, Era era) => (0.05 + (1 - reliability) * 0.15) * era.WearFactor;

    /// <summary>Performance a worn part gives: full down to 50 % condition, then up to 3 points less (the real risk of a worn part is breaking).</summary>
    public static double Effective(int performance, double condition) =>
        performance - Math.Max(0, 0.5 - condition) * 6;

    /// <summary>
    /// Chance (per race) that the part breaks: half a percent for a 0.90 part, one and a half for a 0.70 one,
    /// four points more once it is worn out. A car of six fresh 0.85 parts: about 4.4 % a race, so the grid
    /// loses one car or so per race to failures (as in modern F1).
    /// </summary>
    public static double FailureChance(double reliability, double condition) =>
        (1 - reliability) * 0.05 + (condition < 0.3 ? 0.04 : 0);

    /// <summary>A fitted part as the race sees it.</summary>
    public sealed record FittedPart(CarPartType Type, int Performance, double Reliability, double Condition);

    public static Dictionary<CarStat, double> CarStats(IEnumerable<FittedPart> parts)
    {
        var stats = Stats.ToDictionary(s => s, _ => 0.0);
        foreach (var p in parts)
            foreach (var (stat, w) in Contribution(p.Type))
                stats[stat] += w * Effective(p.Performance, p.Condition);
        return stats;
    }

    /// <summary>The car's chance of a mechanical failure this race (any part).</summary>
    public static double CarFailureChance(IEnumerable<FittedPart> parts) =>
        1 - parts.Aggregate(1.0, (keep, p) => keep * (1 - FailureChance(p.Reliability, p.Condition)));

    // ---------- Circuits ----------

    /// <summary>
    /// What a circuit asks of the car, from its speed profile: time near top speed, in fast and slow corners,
    /// braking (speed falling) and accelerating out of slow corners. Weights add to 1.
    /// </summary>
    public static Dictionary<CarStat, double> TrackWeights(IReadOnlyList<double> speedKmh)
    {
        var w = Stats.ToDictionary(s => s, _ => 0.0);
        int n = speedKmh.Count;
        if (n < 4) return Stats.ToDictionary(s => s, _ => 1.0 / Stats.Length);
        double top = speedKmh.Max();
        for (int i = 0; i < n; i++)
        {
            double v = speedKmh[i], dv = speedKmh[(i + 1) % n] - v;
            if (v >= top * 0.88) w[CarStat.TopSpeed] += 1;
            else if (v >= 175) w[CarStat.HighSpeedCorners] += 1;
            else w[CarStat.LowSpeedCorners] += 1.3;
            if (dv < -0.5) w[CarStat.Braking] += 1.6;
            else if (dv > 0.3 && v < top * 0.8) w[CarStat.Acceleration] += 1.2;
        }
        double sum = w.Values.Sum();
        return w.ToDictionary(kv => kv.Key, kv => kv.Value / sum);
    }

    /// <summary>The circuit's weights with the era's emphasis (the hybrid era rewards acceleration more everywhere).</summary>
    public static Dictionary<CarStat, double> EraWeights(IReadOnlyList<double> speedKmh, Era era)
    {
        var raw = TrackWeights(speedKmh);
        var w = Stats.ToDictionary(s => s, s => raw[s] * era.Weight(s));
        double sum = w.Values.Sum();
        return w.ToDictionary(kv => kv.Key, kv => kv.Value / sum);
    }

    /// <summary>A car's points on a circuit: its stats weighted by what the circuit (and the era) asks for.</summary>
    public static double Points(IReadOnlyDictionary<CarStat, double> stats, IReadOnlyDictionary<CarStat, double> weights) =>
        Stats.Sum(s => stats.GetValueOrDefault(s) * weights.GetValueOrDefault(s));

    /// <summary>
    /// Every car's pace multiplier on a circuit, relative to the grid's average car (so lap times stay real
    /// while the gaps grow): <see cref="Era.PacePerPoint"/> per point above or below the average, times the
    /// team's simulator.
    /// </summary>
    public static Dictionary<string, double> GridPace(IReadOnlyList<(string CarId, IReadOnlyDictionary<CarStat, double> Stats, int SimulatorLevel)> cars,
        IReadOnlyDictionary<CarStat, double> weights, Era era)
    {
        if (cars.Count == 0) return new();
        double mean = cars.Average(c => Points(c.Stats, weights));
        return cars.ToDictionary(c => c.CarId, c => 1 + era.PacePerPoint * (Points(c.Stats, weights) - mean));
    }

    /// <summary>The car's overall rating on the stats (for tables): the average stat.</summary>
    public static double Rating(IReadOnlyDictionary<CarStat, double> stats) => stats.Values.DefaultIfEmpty(0).Average();

    // ---------- AI factories ----------

    /// <summary>
    /// What a computer-run team designs next: the part furthest behind the rest of its car, one unit per car.
    /// <paramref name="risk"/> (0..1, the team's character) sets how often it goes for aggressive designs.
    /// Null when it cannot afford it.
    /// </summary>
    public static (CarPartType Type, DesignApproach Approach, int Units)? AiPick(IReadOnlyDictionary<CarPartType, int> best, ISet<CarPartType> busy, long funds, double roll, Func<DesignApproach, long> cost, double risk = 0.5)
    {
        double aggressive = 0.1 + 0.6 * risk, conservative = 0.35 * (1 - risk);
        var approach = roll < aggressive ? DesignApproach.Aggressive : roll < aggressive + conservative ? DesignApproach.Conservative : DesignApproach.Balanced;
        // Keep money for repairs and the season: only spend if a fifth of the funds would remain.
        if (cost(approach) > funds * 0.8) approach = DesignApproach.Balanced;
        if (cost(approach) > funds * 0.8) approach = DesignApproach.Conservative;
        if (cost(approach) > funds * 0.8) return null;
        var free = Parts.Where(p => !busy.Contains(p)).ToList();
        if (free.Count == 0) return null;
        int lowest = free.Min(p => best.GetValueOrDefault(p));
        var candidates = free.Where(p => best.GetValueOrDefault(p) <= lowest + 2).ToList();
        return (candidates[(int)(roll * 997) % candidates.Count], approach, 2);
    }
}
