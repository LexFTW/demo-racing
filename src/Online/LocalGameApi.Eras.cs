using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// Seasons and eras on the on-device server. Seasons follow one another (off-season prize money, the
/// season's development money). When the pressure on the FIA fills up (LocalGameApi.Rules) the next season is the
/// regulation's last: in it the managers vote between three proposals (the AI teams vote for what suits their
/// facilities); the vote closes at mid-season so the teams can prepare the new car, and at the end of the
/// season the new era resets every car to its prepared Mk1 parts.
/// </summary>
public sealed partial class LocalGameApi
{
    private StoredVote? VoteOf(LeagueResponse league) =>
        _s.EraVotes.FirstOrDefault(v => v.LeagueId == league.Id && v.Season == league.SeasonNumber);

    /// <summary>Opens the vote when the season is the last of its era (idempotent).</summary>
    private void OpenEraVoteIfDue(LeagueResponse league)
    {
        if (league.EraLastSeason != league.SeasonNumber || VoteOf(league) != null || league.NextEraId != null) return;
        var candidates = Eras.Candidates(Rulebook.Eras, league.EraId, league.EraCause, league.Id + league.SeasonNumber, Roll);
        if (candidates.Count == 0) candidates = Eras.Candidates(Eras.All, league.EraId, league.EraCause, league.Id + league.SeasonNumber, Roll);
        _s.EraVotes.Add(new StoredVote
        {
            LeagueId = league.Id,
            Season = league.SeasonNumber,
            Candidates = candidates.Select(e => Adopt(league, e)).ToList(),
            ClosesAfterRound = Math.Max(1, (league.Calendar.Count + 1) / 2),
        });
        Publish(league.Id, "EraVoteOpened", new { season = league.SeasonNumber });
        PushAll(league, PushKind.Decisions, "Se vota el próximo reglamento", _ => $"Hay {candidates.Count} propuestas. La votación se cierra tras la ronda {Math.Max(1, (league.Calendar.Count + 1) / 2)}.", "rules");
    }

