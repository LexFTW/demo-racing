using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// The season on the on-device server: the calendar, race results, championship points and each team's
/// race income and expenses (<see cref="RaceEconomy"/>). The last round closes the league.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>The races of the league's current season.</summary>
    private List<RaceReportResponse> RacesOf(string leagueId)
    {
        int season = _s.Leagues.FirstOrDefault(l => l.Id == leagueId)?.SeasonNumber ?? 1;
        return _s.Races.Where(r => r.LeagueId == leagueId && r.Season == season).OrderBy(r => r.Round).ToList();
    }

    public Task<ApiResult<SeasonResponse>> GetSeason(string leagueId)
    {
        Sync(leagueId);
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<SeasonResponse>("Liga"));
        return Done(ApiResult<SeasonResponse>.Ok(BuildSeason(league)));
    }

    private SeasonResponse BuildSeason(LeagueResponse league)
    {
        var races = RacesOf(league.Id);
        int next = races.Count + 1;
        var calendar = league.Calendar.Select((trackId, i) =>
        {
            var e = LeagueCalendar.Get(trackId);
            var race = races.FirstOrDefault(r => r.Round == i + 1);
            var winner = race?.Classification.FirstOrDefault(c => c.Position == 1 && !c.Retired);
            return new CalendarRound
            {
                Round = i + 1,
                TrackId = trackId,
                Name = e.Name,
                Country = e.Country,
                Status = race != null ? RoundStatus.Done : i + 1 == next ? RoundStatus.Next : RoundStatus.Upcoming,
                WinnerDriverId = winner?.DriverId,
                WinnerTeamId = winner?.TeamId,
            };
        }).ToList();

        var entries = races.SelectMany(r => r.Classification).ToList();
        // A driver's team: the one he raced for last.
        var lastTeam = new Dictionary<string, string>();
        foreach (var e in entries) lastTeam[e.DriverId] = e.TeamId;
        var drivers = Standings.Table(entries.Select(e => new Standings.Finish(e.DriverId, e.Position, e.Retired, e.Points)))
            .Select((r, i) => Row(r, i, lastTeam.TryGetValue(r.Id, out var t) ? t : "")).ToList();
        var teams = Standings.Table(entries.Select(e => new Standings.Finish(e.TeamId, e.Position, e.Retired, e.Points)))
            .Select((r, i) => Row(r, i, r.Id)).ToList();
        // Teams that haven't scored yet still appear (at the back) once the season has started.
        if (races.Count > 0)
            foreach (var t in Teams.All.Where(t => teams.All(x => x.Id != t.Id)))
                teams.Add(new StandingRow { Position = teams.Count + 1, Id = t.Id, TeamId = t.Id, Best = 99 });

        return new SeasonResponse
        {
            LeagueId = league.Id, Season = league.SeasonNumber, Calendar = calendar, NextRound = next, Drivers = drivers, Teams = teams, Races = races,
            History = _s.History.Where(h => h.LeagueId == league.Id).OrderBy(h => h.Season).ToList(),
        };
    }

    private static StandingRow Row(Standings.Row r, int index, string teamId) => new()
    {
        Position = index + 1, Id = r.Id, TeamId = teamId, Points = r.Points, Wins = r.Wins, Podiums = r.Podiums, Best = r.Best,
    };

    public Task<ApiResult<RaceReportResponse>> SubmitRaceResult(string leagueId, RaceResultRequest req)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<RaceReportResponse>("Liga"));
        if (league.Status != LeagueStatus.Season) return Done(Conflict<RaceReportResponse>("Solo puntúan las carreras de la temporada"));
        int next = RacesOf(leagueId).Count + 1;
        if (req.Round != next) return Done(Conflict<RaceReportResponse>($"La siguiente carrera es la ronda {next}"));
        ExpireMessages(league, preOfNextRace: true);
        if (next > league.Calendar.Count) return Done(Conflict<RaceReportResponse>("La temporada ha terminado"));
        if (req.TrackId != league.Calendar[next - 1])
            return Done(Invalid<RaceReportResponse>($"La ronda {next} se corre en {LeagueCalendar.Get(league.Calendar[next - 1]).Name}"));
        var entries = req.Entries ?? new List<RaceEntry>();
        if (entries.Count == 0) return Done(Invalid<RaceReportResponse>("El resultado no tiene coches"));
        if (entries.Select(e => e.Position).Distinct().Count() != entries.Count || entries.Any(e => e.Position < 1 || e.Position > entries.Count))
            return Done(Invalid<RaceReportResponse>("Las posiciones del resultado no son válidas"));
        if (entries.Select(e => e.DriverId).Distinct().Count() != entries.Count || entries.Any(e => string.IsNullOrEmpty(e.DriverId)))
            return Done(Invalid<RaceReportResponse>("Un piloto aparece dos veces en el resultado"));

        var classification = entries.OrderBy(e => e.Position).Select(e => new RaceEntry
        {
            CarId = e.CarId, TeamId = e.TeamId, DriverId = e.DriverId, Position = e.Position,
            Retired = e.Retired, PitStops = Math.Max(0, e.PitStops),
            FailedPart = e.Retired && Enum.TryParse<CarPartType>(e.FailedPart, out _) ? e.FailedPart : null,
            Grid = Math.Clamp(e.Grid, 0, entries.Count), BestLapMs = Math.Clamp(e.BestLapMs, 0, 600_000), Laps = Math.Max(0, e.Laps),
            Overtakes = Math.Clamp(e.Overtakes, 0, 200), Mistakes = Math.Clamp(e.Mistakes, 0, 200), Penalties = Math.Clamp(e.Penalties, 0, 50),
        }).ToList();

        var scored = league.Rules.Score(classification.Select(c => (c.Position, c.Retired, c.Grid, c.BestLapMs)).ToList(), next == league.Calendar.Count);
        for (int i = 0; i < classification.Count; i++) classification[i].Points = scored[i];

        // Sponsors pay by their contracts (computer-run teams have filled their places by now).
        RunAiSponsors(league);
        var standing = BuildSeason(league).Teams.ToDictionary(t => t.Id, t => t.Position);
        var finances = new List<TeamRaceFinances>();
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == leagueId))
        {
            var cars = classification.Where(c => c.TeamId == team.TeamId).ToList();
            var lines = RaceEconomy.For(next == 1 ? 0 : standing.GetValueOrDefault(team.TeamId), req.TrackId,
                cars.Select(c => new RaceEconomy.CarResult(c.Position, c.Retired, c.PitStops)).ToList(),
                0, team.Finances.DriverPayroll.Committed, league.Calendar.Count, Upkeep(team), Eras.SponsorFactor(Level(team, Facility.Offices), Eras.Get(league.EraId)),
                SponsorRace(league, team, next == 1 ? 0 : standing.GetValueOrDefault(team.TeamId), cars));
            // The fuel contract: the supplier pays, or the team pays it.
            if (SupplierOf(team) is { PerRace: not 0 } fuel) lines.Add(new RaceEconomy.Line($"Combustible · {fuel.Name}", fuel.PerRace));
            if (AcademyCost(team) is > 0 and var school) lines.Add(new RaceEconomy.Line("Academia de pilotos", -school));
            long net = lines.Sum(l => l.Amount);
            team.Finances.Balance += net;
            finances.Add(new TeamRaceFinances
            {
                LeagueTeamId = team.Id,
                TeamId = team.TeamId,
                Lines = lines.Select(l => new MoneyLine { Label = l.Label, Amount = l.Amount }).ToList(),
                Income = lines.Where(l => l.Amount > 0).Sum(l => l.Amount),
                Expenses = -lines.Where(l => l.Amount < 0).Sum(l => l.Amount),
                Net = net,
                BalanceAfter = team.Finances.Balance,
                Points = cars.Sum(c => c.Points),
            });
        }

        var report = new RaceReportResponse
        {
            Id = NewId(), LeagueId = leagueId, Season = league.SeasonNumber, Round = next, TrackId = req.TrackId, CreatedAt = Now(),
            Classification = classification, Finances = finances,
        };
        _s.Races.Add(report);
        // The engineers analyse the car against the grid before the factories move on.
        AnalyseRace(league, next, req.TrackId, classification);
        GrantTunnelHours(league);
        AwardExperience(league, classification);
        RunAcademies(league, next);
        // Form eases back after every race; then the people in each team have their say about it.
        EaseForm(leagueId);
        PostRaceMessages(league, next, classification);
        var built = AdvanceFactories(leagueId, classification);
        StaffAfterRace(league, next);
        IssuesAfterRace(league);
        foreach (var (teamId, parts) in built)
            Publish(leagueId, "PartsBuilt", new { leagueTeamId = teamId, parts });
        AddPressure(league, classification);
        CloseEraVoteIfDue(league, next);
        RaiseRequests(league, next);
        if (next == (league.Calendar.Count + 1) / 2) AnnounceRetirements(league);
        if (next == league.Calendar.Count - 2) NotifyExpiringSoon(league);
        if (next == league.Calendar.Count)
        {
            // The season is over: the constructors' prizes are paid and next season's bonuses known (the
            // game celebrates both), then the contract window opens.
            var final = BuildSeason(league);
            PayConstructorsPrizes(league, final);
            JudgeObjectives(league, final);
            AwardSeasonBonuses(league, final);
            league.Status = LeagueStatus.Offseason;
            OpenContractWindow(league);
            JudgeRegulation(league);
            OpenRuleVoteIfDue(league);
        }
        Commit();
        Publish(leagueId, "RaceResultRecorded", new { round = next, trackId = req.TrackId });
        if (league.Status == LeagueStatus.Offseason) Publish(leagueId, "LeagueStageChanged", new { status = league.Status });
        return Done(ApiResult<RaceReportResponse>.Ok(report));
    }
}
