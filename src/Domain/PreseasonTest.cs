using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>
/// The rules of the preseason test: every new car is born with three or four hidden problems (<see cref="Issues"/>),
/// each in one of four areas. A test day has two sessions; in each the team sends one driver out with a plan
/// (<see cref="Focus"/>) that gathers evidence, mostly in its own area. Enough evidence shows a symptom, more finds
/// the problem (and the factory fixes it before the first race). Something may happen halfway (<see cref="Events"/>).
/// What isn't found slows the car (or wears its tyres, burns more fuel, breaks it) in the first Grands Prix.
/// Pure rules: the league keeps the state.
/// </summary>
public static class PreseasonTest
{
    public const string Aero = "AERO", Setup = "SETUP", Race = "RACE", Reliability = "RELIABILITY", Rivals = "RIVALS";
    public static readonly string[] Areas = { Aero, Setup, Race, Reliability };
    public static readonly string[] Focuses = { Aero, Setup, Race, Reliability, Rivals };
    public const int SessionsPerDay = 2;

    /// <summary>Evidence of an average session in its own area, and what the other areas get along the way (of 100).</summary>
    public const double MainEvidence = 30, SideEvidence = 5;
    /// <summary>An area with this much evidence has nothing left to hide.</summary>
    public const double Clean = 90;
    /// <summary>Grands Prix a problem lasts when the test didn't find it, and when it at least showed a symptom.</summary>
    public const int RacesUnknown = 4, RacesSuspected = 2;

    public static string AreaName(string area) => area switch
    {
        Aero => "Aerodinámica", Setup => "Reglaje", Race => "Ritmo de carrera", Reliability => "Fiabilidad", _ => "Rivales",
    };

    /// <summary>The area inside a sentence ("el reglaje").</summary>
    public static string TheArea(string area) => area switch
    {
        Aero => "la aerodinámica", Setup => "el reglaje", Race => "el ritmo de carrera", _ => "la fiabilidad",
    };

    /// <summary>A plan for a session. <paramref name="Offset"/>: seconds its best lap is off the car's real pace (fuel, sensors).</summary>
    public sealed record FocusPlan(string Id, string Name, string Description, string Extra, int Laps, double Offset);

    public static FocusPlan Focus(string id) => id switch
    {
        Aero => new(Aero, "Aerodinámica", "Vueltas con sensores y parafina para ver si la carga cuadra con el túnel.", "Tus diseños en marcha llegan un día antes", 48, 1.1),
        Setup => new(Setup, "Reglaje", "Tandas cortas con poca gasolina, cambiando el coche entre salidas.", "Deja tu tiempo más rápido en la tabla", 56, 0),
        Race => new(Race, "Simulación de carrera", "Tandas largas con el depósito lleno para ver cómo aguanta la goma.", "El piloto gana química con su ingeniero", 92, 1.6),
        Reliability => new(Reliability, "Fiabilidad", "Kilómetros y más kilómetros hasta que algo falle.", "Las piezas montadas ganan un 1 % de fiabilidad", 110, 0.8),
        _ => new(Rivals, "Mirar a los rivales", "Pocas vueltas: los ingenieros miden a los demás desde el muro.", "Estimas mucho mejor su ritmo real", 34, 0.6),
    };

    // ---------- Problems ----------

    /// <summary>
    /// Something wrong with the new car. Its effect (at normal severity): points off the car's stats, tyre wear, fuel
    /// burn and breakdown chance multipliers.
    /// </summary>
    public sealed record Issue(string Id, string Area, string Name, string Symptom, string Effect, string Fix)
    {
        public Dictionary<CarStat, double> Stats { get; init; } = new();
        public double TyreWear { get; init; } = 1;
        public double Fuel { get; init; } = 1;
        public double Breakdowns { get; init; } = 1;
    }

    public static readonly IReadOnlyList<Issue> Issues = new List<Issue>
    {
        new("PORPOISING", Aero, "Rebotes en recta", "El coche bota al final de las rectas", "Pierde en curvas rápidas y en punta", "Suelo más rígido y otra altura de rodaje")
            { Stats = new() { [CarStat.HighSpeedCorners] = 1.0, [CarStat.TopSpeed] = 0.5 } },
        new("WING", Aero, "El alerón no da lo del túnel", "La carga medida no cuadra con la del túnel de viento", "Pierde en todas las curvas", "Alerón corregido con los datos de pista")
            { Stats = new() { [CarStat.HighSpeedCorners] = 0.75, [CarStat.LowSpeedCorners] = 0.75 } },
        new("TRACTION", Setup, "Patina a la salida de las curvas", "Al acelerar, la trasera se mueve", "Pierde en aceleración", "Nueva geometría de la suspensión trasera")
            { Stats = new() { [CarStat.Acceleration] = 1.4 } },
        new("BRAKES", Setup, "Frenos que no muerden en frío", "El pedal se queda largo en la primera frenada", "Pierde en frenada", "Otros conductos de freno")
            { Stats = new() { [CarStat.Braking] = 1.4 } },
        new("TYRES", Race, "Se come los neumáticos", "La goma trasera se abre antes de tiempo", "Los neumáticos duran menos", "Reparto de pesos corregido") { TyreWear = 1.1 },
        new("FUEL", Race, "Gasta más gasolina de la cuenta", "El depósito llega justo al final de la tanda", "Consume más en carrera", "Nuevo mapa de motor") { Fuel = 1.05 },
        new("HEAT", Reliability, "El motor se calienta", "La temperatura del agua sube vuelta a vuelta", "Se avería bastante más", "Entradas de aire más grandes") { Breakdowns = 2.2 },
        new("GEARBOX", Reliability, "Vibraciones en la caja de cambios", "Algo vibra detrás al reducir", "Se avería bastante más", "Soportes de la caja reforzados") { Breakdowns = 2 },
    };

