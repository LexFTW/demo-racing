using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>
/// The season calendar: which circuits a league races, in which order, and how each Grand Prix is called.
/// A league picks any subset; the rounds always follow <see cref="DefaultOrder"/> (the real season's order).
/// </summary>
public static class LeagueCalendar
{
    public sealed record Event(string TrackId, string Name, string Country, string CountryCode, bool FlyAway, int Month, int Day);

    /// <summary>Season order, as in the real calendar (Melbourne opens, Abu Dhabi closes).</summary>
    public static readonly IReadOnlyList<Event> Events = new[]
    {
        new Event("melbourne-circuit", "GP de Australia", "Australia", "AU", true, 3, 8),
        new Event("suzuka-circuit", "GP de Japón", "Japón", "JP", true, 3, 29),
        new Event("bahrain-circuit", "GP de Baréin", "Baréin", "BH", true, 4, 12),
        new Event("qiddiya-circuit", "GP de Arabia Saudí", "Arabia Saudí", "SA", true, 4, 19),
        new Event("barcelona-circuit", "GP de Barcelona-Catalunya", "España", "ES", false, 6, 14),
        new Event("austria-circuit", "GP de Austria", "Austria", "AT", false, 6, 28),
        new Event("silverstone-circuit", "GP de Gran Bretaña", "Reino Unido", "GB", false, 7, 5),
        new Event("spa-circuit", "GP de Bélgica", "Bélgica", "BE", false, 7, 26),
        new Event("monza-circuit", "GP de Italia", "Italia", "IT", false, 9, 6),
        new Event("madring-circuit", "GP de España", "España", "ES", false, 9, 13),
        new Event("austin-circuit", "GP de Estados Unidos", "Estados Unidos", "US", true, 10, 25),
        new Event("brasil-circuit", "GP de São Paulo", "Brasil", "BR", true, 11, 8),
        new Event("yasmarina-circuit", "GP de Abu Dabi", "Emiratos Árabes Unidos", "AE", true, 12, 6),
    };

    public static readonly IReadOnlyList<string> DefaultOrder = Events.Select(e => e.TrackId).ToList();

    private static readonly Dictionary<string, Event> ById = Events.ToDictionary(e => e.TrackId);

    /// <summary>Races no longer in the calendar: leagues that ran them still show them in their results.</summary>
    private static readonly Dictionary<string, Event> Past = new()
    {
        ["monaco-circuit"] = new Event("monaco-circuit", "GP de Mónaco", "Mónaco", "MC", false, 6, 7),
    };

    /// <summary>The circuit that took a withdrawn one's place, for the rounds a league has still to run.</summary>
    public static string Current(string trackId) => trackId == "monaco-circuit" ? "monza-circuit" : trackId;

    public static bool IsKnown(string trackId) => ById.ContainsKey(trackId);

    public static Event Get(string trackId) =>
        ById.TryGetValue(trackId, out var e) || Past.TryGetValue(trackId, out e) ? e : new Event(trackId, trackId, "", "", false, 7, 1);

    /// <summary>First year of a league's first season.</summary>
    public const int FirstYear = 2026;

    /// <summary>Paid to every team at each week's sponsor event.</summary>
    public const long SponsorEventFee = 300_000;

    /// <summary>
    /// A league's calendar from the circuits it picked: known ids only, no repeats, in season order.
    /// Nothing picked means the full calendar.
    /// </summary>
    public static List<string> Normalize(IEnumerable<string>? picked)
    {
        var set = new HashSet<string>((picked ?? Array.Empty<string>()).Select(Current));
        var list = DefaultOrder.Where(set.Contains).ToList();
        return list.Count > 0 ? list : DefaultOrder.ToList();
    }
}

/// <summary>Championship points: the current F1 scale (top ten score; no fastest-lap point since 2025).</summary>
public static class ChampionshipPoints
{
    public static readonly IReadOnlyList<int> Table = new[] { 25, 18, 15, 12, 10, 8, 6, 4, 2, 1 };

    public static int For(int position, bool retired) =>
        retired || position < 1 || position > Table.Count ? 0 : Table[position - 1];
}

/// <summary>
/// What a Grand Prix earns and costs a team. Every team starts a league equal, so income comes from
/// results: sponsors pay more the higher the team sits in the constructors' championship, a fixed share of
/// the TV rights, prize money per car by finishing position and a sponsor bonus for each car in the points.
/// Expenses: freight (a fly-away round costs double), running the weekend, tyres and pit stops, crash
/// repairs, and the share of both payrolls the round has to pay.
/// </summary>
public static class RaceEconomy
{
    public sealed record Line(string Label, long Amount);

    /// <summary>One of the team's cars in the result.</summary>
    public sealed record CarResult(int Position, bool Retired, int PitStops);

    public const long TvRights = 1_500_000;
    /// <summary>Sponsors before any race (and the middle of the scale).</summary>
    public const long SponsorBase = 3_500_000;
    /// <summary>Per place in the constructors' championship: the leader gets 5 steps above the base, the last 5 below.</summary>
    public const long SponsorStep = 100_000;
    public const long PointsBonus = 300_000;
    public const long FreightEurope = 900_000;
    public const long FreightFlyAway = 1_800_000;
    public const long WeekendOperations = 1_200_000;
    public const long PerPitStop = 60_000;
    public const long CrashRepair = 2_000_000;
    /// <summary>Weeks of staff wages between two rounds.</summary>
    public const int WeeksPerRound = 2;

