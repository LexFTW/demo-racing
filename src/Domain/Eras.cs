using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>The team's infrastructure: each facility has a level (1..5) and each era values them differently.</summary>
public enum Facility
{
    WindTunnel, EngineCentre, ChassisWorkshop, Simulator, Factory,
    Offices, YouthAcademy, Scouting, Medical, DataCentre, TestTrack, Hospitality,
}

/// <summary>
/// An era of the regulations (like the V10, V8, hybrid or ground-effect years of F1). It sets how much of
/// the result is the car and how much the driver, which car stats the circuits reward most, how each
/// department's designs pay off, the economic rules (part costs, reliability, wear, the budget cap and the
/// season's development money) and how much each facility is worth.
/// </summary>
public sealed record Era(
    string Id,
    string Name,
    string Description,
    /// <summary>Share of the pace differences that comes from the car (0.8 = 80 % car, 20 % driver).</summary>
    double CarShare,
    IReadOnlyDictionary<CarStat, double> Emphasis,
    /// <summary>Design gain per department (AERO, POWERTRAIN, CHASSIS); below 1 is a development freeze.</summary>
    IReadOnlyDictionary<string, double> DepartmentGain,
    double CostFactor,
    double ReliabilityShift,
    double WearFactor,
    /// <summary>Most a team can spend on designs, repairs and transition work in a season (0 = no cap).</summary>
    long BudgetCap,
    /// <summary>Development money every team receives at the start of each season of the era.</summary>
    long SeasonAllowance,
    IReadOnlyDictionary<Facility, double> FacilityImpact)
{
    public double Weight(CarStat s) => Emphasis.TryGetValue(s, out var v) ? v : 1;
    public double Gain(string department) => DepartmentGain.TryGetValue(department, out var v) ? v : 1;
    public double Impact(Facility f) => FacilityImpact.TryGetValue(f, out var v) ? v : 1;

    /// <summary>Spread (one standard deviation) of the pace differences over the grid, car and driver together.</summary>
    public const double TotalSpread = 0.02;
    /// <summary>Standard deviation of the drivers' pace multiplier in the roster (Skill), measured.</summary>
    public const double RosterSkillSd = 0.017;
    /// <summary>Standard deviation of the car points over the grid mid-season, measured with the AI factories.</summary>
    public const double CarPointsSd = 2.4;

    /// <summary>Pace per weighted car point, so the car accounts for <see cref="CarShare"/> of the variance.</summary>
    public double PacePerPoint => TotalSpread * Math.Sqrt(CarShare) / CarPointsSd;

    /// <summary>How much of the driver's pace rating counts (1 = the roster's full spread).</summary>
    public double DriverScale => TotalSpread * Math.Sqrt(1 - CarShare) / RosterSkillSd;

    public string ShareLabel => $"{CarShare * 100:0} % coche · {(1 - CarShare) * 100:0} % piloto";
}

public static class Eras
{
    /// <summary>Seasons an era lasts; the vote for the next one runs in its last season.</summary>
    public const int Length = 2;

    private static Dictionary<CarStat, double> E(params (CarStat, double)[] x) => x.ToDictionary(p => p.Item1, p => p.Item2);
    private static Dictionary<string, double> D(double aero, double power, double chassis) =>
        new() { ["AERO"] = aero, ["POWERTRAIN"] = power, ["CHASSIS"] = chassis };
    private static Dictionary<Facility, double> F(double tunnel, double engine, double chassis, double sim, double factory) =>
        new() { [Facility.WindTunnel] = tunnel, [Facility.EngineCentre] = engine, [Facility.ChassisWorkshop] = chassis, [Facility.Simulator] = sim, [Facility.Factory] = factory };

    public const string StartId = "reg-2026";

