using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>
/// The drivers' lives: every season they turn a year older, grow towards their potential while young, fade from
/// their mid thirties and, one day, retire; for each one who goes, a youngster comes up (a "regen").
/// </summary>
public static class Generations
{
    /// <summary>The year the first season of a league stands for: ages are counted from it.</summary>
    public const int FirstYear = 2026;
    public const int RetireFrom = 35;
    /// <summary>With no seat, a driver may give up before that.</summary>
    public const int GiveUpFrom = 30;

    /// <summary>
    /// How likely a driver is to announce this season that it is his last. By age, more without a seat or when
    /// he is no longer competitive, much less while he fights at the front.
    /// </summary>
    /// <param name="championshipPosition">His place in the drivers' championship (0 = hasn't raced).</param>
    public static double RetireChance(int age, bool seated, int overall, int championshipPosition, int season)
    {
        if (!seated && age is >= GiveUpFrom and < RetireFrom) return 0.12 + 0.03 * (age - GiveUpFrom);
        if (age < RetireFrom) return 0;
        double p = age switch { 35 => 0.08, 36 => 0.12, 37 => 0.18, 38 => 0.26, 39 => 0.36, 40 => 0.48, 41 => 0.58, 42 => 0.68, _ => 0.8 };
        if (!seated) p *= 1.8;
        else if (championshipPosition is >= 1 and <= 5) p *= 0.4;
        else if (overall < 80) p *= 1.4;
        // Nobody wants the grid emptied as soon as the league starts.
        if (season <= 1) p *= 0.5;
        return Math.Min(0.95, p);
    }

    /// <summary>
    /// What a year does to a stat, in points (not rounded): a share of the way to his potential while young,
    /// nothing in his prime, less from 33-35 on (each body has its year: <paramref name="longevity"/>, 0..1).
    /// Pace goes first; what comes with experience, last.
    /// </summary>
    public static double YearChange(string stat, int newAge, int value, int potential, double longevity, bool seated)
    {
        double share = newAge <= 19 ? 0.22 : newAge <= 22 ? 0.20 : newAge <= 25 ? 0.16 : newAge <= 28 ? 0.08 : 0;
        if (share > 0) return Math.Max(0, potential - value) * share * (seated ? 1 : 0.8);
        double past = newAge - (33 + longevity * 3);
        if (past < 0) return 0;
        double weight = stat switch { "pace" or "starts" => 1.2, "braking" => 1, "consistency" or "tyreManagement" => 0.4, _ => 0.7 };
        return -Math.Min(3, 0.6 + 0.3 * past) * weight;
    }

    // ---------- Youngsters ----------

    private const string Prefix = "regen-";
    public static bool IsRegen(string key) => key.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// The key of a new youngster. Everything about him comes out of it, so the server, the phones and the race
    /// always see the same driver. <paramref name="inherited"/>: the stat he takes after the one who retires.
    /// </summary>
    public static string KeyFor(double roll, string inherited) =>
        $"{Prefix}{(uint)(roll * uint.MaxValue):x8}-{Math.Max(0, Array.IndexOf(Stats, inherited))}";

    private static readonly string[] Stats = { "pace", "braking", "racecraft", "defending", "consistency", "tyreManagement", "starts" };

    /// <summary>A youngster as he arrives: roster-scale stats now and at his best.</summary>
    public sealed record Youngster(string Key, string FirstName, string LastName, string Country, string CountryName, int Age,
        IReadOnlyDictionary<string, int> Now, IReadOnlyDictionary<string, int> Best)
    {
        private static int Rate(IReadOnlyDictionary<string, int> s) => (int)Math.Round(s["pace"] * 0.4 + s.Values.Average() * 0.6);
        public int Overall => Rate(Now);
        public int Potential => Rate(Best);
    }

