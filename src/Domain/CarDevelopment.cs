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
    public const double StartingReliability = 0.85;
    public const long RepairCost = 400_000;

    /// <summary>The chief's rating (0 = nobody in the job) scales the design: 50 is neutral, a star adds ~20 %.</summary>
    public static double ChiefFactor(int chiefOverall) => chiefOverall <= 0 ? 0.8 : 0.7 + chiefOverall / 100.0 * 0.6;

    public static double ChiefReliability(int chiefOverall) => chiefOverall <= 0 ? -0.03 : (chiefOverall - 50) / 500.0;

    /// <summary>What a design costs: the design plus each unit (cheaper with a better factory), times the era's cost factor.</summary>
    public static long Cost(DesignApproach a, int units, Era era, int factoryLevel) =>
        (long)Math.Round((Spec(a).DesignCost + Math.Clamp(units, 1, 2) * UnitCost * Eras.UnitCostFactor(factoryLevel, era)) * era.CostFactor / 100_000) * 100_000;

    /// <summary>Everything that scales a design: the chief, the era's rules for the department and the department's facility.</summary>
    public static double GainFactor(CarPartType type, int chiefOverall, Era era, int facilityLevel)
    {
        string dept = Department(type);
        return ChiefFactor(chiefOverall) * era.Gain(dept) * Eras.DesignBonus(facilityLevel, era, Eras.For(dept));
    }

    /// <summary>Expected gain over the team's best part of that type: (min, max).</summary>
    public static (int Min, int Max) ExpectedGain(DesignApproach a, double gainFactor)
    {
        var s = Spec(a);
        return (Math.Max(1, (int)Math.Round(s.MinGain * gainFactor)), Math.Max(1, (int)Math.Round(s.MaxGain * gainFactor)));
    }

    public static double ExpectedReliability(DesignApproach a, int chiefOverall, Era era) =>
        Math.Clamp(Spec(a).Reliability + ChiefReliability(chiefOverall) + era.ReliabilityShift, 0.5, 0.98);

    /// <summary>The design's result, rolled when it starts (<paramref name="roll"/> 0..1) and revealed when it is built.</summary>
    public static (int Gain, double Reliability) Outcome(DesignApproach a, double gainFactor, double reliability, double roll)
    {
        var (min, max) = ExpectedGain(a, gainFactor);
        int gain = min + (int)Math.Round((max - min) * Math.Clamp(roll, 0, 1));
        double rel = Math.Clamp(reliability + (roll - 0.5) * 0.04, 0.5, 0.98);
        return (Math.Max(1, gain), rel);
    }

    // ---------- Wear and failures ----------

    /// <summary>Condition lost per race by a fitted part (less reliable parts wear faster).</summary>
    public static double WearPerRace(double reliability, Era era) => (0.06 + (1 - reliability) * 0.25) * era.WearFactor;

    /// <summary>Performance a worn part gives: full down to 50 % condition, then up to 3 points less (the real risk of a worn part is breaking).</summary>
    public static double Effective(int performance, double condition) =>
        performance - Math.Max(0, 0.5 - condition) * 6;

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
        return cars.ToDictionary(c => c.CarId, c => (1 + era.PacePerPoint * (Points(c.Stats, weights) - mean)) * Eras.SimulatorPace(c.SimulatorLevel, era));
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