    public static readonly IReadOnlyList<Era> All = new[]
    {
        new Era(StartId, "Reglamento 2026",
            "Coches nuevos y equilibrados: ninguna estadística manda y el coche decide el 80 % del resultado. Tope de gasto moderado.",
            0.80, E(), D(1, 1, 1), 1.0, 0, 1.0, 70_000_000, 40_000_000, F(1, 1, 1, 1, 1)),
        new Era("v10", "Era V10",
            "Motores gritones y frágiles: la velocidad punta manda, el piloto pesa más que nunca y no hay tope de gasto. Motores baratos pero que se rompen.",
            0.65, E((CarStat.TopSpeed, 1.45), (CarStat.Acceleration, 1.1), (CarStat.HighSpeedCorners, 0.9), (CarStat.LowSpeedCorners, 0.85)),
            D(0.9, 1.25, 1), 0.8, -0.05, 1.3, 0, 50_000_000, F(0.8, 1.35, 1, 1.25, 1)),
        new Era("v8", "V8 congelados",
            "El motor queda congelado: el desarrollo se va a la aerodinámica y las curvas rápidas. Piezas fiables y duraderas.",
            0.75, E((CarStat.HighSpeedCorners, 1.35), (CarStat.LowSpeedCorners, 1.1), (CarStat.TopSpeed, 0.8)),
            D(1.3, 0.35, 1), 1.0, 0.04, 0.8, 0, 45_000_000, F(1.5, 0.4, 1, 1, 1)),
        new Era("hybrid", "Era híbrida",
            "Unidades de potencia complejísimas: motor y aceleración lo son todo, el coche decide el 88 %. Piezas caras y delicadas.",
            0.88, E((CarStat.Acceleration, 1.4), (CarStat.TopSpeed, 1.2), (CarStat.LowSpeedCorners, 0.9)),
            D(1, 1.4, 0.95), 1.4, -0.06, 1.1, 0, 40_000_000, F(1, 1.6, 0.9, 1, 1.2)),
        new Era("ground-effect", "Efecto suelo",
            "El suelo genera la carga: curvas rápidas y frenada, túnel de viento y chasis al máximo valor. Tope de gasto estricto.",
            0.80, E((CarStat.HighSpeedCorners, 1.4), (CarStat.Braking, 1.15), (CarStat.LowSpeedCorners, 0.9)),
            D(1.2, 0.9, 1.15), 1.1, 0, 1.0, 50_000_000, 45_000_000, F(1.3, 0.9, 1.3, 1.1, 1)),
        new Era("sustainable", "Combustible sostenible",
            "Recuperación de energía en frenada y aceleración, reglas económicas muy duras y más peso del piloto. El simulador vale oro.",
            0.72, E((CarStat.Braking, 1.25), (CarStat.Acceleration, 1.2), (CarStat.TopSpeed, 0.85)),
            D(1, 1.1, 1.05), 0.9, 0.03, 0.9, 40_000_000, 35_000_000, F(1, 1.1, 1, 1.35, 1.2)),
    };

    private static readonly Dictionary<string, Era> ById = All.ToDictionary(e => e.Id);

    public static Era Get(string? id) => id != null && ById.TryGetValue(id, out var e) ? e : ById[StartId];

    /// <summary>The 3 proposals for the next era (never the current one), fixed by <paramref name="seed"/>.</summary>
    public static List<Era> Candidates(string currentId, string seed, Func<string, double> roll) =>
        All.Where(e => e.Id != currentId).OrderBy(e => roll(seed + e.Id)).Take(3).ToList();

    /// <summary>Whether the season is the last of its era (when the vote for the next one runs).</summary>
    public static bool IsLastSeason(int season, int eraStartSeason) => season - eraStartSeason >= Length - 1;

    // ---------- Facilities ----------

    public const int MaxLevel = 5;
    public const int StartLevel = 1;

