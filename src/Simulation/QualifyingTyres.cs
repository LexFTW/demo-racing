using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Simulation;

/// <summary>One set of tyres of the weekend allocation: new until it has done a run, then used (worn, heat-cycled).</summary>
public sealed class TyreSet
{
    public TyreSet(TyreCompound compound, double wear = 0, int heatCycles = 0)
    {
        Compound = compound;
        Wear = wear;
        HeatCycles = heatCycles;
    }

    public TyreCompound Compound { get; }
    public double Wear { get; set; }
    public int HeatCycles { get; set; }
    public bool IsNew => HeatCycles == 0;
    public TyreSet Clone() => new(Compound, Wear, HeatCycles);
}

/// <summary>How the driver prepares the tyres on the out-lap before a qualifying lap.</summary>
public enum OutLapPrep { Gentle, Normal, Aggressive }

/// <summary>
/// Qualifying tyre rules of the game: the sets each car has for the session (a few new softs, softs already
/// used in practice, a medium and a hard), which set a team picks for a run, and how the out-lap preparation
/// and the circuit's tyre energy decide the temperature the tyres reach.
/// </summary>
public static class QualifyingTyres
{
    /// <summary>Sets each car starts qualifying with (what is left after practice).</summary>
    public static List<TyreSet> Allocation() => new()
    {
        new(TyreCompound.Soft), new(TyreCompound.Soft), new(TyreCompound.Soft), new(TyreCompound.Soft),
        new(TyreCompound.Soft, 0.10, 1), new(TyreCompound.Soft, 0.16, 1),
        new(TyreCompound.Medium), new(TyreCompound.Medium, 0.12, 1),
        new(TyreCompound.Hard),
        // Rain tyres: unused unless it rains.
        new(TyreCompound.Intermediate), new(TyreCompound.Intermediate), new(TyreCompound.Intermediate), new(TyreCompound.Intermediate),
        new(TyreCompound.Wet), new(TyreCompound.Wet), new(TyreCompound.Wet),
    };

    /// <summary>Peak grip lost per heat cycle (a used set never comes back to its first-run grip).</summary>
    public const double HeatCycleGripLoss = 0.0035;

    /// <summary>Tyres change temperature more slowly in qualifying (one lap at a time, so preparation matters).</summary>
    public const double RelaxScale = 2.0;

    /// <summary>Extra heat target (°C over the window centre) on a flying lap, on top of pushing.</summary>
    public const double FlyingBias = 2;

    /// <summary>Out-lap temperature target (°C from the window centre) for each preparation.</summary>
    public static double OutLapBias(OutLapPrep prep) => prep switch
    {
        OutLapPrep.Gentle => -24,
        OutLapPrep.Aggressive => 6,
        _ => -10,
    };

    public static string Name(OutLapPrep prep) => prep switch
    {
        OutLapPrep.Gentle => "SUAVE",
        OutLapPrep.Aggressive => "AGRESIVA",
        _ => "NORMAL",
    };

    /// <summary>The set a team takes for a run: a new one if asked and there is one left, else the least worn used one.</summary>
    public static TyreSet? Pick(List<TyreSet> sets, TyreCompound compound, bool preferNew)
    {
        var mine = sets.Where(s => s.Compound == compound).ToList();
        if (mine.Count == 0) return null;
        if (preferNew && mine.FirstOrDefault(s => s.IsNew) is { } fresh) return fresh;
        return mine.Where(s => !s.IsNew).OrderBy(s => s.Wear).FirstOrDefault() ?? mine.First(s => s.IsNew);
    }

    public static int NewCount(IEnumerable<TyreSet> sets, TyreCompound compound) => sets.Count(s => s.Compound == compound && s.IsNew);

    public static TyreSet? BestUsed(IEnumerable<TyreSet> sets, TyreCompound compound) =>
        sets.Where(s => s.Compound == compound && !s.IsNew).OrderBy(s => s.Wear).FirstOrDefault();

    /// <summary>Fits a set: its wear and heat cycles come with it.</summary>
    public static void Fit(RaceCarState car, TyreSet set, double tempOffset)
    {
        TyreModel.Fit(car, set.Compound, tempOffset);
        car.TyreWear = set.Wear;
        car.TyreHeatCycles = set.HeatCycles;
    }
}

