using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>
/// What a building of the base specialises in: at level 3 and again at level 5 the team picks one of two. The choice
/// makes two bases of the same level different; it can be changed later, paying and with a week of works.
/// </summary>
/// <param name="Tier">The level that opens it (3 or 5).</param>
public sealed record Specialty(Facility Facility, int Tier, string Id, string Name, string What);

public static class Specialties
{
    public static readonly int[] Tiers = { 3, 5 };
    public const int ChangeDays = 7;
    public static long ChangeCost(int tier) => tier >= 5 ? 5_000_000 : 3_000_000;

    public static readonly IReadOnlyList<Specialty> All = new Specialty[]
    {
        new(Facility.WindTunnel, 3, "HOURS", "Más horas", "un 30 % más de horas de túnel en cada GP"),
        new(Facility.WindTunnel, 3, "SAFE", "Correlación fina", "la mitad de riesgo de que un alerón salga peor de lo previsto"),
        new(Facility.WindTunnel, 5, "GAIN", "Carga máxima", "los alerones ganan un 12 % más"),
        new(Facility.WindTunnel, 5, "FAST", "Túnel nocturno", "los alerones se diseñan en un 25 % menos de tiempo"),

        new(Facility.EngineCentre, 3, "GAIN", "Potencia", "motor y caja ganan un 10 % más"),
        new(Facility.EngineCentre, 3, "RELIABLE", "Fiabilidad", "motor y caja salen con 5 puntos más de fiabilidad"),
        new(Facility.EngineCentre, 5, "CHEAP", "Fundición propia", "motor y caja cuestan un 25 % menos"),
        new(Facility.EngineCentre, 5, "FAST", "Bancos de pruebas", "motor y caja se diseñan en un 25 % menos de tiempo"),

        new(Facility.ChassisWorkshop, 3, "GAIN", "Agarre", "suspensión y frenos ganan un 10 % más"),
        new(Facility.ChassisWorkshop, 3, "WEAR", "Resistencia", "suspensión y frenos se gastan un 30 % menos"),
        new(Facility.ChassisWorkshop, 5, "SAFE", "Simulación de cargas", "la mitad de riesgo de que suspensión y frenos salgan peor"),
        new(Facility.ChassisWorkshop, 5, "FAST", "Fibra en un día", "suspensión y frenos se diseñan en un 25 % menos de tiempo"),

        new(Facility.Factory, 3, "CHEAP", "Producción en serie", "todos los diseños cuestan un 15 % menos"),
        new(Facility.Factory, 3, "FAST", "Taller rápido", "todos los diseños tardan un 20 % menos"),
        new(Facility.Factory, 5, "REPAIR", "Taller de reparaciones", "reparar una pieza cuesta la mitad"),
        new(Facility.Factory, 5, "LINE", "Otra línea", "un diseño más a la vez"),

        new(Facility.TestTrack, 3, "RELIABLE", "Kilómetros", "las piezas nuevas salen con 4 puntos más de fiabilidad"),
        new(Facility.TestTrack, 3, "WEAR", "Rodaje", "las piezas montadas se gastan un 20 % menos"),
        new(Facility.TestTrack, 5, "GAIN", "Prototipos", "todos los diseños ganan un 6 % más"),
        new(Facility.TestTrack, 5, "FUTURE", "El coche de mañana", "lo invertido en la próxima era vale un 30 % más"),

        new(Facility.Offices, 3, "FIXED", "Contratos sólidos", "los patrocinadores pagan un 15 % más por carrera"),
        new(Facility.Offices, 3, "BONUS", "A resultados", "los bonus de los patrocinadores valen un 50 % más"),
        new(Facility.Offices, 5, "EVENT", "Grandes actos", "el acto de patrocinador semanal paga el triple"),
        new(Facility.Offices, 5, "UPFRONT", "Prima de fichaje", "los contratos nuevos traen un 60 % más de entrada"),

        new(Facility.Simulator, 3, "XP", "Escuela de campeones", "tus pilotos ganan un 30 % más de experiencia"),
        new(Facility.Simulator, 3, "CALM", "Psicología", "vueltas un 20 % más regulares"),
        new(Facility.Simulator, 5, "AGE", "Preparación física", "los años les quitan la mitad a tus veteranos"),
        new(Facility.Simulator, 5, "YOUNG", "Plan de futuro", "tus pilotos de hasta 25 años crecen un 30 % más cada temporada"),

        new(Facility.DataCentre, 3, "RIVALS", "Espionaje legal", "ves las prestaciones de los coches rivales"),
        new(Facility.DataCentre, 3, "RAIN", "Meteorólogos", "ves venir la lluvia como con dos niveles más"),
        new(Facility.DataCentre, 5, "TYRES", "Modelo de neumáticos", "un 6 % menos de desgaste de neumáticos"),
        new(Facility.DataCentre, 5, "COPY", "Aprender del mejor", "ganas un 15 % más en las piezas donde otro equipo va por delante"),

        new(Facility.YouthAcademy, 3, "TALENT", "Red de ojeadores", "un candidato más y con más potencial"),
        new(Facility.YouthAcademy, 3, "TRAIN", "Formación intensiva", "tus juveniles ganan un 30 % más de experiencia"),
        new(Facility.YouthAcademy, 5, "VALUE", "Escaparate", "vendes a tus juveniles un 40 % más caros y cederlos es gratis"),
        new(Facility.YouthAcademy, 5, "STAR", "La perla", "cada temporada, un candidato elegido entre muchos"),
    };