    public static string Name(Facility f) => f switch
    {
        Facility.WindTunnel => "Túnel de viento",
        Facility.EngineCentre => "Centro de motores",
        Facility.ChassisWorkshop => "Taller de chasis",
        Facility.Simulator => "Simulador",
        Facility.Factory => "Fábrica",
        Facility.Offices => "Oficinas",
        Facility.YouthAcademy => "Academia",
        Facility.Scouting => "Ojeadores",
        Facility.Medical => "Centro de rendimiento",
        Facility.DataCentre => "Centro de datos",
        Facility.TestTrack => "Pista de pruebas",
        _ => "Hospitality",
    };

    public static string What(Facility f) => f switch
    {
        Facility.WindTunnel => "mejora los diseños de alerones",
        Facility.EngineCentre => "mejora los diseños de motor y caja de cambios",
        Facility.ChassisWorkshop => "mejora los diseños de suspensión y frenos",
        Facility.Simulator => "tus pilotos ganan más experiencia en cada carrera",
        Facility.Factory => "abarata las unidades y, a nivel 3, permite un tercer diseño a la vez",
        Facility.Offices => "ofertas de patrocinio más ricas",
        Facility.YouthAcademy => "forma a tus pilotos: más ritmo en carrera",
        Facility.Scouting => "descubre antes los datos de los pilotos en subasta",
        Facility.Medical => "forma física y concentración: vueltas más regulares",
        Facility.DataCentre => "telemetría de neumáticos y previsión del agua en pista: menos desgaste y ves venir la lluvia",
        Facility.TestTrack => "las piezas nuevas salen más fiables y se gastan menos",
        _ => "actos de patrocinador más lucrativos cada semana",
    };

    /// <summary>The facility's current effect, in words (for its card).</summary>
    public static string Effect(Facility f, int level, Era era) => f switch
    {
        Facility.Simulator => $"+{(SimulatorXp(level, era) - 1) * 100:0} % de experiencia",
        Facility.Factory => $"unidades −{(1 - UnitCostFactor(level, era)) * 100:0} %, {MaxProjects(level)} diseños a la vez",
        Facility.Offices => $"ofertas de patrocinio +{(SponsorFactor(level, era) - 1) * 100:0} %",
        Facility.YouthAcademy => $"+{(AcademyPace(level, era) - 1) * 100:0.00} % de ritmo",
        Facility.Scouting => ScoutingReveal(level) == 0 ? "sin ventaja en las subastas" : $"ve {ScoutingReveal(level)} ronda{(ScoutingReveal(level) > 1 ? "s" : "")} por delante en las subastas",
        Facility.Medical => $"−{(1 - MedicalNoise(level, era)) * 100:0} % de irregularidad",
        Facility.DataCentre => $"−{(1 - TyreWearFactor(level, era)) * 100:0} % de desgaste de neumáticos, {(RadarMinutes(level) == 0 ? "sin previsión del agua en pista" : $"previsión del agua en pista a {RadarMinutes(level)} min")}{(level >= 4 ? " con la lluvia" : "")}{(level >= 5 ? ", exacta" : "")}",
        Facility.TestTrack => $"+{TestTrackReliability(level, era) * 100:0} pts de fiabilidad, −{(1 - TestTrackWear(level, era)) * 100:0} % de desgaste",
        Facility.Hospitality => $"actos de patrocinador +{(EventFactor(level, era) - 1) * 100:0} %",
        _ => $"+{(DesignBonus(level, era, f) - 1) * 100:0} % en los diseños",
    };

    /// <summary>The facility that boosts a department's designs.</summary>
    public static Facility For(string department) => department switch
    {
        "AERO" => Facility.WindTunnel,
        "POWERTRAIN" => Facility.EngineCentre,
        _ => Facility.ChassisWorkshop,
    };

    /// <summary>Cost to take a facility from <paramref name="level"/> to the next (paid from the cash).</summary>
    public static long UpgradeCost(int level) => (long)Math.Round(3_000_000 * Math.Pow(level + 1, 1.4) / 100_000) * 100_000;

    /// <summary>Days the works take: a week per level.</summary>
    public static int UpgradeDays(int level) => 7 * Math.Max(1, level);