    public static Issue Get(string id) => Issues.FirstOrDefault(i => i.Id == id) ?? Issues[0];

    /// <summary>How bad it is: 1 mild, 2 normal, 3 bad.</summary>
    public static double Scale(int severity) => severity switch { 1 => 0.7, 3 => 1.3, _ => 1 };
    public static string SeverityName(int severity) => severity switch { 1 => "leve", 3 => "grave", _ => "serio" };

    /// <summary>The problems a car is born with: three or four, each with its severity and the evidence that finds it.</summary>
    public static List<(string Id, int Severity, double Need)> Draw(Func<string, double> roll) =>
        Issues.OrderBy(i => roll("issue" + i.Id)).Take(roll("count") < 0.5 ? 3 : 4)
            .Select(i => (i.Id, 1 + (int)(roll("severity" + i.Id) * 3), 55 + Math.Round(roll("need" + i.Id) * 35))).ToList();

    /// <summary>The evidence at which a problem's symptom shows.</summary>
    public static double SymptomAt(double need) => need * 0.4;

    // ---------- What happens halfway ----------

    /// <summary>
    /// One of the two answers to something unforeseen. <paramref name="Factor"/>: how much of the session is left of
    /// use; <paramref name="Area"/>/<paramref name="Evidence"/>: evidence it adds; <paramref name="Risk"/>: chance of a
    /// breakdown that ends the session; <paramref name="Wear"/>: reliability the fitted parts lose.
    /// </summary>
    public sealed record Answer(string Name, string Text, double Factor, long Cost = 0, string? Area = null, double Evidence = 0, double Risk = 0, double Wear = 0, double Scouting = 0);

    public sealed record Event(string Id, string Title, string Text, Answer A, Answer B);

    /// <param name="hunch">The area the driver has a feeling about (only for that event).</param>
    public static Event Get(string id, string hunch) => id switch
    {
        "LEAK" => new(id, "Fuga hidráulica", "Los sensores marcan que baja la presión. El coche aún rueda.",
            new("Parar y arreglarla", "Pierdes un tercio de la tanda, pero los mecánicos revisan el coche a fondo", 0.65, Area: Reliability, Evidence: 14),
            new("Seguir rodando", "Aprovechas toda la tanda, con un 35 % de riesgo de que se rompa", 1, Risk: 0.35)),
        "SAND" => new(id, "Tormenta de arena", "El viento mete arena en la pista y en las entradas de aire.",
            new("Esperar en el box", "Pierdes un tercio de la tanda", 0.68),
            new("Salir igualmente", "Ruedas casi todo, pero la arena castiga las piezas montadas (−1 % de fiabilidad)", 0.95, Wear: 0.01)),
        "FLOOR" => new(id, "Trompo y suelo dañado", "Un toque con el piano ha roto el suelo del coche.",
            new("Montar el de repuesto", "Sigues con el plan completo", 1, Cost: 250_000),
            new("Reparar el roto", "Gratis, pero pierdes un tercio de la tanda", 0.67)),
        "FLAG" => new(id, "Bandera roja", "Un rival se ha parado en pista y el reloj sigue corriendo.",
            new("Hacer horas extra", "Los mecánicos recuperan el tiempo perdido por la noche", 1, Cost: 150_000),
            new("Acortar el plan", "Gratis, pero la tanda se queda corta", 0.75)),
        "HUNCH" => new(id, "El piloto nota algo", $"«No es lo que estamos mirando, pero hay algo raro en {TheArea(hunch)}».",
            new("Hacerle caso", $"Media tanda se dedica a mirar {TheArea(hunch)}", 0.55, Area: hunch, Evidence: 24),
            new("Seguir el plan", "Lo apuntáis para otro día", 1)),
        _ => new("SPY", "Un rival lleva algo nuevo", "En el box de al lado han destapado un coche con piezas que nadie había visto.",
            new("Mandar a dos ingenieros", "Aprendes más de los rivales, con algo menos de trabajo en tu coche", 0.8, Scouting: 1),
            new("A lo nuestro", "La tanda sigue como estaba", 1)),
    };

    /// <summary>What happens in a session (null most quiet days): <paramref name="hidden"/>, an area with a problem nobody has seen.</summary>
    public static string? Draw(double roll, string? hidden)
    {
        if (roll > 0.7) return null;
        string[] pool = hidden != null ? new[] { "LEAK", "HUNCH", "SAND", "FLOOR", "HUNCH", "FLAG", "SPY" } : new[] { "LEAK", "SAND", "FLOOR", "FLAG", "SPY" };
        return pool[Math.Min(pool.Length - 1, (int)(roll / 0.7 * pool.Length))];
    }

    /// <summary>The driver's stat a plan asks for: steady laps, a quick one, or tyres that last.</summary>
    public static string StatFor(string focus) => focus switch { Setup => "pace", Race => "tyreManagement", _ => "consistency" };

    /// <summary>What a driver and his engineer make of a session (0.75–1.2): how good he is at it, how well the engineer reads it.</summary>
    public static double Reading(int driver, int setup) => Math.Clamp(0.15 + 0.008 * driver + 0.003 * setup, 0.75, 1.2);

    /// <summary>How far (seconds, whole width) the estimate of a rival's pace can be off.</summary>
    public static double Doubt(double scouting, bool hides) => 1.3 / (1 + 0.45 * scouting) * (hides ? 1.5 : 1);
}
