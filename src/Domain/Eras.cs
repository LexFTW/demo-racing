using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace DemoRacing.Domain;

/// <summary>
/// The buildings of a team's base: each has a level (1..5), a specialty at levels 3 and 5 (<see cref="Specialties"/>)
/// and a value that changes with the era. Simulator is the drivers' centre and Offices the commercial one (they keep
/// the names saved leagues know them by).
/// </summary>
public enum Facility
{
    WindTunnel, EngineCentre, ChassisWorkshop, Simulator, Factory, Offices, YouthAcademy, DataCentre, TestTrack,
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
    /// <summary>What it is a remedy for (<see cref="PressureCause"/> ids): the FIA proposes it more when that is what broke the old one.</summary>
    public IReadOnlyList<string> Answers { get; init; } = Array.Empty<string>();
    /// <summary>How often it comes up among the proposals (1 = normal, 0 = never).</summary>
    public double Chance { get; init; } = 1;
    /// <summary>Seasons it lasts at least and at most, whatever the pressure for a change.</summary>
    public int MinSeasons { get; init; } = 2;
    public int MaxSeasons { get; init; } = 6;
    /// <summary>What it changes in the race itself.</summary>
    public RaceRules Race { get; init; } = RaceRules.Default;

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
    [JsonIgnore] public double PacePerPoint => TotalSpread * Math.Sqrt(CarShare) / CarPointsSd;

    /// <summary>How much of the driver's pace rating counts (1 = the roster's full spread).</summary>
    [JsonIgnore] public double DriverScale => TotalSpread * Math.Sqrt(1 - CarShare) / RosterSkillSd;

    [JsonIgnore] public string ShareLabel => $"{CarShare * 100:0} % coche · {(1 - CarShare) * 100:0} % piloto";
}

public static partial class Eras
{
    private static Dictionary<CarStat, double> E(params (CarStat, double)[] x) => x.ToDictionary(p => p.Item1, p => p.Item2);
    private static Dictionary<string, double> D(double aero, double power, double chassis) =>
        new() { ["AERO"] = aero, ["POWERTRAIN"] = power, ["CHASSIS"] = chassis };
    private static Dictionary<Facility, double> F(double tunnel, double engine, double chassis, double drivers, double factory, double track, double commercial, double data) =>
        new()
        {
            [Facility.WindTunnel] = tunnel, [Facility.EngineCentre] = engine, [Facility.ChassisWorkshop] = chassis, [Facility.Simulator] = drivers, [Facility.Factory] = factory,
            [Facility.TestTrack] = track, [Facility.Offices] = commercial, [Facility.DataCentre] = data,
        };

    public const string StartId = "reg-2026";

