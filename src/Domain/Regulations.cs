using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DemoRacing.Domain;

/// <summary>
/// Which regulations exist. The ones the game ships with (<see cref="All"/>) are found by their id. The server's come
/// from Supabase and can be retouched at any time, so a league keeps its own copy of the ones it uses, stamped with
/// what they said that day ("v10#3f2a…"): <see cref="Get"/> finds a copy once the league that carries it has been read
/// (<see cref="Learn"/>), and a retouch never changes a league halfway.
/// </summary>
public static partial class Eras
{
    /// <summary>Apart, so that it fills from <see cref="All"/> once that exists.</summary>
    private static class Registry
    {
        public static readonly ConcurrentDictionary<string, Era> Known = new(All.ToDictionary(e => e.Id));
    }
    private static ConcurrentDictionary<string, Era> Known => Registry.Known;

    /// <summary>What a regulation says, the same text whatever order its pieces were written in.</summary>
    private static string Content(Era e) => JsonSerializer.Serialize(e with
    {
        Emphasis = CarDevelopment.Stats.ToDictionary(s => s, e.Weight),
        DepartmentGain = new[] { "AERO", "POWERTRAIN", "CHASSIS" }.ToDictionary(d => d, e.Gain),
        FacilityImpact = Enum.GetValues<Facility>().ToDictionary(f => f, e.Impact),
        Answers = e.Answers.OrderBy(a => a, StringComparer.Ordinal).ToList(),
    });

    /// <summary>The id a regulation has in the tables, without a league copy's stamp.</summary>
    public static string BaseId(string id) => id.IndexOf('#') is > 0 and var at ? id[..at] : id;

    /// <summary>The regulation of an id: that copy, else the game's own with that name, else the starting one.</summary>
    public static Era Get(string? id) =>
        id == null ? Known[StartId] : Known.TryGetValue(id, out var e) || Known.TryGetValue(BaseId(id), out e) ? e : Known[StartId];

    /// <summary>Copies carried by a league become findable by their id.</summary>
    public static void Learn(IEnumerable<Era> copies)
    {
        // Only stamped ones: nobody rewrites the game's own.
        foreach (var e in copies) if (e.Id.Contains('#')) Known.TryAdd(e.Id, e);
    }

    /// <summary>The copy a league keeps: the game's own as it is; anything else stamped with its content.</summary>
    public static Era Stamp(Era era)
    {
        string id = BaseId(era.Id), text = Content(era with { Id = id });
        if (All.FirstOrDefault(e => e.Id == id) is { } own && Content(own) == text) return own;
        var copy = era with { Id = $"{id}#{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8].ToLowerInvariant()}" };
        Known.TryAdd(copy.Id, copy);
        return copy;
    }

    /// <summary>
    /// The 3 proposals for the next regulation (never the current one), fixed by <paramref name="seed"/>: the likelier
    /// ones more often, and three times as often those that answer what broke the old one.
    /// </summary>
    public static List<Era> Candidates(IEnumerable<Era> library, string currentId, string? cause, string seed, Func<string, double> roll) =>
        library.Where(e => BaseId(e.Id) != BaseId(currentId) && e.Chance > 0)
            .OrderBy(e => -Math.Log(Math.Max(1e-9, roll(seed + BaseId(e.Id)))) / (e.Chance * (cause != null && e.Answers.Contains(cause) ? 3 : 1)))
            .ThenBy(e => e.Id, StringComparer.Ordinal).Take(3).ToList();
}

/// <summary>
/// Something that wears a regulation out. Each season it can add up to <see cref="PerSeason"/> points to the pressure
/// on the FIA: none while its measure is at <see cref="From"/>, all of them once it reaches <see cref="To"/> (which can
/// be the lower one: the fewer overtakes, the more boredom).
/// </summary>
public sealed record PressureCause(string Id, string Name, string Description, double PerSeason, double From, double To)
{
    public const string Dominance = "dominio", Boredom = "aburrimiento", Money = "dinero", Safety = "seguridad", Age = "desgaste";

    /// <summary>At this much pressure the FIA announces new regulations.</summary>
    public const double Full = 100;

    public static readonly IReadOnlyList<PressureCause> Default = new[]
    {
        // Share of the season's wins taken by one team.
        new PressureCause(Dominance, "Dominio", "Un solo equipo lo gana casi todo", 34, 0.35, 0.90),
        // Overtakes per car and race.
        new PressureCause(Boredom, "Aburrimiento", "Pocos adelantamientos en las carreras", 26, 8.5, 4.0),
        // Share of the teams with less than 10 M in cash.
        new PressureCause(Money, "Dinero", "Equipos con la caja casi vacía", 24, 0.05, 0.50),
        // Share of the cars that don't finish.
        new PressureCause(Safety, "Seguridad", "Demasiados accidentes y averías", 22, 0.07, 0.25),
        // Seasons under the same regulation: the first one adds little, each one more.
        new PressureCause(Age, "Desgaste", "El reglamento se va quedando viejo", 30, 0, 4),
    };

    /// <summary>Cash under which a team counts as out of money.</summary>
    public const long Broke = 10_000_000;

    /// <summary>Points one race adds, for this measure and a season of <paramref name="rounds"/> races.</summary>
    public double PerRace(double measure, int rounds) =>
        PerSeason * (Math.Abs(To - From) < 1e-9 ? 0 : Math.Clamp((measure - From) / (To - From), 0, 1)) / Math.Max(1, rounds);
}