    /// <summary>Prize money per car, P1..P22 (retired cars earn nothing).</summary>
    public static readonly IReadOnlyList<long> PrizeMoney = new long[]
    {
        3_000_000, 2_400_000, 2_000_000, 1_700_000, 1_500_000, 1_300_000, 1_150_000, 1_000_000, 900_000, 800_000,
        700_000, 620_000, 550_000, 500_000, 450_000, 400_000, 360_000, 320_000, 290_000, 260_000, 230_000, 200_000,
    };

    public static long Prize(int position, bool retired) =>
        retired || position < 1 ? 0 : PrizeMoney[Math.Min(position, PrizeMoney.Count) - 1];

    /// <param name="constructorsPosition">Where the team stands before the race (1..11); 0 = no race yet.</param>
    public static long Sponsors(int constructorsPosition) =>
        constructorsPosition <= 0 ? SponsorBase : SponsorBase + (6 - Math.Min(constructorsPosition, 11)) * SponsorStep;

    /// <param name="constructorsPosition">The team's place in the constructors' championship before this race (0 = first race).</param>
    /// <param name="staffWeekly">Staff wages per week (the committed staff payroll).</param>
    /// <param name="driverSeason">Driver wages per season (the committed driver payroll).</param>
    /// <param name="rounds">Races in the league's calendar (the driver payroll is spread over them).</param>
    /// <param name="sponsorLines">League teams: what their sponsor contracts pay this race (<see cref="DemoRacing.Domain.Sponsors"/>),
    /// in place of the generic sponsorship and its points bonus.</param>
    public static List<Line> For(int constructorsPosition, string trackId, IReadOnlyList<CarResult> cars, long staffWeekly, long driverSeason, int rounds, long facilitiesUpkeep = 0, double sponsorFactor = 1, IReadOnlyList<Line>? sponsorLines = null)
    {
        var lines = new List<Line>();
        if (sponsorLines != null) lines.AddRange(sponsorLines);
        else lines.Add(new(constructorsPosition > 0 ? $"Patrocinadores ({constructorsPosition}º en constructores)" : "Patrocinadores", (long)Math.Round(Sponsors(constructorsPosition) * sponsorFactor)));
        lines.Add(new("Derechos de TV", TvRights));
        long prizes = cars.Sum(c => Prize(c.Position, c.Retired));
        if (prizes > 0) lines.Add(new("Premios por posición", prizes));
        int scored = cars.Count(c => ChampionshipPoints.For(c.Position, c.Retired) > 0);
        if (scored > 0 && sponsorLines == null) lines.Add(new($"Bonus de patrocinador ({scored}× en los puntos)", scored * PointsBonus));

        bool flyAway = LeagueCalendar.Get(trackId).FlyAway;
        lines.Add(new(flyAway ? "Logística (fuera de Europa)" : "Logística", -(flyAway ? FreightFlyAway : FreightEurope)));
        lines.Add(new("Operativa del fin de semana", -WeekendOperations));
        int stops = cars.Sum(c => c.PitStops);
        if (stops > 0) lines.Add(new($"Neumáticos y paradas ({stops})", -stops * PerPitStop));
        int crashes = cars.Count(c => c.Retired);
        if (crashes > 0) lines.Add(new($"Reparaciones ({crashes} abandono{(crashes > 1 ? "s" : "")})", -crashes * CrashRepair));
        if (staffWeekly > 0) lines.Add(new("Nómina de personal", -staffWeekly * WeeksPerRound));
        if (driverSeason > 0) lines.Add(new("Nómina de pilotos", -driverSeason / Math.Max(1, rounds)));
        if (facilitiesUpkeep > 0) lines.Add(new("Mantenimiento de instalaciones", -facilitiesUpkeep));
        return lines;
    }
}

/// <summary>Championship tables from the race results.</summary>
public static class Standings
{
    /// <summary>One finish: who (driver key or team id), where, and the points it scored.</summary>
    public sealed record Finish(string Id, int Position, bool Retired, int Points);

    public sealed record Row(string Id, int Points, int Wins, int Podiums, int Best, int Races);

    /// <summary>Points, then wins, then podiums, then best finish (the F1 countback, simplified).</summary>
    public static List<Row> Table(IEnumerable<Finish> finishes) => finishes
        .GroupBy(f => f.Id)
        .Select(g => new Row(g.Key, g.Sum(f => f.Points), g.Count(f => !f.Retired && f.Position == 1),
            g.Count(f => !f.Retired && f.Position <= 3), g.Where(f => !f.Retired).Select(f => f.Position).DefaultIfEmpty(99).Min(),
            g.Count()))
        .OrderByDescending(r => r.Points).ThenByDescending(r => r.Wins).ThenByDescending(r => r.Podiums)
        .ThenBy(r => r.Best).ThenBy(r => r.Id, StringComparer.Ordinal)
        .ToList();
}
