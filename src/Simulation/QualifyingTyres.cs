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