    /// <summary>After a race: closes the vote at mid-season (the AI teams cast theirs) and fixes the next era.</summary>
    private void CloseEraVoteIfDue(LeagueResponse league, int roundJustRaced)
    {
        OpenEraVoteIfDue(league);
        var vote = VoteOf(league);
        if (vote == null || vote.Winner != null || roundJustRaced < vote.ClosesAfterRound) return;
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t) && !vote.Votes.ContainsKey(t.Id)))
            vote.Votes[team.Id] = AiVote(team, vote.Candidates);
        var tally = vote.Candidates.ToDictionary(c => c, c => vote.Votes.Values.Count(v => v == c));
        vote.Winner = vote.Candidates.OrderByDescending(c => tally[c]).ThenBy(c => Roll(league.Id + "tie" + c)).First();
        league.NextEraId = vote.Winner;
        var era = Eras.Get(vote.Winner);
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && !IsAiTeam(t)))
            Notify(team, "hq", "FIA", $"Reglamento de la temporada {league.SeasonNumber + 1}: {era.Name}",
                $"{era.Description} En carrera: {era.Race.Summary}. Ya puedes preparar el coche nuevo en la fábrica.", "rules");
        Publish(league.Id, "EraVoteClosed", new { eraId = vote.Winner, from = league.SeasonNumber + 1 });
    }

    /// <summary>An AI team votes for the era that values the facilities it has built (a little at random).</summary>
    private string AiVote(LeagueTeamResponse team, List<string> candidates) => candidates
        .OrderByDescending(c => Enum.GetValues<Facility>().Sum(f => Eras.Get(c).Impact(f) * (Level(team, f) - Eras.StartLevel))
            + Roll(team.Id + c) * 1.5)
        .First();

    public Task<ApiResult<EraResponse>> GetEra(string leagueId, string? leagueTeamId)
    {
        Sync(leagueId);
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<EraResponse>("Liga"));
        if (league.Status is LeagueStatus.Preseason or LeagueStatus.Season) OpenEraVoteIfDue(league);
        OpenRuleVoteIfDue(league);
        return Done(ApiResult<EraResponse>.Ok(EraView(league, leagueTeamId)));
    }

    private EraResponse EraView(LeagueResponse league, string? leagueTeamId)
    {
        var vote = VoteOf(league);
        return new EraResponse
        {
            LeagueId = league.Id,
            EraId = league.EraId,
            Season = league.SeasonNumber,
            EraStartSeason = league.EraStartSeason,
            LastSeason = league.EraLastSeason,
            Cause = league.EraCause,
            Pressure = Rulebook.Causes.Select(c => new PressureResponse { Id = c.Id, Name = c.Name, Description = c.Description, Points = Math.Round(league.Pressure.GetValueOrDefault(c.Id), 1) }).ToList(),
            RuleVote = RuleVoteOf(league) is { } rule ? View(rule, leagueTeamId) : null,
            PastRuleVotes = _s.RuleVotes.Where(v => v.LeagueId == league.Id && v.Approved != null).OrderByDescending(v => v.Season).Select(v => View(v, leagueTeamId)).ToList(),
            NextEraId = league.NextEraId,
            Vote = vote == null ? null : new EraVoteResponse
            {
                Season = vote.Season,
                Candidates = vote.Candidates,
                Tally = vote.Candidates.ToDictionary(c => c, c => vote.Votes.Values.Count(v => v == c)),
                YourVote = leagueTeamId != null && vote.Votes.TryGetValue(leagueTeamId, out var mine) ? mine : null,
                ClosesAfterRound = vote.ClosesAfterRound,
                Open = vote.Winner == null,
                WinnerId = vote.Winner,
            },
        };
    }

    public Task<ApiResult<EraResponse>> VoteEra(string leagueId, EraVoteRequest req)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<EraResponse>("Liga"));
        OpenEraVoteIfDue(league);
        var vote = VoteOf(league);
        if (vote == null) return Done(Conflict<EraResponse>("No hay ninguna votación de era abierta"));
        if (vote.Winner != null) return Done(Conflict<EraResponse>("La votación ya se ha cerrado"));
        if (!vote.Candidates.Contains(req.EraId)) return Done(Invalid<EraResponse>("Esa era no está entre las propuestas"));
        if (_s.LeagueTeams.All(t => t.Id != req.LeagueTeamId || t.LeagueId != leagueId)) return Done(NotFound<EraResponse>("Equipo"));
        vote.Votes[req.LeagueTeamId] = req.EraId;
        Commit();
        Publish(leagueId, "EraVoteCast", new { leagueTeamId = req.LeagueTeamId });
        return Done(ApiResult<EraResponse>.Ok(EraView(league, req.LeagueTeamId)));
    }

    /// <summary>
    /// Off-season → next season: the season's champions go to the history (the constructors' prize money was
    /// paid after the last Grand Prix),
    /// a new era (if one was voted) resets every car to its prepared Mk1 parts, every team gets the era's
    /// development money, and the spending count restarts.
    /// </summary>
    /// <summary>The constructors' championship prize money (P1 30 M … P11 10 M unless a vote changed it), once a season.</summary>
    private void PayConstructorsPrizes(LeagueResponse league, SeasonResponse season)
    {
        if (league.PrizesPaidSeason >= league.SeasonNumber || season.Races.Count == 0) return;
        var position = season.Teams.ToDictionary(t => t.Id, t => t.Position);
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
            if (position.TryGetValue(team.TeamId, out int pos)) team.Finances.Balance += league.Rules.Prize(pos);
        league.PrizesPaidSeason = league.SeasonNumber;
    }

    private void NextSeason(LeagueResponse league, int day)
    {
        // The window's last midnight: the drivers' last choice.
        if (league.Status == LeagueStatus.Offseason) ResolveDriverOffers(league);
        var season = BuildSeason(league);
        if (season.Races.Count > 0)
            _s.History.Add(new SeasonSummary
            {
                LeagueId = league.Id, Season = league.SeasonNumber, EraId = league.EraId,
                DriverChampionId = season.Drivers.FirstOrDefault()?.Id ?? "", DriverChampionTeamId = season.Drivers.FirstOrDefault()?.TeamId ?? "",
                DriverPoints = season.Drivers.FirstOrDefault()?.Points ?? 0,
                TeamChampionId = season.Teams.FirstOrDefault()?.Id ?? "", TeamPoints = season.Teams.FirstOrDefault()?.Points ?? 0,
            });
        // Leagues saved before the prize moved to the last Grand Prix still get it here.
        if (league.PrizesPaidSeason < league.SeasonNumber) PayConstructorsPrizes(league, season);
        JudgeObjectives(league, season);
        CloseRuleVote(league);
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();

        if (league.NextEraId is { } nextId)
        {
            var next = Eras.Get(nextId);
            foreach (var team in teams)
            {
                _s.Parts.RemoveAll(p => p.LeagueTeamId == team.Id);
                _s.Projects.RemoveAll(p => p.Public.LeagueTeamId == team.Id);
                var prep = new Dictionary<string, long>(team.Prep);
                NewEraParts(team, next, dept => Eras.PrepPoints((long)(prep.GetValueOrDefault(dept) * (Has(team, Facility.TestTrack, "FUTURE") ? 1.3 : 1)), next, dept));
                team.Prep.Clear();
            }
            league.EraId = nextId;
            league.EraStartSeason = league.SeasonNumber + 1;
            league.NextEraId = null;
            (league.EraLastSeason, league.EraCause) = (0, null);
            league.Pressure.Clear();
            ForgetRegulations(league);
            Publish(league.Id, "EraChanged", new { eraId = nextId });
        }

        var era = Eras.Get(league.EraId);
        foreach (var team in teams)
        {
            team.Finances.DevelopmentBudget += league.Rules.Allowance(era);
            if (Eras.Dividend(team.Finances.Balance) is > 0 and var dividend)
            {
                team.Finances.Balance -= dividend;
                Notify(team, "hq", "La junta", $"La junta reparte {Ui(dividend)}", $"Acabaste la temporada con más de {Ui(Eras.CashKept)} en caja y los accionistas se llevan la mitad de lo que sobraba. Lo que inviertas en el equipo antes del final no se reparte.", "finances");
            }
            team.SeasonSpent = 0;
            team.LastPlace = season.Teams.FirstOrDefault(t => t.Id == team.TeamId)?.Position ?? 0;
            // The winter rebuild: every fitted part starts the season as new.
            foreach (var part in _s.Parts.Where(p => p.LeagueTeamId == team.Id && p.FittedTo != null)) part.Condition = 1;
        }
        league.SeasonNumber++;
        if (league.Calendar.Any(t => LeagueCalendar.Current(t) != t)) league.Calendar = LeagueCalendar.Normalize(league.Calendar);
        league.Status = LeagueStatus.Preseason;
        league.SeasonStartDay = day;
        league.RaceDays = new();
        UpdateGameDate(league);
        CloseContractWindow(league);
        Publish(league.Id, "LeagueStageChanged", new { status = league.Status });
        OpenEraVoteIfDue(league);
        foreach (var team in teams.Where(IsAiTeam)) RunAiFactory(team, league.Id);
    }
}