    /// <summary>Upkeep per race of a facility.</summary>
    public static long Upkeep(int level) => level * 40_000L;

    /// <summary>Design gain from the department's facility: +6 % per level above 1, scaled by the era.</summary>
    public static double DesignBonus(int level, Era era, Facility f) => 1 + 0.06 * (level - StartLevel) * era.Impact(f);

    /// <summary>Simulator: the drivers' race experience +15 % per level above 1, scaled by the era (see <see cref="DriverProgression"/>).</summary>
    public static double SimulatorXp(int level, Era era) => 1 + 0.15 * (level - StartLevel) * era.Impact(Facility.Simulator);

    /// <summary>Unit cost factor from the factory: −8 % per level above 1 (scaled by the era).</summary>
    public static double UnitCostFactor(int level, Era era) => Math.Max(0.5, 1 - 0.08 * (level - StartLevel) * era.Impact(Facility.Factory));

    public static int MaxProjects(int factoryLevel) => factoryLevel >= 3 ? 3 : 2;

    private static double Steps(int level, Era era, Facility f) => (level - StartLevel) * era.Impact(f);

    /// <summary>Offices: the race sponsors pay +5 % per level above 1.</summary>
    public static double SponsorFactor(int level, Era era) => 1 + 0.05 * Steps(level, era, Facility.Offices);
    /// <summary>Hospitality: the weekly sponsor event pays +20 % per level above 1.</summary>
    public static double EventFactor(int level, Era era) => 1 + 0.2 * Steps(level, era, Facility.Hospitality);
    /// <summary>Youth academy: the team's drivers +0.08 % pace per level above 1.</summary>
    public static double AcademyPace(int level, Era era) => 1 + 0.0008 * Steps(level, era, Facility.YouthAcademy);
    /// <summary>Scouting: auction rounds seen ahead (one at level 3, two at level 5).</summary>
    public static int ScoutingReveal(int level) => (level - StartLevel) / 2;
    /// <summary>Medical and performance centre: lap-to-lap noise −6 % per level above 1.</summary>
    public static double MedicalNoise(int level, Era era) => Math.Max(0.5, 1 - 0.06 * Steps(level, era, Facility.Medical));
    /// <summary>Data centre: tyre wear −2 % per level above 1.</summary>
    /// <summary>How far ahead the team sees the water on the track (minutes) with a data centre of this level
    /// (level 1: only what is on the track now).</summary>
    public static int RadarMinutes(int level) => level switch { <= 1 => 0, 2 => 10, 3 => 20, 4 => 40, _ => 60 };

    public static double TyreWearFactor(int level, Era era) => Math.Max(0.8, 1 - 0.02 * Steps(level, era, Facility.DataCentre));
    /// <summary>Test track: new parts +1.5 reliability points per level above 1…</summary>
    public static double TestTrackReliability(int level, Era era) => 0.015 * Steps(level, era, Facility.TestTrack);
    /// <summary>…and fitted parts wear 5 % less per level above 1.</summary>
    public static double TestTrackWear(int level, Era era) => Math.Max(0.6, 1 - 0.05 * Steps(level, era, Facility.TestTrack));

    // ---------- Season end ----------

    /// <summary>Constructors' championship prize money, paid at the end of each season (P1 30 M … P11 10 M).</summary>
    public static long ConstructorsPrize(int position) => Math.Max(10_000_000, 30_000_000 - (position - 1) * 2_000_000L);

    /// <summary>
    /// Transition work for the next era (per department): the parts that department starts the new era
    /// with, in points (diminishing returns: 4 M → 4, 9 M → 6, 25 M → 10, the most).
    /// </summary>
    public static int PrepPoints(long invested, Era next, string department) =>
        (int)Math.Floor(2 * Math.Sqrt(Math.Min(invested, MaxPrep) / 1_000_000.0) * next.Gain(department));

    public const long MaxPrep = 25_000_000;
}
