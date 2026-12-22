using System;

namespace DemoRacing.Simulation;

/// <summary>How much fuel a car starts the race with (no refuelling, as in modern F1).</summary>
public enum FuelLoad { Short, Normal, Safe }

/// <summary>
/// Race fuel. There is no refuelling: the car starts with the load the team chose and burns it lap by lap.
/// A heavy car is slower (about three hundredths a lap per kilo, against the average load of the race, so
/// the race's lap times stay where they were) and works its tyres a little harder. It burns more attacking
/// and less looking after the car or behind a safety car; "save fuel" (lift and coast) burns less still at
/// the price of some tenths a lap. Starting short is quicker but needs saving; a car that runs dry stops.
/// The supplier changes the consumption (<see cref="RaceCarState.FuelEfficiency"/>).
/// Practice and qualifying run with little fuel: none of this applies there.
/// </summary>
public static class FuelModel
{
    /// <summary>Lap time lost per kilo on board (fraction of the lap: 100 kg ≈ 3 % ≈ 2.8 s).</summary>
    public const double WeightLoss = 0.0003;
    /// <summary>Tyre wear added per kilo above the race's average load.</summary>
    public const double WeightWear = 0.0012;
    /// <summary>Pace kept while saving fuel (lifting before the braking points).</summary>
    public const double SavePace = 0.993;
    /// <summary>The kilos a car keeps for the in-lap and the stewards' sample.</summary>
    public const double Reserve = 1.0;

    /// <summary>Kilos a lap at normal pace, from the circuit's average speed: about 1.2 at Monaco, 1.8 at the fastest.</summary>
    public static double PerLap(double averageKmh) => 1.15 + 0.65 * Math.Clamp((averageKmh - 160) / 110, 0, 1);

    /// <summary>What the whole race needs at normal pace, with the reserve.</summary>
    public static double Need(double perLap, int laps) => perLap * laps + Reserve;

    /// <summary>The load for a choice: short needs some saving, normal a little margin, safe plenty.</summary>
    public static double LoadFor(FuelLoad load, double perLap, int laps) => Need(perLap, laps) * load switch
    {
        FuelLoad.Short => 0.96,
        FuelLoad.Safe => 1.05,
        _ => 1.015,
    };

    public static string Name(FuelLoad l) => l switch { FuelLoad.Short => "Justa", FuelLoad.Safe => "Con margen", _ => "Normal" };

    public static string Describe(FuelLoad l) => l switch
    {
        FuelLoad.Short => "Más ligero al principio, pero habrá que ahorrar unas vueltas",
        FuelLoad.Safe => "Sin preocupaciones, a cambio de algo de peso",
        _ => "Un poco de margen: lo justo para atacar cuando toque",
    };

    /// <summary>How much more or less a car burns in each situation.</summary>
    public static double BurnFactor(DriverMode mode, EnergyMode energy, bool save, bool caution)
    {
        if (caution) return 0.55;
        double f = mode switch { DriverMode.Push => 1.07, DriverMode.Conserve => 0.95, _ => 1.0 };
        if (energy == EnergyMode.Boost) f *= 1.02;
        if (save) f *= 0.88;
        return f;
    }

    /// <summary>The pace a car has for the fuel it carries (1 at the race's average load).</summary>
    public static double PaceFactor(RaceCarState car) =>
        car.FuelPerLap <= 0 ? 1 : (1 - WeightLoss * (car.Fuel - car.FuelReference)) * (car.FuelSave ? SavePace : 1);

    /// <summary>Tyre wear for the fuel on board.</summary>
    public static double WearFactor(RaceCarState car) =>
        car.FuelPerLap <= 0 ? 1 : Math.Max(0.85, 1 + WeightWear * (car.Fuel - car.FuelReference));

    /// <summary>Burns the fuel of <paramref name="laps"/> laps (a fraction for a tick).</summary>
    public static void Burn(RaceCarState car, double laps, bool caution)
    {
        if (car.FuelPerLap <= 0) return;
        car.Fuel = Math.Max(0, car.Fuel - car.FuelPerLap * car.FuelEfficiency * laps * BurnFactor(car.Mode, car.Energy, car.FuelSave, caution));
    }

    /// <summary>Kilos left at the flag at normal pace (negative: it will run dry without saving).</summary>
    public static double Margin(RaceCarState car, int lapsRemaining) =>
        car.Fuel - Reserve - car.FuelPerLap * car.FuelEfficiency * Math.Max(0, lapsRemaining - 1 + (1 - car.Progress));

    /// <summary>The margin in laps (for the screen).</summary>
    public static double MarginLaps(RaceCarState car, int lapsRemaining) =>
        car.FuelPerLap <= 0 ? 0 : Margin(car, lapsRemaining) / (car.FuelPerLap * car.FuelEfficiency);

    /// <summary>Should the driver save? When the fuel won't reach the flag at normal pace (with a little slack).</summary>
    public static bool SaveNeeded(RaceCarState car, int lapsRemaining) =>
        car.FuelPerLap > 0 && Margin(car, lapsRemaining) < 0.25 * car.FuelPerLap;
}