    /// <summary>The regulations the game ships with (the same rows as Supabase's <c>reglamentos</c>, which the server reads).</summary>
    public static readonly IReadOnlyList<Era> All = new[]
    {
        new Era(StartId, "Reglamento 2026",
            "Coches nuevos y equilibrados: ninguna estadística manda y el coche decide el 80 % del resultado. Tope de gasto moderado.",
            0.80, E(), D(1, 1, 1), 1.0, 0, 1.0, 70_000_000, 40_000_000, F(1, 1, 1, 1, 1, 1, 1, 1))
            { Answers = new[] { PressureCause.Money } },
        new Era("v10", "Era V10",
            "Vuelven el repostaje y los motores gritones y frágiles: la velocidad punta manda y el piloto pesa más que nunca. Sin DRS ni híbrido, adelantar es cosa tuya.",
            0.65, E((CarStat.TopSpeed, 1.45), (CarStat.Acceleration, 1.1), (CarStat.HighSpeedCorners, 0.9), (CarStat.LowSpeedCorners, 0.85)),
            D(0.9, 1.25, 1), 0.8, -0.05, 1.3, 0, 50_000_000, F(0.8, 1.35, 1, 1.25, 1, 1.35, 1.15, 0.75))
            { Answers = new[] { PressureCause.Money, PressureCause.Dominance }, Race = new() { Refuelling = true, Hybrid = HybridKind.None, Overtake = OvertakeAid.None } },
        new Era("v8", "V8 congelados",
            "El motor queda congelado y llegan el KERS y el DRS: el desarrollo se va a la aerodinámica y las curvas rápidas. Piezas fiables y duraderas.",
            0.75, E((CarStat.HighSpeedCorners, 1.35), (CarStat.LowSpeedCorners, 1.1), (CarStat.TopSpeed, 0.8)),
            D(1.3, 0.35, 1), 1.0, 0.04, 0.8, 0, 45_000_000, F(1.5, 0.4, 1, 1, 1, 0.7, 1, 1.1))
            { Answers = new[] { PressureCause.Boredom, PressureCause.Safety }, Race = new() { Hybrid = HybridKind.Kers, Overtake = OvertakeAid.Drs } },
        new Era("hybrid", "Era híbrida",
            "Unidades de potencia complejísimas: motor y aceleración lo son todo, el coche decide el 88 %. Piezas caras y delicadas.",
            0.88, E((CarStat.Acceleration, 1.4), (CarStat.TopSpeed, 1.2), (CarStat.LowSpeedCorners, 0.9)),
            D(1, 1.4, 0.95), 1.4, -0.06, 1.1, 0, 40_000_000, F(1, 1.6, 0.9, 0.85, 1.2, 1.35, 0.9, 1.2))
            { Answers = new[] { PressureCause.Age }, Race = new() { Overtake = OvertakeAid.Drs } },
        new Era("ground-effect", "Efecto suelo",
            "El suelo genera la carga: curvas rápidas y frenada, túnel de viento y chasis al máximo valor. Tope de gasto estricto.",
            0.80, E((CarStat.HighSpeedCorners, 1.4), (CarStat.Braking, 1.15), (CarStat.LowSpeedCorners, 0.9)),
            D(1.2, 0.9, 1.15), 1.1, 0, 1.0, 50_000_000, 45_000_000, F(1.3, 0.9, 1.3, 1.1, 1, 1, 1, 1.15))
            { Answers = new[] { PressureCause.Boredom, PressureCause.Money }, Race = new() { Overtake = OvertakeAid.Drs } },
        new Era("sustainable", "Combustible sostenible",
            "Recuperación de energía en frenada y aceleración, reglas económicas muy duras y más peso del piloto. El simulador vale oro.",
            0.72, E((CarStat.Braking, 1.25), (CarStat.Acceleration, 1.2), (CarStat.TopSpeed, 0.85)),
            D(1, 1.1, 1.05), 0.9, 0.03, 0.9, 40_000_000, 35_000_000, F(1, 1.1, 1, 1.35, 1.2, 0.85, 0.85, 1.2))
            { Answers = new[] { PressureCause.Money, PressureCause.Safety } },
        new Era("turbo-80", "Turbos de los 80",
            "Vuelven los turbos salvajes y el repostaje: aceleración brutal, frenadas imposibles y motores que revientan. Sin tope de gasto y con mucho piloto.",
            0.68, E((CarStat.Acceleration, 1.45), (CarStat.TopSpeed, 1.25), (CarStat.Braking, 1.1), (CarStat.HighSpeedCorners, 0.75)),
            D(0.85, 1.45, 1), 0.9, -0.08, 1.4, 0, 50_000_000, F(0.75, 1.6, 1, 1.2, 1.1, 1.4, 1.1, 0.7))
            { Answers = new[] { PressureCause.Age, PressureCause.Dominance }, Chance = 0.8, Race = new() { Refuelling = true, Hybrid = HybridKind.None, Overtake = OvertakeAid.None } },
        new Era("active-suspension", "Suspensión activa",
            "El chasis piensa solo: la suspensión copia el asfalto, las curvas lentas y la frenada mandan y el taller de chasis vale oro. Muy caro.",
            0.86, E((CarStat.LowSpeedCorners, 1.4), (CarStat.Braking, 1.25), (CarStat.HighSpeedCorners, 1.1), (CarStat.TopSpeed, 0.8)),
            D(1, 0.8, 1.45), 1.3, -0.02, 1.0, 0, 45_000_000, F(1.05, 0.8, 1.6, 0.85, 1.2, 1, 1, 1.3))
            { Answers = new[] { PressureCause.Age, PressureCause.Safety }, Chance = 0.8, Race = new() { Hybrid = HybridKind.None, Overtake = OvertakeAid.None } },
        new Era("one-set", "Un juego por carrera",
            "Como en 2005: las gomas de la salida tienen que llegar a meta y en boxes solo se reposta. Gana quien cuida el coche; los frenos y la suspensión mandan.",
            0.70, E((CarStat.Braking, 1.3), (CarStat.LowSpeedCorners, 1.15), (CarStat.TopSpeed, 1.1), (CarStat.Acceleration, 0.85)),
            D(1, 1.1, 1.2), 0.85, 0, 1.1, 60_000_000, 40_000_000, F(1, 1.1, 1.25, 1.2, 1, 1, 1, 1.35))
            { Answers = new[] { PressureCause.Money, PressureCause.Safety }, Chance = 0.8, Race = new() { Refuelling = true, TyreChanges = false, Hybrid = HybridKind.None, Overtake = OvertakeAid.None } },
    };

