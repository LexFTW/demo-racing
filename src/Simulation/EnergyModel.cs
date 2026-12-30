using System;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

/// <summary>How the driver uses the battery (2026 power units: ~50% of the power is electric).</summary>
public enum EnergyMode { Harvest, Balanced, Boost }

/// <summary>
/// Battery and deployment, 2026 style. The battery charges under braking and in corners and is spent on the
/// straights. <see cref="EnergyMode.Balanced"/> is energy-neutral over a lap; <see cref="EnergyMode.Boost"/>
/// is faster on the straights but empties the battery in a few laps; <see cref="EnergyMode.Harvest"/> is
/// slower on the straights but refills it. An empty battery costs a lot of straight-line speed.
/// Overtake Mode (replaces DRS): within 1 s of the car ahead at a zone's detection point, the car gets an
/// extra deployment for that straight. As in the 2026 rules it is an extra allowance on top of the normal one:
/// it doesn't come out of the battery, so attacking doesn't leave the car without energy for the next laps,
/// and it works even with the battery flat.
/// Other regulations (<see cref="RaceRules"/>): the KERS is a small battery that fills up every lap and gives a few
/// seconds of extra power, spread by the driver (Balanced), kept (Harvest) or spent at once (Boost); without a hybrid
/// there is nothing to manage; and the DRS gives more than Overtake Mode, but not on a wet track.
/// </summary>
public static class EnergyModel
{
    /// <summary>refKmh / top speed above which the car is on a straight (deploying).</summary>
    public const double StraightRatio = 0.8;
    /// <summary>Below this the car is braking / cornering (harvesting).</summary>
    public const double CornerRatio = 0.7;

    /// <summary>Battery used per lap on the straights, by mode (fraction of a full battery).</summary>
    public static double DeployPerLap(EnergyMode m) => m switch
    {
        EnergyMode.Harvest => 0.10,
        EnergyMode.Boost => 0.46,
        _ => 0.25,
    };

    /// <summary>Battery recovered per lap braking / cornering, by mode.</summary>
    public static double HarvestPerLap(EnergyMode m) => m switch
    {
        EnergyMode.Harvest => 0.34,
        EnergyMode.Boost => 0.21,
        _ => 0.25,
    };

    /// <summary>Net battery change per lap (Balanced = 0, Boost about -25%, Harvest about +24%).</summary>
    public static double NetPerLap(EnergyMode m) => HarvestPerLap(m) - DeployPerLap(m);

    /// <summary>Pace on the straights by mode (Balanced = reference).</summary>
    public static double StraightPace(EnergyMode m) => m switch
    {
        EnergyMode.Harvest => 0.990,
        EnergyMode.Boost => 1.009,
        _ => 1.0,
    };

    /// <summary>Straight-line pace with a flat battery: only the combustion engine.</summary>
    public const double EmptyPace = 0.982;
    /// <summary>Overtake Mode: extra pace on the zone's straight (its own energy allowance, not the battery).</summary>
    public const double OvertakeGain = 0.025;
    /// <summary>DRS: extra pace with the rear wing open.</summary>
    public const double DrsGain = 0.032;
    /// <summary>Water on the track from which race control disables the DRS.</summary>
    public const double DrsMaxWetness = 0.2;
    /// <summary>The KERS: extra pace while it pushes, and the seconds a full charge lasts.</summary>
    public const double KersGain = 0.045, KersSeconds = 6.7;
    /// <summary>Gap (s) to the car ahead at the detection point that earns Overtake Mode.</summary>
    public const double OvertakeGap = 1.0;
    /// <summary>Battery at the start of the race.</summary>
    public const double StartBattery = 0.8;

    /// <summary>Seconds per lap on the straights and in the corners, from a circuit's speed profile.</summary>
    public static (double Straight, double Corner) PhaseSeconds(double[] speedKmh, double lapSeconds)
    {
        if (speedKmh.Length == 0) return (lapSeconds * 0.4, lapSeconds * 0.4);
        double max = 0;
        foreach (var v in speedKmh) max = Math.Max(max, v);
        double total = 0, straight = 0, corner = 0;
        foreach (var v in speedKmh)
        {
            double w = 1 / Math.Max(30, v), r = v / max;
            total += w;
            if (r >= StraightRatio) straight += w;
            else if (r < CornerRatio) corner += w;
        }
        return (lapSeconds * straight / total, lapSeconds * corner / total);
    }

    /// <summary>
    /// Updates the battery for one tick and returns the pace multiplier from the power unit.
    /// </summary>
    /// <param name="straightSeconds">Seconds per lap spent on the straights at this circuit.</param>
    /// <param name="cornerSeconds">Seconds per lap spent braking / cornering.</param>
    public static double Update(RaceCarState car, double dt, double speedRatio, bool caution, double straightSeconds, double cornerSeconds, RaceRules? rules = null)
    {
        rules ??= RaceRules.Default;
        double aid = speedRatio >= StraightRatio && car.OvertakeActive ? 1 + (rules.Overtake == OvertakeAid.Drs ? DrsGain : OvertakeGain) : 1;
        if (rules.Hybrid == HybridKind.None) return aid;
        if (rules.Hybrid == HybridKind.Kers) return aid * Kers(car, dt, speedRatio, caution, straightSeconds, cornerSeconds);
        var mode = caution ? EnergyMode.Harvest : car.Energy;
        double factor = 1;
        if (speedRatio >= StraightRatio)
        {
            double use = DeployPerLap(mode) / Math.Max(1, straightSeconds);
            if (car.Battery > 0.001)
            {
                factor = StraightPace(mode);
                car.Battery = Math.Max(0, car.Battery - use * dt);
            }
            else factor = EmptyPace;
            // Overtake Mode's extra deployment comes on top, from its own allowance.
            factor *= aid;
        }
        else if (speedRatio < CornerRatio)
        {
            car.Battery = Math.Min(1, car.Battery + HarvestPerLap(mode) / Math.Max(1, cornerSeconds) * dt);
        }
        return factor;
    }

    /// <summary>The KERS for one tick: it fills up braking, once a lap, and pushes on the straights as the driver was told.</summary>
    private static double Kers(RaceCarState car, double dt, double speedRatio, bool caution, double straightSeconds, double cornerSeconds)
    {
        if (speedRatio < CornerRatio)
        {
            car.Battery = Math.Min(1, car.Battery + dt / Math.Max(1, cornerSeconds) * 1.05);
            return 1;
        }
        if (speedRatio < StraightRatio || caution || car.Energy == EnergyMode.Harvest || car.Battery <= 0.001) return 1;
        // Spread over the lap's straights, or all it has at once.
        double seconds = car.Energy == EnergyMode.Boost ? KersSeconds : Math.Max(KersSeconds, straightSeconds);
        car.Battery = Math.Max(0, car.Battery - dt / seconds);
        return 1 + KersGain * KersSeconds / seconds;
    }

    /// <summary>The name of an energy order under these rules.</summary>
    public static string Name(EnergyMode m, RaceRules rules) => rules.Hybrid != HybridKind.Kers ? Name(m) : m switch
    {
        EnergyMode.Harvest => "GUARDAR", EnergyMode.Boost => "¡KERS!", _ => "REPARTIR",
    };

    public static string Name(EnergyMode m) => m switch
    {
        EnergyMode.Harvest => "RECARGAR", EnergyMode.Boost => "BOOST", _ => "EQUILIBRADO",
    };
}
