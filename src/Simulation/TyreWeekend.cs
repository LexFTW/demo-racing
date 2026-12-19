using System;
using System.Collections.Generic;

namespace DemoRacing.Simulation;

/// <summary>
/// The weekend's tyre picture, shared by practice, qualifying and the race:
/// <list type="bullet">
/// <item>the truth: how hard this circuit and this weekend's conditions are on each dry compound (the
/// circuit's energy plus a weekend swing of up to ±20 % per compound that nobody knows beforehand);</item>
/// <item>the track: rubber laid by every lap (a green track grains the tyres, a rubbered one is kind to
/// them; rain washes it away) and the asphalt temperature (hot asphalt heats and wears the tyres);</item>
/// <item>what each team has learnt: laps run on each compound in practice. With no data the engineer
/// only knows the circuit's reputation; after <see cref="LapsForFullData"/> laps he knows the truth.</item>
/// </list>
/// The engine changes it as the sessions run; the caller keeps the same instance for the whole weekend.
/// </summary>
public sealed class TyreWeekend
{
    public static readonly TyreCompound[] Dry = { TyreCompound.Soft, TyreCompound.Medium, TyreCompound.Hard };
    /// <summary>Practice laps on a compound for the engineer to know exactly how it degrades.</summary>
    public const double LapsForFullData = 10;
    /// <summary>Asphalt temperature (°C) at which the circuit's reputation is measured.</summary>
    public const double ReferenceTrackTemp = 35;
    /// <summary>Largest weekend swing of a compound's wear (share).</summary>
    public const double WeekendSwing = 0.20;

    private readonly double[] _swing = new double[3];
    private readonly Dictionary<string, double[]> _laps = new();

    public uint Seed { get; }
    /// <summary>The circuit's wear on every compound (1 = average; Silverstone ~1.3, Monaco ~0.65).</summary>
    public double CircuitWear { get; }
    /// <summary>Rubber on the racing line (0 green .. 1 fully rubbered in).</summary>
    public double Rubber { get; set; }

    public TyreWeekend(uint seed, double tyreEnergy, double rubber = 0)
    {
        Seed = seed;
        CircuitWear = Math.Clamp(1 + 0.035 * tyreEnergy, 0.6, 1.4);
        Rubber = rubber;
        for (int i = 0; i < 3; i++) _swing[i] = (Hash(seed, 101 + i) * 2 - 1) * WeekendSwing;
    }

    public static int Index(TyreCompound c) => c switch { TyreCompound.Soft => 0, TyreCompound.Medium => 1, TyreCompound.Hard => 2, _ => -1 };

    /// <summary>Wear multiplier on a green track (graining) down to a rubbered one.</summary>
    public double RubberWear => 1.15 - 0.30 * Rubber;

    /// <summary>Hot asphalt wears the tyres more, a cool one less.</summary>
    public static double TemperatureWear(double trackTemp) => Math.Clamp(1 + 0.012 * (trackTemp - ReferenceTrackTemp), 0.8, 1.3);

    /// <summary>How much faster than the reference this compound wears right now (the truth).</summary>
    public double WearFactor(TyreCompound c, double trackTemp)
    {
        int i = Index(c);
        double weekend = i < 0 ? 1 : 1 + _swing[i];
        return CircuitWear * weekend * RubberWear * TemperatureWear(trackTemp);
    }

    /// <summary>A car covered <paramref name="laps"/> of a lap: rubber on the line, practice data for its team.</summary>
    public void Drive(string teamId, TyreCompound compound, double laps, bool practice)
    {
        Rubber += (1 - Rubber) * 0.0025 * laps;
        int i = Index(compound);
        if (!practice || i < 0) return;
        if (!_laps.TryGetValue(teamId, out var l)) _laps[teamId] = l = new double[3];
        l[i] += laps;
    }

    /// <summary>Rain washes the rubber off (half of it in about ten minutes of a soaked track).</summary>
    public void Wash(double dt, double wetness)
    {
        if (wetness > 0.15) Rubber *= Math.Exp(-dt * wetness / 900);
    }

    /// <summary>The team's data on a compound: 0 (only the circuit's reputation) .. 1 (knows it exactly).</summary>
    public double Data(string teamId, TyreCompound c)
    {
        int i = Index(c);
        if (i < 0) return 1;
        return _laps.TryGetValue(teamId, out var l) ? Math.Min(1, l[i] / LapsForFullData) : 0;
    }

    /// <summary>Gives a team data as if it had run in practice (a weekend nobody watched).</summary>
    public void GiveData(string teamId, double laps)
    {
        if (!_laps.TryGetValue(teamId, out var l)) _laps[teamId] = l = new double[3];
        for (int i = 0; i < 3; i++) l[i] = Math.Max(l[i], laps);
    }

    /// <summary>
    /// Laps a fresh set lasts at normal pace before the cliff, as the team's engineer estimates it now, and
    /// how unsure he is (± laps). Without data he assumes an average weekend; with data he sees the truth.
    /// </summary>
    public (double Laps, double Spread) Estimate(string teamId, TyreCompound c, int totalLaps, double trackTemp)
    {
        double baseLife = TyreModel.Spec(c).LifeShare * totalLaps;
        int i = Index(c);
        if (i < 0) return (baseLife, 0);
        double conditions = CircuitWear * RubberWear * TemperatureWear(trackTemp);
        double truth = baseLife / (conditions * (1 + _swing[i]));
        double guess = baseLife / conditions;
        double k = Data(teamId, c);
        double laps = guess + (truth - guess) * k;
        double spread = baseLife / conditions * (0.03 + (WeekendSwing + 0.02) * (1 - k));
        return (laps, spread);
    }

    private static double Hash(uint seed, int salt)
    {
        unchecked
        {
            uint h = seed * 2654435761u ^ (uint)salt * 40503u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }
    }
}
