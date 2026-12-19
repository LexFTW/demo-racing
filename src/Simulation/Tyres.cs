using DemoRacing.Domain;
using System;

namespace DemoRacing.Simulation;

/// <summary>Per-compound behaviour. Tyre life is expressed as a share of the race distance, so every race
/// length asks for at least one stop and the strategy question (which compounds, when) stays the same.</summary>
/// <param name="Grip">Pace multiplier when fresh and in the window.</param>
/// <param name="WindowCentre">Ideal operating temperature (°C).</param>
/// <param name="LifeShare">Share of the race a compound lasts at normal pace before reaching the stop threshold.</param>
public sealed record TyreSpec(TyreCompound Compound, double Grip, double WindowCentre, double LifeShare)
{
    /// <summary>± °C around <see cref="WindowCentre"/> where the tyre gives full grip.</summary>
    public const double WindowHalfWidth = 12;
    public double WindowLow => WindowCentre - WindowHalfWidth;
    public double WindowHigh => WindowCentre + WindowHalfWidth;
}

/// <summary>
/// Tyre temperature and wear, and the grip they leave. Deliberately simple (a manager game, not a tyre
/// physics model): temperature relaxes towards a target set by driving mode, dirty air and caution periods;
/// wear accumulates with pace, overheating and the driver's tyre management.
/// </summary>
public static class TyreModel
{
    /// <summary>Wear at which a stop is due (grip then starts falling off a cliff).</summary>
    public const double StopThreshold = 0.72;
    /// <summary>Temperature of a fresh set leaving the pits / sitting on the grid (cold: slower out-lap).</summary>
    public const double ColdOffset = -26;
    public const double GridOffset = -14;
    private const double RelaxSeconds = 22;

    public static TyreSpec Spec(TyreCompound compound) => compound switch
    {
        TyreCompound.Soft => new(compound, 1.006, 100, 0.28),
        TyreCompound.Hard => new(compound, 0.990, 88, 0.80),
        // Rain tyres: their window sits low (water cools them); grip in the wet comes from WeatherModel.
        TyreCompound.Intermediate => new(compound, 1.000, 70, 0.75),
        TyreCompound.Wet => new(compound, 1.000, 58, 0.90),
        _ => new(TyreCompound.Medium, 1.000, 94, 0.48),
    };

    public static void Fit(RaceCarState car, TyreCompound compound, double tempOffset)
    {
        car.TyreCompound = compound;
        car.TyreWear = 0;
        car.TyreAge = 0;
        car.TyreTemp = Spec(compound).WindowCentre + tempOffset;
        car.TyreHeatCycles = 0;
        if (WeatherModel.IsWetTyre(compound)) car.UsedWetTyres = true;
    }

    /// <summary>Advances temperature and wear by <paramref name="dt"/> simulated seconds.</summary>
    /// <param name="dirtyAir">0..1: how deep in another car's wake (overheats the tyres).</param>
    /// <param name="paceShare">Fraction of a lap covered this tick at reference pace (wear follows distance).</param>
    /// <param name="wetness">Water on the track (cools every tyre; rain tyres overheat when it dries).</param>
    /// <param name="wearFactor">The weekend's wear on this compound (circuit, rubber, asphalt; see <see cref="TyreWeekend"/>).</param>
    /// <param name="trackTemp">Asphalt temperature (°C): hot asphalt heats the tyres.</param>
    public static void Update(RaceCarState car, double dt, DriverMode mode, double dirtyAir, bool caution, double paceShare, int totalLaps, int tyreManagement, double relaxScale = 1, double wetness = 0,
        double wearFactor = 1, double trackTemp = TyreWeekend.ReferenceTrackTemp)
    {
        var spec = Spec(car.TyreCompound);
        double target = spec.WindowCentre
            + (trackTemp - TyreWeekend.ReferenceTrackTemp) * 0.35
            + mode switch { DriverMode.Push => 12, DriverMode.Conserve => -9, _ => 0 }
            + dirtyAir * 13
            + (caution ? -16 : 0)
            + car.TyreHeatBias
            + WeatherModel.TemperatureOffset(car.TyreCompound, wetness);
        car.TyreTemp += (target - car.TyreTemp) * (1 - Math.Exp(-dt / (RelaxSeconds * relaxScale)));

        double overheat = Math.Max(0, car.TyreTemp - spec.WindowHigh);
        // Pushing on cold tyres tears the surface (graining); past the cliff the rubber goes quickly.
        double cold = mode == DriverMode.Push && !caution ? Math.Max(0, spec.WindowLow - car.TyreTemp) : 0;
        double pastCliff = car.TyreWear > StopThreshold ? CliffWear : 1;
        double modeWear = mode switch { DriverMode.Push => 1.55, DriverMode.Conserve => 0.62, _ => 1.0 };
        double management = 1.22 - 0.44 * tyreManagement / 100.0;
        double perLap = StopThreshold / Math.Max(1, spec.LifeShare * totalLaps);
        double cautionWear = caution ? 0.35 : 1;
        double weather = WeatherModel.WearFactor(car.TyreCompound, wetness);
        car.TyreWear = Math.Min(1, car.TyreWear + perLap * paceShare * modeWear * management * cautionWear * weather * (1 + overheat * 0.04) * (1 + cold * 0.025) * pastCliff * wearFactor * Teams.TraitsOf(car.CarId).TyreWear);
        car.TyreAge += paceShare;
    }