    // ---------- Facilities ----------

    public const int MaxLevel = 5;
    public const int StartLevel = 1;

    public static string Name(Facility f) => f switch
    {
        Facility.WindTunnel => "Túnel de viento",
        Facility.EngineCentre => "Centro de motores",
        Facility.ChassisWorkshop => "Taller de chasis",
        Facility.Simulator => "Centro de pilotos",
        Facility.Factory => "Fábrica",
        Facility.Offices => "Comercial",
        Facility.YouthAcademy => "Academia",
        Facility.DataCentre => "Centro de datos",
        _ => "Pista de pruebas",
    };

    /// <summary>What the facility does, for its card.</summary>
    public static string What(Facility f) => f switch
    {
        Facility.WindTunnel => "mejora los diseños de alerones",
        Facility.EngineCentre => "mejora los diseños de motor y caja de cambios",
        Facility.ChassisWorkshop => "mejora los diseños de suspensión y frenos",
        Facility.Simulator => "tus pilotos ganan más experiencia y ruedan más regulares",
        Facility.Factory => "abarata los diseños y, a nivel 3, permite un tercero a la vez",
        Facility.Offices => "los patrocinadores y sus actos dejan más dinero",
        Facility.YouthAcademy => "forma a tus propios pilotos (Equipo › Academia)",
        Facility.DataCentre => "cuida los neumáticos y ve venir la lluvia",
        _ => "las piezas nuevas salen más fiables y se gastan menos",
    };

    /// <summary>The facility's current effect, in words (for its card).</summary>
    public static string Effect(Facility f, int level, Era era) => f switch
    {
        Facility.Simulator => $"experiencia +{(SimulatorXp(level, era) - 1) * 100:0} %, irregularidad −{(1 - LapNoise(level, era)) * 100:0} %",
        Facility.Factory => $"diseños −{(1 - DesignCostFactor(level, era)) * 100:0} %, {MaxProjects(level)} a la vez",
        Facility.Offices => $"patrocinios +{(SponsorFactor(level, era) - 1) * 100:0} %, actos +{(EventFactor(level, era) - 1) * 100:0} %",
        Facility.YouthAcademy => $"{Academy.Slots(level)} plaza{(Academy.Slots(level) > 1 ? "s" : "")}, {Academy.Candidates(level)} candidatos, formación +{(Academy.Training(level) - 1) * 100:0} %",
        Facility.DataCentre => $"desgaste de neumáticos −{(1 - TyreWearFactor(level, era)) * 100:0} %, {(ForecastLaps(level) == 0 ? "sin previsión de lluvia" : $"lluvia a {ForecastLaps(level)} vueltas")}",
        Facility.TestTrack => $"fiabilidad +{TestTrackReliability(level, era) * 100:0.#}, desgaste −{(1 - TestTrackWear(level, era)) * 100:0} %",
        _ => $"+{(DesignBonus(level, era, f) - 1) * 100:0} % en sus diseños",
    };

    /// <summary>The facility that boosts a department's designs.</summary>
    public static Facility For(string department) => department switch
    {
        "AERO" => Facility.WindTunnel,
        "POWERTRAIN" => Facility.EngineCentre,
        _ => Facility.ChassisWorkshop,
    };

    /// <summary>
    /// Cost to take a facility from <paramref name="level"/> to the next (paid from the cash). By where the team
    /// finished last season (0 = none yet): the champion pays 15 % more and the last a quarter less, so nobody is
    /// left behind for good.
    /// </summary>
    public static long UpgradeCost(int level, int lastPlace = 0) =>
        (long)Math.Round((level switch { <= 1 => 5_000_000, 2 => 9_000_000, 3 => 15_000_000, _ => 24_000_000 }) * PlaceFactor(lastPlace) / 100_000) * 100_000;
    public static double PlaceFactor(int lastPlace) => lastPlace <= 0 ? 1 : 1.15 - 0.04 * (Math.Min(lastPlace, 11) - 1);

