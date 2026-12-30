using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

/// <summary>A complete race strategy: starting tyre and the stops, with its estimated race time.</summary>
/// <remarks><see cref="WindowFrom"/>..<see cref="WindowTo"/>: laps where the first stop costs at most
/// <see cref="StrategyPlanner.WindowSeconds"/> more than at its best lap (0 = no stop).</remarks>
public sealed record StrategyOption(string Name, TyreCompound Start, IReadOnlyList<PlannedStop> Stops, double Seconds)
{
    public int WindowFrom { get; init; }
    public int WindowTo { get; init; }

    /// <summary>Compounds in order, e.g. "M-H".</summary>
    public string Sequence => string.Join("-", new[] { Start }.Concat(Stops.Select(s => s.Compound)).Select(Letter));

    public static string Letter(TyreCompound c) => c switch
    {
        TyreCompound.Soft => "S", TyreCompound.Hard => "H", TyreCompound.Intermediate => "I", TyreCompound.Wet => "W", _ => "M",
    };
}

/// <summary>
/// Race strategy options, like the strategy screen of the F1 games: every plan of up to two stops that
/// keeps the two-dry-compound rule is timed with the race's tyre model (compound grip, wear per lap, the
/// cliff past the stop threshold) plus the time lost in the pit lane, with the stop laps searched for the
/// quickest. Tyre life comes from the team's engineer (his estimate from the practice data, see
/// <see cref="TyreWeekend"/>), and a plan only uses the sets the car still has. Before the start every
/// stint is on a set from the rack; during the race the first stint is the tyre the car is on now.
/// </summary>
public static class StrategyPlanner
{
    /// <summary>Time lost per stop: pit-lane speed limit plus the stop itself (seconds).</summary>
    public const double PitLossSeconds = 21;
    /// <summary>A stop lap is "in the window" if it costs at most this much more than the best lap.</summary>
    public const double WindowSeconds = 3;
    private static readonly TyreCompound[] Dry = TyreWeekend.Dry;
    /// <summary>Shortest stint a plan uses on a set from the rack (no one-lap stint just to tick the two-compound rule).</summary>
    public const int MinStint = 8;

    /// <summary>Laps a fresh set lasts on an average weekend (no data, no circuit).</summary>
    public static double[] DefaultLife(int totalLaps) => Dry.Select(c => TyreModel.Spec(c).LifeShare * totalLaps).ToArray();

    /// <summary>The car's engineer's estimate (the average weekend before the engine has filled it in).</summary>
    public static double[] LifeOf(RaceCarState car, int totalLaps) =>
        car.TyreLife is { Length: 3 } l && l.All(x => x > 0) ? l : DefaultLife(totalLaps);

    public static List<StrategyOption> Options(int totalLaps, int count = 4) => Options(totalLaps, 0, null, null, count);

    public static List<StrategyOption> Options(int totalLaps, double wetness, int count = 4) => Options(totalLaps, wetness, null, null, count);

    /// <summary>Pre-race options for one car: its engineer's tyre life and the sets it has left.</summary>
    public static List<StrategyOption> ForCar(RaceCarState car, int totalLaps, double wetness, int count = 4, RaceRules? rules = null) =>
        Options(totalLaps, wetness, LifeOf(car, totalLaps), car.SetsLeft, count, FuelPlan.Of(car, rules));

    /// <summary>
    /// Options for a race that starts this wet: the rain tyre first (no planned stop, the team switches to
    /// slicks when the track dries), then the dry plans with what a few laps on slicks in the wet would cost.
    /// </summary>
    public static List<StrategyOption> Options(int totalLaps, double wetness, double[]? life, int[]? sets, int count = 4, FuelPlan? fuel = null)
    {
        var dry = Plans(totalLaps, life ?? DefaultLife(totalLaps), sets, null, 0, 0, 1, count, fuel ?? FuelPlan.None);
        if (WeatherModel.WetCompoundFor(wetness) is not { } wet || dry.Count == 0) return dry;
        double best = dry[0].Seconds;
        var options = new List<StrategyOption> { new(wet == TyreCompound.Wet ? "LLUVIA" : "INTERMEDIOS", wet, Array.Empty<PlannedStop>(), best) };
        foreach (var o in dry.Take(count - 1))
            options.Add(o with { Seconds = o.Seconds + WeatherModel.GainPerLap(o.Start, wet, wetness) * Math.Min(8, totalLaps) });
        return options;
    }