    public static string Key(Facility f, int tier) => $"{f}{tier}";
    public static IEnumerable<Specialty> For(Facility f, int tier) => All.Where(s => s.Facility == f && s.Tier == tier);
    public static Specialty? Chosen(IReadOnlyDictionary<string, string> mine, Facility f, int tier) =>
        mine.TryGetValue(Key(f, tier), out var id) ? For(f, tier).FirstOrDefault(s => s.Id == id) : null;
    public static bool Has(IReadOnlyDictionary<string, string> mine, Facility f, string id) =>
        Tiers.Any(t => mine.TryGetValue(Key(f, t), out var x) && x == id);
    /// <summary>A choice the level already allows and nobody has made yet.</summary>
    public static int? Pending(IReadOnlyDictionary<string, string> mine, Facility f, int level) =>
        Tiers.Where(t => level >= t && !mine.ContainsKey(Key(f, t))).Cast<int?>().FirstOrDefault();

    // ---------- What they do ----------

    private static bool Dept(IReadOnlyDictionary<string, string> mine, string department, string id) => Has(mine, Eras.For(department), id);

    /// <summary>A design's days with this base.</summary>
    public static int Days(int days, string department, IReadOnlyDictionary<string, string> mine) =>
        Math.Max(1, (int)Math.Round(days * (Dept(mine, department, "FAST") ? 0.75 : 1) * (Has(mine, Facility.Factory, "FAST") ? 0.8 : 1)));

    public static double CostFactor(string department, IReadOnlyDictionary<string, string> mine) =>
        (Dept(mine, department, "CHEAP") ? 0.75 : 1) * (Has(mine, Facility.Factory, "CHEAP") ? 0.85 : 1);

    /// <summary>A design's forecast with this base. <paramref name="behind"/>: another team has a better part of this type.</summary>
    public static CarDevelopment.DesignForecast Apply(CarDevelopment.DesignForecast f, string department, IReadOnlyDictionary<string, string> mine, bool behind)
    {
        double gain = 1 + (Dept(mine, department, "GAIN") ? department == "AERO" ? 0.12 : 0.10 : 0)
            + (Has(mine, Facility.TestTrack, "GAIN") ? 0.06 : 0) + (behind && Has(mine, Facility.DataCentre, "COPY") ? 0.15 : 0);
        int min = Math.Max(1, (int)Math.Round(f.MinGain * gain));
        return f with
        {
            MinGain = min, MaxGain = Math.Max(min, (int)Math.Round(f.MaxGain * gain)),
            Reliability = Math.Min(0.98, f.Reliability + (Dept(mine, department, "RELIABLE") ? 0.05 : 0)),
            Worse = f.Worse * (Dept(mine, department, "SAFE") ? 0.5 : 1),
        };
    }

    public static double PartWear(string department, IReadOnlyDictionary<string, string> mine) =>
        (Dept(mine, department, "WEAR") ? 0.7 : 1) * (Has(mine, Facility.TestTrack, "WEAR") ? 0.8 : 1);
    public static long RepairCost(IReadOnlyDictionary<string, string> mine) =>
        Has(mine, Facility.Factory, "REPAIR") ? CarDevelopment.RepairCost / 2 : CarDevelopment.RepairCost;
}
