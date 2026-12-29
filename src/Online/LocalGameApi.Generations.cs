using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// The drivers' lives in a league (<see cref="Generations"/>): at mid-season the veterans who leave say so, and
/// when the new season begins everybody is a year older, the ones who said goodbye are gone and as many youngsters
/// join the free agents.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>Leagues saved before drivers aged: his real age if the roster knows it, plus the seasons raced.</summary>
    private void EnsureAge(LeagueDriverResponse d)
    {
        if (d.Age > 0) return;
        int born = Drivers.Find(d.DriverId)?.BirthYear ?? 0;
        int first = born > 0 ? Generations.FirstYear - born : AgeOf(d);
        int season = _s.Leagues.FirstOrDefault(l => l.Id == d.LeagueId)?.SeasonNumber ?? 1;
        d.Age = first + Math.Max(0, season - 1);
        d.XpRate = DriverProgression.XpRate(d.Age, Roll(d.DriverId + "xp"));
    }

    private List<LeagueDriverResponse> ActiveDrivers(LeagueResponse league)
    {
        var list = _s.Drivers.Where(d => d.LeagueId == league.Id && d.RetiredSeason == 0).ToList();
        foreach (var d in list) { EnsureAge(d); EnsureProgression(d); }
        return list;
    }

    /// <summary>Drivers a league keeps on the market, seats included.</summary>
    private const int PoolSize = 34;

    /// <summary>What a team sees in a driver: his rating and, if he is young, part of what he may become.</summary>
    private static double Prospect(LeagueDriverResponse d) =>
        d.Overall + (AgeOf(d) <= 24 ? 0.25 * Math.Max(0, d.Potential - d.Overall) : 0) - (d.Retiring ? 3 : 0);

    /// <summary>Half way through the season: who says it is his last (time enough to look for somebody else).</summary>
    private void AnnounceRetirements(LeagueResponse league)
    {
        var places = BuildSeason(league).Drivers.ToDictionary(r => r.Id, r => r.Position);
        var going = new List<LeagueDriverResponse>();
        foreach (var d in ActiveDrivers(league).Where(d => !d.Retiring))
        {
            bool seated = TeamOfDriver(league.Id, d.DriverId) != null;
            double chance = Generations.RetireChance(d.Age, seated, d.Overall, places.GetValueOrDefault(d.DriverId), league.SeasonNumber);
            if (Roll($"{league.Id}|{league.SeasonNumber}|{d.DriverId}|retire") >= chance) continue;
            d.Retiring = true;
            going.Add(d);
        }
        if (going.Count == 0) return;
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            foreach (var d in going.Where(d => team.DriverIds.Contains(d.DriverId)))
                Notify(team, "driver", DriverName(d), $"{DriverName(d)} se retira",
                    $"«A mis {d.Age} años, esta será mi última temporada. Quiero disfrutar de las carreras que quedan y despedirme bien.» Correrá hasta el final: tienes media temporada para pensar quién ocupará su asiento.",
                    "contracts");
            var others = going.Where(d => !team.DriverIds.Contains(d.DriverId)).OrderByDescending(d => d.Overall).Take(5)
                .Select(d => $"{DriverName(d)} ({d.Age}{(TeamOfDriver(league.Id, d.DriverId) is { } his ? $", {TeamName(his)}" : "")})").ToList();
            if (others.Count > 0)
                Notify(team, "hq", "Dirección deportiva", others.Count == 1 ? "Un piloto anuncia su retirada" : $"{others.Count} pilotos anuncian su retirada",
                    $"Lo dejan al acabar la temporada: {string.Join(", ", others)}.", "contracts");
        }
        Publish(league.Id, "RetirementsAnnounced", new { count = going.Count });
    }

    /// <summary>The new season begins: those who said goodbye go, youngsters come, and the rest are a year older.</summary>
    private void TurnOfTheYear(LeagueResponse league)
    {
        var active = ActiveDrivers(league);
        var retired = active.Where(d => d.Retiring).ToList();
        foreach (var d in retired)
        {
            d.Retiring = false;
            d.RetiredSeason = league.SeasonNumber - 1;
            d.SeasonBonus = 0;
            d.SeasonBonusReason = null;
        }
        var news = new Dictionary<string, string>();
        foreach (var d in active.Except(retired))
            if (AgeAYear(league, d, TeamOfDriver(league.Id, d.DriverId)) is { } what) news[d.DriverId] = what;

        var arrived = new List<LeagueDriverResponse>();
        NewAcademyYear(league, news);
        // As many come as are missing: those who leave the academies count too, and if there are too many for the
        // seats, the ones nobody wants look for a career elsewhere.
        int market = active.Except(retired).Count(OnMarket), missing = Math.Clamp(PoolSize - market, 0, retired.Count);
        var seated = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).SelectMany(t => t.DriverIds).ToHashSet();
        foreach (var d in active.Except(retired).Where(d => OnMarket(d) && !seated.Contains(d.DriverId) && d.Age >= 22).OrderBy(Prospect).Take(Math.Max(0, market - PoolSize - 2)))
            d.RetiredSeason = league.SeasonNumber - 1;
        foreach (var d in retired.OrderByDescending(d => d.Overall).Take(missing))
        {
            // The youngster takes after him in what he did best.
            string best = DriverStatKeys.OrderByDescending(k => d.Stats.GetValueOrDefault(k)).First();
            string key = Generations.KeyFor(Roll($"{league.Id}|{league.SeasonNumber}|{d.DriverId}|regen"), best);
            if (_s.Drivers.Any(x => x.LeagueId == league.Id && x.DriverId == key) || Generations.Create(key) is not { } y) continue;
            var young = ToLeagueDriver(y, league.Id);
            _s.Drivers.Add(young);
            arrived.Add(young);
        }

        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            var mine = team.DriverIds.Where(news.ContainsKey).Select(id => news[id]).ToList();
            if (mine.Count > 0) Notify(team, "hq", "Dirección deportiva", "Tus pilotos, un año después", string.Join(" ", mine), "drivers");
            if (arrived.Count > 0)
                Notify(team, "hq", "Dirección deportiva", arrived.Count == 1 ? "Llega un joven piloto" : $"Llegan {arrived.Count} jóvenes pilotos",
                    $"Nueva generación entre los agentes libres: {string.Join(", ", arrived.OrderByDescending(d => d.Potential).Take(5).Select(d => $"{DriverName(d)} ({d.Age}, {d.Identity.Country.Name}; {PotentialText(d)})"))}.", "contracts");
        }
        if (arrived.Count > 0) Publish(league.Id, "DriversAdded", new { count = arrived.Count });
    }

    /// <summary>What the scouts say of a youngster: a range around his potential, not the exact figure.</summary>
    public static string PotentialText(LeagueDriverResponse d)
    {
        int low = d.Potential - 2 - (int)(Roll(d.DriverId + "low") * 5), high = d.Potential + 2 + (int)(Roll(d.DriverId + "high") * 5);
        return $"potencial {Math.Max(d.Overall, low)}–{Math.Min(99, high)}";
    }

    /// <summary>A birthday: he grows or fades (<see cref="Generations.YearChange"/>). What to tell his manager, or null.</summary>
    private static string? AgeAYear(LeagueResponse league, LeagueDriverResponse d, LeagueTeamResponse? team)
    {
        d.Age++;
        d.XpRate = DriverProgression.XpRate(d.Age, Roll(d.DriverId + "xp"));
        int before = d.Overall;
        double longevity = Roll(d.DriverId + "longevity");
        foreach (string k in DriverStatKeys)
        {
            int value = d.Stats.GetValueOrDefault(k), potential = d.PotentialStats.GetValueOrDefault(k);
            double change = Generations.YearChange(k, d.Age, value, potential, longevity, d.Salary > 0 || d.AcademyTeamId != null);
            if (team != null && change < 0 && Has(team, Facility.Simulator, "AGE")) change *= 0.5;
            if (team != null && change > 0 && d.Age <= 25 && Has(team, Facility.Simulator, "YOUNG")) change *= 1.3;
            // The fraction is a chance of one more point.
            int points = (int)Math.Truncate(change);
            if (Roll($"{league.Id}|{league.SeasonNumber}|{d.DriverId}|{k}|year") < Math.Abs(change - points)) points += Math.Sign(change);
            if (points == 0) continue;
            points = Math.Clamp(value + points, 40, 99) - value;
            d.Stats[k] = value + points;
            d.Trained[k] = d.Trained.GetValueOrDefault(k) + points;
            // What the years take doesn't come back with training.
            if (points < 0) d.PotentialStats[k] = Math.Max(d.Stats[k], potential + points);
        }
        d.Overall = DriverProgression.Overall(d.BaseOverall, d.Trained, DriverStatKeys);
        d.Potential = d.Overall < before ? Math.Max(d.Overall, d.Potential + d.Overall - before) : Math.Max(d.Potential, d.Overall);
        d.MarketValue = MarketValue(d.Overall);
        string name = $"{d.Identity.FirstName} {d.Identity.LastName}";
        return d.Overall > before ? $"{name} cumple {d.Age} y sigue creciendo: su media pasa de {before} a {d.Overall}."
            : d.Overall < before ? $"{name} cumple {d.Age} y los años empiezan a notarse: su media pasa de {before} a {d.Overall}." : null;
    }

    private static LeagueDriverResponse ToLeagueDriver(Generations.Youngster y, string leagueId) => new()
    {
        Id = $"{leagueId}:{y.Key}", DriverId = y.Key, LeagueId = leagueId, Age = y.Age,
        Identity = new DriverIdentity
        {
            FirstName = y.FirstName, LastName = y.LastName, Country = new Country { Code = y.Country, Name = y.CountryName },
            DateOfBirth = $"{Generations.FirstYear - y.Age}-06-01",
        },
        Stats = y.Now.ToDictionary(kv => kv.Key, kv => kv.Value), PotentialStats = y.Best.ToDictionary(kv => kv.Key, kv => kv.Value),
        Overall = y.Overall, BaseOverall = y.Overall, Potential = y.Potential,
        XpRate = DriverProgression.XpRate(y.Age, Roll(y.Key + "xp")), Form = y.Now.Keys.ToDictionary(k => k, _ => 0), MarketValue = MarketValue(y.Overall),
    };
}
