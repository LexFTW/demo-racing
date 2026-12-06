using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Simulation;

/// <summary>A complete race strategy: starting tyre and the stops, with its estimated race time.</summary>
public sealed record StrategyOption(string Name, TyreCompound Start, IReadOnlyList<PlannedStop> Stops, double Seconds)
{
    /// <summary>Compounds in order, e.g. "M-H".</summary>
    public string Sequence => string.Join("-", new[] { Start }.Concat(Stops.Select(s => s.Compound)).Select(Letter));

    public static string Letter(TyreCompound c) => c switch
    {
        TyreCompound.Soft => "S", TyreCompound.Hard => "H", TyreCompound.Intermediate => "I", TyreCompound.Wet => "W", _ => "M",
    };
}

/// <summary>
/// Pre-race strategy options, like the strategy screen of the F1 games: every one- and two-stop plan that
/// uses at least two dry compounds is timed with the same tyre model the race uses (compound grip, wear per
/// lap, the cliff past the stop threshold) plus the time lost in the pit lane, with the stop laps searched
/// for the quickest; the best few distinct plans are offered, quickest first.
/// </summary>
public static class StrategyPlanner
{
    /// <summary>Time lost per stop: pit-lane speed limit plus the stop itself (seconds).</summary>
    public const double PitLossSeconds = 21;
    private static readonly TyreCompound[] Dry = { TyreCompound.Soft, TyreCompound.Medium, TyreCompound.Hard };

    /// <summary>
    /// Options for a race that starts this wet: the rain tyre first (no planned stop, the team switches to
    /// slicks when the track dries), then the dry plans with what a few laps on slicks in the wet would cost.
    /// </summary>
    public static List<StrategyOption> Options(int totalLaps, double wetness, int count = 4)
    {
        var dry = Options(totalLaps, count);
        if (WeatherModel.WetCompoundFor(wetness) is not { } wet || dry.Count == 0) return dry;
        double best = dry[0].Seconds;
        var options = new List<StrategyOption> { new(wet == TyreCompound.Wet ? "LLUVIA" : "INTERMEDIOS", wet, Array.Empty<PlannedStop>(), best) };
        foreach (var o in dry.Take(count - 1))
            options.Add(o with { Seconds = o.Seconds + WeatherModel.GainPerLap(o.Start, wet, wetness) * Math.Min(8, totalLaps) });
        return options;
    }

    public static List<StrategyOption> Options(int totalLaps, int count = 4)
    {
        var all = new List<StrategyOption>();
        foreach (var a in Dry)
            foreach (var b in Dry)
            {
                if (a == b) continue;
                if (Best1(a, b, totalLaps) is { } one) all.Add(one);
            }
        if (totalLaps >= 12)
            foreach (var a in Dry)
                foreach (var b in Dry)
                    foreach (var c in Dry)
                    {
                        if (a == b && b == c) continue;
                        if (a == b || b == c) continue; // a new set of the same compound in a row adds nothing here
                        if (Best2(a, b, c, totalLaps) is { } two) all.Add(two);
                    }
        return all.OrderBy(o => o.Seconds).Take(count).ToList();
    }

    private static StrategyOption? Best1(TyreCompound a, TyreCompound b, int laps)
    {
        StrategyOption? best = null;
        for (int stop = 2; stop <= laps - 2; stop++)
        {
            double t = Stint(a, stop, laps) + Stint(b, laps - stop, laps) + PitLossSeconds;
            if (double.IsInfinity(t)) continue;
            if (best == null || t < best.Seconds)
                best = new StrategyOption("1 PARADA", a, new[] { new PlannedStop(stop, b) }, t);
        }
        return best;
    }

    private static StrategyOption? Best2(TyreCompound a, TyreCompound b, TyreCompound c, int laps)
    {
        StrategyOption? best = null;
        for (int s1 = 2; s1 <= laps - 4; s1++)
            for (int s2 = s1 + 2; s2 <= laps - 2; s2++)
            {
                double t = Stint(a, s1, laps) + Stint(b, s2 - s1, laps) + Stint(c, laps - s2, laps) + 2 * PitLossSeconds;
                if (double.IsInfinity(t)) continue;
                if (best == null || t < best.Seconds)
                    best = new StrategyOption("2 PARADAS", a, new[] { new PlannedStop(s1, b), new PlannedStop(s2, c) }, t);
            }
        return best;
    }

    /// <summary>Time for a stint of <paramref name="laps"/> laps on a fresh set (infinite if the tyre would be destroyed).</summary>
    public static double Stint(TyreCompound compound, int laps, int totalLaps)
    {
        var spec = TyreModel.Spec(compound);
        double perLap = TyreModel.StopThreshold / Math.Max(1, spec.LifeShare * totalLaps);
        if (perLap * laps > 0.98) return double.PositiveInfinity;
        double t = 0, wear = 0;
        for (int i = 0; i < laps; i++)
        {
            wear += perLap * 0.5;
            double cliff = Math.Max(0, wear - TyreModel.StopThreshold) / (1 - TyreModel.StopThreshold);
            double grip = spec.Grip * (1 - 0.014 * wear - 0.06 * cliff * cliff);
            t += RaceOrderCalculator.BaseLapSeconds / grip;
            wear += perLap * 0.5;
        }
        return t;
    }
}