/// <summary>
/// The weekend's tyres (as in Motorsport Manager): before the Grand Prix each team splits a fixed number of
/// dry sets between soft, medium and hard; the rain sets come on top. Practice, qualifying and the race all
/// draw on the same sets, which keep their wear and heat cycles from one session to the next.
/// </summary>
public static class TyreAllocation
{
    public const int DrySets = 10;
    public const int Intermediates = 4;
    public const int FullWets = 3;
    /// <summary>Time penalty for a dry race without using two different dry compounds.</summary>
    public const double TwoCompoundPenalty = 20;

    /// <summary>The engineer's split for a circuit: softs where tyres are hard to work, hards where they overheat.</summary>
    public static (int Soft, int Medium, int Hard) Recommended(double tyreEnergy) =>
        tyreEnergy >= 5 ? (4, 3, 3) : tyreEnergy <= -4 ? (6, 3, 1) : (5, 3, 2);

    /// <summary>A computer-run team's split: the engineer's, now and then one set moved for its own reasons.</summary>
    public static (int Soft, int Medium, int Hard) ForAi(string teamId, double tyreEnergy)
    {
        var (s, m, h) = Recommended(tyreEnergy);
        uint hash = 2166136261u;
        foreach (char c in teamId) hash = (hash ^ c) * 16777619u;
        return (hash % 5) switch
        {
            0 when h > 1 => (s + 1, m, h - 1),
            1 when s > 3 => (s - 1, m, h + 1),
            2 when m > 1 => (s + 1, m - 1, h),
            _ => (s, m, h),
        };
    }

    public static bool Valid(int soft, int medium, int hard) => soft >= 0 && medium >= 0 && hard >= 0 && soft + medium + hard == DrySets;

    /// <summary>New sets for the weekend: the dry split plus the rain tyres.</summary>
    public static List<TyreSet> Build(int soft, int medium, int hard)
    {
        var sets = new List<TyreSet>();
        for (int i = 0; i < soft; i++) sets.Add(new TyreSet(TyreCompound.Soft));
        for (int i = 0; i < medium; i++) sets.Add(new TyreSet(TyreCompound.Medium));
        for (int i = 0; i < hard; i++) sets.Add(new TyreSet(TyreCompound.Hard));
        for (int i = 0; i < Intermediates; i++) sets.Add(new TyreSet(TyreCompound.Intermediate));
        for (int i = 0; i < FullWets; i++) sets.Add(new TyreSet(TyreCompound.Wet));
        return sets;
    }

    public static List<TyreSet> Build((int Soft, int Medium, int Hard) split) => Build(split.Soft, split.Medium, split.Hard);

    /// <summary>
    /// A race simulated without its practice and qualifying (computer-run league races): the sets as they
    /// would come out of them, a medium and a hard run in, two softs used in qualifying.
    /// </summary>
    public static List<TyreSet> AfterQualifying((int Soft, int Medium, int Hard) split)
    {
        var sets = Build(split);
        void Use(TyreCompound c, double wear, int count)
        {
            foreach (var s in sets.Where(x => x.Compound == c && x.IsNew).Take(count)) { s.Wear = wear; s.HeatCycles = 1; }
        }
        Use(TyreCompound.Medium, 0.12, 1);
        Use(TyreCompound.Hard, 0.08, 1);
        Use(TyreCompound.Soft, 0.14, 2);
        return sets;
    }

    /// <summary>Dry compounds as bits (used for the two-compound rule).</summary>
    public static int Bit(TyreCompound c) => c switch { TyreCompound.Soft => 1, TyreCompound.Medium => 2, TyreCompound.Hard => 4, _ => 0 };

    public static int DryCount(int bits) => (bits & 1) + ((bits >> 1) & 1) + ((bits >> 2) & 1);

    /// <summary>The compound to fit when the asked one has no set left: the dry (or wet) one with the most life.</summary>
    public static TyreSet? PickOrSubstitute(List<TyreSet> sets, TyreCompound compound, bool preferNew)
    {
        if (QualifyingTyres.Pick(sets, compound, preferNew) is { } set) return set;
        bool wet = compound is TyreCompound.Intermediate or TyreCompound.Wet;
        return sets.Where(s => (s.Compound is TyreCompound.Intermediate or TyreCompound.Wet) == wet)
            .OrderBy(s => s.Wear + (s.IsNew ? 0 : 0.05)).FirstOrDefault();
    }
}
