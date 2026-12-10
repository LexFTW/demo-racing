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

    public sealed record DesignSpec(int MinGain, int MaxGain, double Reliability, int Races, long DesignCost);

    public static DesignSpec Spec(DesignApproach a) => a switch
    {
        DesignApproach.Conservative => new(3, 6, 0.92, 1, 3_000_000),
        DesignApproach.Balanced => new(6, 10, 0.85, 2, 5_000_000),
        _ => new(10, 16, 0.72, 3, 8_000_000),
    };

    /// <summary>Building each unit of a design (one per car).</summary>
    public const long UnitCost = 1_000_000;
    public const int MaxProjects = 2;
    public const double StartingReliability = 0.85;
    public const long RepairCost = 400_000;

    /// <summary>The chief's rating (0 = nobody in the job) scales the design: 50 is neutral, a star adds ~20 %.</summary>
    public static double ChiefFactor(int chiefOverall) => chiefOverall <= 0 ? 0.8 : 0.7 + chiefOverall / 100.0 * 0.6;

    public static double ChiefReliability(int chiefOverall) => chiefOverall <= 0 ? -0.03 : (chiefOverall - 50) / 500.0;

    public static long Cost(DesignApproach a, int units) => Spec(a).DesignCost + Math.Clamp(units, 1, 2) * UnitCost;

    /// <summary>Expected gain over the team's best part of that type: (min, max) after the chief.</summary>
    public static (int Min, int Max) ExpectedGain(DesignApproach a, int chiefOverall)
    {
        var s = Spec(a);
        double f = ChiefFactor(chiefOverall);
        return ((int)Math.Round(s.MinGain * f), (int)Math.Round(s.MaxGain * f));
    }

    /// <summary>The design's result, rolled when it starts (<paramref name="roll"/> 0..1) and revealed when it is built.</summary>
    public static (int Gain, double Reliability) Outcome(DesignApproach a, int chiefOverall, double roll)
    {
        var (min, max) = ExpectedGain(a, chiefOverall);
        int gain = min + (int)Math.Round((max - min) * Math.Clamp(roll, 0, 1));
        double rel = Math.Clamp(Spec(a).Reliability + ChiefReliability(chiefOverall) + (roll - 0.5) * 0.04, 0.5, 0.98);
        return (Math.Max(1, gain), rel);
    }

    // ---------- Wear and failures ----------

    /// <summary>Condition lost per race by a fitted part (less reliable parts wear faster).</summary>
    public static double WearPerRace(double reliability) => 0.06 + (1 - reliability) * 0.25;

    /// <summary>Performance a worn part gives: full down to 50 % condition, then up to 10 points less.</summary>
    public static double Effective(int performance, double condition) =>
        performance - Math.Max(0, 0.5 - condition) * 20;

    /// <summary>Chance (per race) that the part breaks.</summary>
    public static double FailureChance(double reliability, double condition) =>
        (1 - reliability) * 0.08 + (condition < 0.35 ? 0.06 : 0);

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

    /// <summary>Pace gained per weighted stat point: +20 points on every stat is 1.6 %, about the spread of the real grid.</summary>
    public const double PacePerPoint = 0.0008;

    /// <summary>Pace multiplier of a car on a circuit (1 = the common starting car).</summary>
    public static double Pace(IReadOnlyDictionary<CarStat, double> stats, IReadOnlyDictionary<CarStat, double> trackWeights) =>
        1 + PacePerPoint * Stats.Sum(s => stats.GetValueOrDefault(s) * trackWeights.GetValueOrDefault(s));

    /// <summary>The car's overall rating on the stats (for tables): the average stat.</summary>
    public static double Rating(IReadOnlyDictionary<CarStat, double> stats) => stats.Values.DefaultIfEmpty(0).Average();

    // ---------- AI factories ----------

    /// <summary>
    /// What a computer-run team designs next: the part furthest behind the rest of its car, balanced
    /// approach, one unit per car. Null when it cannot afford it.
    /// </summary>
    public static (CarPartType Type, DesignApproach Approach, int Units)? AiPick(IReadOnlyDictionary<CarPartType, int> best, ISet<CarPartType> busy, long funds, double roll)
    {
        var approach = roll < 0.25 ? DesignApproach.Aggressive : roll < 0.4 ? DesignApproach.Conservative : DesignApproach.Balanced;
        // Keep money for repairs and the season: only spend if a fifth of the funds would remain.
        if (Cost(approach, 2) > funds * 0.8) approach = DesignApproach.Conservative;
        if (Cost(approach, 2) > funds * 0.8) return null;
        var free = Parts.Where(p => !busy.Contains(p)).ToList();
        if (free.Count == 0) return null;
        int lowest = free.Min(p => best.GetValueOrDefault(p));
        var candidates = free.Where(p => best.GetValueOrDefault(p) <= lowest + 2).ToList();
        return (candidates[(int)(roll * 997) % candidates.Count], approach, 2);
    }
}