    /// <summary>
    /// The race from where a car is now: stay out, or one or two more stops, its current tyre (and wear)
    /// first; quickest first. Stop laps are absolute (the car pits at the end of that lap).
    /// </summary>
    public static List<StrategyOption> FromHere(RaceCarState car, int totalLaps, int count = 3, RaceRules? rules = null)
    {
        int lapsLeft = totalLaps - Math.Max(1, car.Lap) + 1;
        if (lapsLeft < 1 || WeatherModel.IsWetTyre(car.TyreCompound)) return new();
        return Plans(lapsLeft, LifeOf(car, totalLaps), car.SetsLeft, car.TyreCompound, car.TyreWear, car.DryCompoundsUsed, Math.Max(1, car.Lap), count, FuelPlan.Of(car, rules));
    }

    /// <summary>
    /// Time an undercut wins on a rival whose tyres are this worn: the lap and a half on new tyres against
    /// his old ones before he answers, less the cold out-lap. Bigger than the gap = the undercut works.
    /// </summary>
    public static double UndercutGain(double rivalWear, TyreCompound rivalCompound = TyreCompound.Medium) =>
        1.5 * RaceOrderCalculator.BaseLapSeconds * (1 / TyreModel.WearGrip(rivalWear, rivalCompound) - 1 / TyreModel.WearGrip(0.03)) - 0.8;

    /// <summary>Laps the car's current tyre has left before the cliff, at normal pace (its engineer's estimate).</summary>
    public static double LapsToCliff(RaceCarState car, int totalLaps)
    {
        int i = TyreWeekend.Index(car.TyreCompound);
        if (i < 0) return double.PositiveInfinity;
        double perLap = TyreModel.StopThreshold / Math.Max(1, LifeOf(car, totalLaps)[i]);
        return Math.Max(0, (TyreModel.StopThreshold - car.TyreWear) / perLap);
    }

    /// <param name="laps">Laps to plan (the whole race, or the laps left).</param>
    /// <param name="current">The tyre the car runs now (null: before the start, the first set comes off the rack).</param>
    /// <param name="usedBits">Dry compounds already run (two-compound rule).</param>
    /// <param name="firstLap">Lap the plan starts on, to make the stop laps absolute.</param>
    private static List<StrategyOption> Plans(int laps, double[] life, int[]? sets, TyreCompound? current, double currentWear, int usedBits, int firstLap, int count, FuelPlan fuel)
    {
        if (!fuel.TyreChanges) return OneSet(laps, life, sets, current, currentWear, firstLap, count, fuel);
        var fresh = Dry.Select((c, i) => Prefix(c, life[i], 0, laps)).ToArray();
        double[]? now = current is { } cc && TyreWeekend.Index(cc) is var ci && ci >= 0 ? Prefix(cc, life[ci], currentWear, laps) : null;
        if (current != null && now == null) return new();
        var all = new List<StrategyOption>();
        var starts = current is { } on ? new[] { on } : Dry;
        foreach (var a in starts)
        {
            var first = now ?? fresh[TyreWeekend.Index(a)];
            // Stay out to the flag.
            if (current != null && Allowed(new[] { a }, current, sets, usedBits) && !double.IsInfinity(first[laps]))
                all.Add(new StrategyOption("SIN PARADAS", a, Array.Empty<PlannedStop>(), first[laps] + fuel.OnBoard(laps)));
            foreach (var b in Dry)
            {
                if (Allowed(new[] { a, b }, current, sets, usedBits) && Best1(a, b, first, fresh, laps, firstLap, current != null, fuel) is { } one) all.Add(one);
                if (laps < 8) continue;
                foreach (var c in Dry)
                {
                    if (a == b && b == c) continue;
                    if (Allowed(new[] { a, b, c }, current, sets, usedBits) && Best2(a, b, c, first, fresh, laps, firstLap, current != null, fuel) is { } two) all.Add(two);
                }
            }
        }
        return all.OrderBy(o => o.Seconds).DistinctBy(o => o.Sequence).Take(count).ToList();
    }

    /// <summary>The plan keeps the two-compound rule and only uses sets the car has (the tyre on the car is free).</summary>
    private static bool Allowed(TyreCompound[] seq, TyreCompound? current, int[]? sets, int usedBits)
    {
        int bits = usedBits;
        foreach (var c in seq) bits |= TyreAllocation.Bit(c);
        if (TyreAllocation.DryCount(bits) < 2) return false;
        if (sets == null) return true;
        var need = new int[3];
        for (int k = current == null ? 0 : 1; k < seq.Length; k++) need[TyreWeekend.Index(seq[k])]++;
        for (int i = 0; i < 3; i++) if (sets.Length > i && sets[i] >= 0 && need[i] > sets[i]) return false;
        return true;
    }