    /// <summary>Days the works take.</summary>
    public static int UpgradeDays(int level) => level switch { <= 1 => 7, 2 => 10, 3 => 14, _ => 18 };

    /// <summary>Upkeep per race of a facility: a big one costs much more to keep (40 K at level 1, 450 K at level 5).</summary>
    public static long Upkeep(int level) => (long)Math.Round(40 * Math.Pow(Math.Max(1, level), 1.5) / 10) * 10_000L;

    /// <summary>Design gain from the department's facility: +6 % per level above 1, scaled by the era.</summary>
    public static double DesignBonus(int level, Era era, Facility f) => 1 + 0.06 * (level - StartLevel) * era.Impact(f);

    /// <summary>Simulator: the drivers' race experience +12 % per level above 1, scaled by the era (see <see cref="DriverProgression"/>).</summary>
    public static double SimulatorXp(int level, Era era) => 1 + 0.12 * (level - StartLevel) * era.Impact(Facility.Simulator);

    /// <summary>What designs cost with this factory: −5 % per level above 1 (scaled by the era).</summary>
    public static double DesignCostFactor(int level, Era era) => Math.Max(0.6, 1 - 0.05 * (level - StartLevel) * era.Impact(Facility.Factory));

    public static int MaxProjects(int factoryLevel) => factoryLevel >= 3 ? 3 : 2;

    private static double Steps(int level, Era era, Facility f) => (level - StartLevel) * era.Impact(f);

    /// <summary>Offices: sponsors offer +7 % per level above 1.</summary>
    public static double SponsorFactor(int level, Era era) => 1 + 0.07 * Steps(level, era, Facility.Offices);
    /// <summary>The weekly sponsor event pays +25 % per level above 1.</summary>
    public static double EventFactor(int level, Era era) => 1 + 0.25 * Steps(level, era, Facility.Offices);
    /// <summary>Drivers' centre: lap-to-lap noise −5 % per level above 1.</summary>
    public static double LapNoise(int level, Era era) => Math.Max(0.5, 1 - 0.05 * Steps(level, era, Facility.Simulator));
    /// <summary>Data centre: tyre wear −2 % per level above 1.</summary>
    /// <summary>How many laps ahead the team sees the water on the track with a data centre of this level
    /// (level 1: only what is on the track now).</summary>
    public static int ForecastLaps(int level) => level switch { <= 1 => 0, 2 => 3, 3 => 6, 4 => 12, _ => 25 };

    public static double TyreWearFactor(int level, Era era) => Math.Max(0.8, 1 - 0.02 * Steps(level, era, Facility.DataCentre));
    /// <summary>Test track: new parts +1.5 reliability points per level above 1…</summary>
    public static double TestTrackReliability(int level, Era era) => 0.015 * Steps(level, era, Facility.TestTrack);
    /// <summary>…and fitted parts wear 5 % less per level above 1.</summary>
    public static double TestTrackWear(int level, Era era) => Math.Max(0.6, 1 - 0.05 * Steps(level, era, Facility.TestTrack));

    // ---------- Season end ----------

    /// <summary>
    /// The board's dividend, when a season gives way to the next: half of the cash above <see cref="CashKept"/>. Money
    /// is to be spent on the team; without it the winners end up with hundreds of millions nobody can catch.
    /// </summary>
    public static long Dividend(long cash) => cash <= CashKept ? 0 : (cash - CashKept) / 2 / 100_000 * 100_000;
    public const long CashKept = 60_000_000;

    /// <summary>
    /// Transition work for the next era (per department): the parts that department starts the new era
    /// with, in points (diminishing returns: 4 M → 4, 9 M → 6, 25 M → 10, the most).
    /// </summary>
    public static int PrepPoints(long invested, Era next, string department) =>
        (int)Math.Floor(2 * Math.Sqrt(Math.Min(invested, MaxPrep) / 1_000_000.0) * next.Gain(department));

    public const long MaxPrep = 25_000_000;
}
