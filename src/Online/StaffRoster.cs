using System.Collections.Generic;

namespace DemoRacing.Online;

/// <summary>
/// The real people of the 2026 grid that the staff market opens with: every race engineer (each driver's,
/// plus Aston Martin's second engineers) and the technical heads of the eleven teams. Sources: Motorsport.com
/// «Every race engineer in F1 2026», F1 Oversteer, team press packs and RACER (Cadillac's September 2026
/// signings). Ratings are the game's own estimate of each one's standing; birth years are approximate.
/// Everyone starts free in the market (the AI signs as before); fictional members fill the rest.
/// </summary>
public static class StaffRoster
{
    /// <summary>A real member: overall rating (the stats spread around it) and, for chiefs, their specialties.</summary>
    public sealed record Person(string First, string Last, string Country, int Born, int Overall, string[]? Specialties = null);

    public static readonly Dictionary<string, (string Code, string Name)> Countries = new()
    {
        ["GB"] = ("GB", "Reino Unido"), ["IT"] = ("IT", "Italia"), ["ES"] = ("ES", "España"), ["DE"] = ("DE", "Alemania"),
        ["FR"] = ("FR", "Francia"), ["US"] = ("US", "Estados Unidos"), ["GR"] = ("GR", "Grecia"), ["DK"] = ("DK", "Dinamarca"),
        ["NL"] = ("NL", "Países Bajos"), ["JP"] = ("JP", "Japón"), ["AU"] = ("AU", "Australia"), ["BR"] = ("BR", "Brasil"), ["PT"] = ("PT", "Portugal"),
    };

    private const string A = Department.Aero, C = Department.Chassis, P = Department.Powertrain;

    /// <summary>The race engineers of 2026 (team and driver in the comment).</summary>
    public static readonly Person[] RaceEngineers =
    {
        new("Gianpiero", "Lambiase", "GB", 1980, 92),   // Red Bull · Verstappen
        new("Peter", "Bonnington", "GB", 1975, 90),     // Mercedes · Antonelli
        new("Will", "Joseph", "GB", 1980, 86),          // McLaren · Norris
        new("Carlo", "Santi", "IT", 1965, 84),          // Ferrari · Hamilton
        new("Tom", "Stallard", "GB", 1978, 84),         // McLaren · Piastri
        new("Marcus", "Dudley", "GB", 1982, 82),        // Mercedes · Russell
        new("Bryan", "Bozzi", "IT", 1990, 80),          // Ferrari · Leclerc
        new("James", "Urwin", "GB", 1985, 78),          // Williams · Albon
        new("Chris", "Cronin", "GB", 1975, 78),         // Aston Martin · Alonso
        new("Gaëtan", "Jégo", "FR", 1988, 76),          // Williams · Sainz
        new("José Manuel", "López", "ES", 1983, 76),    // Audi · Bortoleto
        new("Josh", "Peckett", "GB", 1987, 76),         // Alpine · Gasly
        new("Richard", "Wood", "GB", 1985, 75),         // Red Bull · Hadjar
        new("Pierre", "Hamelin", "FR", 1982, 74),       // Racing Bulls · Lindblad
        new("Andrew", "Vizard", "GB", 1985, 74),        // Aston Martin · Alonso
        new("Gary", "Gannon", "US", 1972, 74),          // Aston Martin · Stroll
        new("Stuart", "Barlow", "GB", 1980, 74),        // Alpine · Colapinto
        new("John", "Howard", "GB", 1978, 74),          // Cadillac · Bottas
        new("Carlo", "Pasetti", "IT", 1985, 74),        // Cadillac · Pérez
        new("Alexandre", "Iliopoulos", "GR", 1985, 72), // Racing Bulls · Lawson
        new("Laura", "Müller", "DE", 1990, 72),         // Haas · Ocon
        new("Ronan", "O'Hare", "GB", 1983, 72),         // Haas · Bearman
        new("Steven", "Petrik", "US", 1988, 72),        // Audi · Hülkenberg
        new("Stephen", "Glass", "GB", 1980, 70),        // Aston Martin · Stroll
    };