    /// <summary>Shortest stint: <see cref="MinStint"/>, less in a short race; the tyre already on the car can stop at once.</summary>
    private static int Min(int laps, int stints) => Math.Max(1, Math.Min(MinStint, laps / (stints * 2)));

    private static StrategyOption? Best1(TyreCompound a, TyreCompound b, double[] first, double[][] fresh, int laps, int firstLap, bool onCar, FuelPlan fuel)
    {
        int m = Min(laps, 2), lo = onCar ? 1 : m, hi = laps - m;
        var fb = fresh[TyreWeekend.Index(b)];
        double best = double.PositiveInfinity;
        int at = 0;
        var t = new double[laps];
        for (int s = 1; s < laps; s++) t[s] = double.PositiveInfinity;
        for (int s = lo; s <= hi; s++)
        {
            // (With refuelling, the car only carries the stint's fuel, and stands while the next one's goes in.)
            t[s] = first[s] + fb[laps - s] + PitLossSeconds + fuel.First(s) + fuel.Stint(laps - s);
            if (t[s] < best) { best = t[s]; at = s; }
        }
        if (double.IsInfinity(best)) return null;
        var (from, to) = Window(t, lo, hi, best);
        return new StrategyOption("1 PARADA", a, new[] { new PlannedStop(firstLap + at - 1, b) }, best)
        { WindowFrom = firstLap + from - 1, WindowTo = firstLap + to - 1 };
    }

    private static StrategyOption? Best2(TyreCompound a, TyreCompound b, TyreCompound c, double[] first, double[][] fresh, int laps, int firstLap, bool onCar, FuelPlan fuel)
    {
        int m = Min(laps, 3), lo = onCar ? 1 : m;
        var fb = fresh[TyreWeekend.Index(b)];
        var fc = fresh[TyreWeekend.Index(c)];
        double best = double.PositiveInfinity;
        int b1 = 0, b2 = 0;
        var byFirst = new double[laps];
        for (int s1 = 1; s1 < laps; s1++) byFirst[s1] = double.PositiveInfinity;
        for (int s1 = lo; s1 <= laps - 2 * m; s1++)
        {
            double bestHere = double.PositiveInfinity;
            for (int s2 = s1 + m; s2 <= laps - m; s2++)
            {
                double t = first[s1] + fb[s2 - s1] + fc[laps - s2] + 2 * PitLossSeconds + fuel.First(s1) + fuel.Stint(s2 - s1) + fuel.Stint(laps - s2);
                if (t < bestHere) bestHere = t;
                if (t < best) { best = t; b1 = s1; b2 = s2; }
            }
            byFirst[s1] = bestHere;
        }
        if (double.IsInfinity(best)) return null;
        var (from, to) = Window(byFirst, lo, laps - 2 * m, best);
        return new StrategyOption("2 PARADAS", a, new[] { new PlannedStop(firstLap + b1 - 1, b), new PlannedStop(firstLap + b2 - 1, c) }, best)
        { WindowFrom = firstLap + from - 1, WindowTo = firstLap + to - 1 };
    }