    public static Youngster? Create(string key)
    {
        var parts = key.Split('-');
        if (!IsRegen(key) || parts.Length != 3 || !uint.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint seed)) return null;
        int likes = int.TryParse(parts[2], out int i) && i >= 0 && i < Stats.Length ? i : 0;
        // A small generator of our own: the same numbers on every device, for ever.
        uint x = seed * 2654435761u + 0x9E3779B9u;
        double Next()
        {
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            if (x == 0) x = 0x9E3779B9u;
            return x / (uint.MaxValue + 1.0);
        }
        for (int k = 0; k < 5; k++) Next();
        var country = Countries[(int)(Next() * Countries.Length)];
        string first = country.First[(int)(Next() * country.First.Length)], last = country.Last[(int)(Next() * country.Last.Length)];
        int age = 17 + (int)(Next() * 2);
        // Most are decent, some good, and a star once in a while.
        double luck = Next(), within = Next();
        double best = luck < 0.42 ? 79 + 5 * within : luck < 0.80 ? 84 + 5 * within : luck < 0.95 ? 88 + 4 * within : 92 + 4 * within;
        double ready = 13 + 5 * Next();
        var now = new Dictionary<string, int>();
        var peak = new Dictionary<string, int>();
        for (int s = 0; s < Stats.Length; s++)
        {
            double own = best - 1 + (Next() - 0.5) * 8 + (s == likes ? 3 : 0);
            peak[Stats[s]] = (int)Math.Round(Math.Clamp(own, 60, 99));
            now[Stats[s]] = (int)Math.Round(Math.Clamp(own - ready - (Next() - 0.5) * 5, 50, 95));
        }
        return new Youngster(key, first, last, country.Code, country.Name, age, now, peak);
    }

    /// <summary>The youngster as the simulation wants him, before any growth (that comes as trained points).</summary>
    public static Driver? AsDriver(string key)
    {
        if (Create(key) is not { } y) return null;
        int S(string k) => RosterEntry.Scale(y.Now[k]);
        uint h = uint.Parse(key.Split('-')[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Driver(Id: key, TeamId: "", Name: $"{y.FirstName} {y.LastName}", Number: 2 + (int)(h % 97),
            Skill: 1 + (y.Now["pace"] - RosterEntry.GridAverage) * RosterEntry.SkillPerPoint, Riskiness: 0.3 + h % 50 / 100.0,
            Abilities: new DriverAbilities(Pace: S("pace"), Braking: S("braking"), Racecraft: S("racecraft"), Defending: S("defending"),
                Consistency: S("consistency"), TyreManagement: S("tyreManagement"), Aggression: 40 + (int)(h % 31), Starts: S("starts")),
            Country: y.Country, Overall: y.Overall) { Key = key };
    }

    private sealed record Land(string Code, string Name, string[] First, string[] Last);

    private static readonly Land[] Countries =
    {
        new("GB", "Reino Unido", new[] { "Harry", "Callum", "Alfie", "Reece", "Toby", "Ewan", "Jude", "Freddie" }, new[] { "Whitlock", "Ashdown", "Pemberton", "Marlowe", "Thackeray", "Holloway", "Redfern", "Carrick" }),
        new("ES", "España", new[] { "Marc", "Iker", "Adrián", "Pau", "Gonzalo", "Unai", "Izan", "Álex" }, new[] { "Belmonte", "Ferrándiz", "Arrieta", "Montalbán", "Segarra", "Olmedo", "Quiroga", "Casals" }),
        new("IT", "Italia", new[] { "Matteo", "Lorenzo", "Tommaso", "Edoardo", "Nicolò", "Pietro", "Gabriele", "Riccardo" }, new[] { "Bellandi", "Mazzanti", "Corsaro", "Vitelli", "Rinaldini", "Fabbriani", "Lombardini", "Tosetti" }),
        new("FR", "Francia", new[] { "Théo", "Louis", "Maxime", "Antoine", "Baptiste", "Gabin", "Rémi", "Clément" }, new[] { "Vasseau", "Delcourt", "Marchand", "Rochefort", "Aubrac", "Chevrel", "Lamarque", "Tessier" }),
        new("DE", "Alemania", new[] { "Jannik", "Finn", "Moritz", "Lukas", "Till", "Jonas", "Emil", "Fabian" }, new[] { "Reichelt", "Brandner", "Hollstein", "Kaltenbach", "Seidel", "Wieland", "Osterkamp", "Lindauer" }),
        new("NL", "Países Bajos", new[] { "Daan", "Sem", "Thijs", "Bram", "Joost", "Ruben", "Lars", "Stijn" }, new[] { "van Dalen", "Hoekstra", "de Graaf", "Vermaat", "Kuipers", "ter Horst", "Brouwer", "Zeeman" }),
        new("BR", "Brasil", new[] { "João", "Rafael", "Thiago", "Davi", "Vinícius", "Murilo", "Heitor", "Caetano" }, new[] { "Figueira", "Tavares", "Monteiro", "Azevedo", "Peixoto", "Barreto", "Sampaio", "Valadão" }),
        new("AR", "Argentina", new[] { "Lautaro", "Tomás", "Facundo", "Joaquín", "Bautista", "Santino", "Ramiro", "Ignacio" }, new[] { "Echeverri", "Bianchetti", "Sosa", "Paredes", "Ledesma", "Galván", "Ferreyra", "Olivera" }),
        new("MX", "México", new[] { "Emiliano", "Diego", "Santiago", "Leonardo", "Patricio", "Rodrigo", "Andrés", "Iker" }, new[] { "Villaseñor", "Arriaga", "Montemayor", "Cárdenas", "Zepeda", "Garza", "Treviño", "Olvera" }),
        new("US", "Estados Unidos", new[] { "Mason", "Tyler", "Carter", "Logan", "Wyatt", "Chase", "Dylan", "Hunter" }, new[] { "Callahan", "Prescott", "Whitaker", "Dalton", "Mercer", "Holbrook", "Langley", "Sutter" }),
        new("AU", "Australia", new[] { "Jack", "Cooper", "Riley", "Lachlan", "Flynn", "Angus", "Zane", "Heath" }, new[] { "Barrowman", "Kingsley", "Ferris", "Maddock", "Tully", "Winslow", "Harcourt", "Dempsey" }),
        new("JP", "Japón", new[] { "Haruto", "Ren", "Sota", "Kaito", "Riku", "Daiki", "Takumi", "Yuma" }, new[] { "Fujimori", "Kurosawa", "Ishida", "Hayashi", "Morikawa", "Tachibana", "Okabe", "Shirai" }),
        new("FI", "Finlandia", new[] { "Aleksi", "Eetu", "Joona", "Niko", "Otso", "Veeti", "Lauri", "Onni" }, new[] { "Kallio", "Rantanen", "Virtala", "Salmela", "Hakola", "Niemelä", "Korpela", "Lehtola" }),
        new("DK", "Dinamarca", new[] { "Magnus", "Oliver", "Emil", "Frederik", "Mikkel", "Noah", "Malthe", "Anton" }, new[] { "Skovgaard", "Lauridsen", "Bjerre", "Toft", "Kjeldsen", "Ravn", "Dalgaard", "Friis" }),
        new("IN", "India", new[] { "Arjun", "Vihaan", "Kabir", "Rohan", "Aarav", "Ishaan", "Dev", "Nikhil" }, new[] { "Malhotra", "Iyer", "Chaudhary", "Bhandari", "Deshmukh", "Sethi", "Rathore", "Menon" }),
        new("CN", "China", new[] { "Haoran", "Yichen", "Zihan", "Junjie", "Minghao", "Ruibo", "Tianyu", "Weilin" }, new[] { "Shen", "Liang", "Fang", "Gao", "Luo", "Xie", "Tang", "Qiu" }),
    };
}