    /// <summary>The technical heads of 2026 (team and role in the comment), with what they know best.</summary>
    public static readonly Person[] DepartmentChiefs =
    {
        new("Adrian", "Newey", "GB", 1958, 97, new[] { A, C }),          // Aston Martin · socio técnico y jefe de equipo
        new("James", "Allison", "GB", 1968, 92, new[] { A, C }),         // Mercedes · director técnico
        new("Rob", "Marshall", "GB", 1968, 90, new[] { C }),             // McLaren · director técnico y diseñador jefe
        new("Peter", "Prodromou", "GB", 1964, 89, new[] { A }),          // McLaren · director técnico de aerodinámica
        new("Pierre", "Waché", "FR", 1974, 88, new[] { C, A }),          // Red Bull · director técnico
        new("Hywel", "Thomas", "GB", 1975, 87, new[] { P }),             // Mercedes · director de motores
        new("Loïc", "Serra", "FR", 1972, 86, new[] { C }),               // Ferrari · director técnico de chasis
        new("Enrico", "Cardile", "IT", 1975, 85, new[] { C, A }),        // Aston Martin · director técnico
        new("Enrico", "Gualtieri", "IT", 1969, 84, new[] { P }),         // Ferrari · director técnico de motor
        new("James", "Key", "GB", 1972, 84, new[] { C, A }),             // Audi · director técnico
        new("Pat", "Symonds", "GB", 1953, 84, new[] { C, A }),           // Cadillac · consultor de ingeniería
        new("John", "Owen", "GB", 1968, 84, new[] { C }),                // Mercedes · director de diseño
        new("Ben", "Hodgkinson", "GB", 1975, 83, new[] { P }),           // Red Bull Ford · director técnico de motores
        new("Pat", "Fry", "GB", 1964, 82, new[] { C }),                  // Williams · director técnico
        new("David", "Sánchez", "FR", 1977, 82, new[] { A }),            // Alpine · director técnico ejecutivo
        new("Dan", "Fallows", "GB", 1973, 82, new[] { A }),              // Racing Bulls · director técnico
        new("Mark", "Temple", "GB", 1970, 82, new[] { A, C }),           // McLaren · director técnico de rendimiento
        new("Mike", "Elliott", "GB", 1974, 81, new[] { A }),             // Alpine · director técnico (CTO)
        new("Paul", "Monaghan", "GB", 1960, 81, new[] { C }),            // Red Bull · ingeniero jefe
        new("Stefan", "Dreyer", "DE", 1971, 80, new[] { P }),            // Audi · director técnico de motor
        new("Nick", "Chester", "GB", 1969, 80, new[] { C }),             // Cadillac · director técnico (CTO)
        new("Tim", "Goss", "GB", 1963, 80, new[] { C, P }),              // Racing Bulls · director técnico (CTO)
        new("Neil", "Houldey", "GB", 1975, 80, new[] { C }),             // McLaren · director técnico de ingeniería
        new("Giacomo", "Tortora", "IT", 1985, 78, new[] { C }),          // Mercedes · jefe de ingeniería
        new("Matt", "Harman", "GB", 1970, 78, new[] { C }),              // Williams · director técnico de ingeniería
        new("Andrea", "De Zordo", "IT", 1980, 78, new[] { C, A }),       // Haas · director técnico
        new("John", "McQuilliam", "GB", 1965, 76, new[] { C }),          // Cadillac · diseñador jefe
        new("Dave", "Robson", "GB", 1975, 76, new[] { C }),              // Williams · jefe de rendimiento del coche
        new("Gioacchino", "Vino", "IT", 1975, 76, new[] { A }),          // Aston Martin · aerodinamista jefe
        new("Eric", "Blandin", "FR", 1975, 76, new[] { A }),             // Cadillac · jefe de aerodinámica
        new("Jon", "Tomlinson", "GB", 1970, 75, new[] { A }),            // Cadillac · aerodinámica
        new("Craig", "Skinner", "GB", 1975, 75, new[] { C, A }),         // Cadillac · ingeniero jefe de desarrollo
        new("Guillaume", "Cattelani", "FR", 1980, 75, new[] { A }),      // Racing Bulls · director técnico adjunto
        new("Tom", "Coupland", "GB", 1980, 74, new[] { C }),             // Haas · diseñador jefe
        new("Eric", "Gandelin", "FR", 1975, 74, new[] { C }),            // Audi · diseñador jefe
    };
}