    /// <summary>
    /// One set of tyres for the whole race: the plans are how many times to stop for fuel (none without refuelling), in
    /// even stints, on each compound that lasts.
    /// </summary>
    private static List<StrategyOption> OneSet(int laps, double[] life, int[]? sets, TyreCompound? current, double currentWear, int firstLap, int count, FuelPlan fuel)
    {
        var all = new List<StrategyOption>();
        foreach (var c in current is { } on ? new[] { on } : Dry)
        {
            int i = TyreWeekend.Index(c);
            if (i < 0 || current == null && sets is { Length: 3 } && sets[i] == 0) continue;
            double tyre = Prefix(c, life[i], currentWear, laps)[laps];
            if (double.IsInfinity(tyre)) continue;
            for (int stops = 0; stops <= (fuel.Refuelling ? 2 : 0); stops++)
            {
                if (stops > 0 && laps / (stops + 1) < Math.Min(MinStint, 3)) continue;
                double best = double.PositiveInfinity;
                PlannedStop[] at = Array.Empty<PlannedStop>();
                var byFirst = new double[laps + 1];
                Array.Fill(byFirst, double.PositiveInfinity);
                for (int s = stops == 0 ? laps : 1; s <= (stops == 0 ? laps : laps - stops); s++)
                {
                    // The stints after the first stop, as even as they come.
                    double t = tyre + stops * PitLossSeconds + (stops == 0 ? fuel.OnBoard(laps) : fuel.First(s));
                    int left = laps - s, second = left / 2;
                    if (stops == 1) t += fuel.Stint(left);
                    if (stops == 2) t += fuel.Stint(left - second) + fuel.Stint(second);
                    byFirst[s] = t;
                    if (t >= best) continue;
                    best = t;
                    at = stops switch
                    {
                        0 => Array.Empty<PlannedStop>(),
                        1 => new[] { new PlannedStop(firstLap + s - 1, c) },
                        _ => new[] { new PlannedStop(firstLap + s - 1, c), new PlannedStop(firstLap + s + (left - second) - 1, c) },
                    };
                }
                if (double.IsInfinity(best)) continue;
                var (from, to) = stops == 0 ? (0, 0) : Window(byFirst, 1, laps - stops, best);
                all.Add(new StrategyOption(stops switch { 0 => "SIN PARADAS", 1 => "1 REPOSTAJE", _ => "2 REPOSTAJES" }, c, at, best)
                { WindowFrom = stops == 0 ? 0 : firstLap + from - 1, WindowTo = stops == 0 ? 0 : firstLap + to - 1 });
            }
        }
        // Different compounds first, then the other numbers of stops.
        return all.OrderBy(o => o.Seconds).DistinctBy(o => o.Sequence).Take(count).ToList();
    }

    private static (int From, int To) Window(double[] t, int lo, int hi, double best)
    {
        int from = hi, to = lo;
        for (int s = lo; s <= hi; s++)
            if (t[s] <= best + WindowSeconds) { from = Math.Min(from, s); to = Math.Max(to, s); }
        return (from, to);
    }

    /// <summary>What the fuel costs a plan: the weight of each stint and, with refuelling, the seconds it takes to go in.</summary>
    public sealed record FuelPlan(bool Refuelling, bool TyreChanges, double PerLap)
    {
        public static readonly FuelPlan None = new(false, true, 0);

        public static FuelPlan Of(RaceCarState car, RaceRules? rules) => rules is null or { Refuelling: false, TyreChanges: true } ? None
            : new(rules.Refuelling, rules.TyreChanges, car.FuelPerLap * car.FuelEfficiency);

        /// <summary>Seconds a tyre change takes anyway: only what the fuel takes on top counts.</summary>
        private const double StopSeconds = 2.4;
        private double Weight(double laps) => RaceOrderCalculator.BaseLapSeconds * FuelModel.WeightLoss * PerLap * laps * (laps / 2 + FuelModel.StintMargin(FuelLoad.Normal));

        /// <summary>The first stint, with the fuel for it on board.</summary>
        public double First(int laps) => Refuelling ? Weight(laps) : 0;
        /// <summary>A stint after a stop: its weight and the time to take it on.</summary>
        public double Stint(int laps) => !Refuelling ? 0 : Weight(laps) + Math.Max(0, FuelModel.RefuelSeconds(PerLap * laps) - StopSeconds);
        /// <summary>To the flag without stopping.</summary>
        public double OnBoard(int laps) => Refuelling ? Weight(laps) : 0;
    }

    /// <summary>Time for the first n laps (n = 0..laps) of a stint from this wear (infinite once the tyre would be destroyed).</summary>
    private static double[] Prefix(TyreCompound compound, double life, double startWear, int laps)
    {
        var spec = TyreModel.Spec(compound);
        double perLap = TyreModel.StopThreshold / Math.Max(1, life);
        var t = new double[laps + 1];
        double wear = startWear;
        for (int i = 1; i <= laps; i++)
        {
            double rate = perLap * (wear > TyreModel.StopThreshold ? TyreModel.CliffWear : 1);
            double mid = wear + rate * 0.5;
            wear += rate;
            t[i] = wear > 0.98 || double.IsInfinity(t[i - 1]) ? double.PositiveInfinity
                : t[i - 1] + RaceOrderCalculator.BaseLapSeconds / (spec.Grip * TyreModel.WearGrip(mid, compound));
        }
        return t;
    }

    /// <summary>Time for a stint of <paramref name="laps"/> laps on a fresh set on an average weekend (infinite if the tyre would be destroyed).</summary>
    public static double Stint(TyreCompound compound, int laps, int totalLaps) =>
        Prefix(compound, TyreModel.Spec(compound).LifeShare * totalLaps, 0, laps)[laps];
}