    /// <summary>Pace multiplier from compound, temperature window, wear (with a cliff past the stop threshold)
    /// and the water on the track.</summary>
    public static double Grip(RaceCarState car, double wetness = 0)
    {
        var spec = Spec(car.TyreCompound);
        double outside = Math.Max(0, Math.Max(spec.WindowLow - car.TyreTemp, car.TyreTemp - spec.WindowHigh));
        double temperature = 1 - Math.Min(0.06, 0.00018 * outside * outside);
        double wear = WearGrip(car.TyreWear, car.TyreCompound);
        double cycles = 1 - QualifyingTyres.HeatCycleGripLoss * Math.Min(car.TyreHeatCycles, 4);
        return spec.Grip * temperature * wear * cycles * WeatherModel.Grip(car.TyreCompound, wetness);
    }

    /// <summary>Wear past the stop threshold goes this much faster (the tyre is finished).</summary>
    public const double CliffWear = 1.6;

    /// <summary>
    /// Grip left at this wear: a steady fade (see <see cref="Fade"/>; it is what makes an undercut work),
    /// then the cliff past <see cref="StopThreshold"/> (about 4 % slower
    /// halfway down it, 12 % at the canvas).
    /// </summary>
    public static double WearGrip(double wear, TyreCompound compound = TyreCompound.Medium)
    {
        double cliff = Math.Max(0, wear - StopThreshold) / (1 - StopThreshold);
        return 1 - Fade(compound) * wear - 0.12 * cliff * Math.Sqrt(cliff);
    }

    /// <summary>
    /// Pace a compound loses over its life before the cliff (share at full wear): the soft fades fast, the
    /// hard is consistent (slower when new, but it keeps its lap times stint-long).
    /// </summary>
    public static double Fade(TyreCompound c) => c switch
    {
        TyreCompound.Soft => 0.065,
        TyreCompound.Hard => 0.025,
        _ => 0.045,
    };

    /// <summary>Is the tyre over the cliff (losing seconds a lap)?</summary>
    public static bool OverCliff(RaceCarState car) => !WeatherModel.IsWetTyre(car.TyreCompound) && car.TyreWear > StopThreshold + 0.03;

    /// <summary>Temperature state for the HUD: -1 cold, 0 in the window, 1 overheating.</summary>
    public static int Window(RaceCarState car)
    {
        var spec = Spec(car.TyreCompound);
        return car.TyreTemp < spec.WindowLow ? -1 : car.TyreTemp > spec.WindowHigh ? 1 : 0;
    }

    /// <summary>Compound for the remaining laps: soft for a short sprint, hard for a long stint.</summary>
    /// <param name="wetness">Water on the track: the rain tyre it asks for wins over the dry choice.</param>
    public static TyreCompound ChooseFor(int lapsRemaining, int totalLaps, double wetness)
    {
        return WeatherModel.WetCompoundFor(wetness) ?? ChooseFor(lapsRemaining, totalLaps);
    }

    public static TyreCompound ChooseFor(int lapsRemaining, int totalLaps)
    {
        double share = (double)lapsRemaining / Math.Max(1, totalLaps);
        return share <= Spec(TyreCompound.Soft).LifeShare * 0.85 ? TyreCompound.Soft
            : share <= Spec(TyreCompound.Medium).LifeShare * 0.85 ? TyreCompound.Medium
            : TyreCompound.Hard;
    }
}
