using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;

namespace DemoRacing.Online;

/// <summary>What a league can be ruled by: the game's own, or what the server read from Supabase.</summary>
public sealed record Rulebook(IReadOnlyList<Era> Eras, IReadOnlyList<SportingNorm> Norms, IReadOnlyList<PressureCause> Causes)
{
    public static readonly Rulebook Default = new(DemoRacing.Domain.Eras.All, SportingNorm.Default, PressureCause.Default);
}

/// <summary>
/// How the rules change. The <b>regulation</b> (the era) has no fixed length: every race adds pressure on the FIA
/// for what goes wrong under it (<see cref="PressureCause"/>); full at the end of a season, the FIA announces that the
/// next one is its last, and in it the managers vote its successor (LocalGameApi.Eras). The <b>sporting rules</b>
/// change by one vote a season: after the last Grand Prix a single proposal comes out at random and every team votes
/// for it, against it or abstains until the contract window closes; approved with more for than against, it is in force
/// from the next season until another vote changes it.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>The regulations, sporting proposals and pressure settings in use (the server's come from Supabase).</summary>
    public Rulebook Rulebook { get; set; } = Rulebook.Default;

    public sealed class StoredRuleVote
    {
        public string LeagueId { get; set; } = "";
        public int Season { get; set; }
        public SportingNorm Norm { get; set; } = new();
        /// <summary>League team id → <see cref="RuleVote"/>.</summary>
        public Dictionary<string, string> Votes { get; set; } = new();
        public bool? Approved { get; set; }
    }

    // ---------- The regulation ----------

    /// <summary>The league keeps its own copy of a regulation, so a retouch in the tables never changes it halfway. Its id.</summary>
    private static string Adopt(LeagueResponse league, Era era)
    {
        var copy = Eras.Stamp(era);
        if (copy.Id.Contains('#') && league.Regulations.All(r => r.Id != copy.Id)) league.Regulations.Add(copy);
        return copy.Id;
    }

    /// <summary>Drops the copies nobody will look up again (proposals that weren't voted).</summary>
    private void ForgetRegulations(LeagueResponse league)
    {
        var used = _s.History.Where(h => h.LeagueId == league.Id).Select(h => h.EraId).Append(league.EraId).ToHashSet();
        league.Regulations.RemoveAll(r => !used.Contains(r.Id));
        _s.EraVotes.RemoveAll(v => v.LeagueId == league.Id && v.Winner != null);
    }

    /// <summary>What a cause measures right after a race (see <see cref="PressureCause.Default"/>).</summary>
    private double Measure(string cause, LeagueResponse league, IReadOnlyList<RaceEntry> cars)
    {
        switch (cause)
        {
            case PressureCause.Dominance:
                var winners = RacesOf(league.Id).Select(r => r.Classification.FirstOrDefault(c => c.Position == 1 && !c.Retired)?.TeamId).OfType<string>().ToList();
                // Two races in, anybody can have won them all: it takes four to call it a dominance.
                return winners.Count == 0 ? 0 : winners.GroupBy(t => t).Max(g => g.Count()) / (double)Math.Max(4, winners.Count);
            case PressureCause.Boredom:
                return cars.Sum(c => c.Overtakes) / (double)Math.Max(1, cars.Count);
            case PressureCause.Money:
                var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
                return teams.Count(t => t.Finances.Balance < PressureCause.Broke) / (double)Math.Max(1, teams.Count);
            case PressureCause.Safety:
                return cars.Count(c => c.Retired) / (double)Math.Max(1, cars.Count);
            default:
                return league.SeasonNumber - league.EraStartSeason + 1;
        }
    }

    /// <summary>After a race: what went wrong in it weighs on the FIA (not once the change is announced).</summary>
    private void AddPressure(LeagueResponse league, IReadOnlyList<RaceEntry> cars)
    {
        if (league.EraLastSeason > 0) return;
        foreach (var c in Rulebook.Causes)
            if (c.PerRace(Measure(c.Id, league, cars), league.Calendar.Count) is > 0 and var points)
                league.Pressure[c.Id] = league.Pressure.GetValueOrDefault(c.Id) + points;
    }

    /// <summary>The season is over: with the pressure full (or the regulation at its limit) the next season is its last.</summary>
    private void JudgeRegulation(LeagueResponse league)
    {
        if (league.EraLastSeason > 0) return;
        var era = Eras.Get(league.EraId);
        int withNext = league.SeasonNumber + 1 - league.EraStartSeason + 1;
        bool full = league.Pressure.Values.Sum() >= PressureCause.Full;
        if (withNext < era.MaxSeasons && (!full || withNext < era.MinSeasons)) return;
        league.EraLastSeason = league.SeasonNumber + 1;
        league.EraCause = full ? league.Pressure.OrderByDescending(p => p.Value).First().Key : PressureCause.Age;
        string why = (Rulebook.Causes.FirstOrDefault(c => c.Id == league.EraCause)?.Description ?? "El reglamento se ha quedado viejo").ToLowerInvariant();
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
            Notify(team, "hq", "FIA", "La FIA cambiará el reglamento",
                $"El reglamento «{era.Name}» tiene los días contados: {why}. La temporada {league.EraLastSeason} será la última. En su primera mitad los equipos votaréis el siguiente y en la segunda podrás preparar el coche nuevo.", "rules");
        Publish(league.Id, "EraEnding", new { lastSeason = league.EraLastSeason });
    }

    // ---------- The season's vote ----------

    private StoredRuleVote? RuleVoteOf(LeagueResponse league) =>
        _s.RuleVotes.FirstOrDefault(v => v.LeagueId == league.Id && v.Season == league.SeasonNumber);

    private static RuleVoteResponse View(StoredRuleVote v, string? leagueTeamId) => new()
    {
        Season = v.Season, Proposal = v.Norm, Votes = new Dictionary<string, string>(v.Votes), Approved = v.Approved,
        YourVote = leagueTeamId != null ? v.Votes.GetValueOrDefault(leagueTeamId) : null,
    };

    /// <summary>After the last Grand Prix: the season's proposal comes out and the computer's teams vote (idempotent).</summary>
    private void OpenRuleVoteIfDue(LeagueResponse league)
    {
        if (league.Status != LeagueStatus.Offseason || RuleVoteOf(league) != null || RacesOf(league.Id).Count == 0) return;
        var recent = _s.RuleVotes.Where(v => v.LeagueId == league.Id && v.Season >= league.SeasonNumber - 2).Select(v => v.Norm.Id).ToHashSet();
        // The regulation the next season will run under is the one a money rule has to make sense with.
        var era = Eras.Get(league.NextEraId ?? league.EraId);
        var norm = SportingNorm.Draw(Rulebook.Norms, league.Rules, era, league.Calendar, LeagueCalendar.DefaultOrder.Where(TrackLibrary.All.ContainsKey).ToList(),
            recent, league.Id + "norm" + league.SeasonNumber, Roll);
        if (norm == null) return;
        if (norm.IsSwap)
        {
            var (leaves, comes) = (LeagueCalendar.Get(norm.CircuitOut!).Name, LeagueCalendar.Get(norm.CircuitIn!).Name);
            norm = norm with { Name = $"Entra el {comes} y sale el {leaves}", Description = $"El {leaves} deja el calendario la próxima temporada y en su lugar se corre el {comes}." };
        }
        var vote = new StoredRuleVote { LeagueId = league.Id, Season = league.SeasonNumber, Norm = norm };
        _s.RuleVotes.Add(vote);
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        foreach (var team in teams)
        {
            if (IsAiTeam(team)) vote.Votes[team.Id] = Interest(league, team, teams, norm) switch { > 0.12 => RuleVote.For, < -0.12 => RuleVote.Against, _ => RuleVote.Abstain };
            else
                Notify(team, "hq", "Comisión de equipos", $"A votación: {norm.Name}",
                    $"{norm.Description} Vota a favor, en contra o abstente antes de que se cierre la ventana de contratos. Si gana el sí, se aplicará desde la temporada {league.SeasonNumber + 1}.", "rules");
        }
        Publish(league.Id, "RuleVoteOpened", new { season = league.SeasonNumber });
    }

    /// <summary>
    /// How much a proposal suits a computer-run team, −1 to 1: what it would have won or lost this season with it,
    /// plus a bit of whim.
    /// </summary>
    private double Interest(LeagueResponse league, LeagueTeamResponse team, IReadOnlyList<LeagueTeamResponse> teams, SportingNorm norm)
    {
        var season = BuildSeason(league);
        // −1 for the champion, +1 for the last; and the same by the money each has.
        int count = Math.Max(2, teams.Count);
        double Side(int place) => Math.Clamp((place - 1) / (count - 1.0) * 2 - 1, -1, 1);
        double behind = Side(season.Teams.FirstOrDefault(t => t.Id == team.TeamId)?.Position ?? count);
        double poor = Side(1 + teams.Count(t => t.Finances.Balance > team.Finances.Balance));
        var (old, now) = (league.Rules, norm.Apply(league.Rules));
        double want = 0;
        if (norm.IsSwap)
        {
            // It misses the circuit where it did better than usual, and is glad to see the back of a bad one.
            var mine = season.Races.Select(r => (r.TrackId, Place: r.Classification.Where(c => c.TeamId == team.TeamId).Select(c => (double)c.Position).DefaultIfEmpty(11).Average())).ToList();
            var there = mine.Where(m => m.TrackId == norm.CircuitOut).Select(m => m.Place).ToList();
            if (there.Count > 0) want += (there.Average() - mine.Average(m => m.Place)) / 5;
        }
        // Its share of all the points there were, with the old rules and with the new ones.
        double Share(SportingRules rules)
        {
            double own = 0, all = 0;
            foreach (var r in season.Races)
            {
                var points = rules.Score(r.Classification.Select(c => (c.Position, c.Retired, c.Grid, c.BestLapMs)).ToList(), r.Round == league.Calendar.Count);
                for (int i = 0; i < points.Length; i++) { all += points[i]; if (r.Classification[i].TeamId == team.TeamId) own += points[i]; }
            }
            return all > 0 ? own / all : 0;
        }
        if (!norm.IsSwap && norm.Kind == SportingNorm.Points)
        {
            want += (Share(now) - Share(old)) * 30;
            // A double finale keeps the title open: who is behind likes the chance, who leads doesn't.
            if (now.DoubleFinale != old.DoubleFinale) want += (now.DoubleFinale ? 0.5 : -0.5) * behind;
        }
        if (now.CapFactor != old.CapFactor) want += Math.Sign(old.CapFactor - now.CapFactor) * poor * 0.7;
        if (now.PrizeSpread != old.PrizeSpread) want += Math.Sign(old.PrizeSpread - now.PrizeSpread) * behind * 0.8;
        if (now.TunnelScale != old.TunnelScale) want += Math.Sign(now.TunnelScale - old.TunnelScale) * behind * 0.8;
        // More money is good news for all, a little less so for the rich, who could do without.
        if (now.DevelopmentFactor != old.DevelopmentFactor) want += Math.Sign(now.DevelopmentFactor - old.DevelopmentFactor) * (0.15 + 0.5 * poor);
        return Math.Clamp(want + (Roll(team.Id + "norm" + league.SeasonNumber) - 0.5) * 0.7, -1, 1);
    }

    public Task<ApiResult<EraResponse>> VoteRule(string leagueId, RuleVoteRequest req)
    {
        Sync(leagueId);
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<EraResponse>("Liga"));
        OpenRuleVoteIfDue(league);
        if (league.Status != LeagueStatus.Offseason || RuleVoteOf(league) is not { Approved: null } vote) return Done(Conflict<EraResponse>("La votación ya se ha cerrado"));
        if (!RuleVote.All.Contains(req.Vote)) return Done(Invalid<EraResponse>("Vota a favor, en contra o abstente"));
        if (_s.LeagueTeams.All(t => t.Id != req.LeagueTeamId || t.LeagueId != leagueId)) return Done(NotFound<EraResponse>("Equipo"));
        vote.Votes[req.LeagueTeamId] = req.Vote;
        Commit();
        Publish(leagueId, "RuleVoteCast", new { leagueTeamId = req.LeagueTeamId });
        return Done(ApiResult<EraResponse>.Ok(EraView(league, req.LeagueTeamId)));
    }

    /// <summary>The season gives way to the next: the vote is counted (who didn't vote abstains) and, if it passed, applied.</summary>
    private void CloseRuleVote(LeagueResponse league)
    {
        if (RuleVoteOf(league) is not { Approved: null } vote) return;
        int yes = vote.Votes.Values.Count(v => v == RuleVote.For), no = vote.Votes.Values.Count(v => v == RuleVote.Against);
        bool passed = yes > no;
        vote.Approved = passed;
        var norm = vote.Norm;
        if (passed && norm.IsSwap) league.Calendar = LeagueCalendar.Normalize(league.Calendar.Where(c => c != norm.CircuitOut).Append(norm.CircuitIn!));
        else if (passed) league.Rules = norm.Apply(league.Rules);
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
            Notify(team, "hq", "Comisión de equipos", $"{(passed ? "Aprobado" : "Rechazado")}: {norm.Name}",
                $"{yes} a favor y {no} en contra. " + (passed ? $"{norm.Description} Se aplica desde esta temporada." : "Todo sigue como estaba."), "rules");
        Publish(league.Id, "RuleVoteClosed", new { name = norm.Name, approved = passed });
    }
}
