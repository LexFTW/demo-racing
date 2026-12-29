using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// Sponsors (see <see cref="Sponsors"/>): each team has four places on its car; every free one gets three
/// offers, renewed after each race. Signing pays the upfront money at once; each race the contracts pay their
/// fee; the bonus only the sponsor whose objective the team chose for that Grand Prix, if it is met. Computer-run teams sign the richest offer for every free
/// place straight away.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>Offers per free place.</summary>
    public const int OffersPerSlot = 3;

    private IEnumerable<SponsorContractResponse> ContractsOf(string leagueTeamId) =>
        _s.SponsorContracts.Where(c => c.LeagueTeamId == leagueTeamId && c.RacesLeft > 0);

    private int ConstructorsPlace(LeagueResponse league, LeagueTeamResponse team)
    {
        if (RacesOf(league.Id).Count == 0) return 0;
        return BuildSeason(league).Teams.FirstOrDefault(t => t.Id == team.TeamId)?.Position ?? 0;
    }

    /// <summary>Fresh offers for the team's free places (once per round: they last until the next race).</summary>
    private void EnsureOffers(LeagueResponse league, LeagueTeamResponse team)
    {
        int round = RacesOf(league.Id).Count;
        _s.SponsorOffers.RemoveAll(o => o.LeagueTeamId == team.Id && o.Round != round);
        var taken = ContractsOf(team.Id).ToList();
        int place = ConstructorsPlace(league, team);
        int maxPrestige = Sponsors.MaxPrestige(place);
        // The offices and the launch's hype (a big launch makes the season's sponsors pay more).
        double offices = Eras.SponsorFactor(Level(team, Facility.Offices), Eras.Get(league.EraId)) * HypeFactor(HypeOf(team));
        // Brands already on this car, or already offering for another of its places, don't offer again;
        // brands on other cars may (it is a market).
        var usedBrands = new HashSet<string>(taken.Select(c => c.SponsorId)
            .Concat(_s.SponsorOffers.Where(o => o.LeagueTeamId == team.Id).Select(o => o.SponsorId)));
        foreach (var slot in Sponsors.Slots)
        {
            string name = slot.ToString();
            if (taken.Any(c => c.Slot == name) || _s.SponsorOffers.Any(o => o.LeagueTeamId == team.Id && o.Slot == name)) continue;
            var pool = Sponsors.Brands.Where(b => b.Prestige <= maxPrestige && !usedBrands.Contains(b.Id))
                .OrderBy(b => Roll($"{league.Id}|{team.Id}|{round}|{name}|{b.Id}")).Take(OffersPerSlot).ToList();
            usedBrands.UnionWith(pool.Select(b => b.Id));
            foreach (var brand in pool)
            {
                string key = $"{league.Id}|{team.Id}|{round}|{name}|{brand.Id}|";
                var t = Sponsors.Offer(brand, slot, place, offices, k => Roll(key + k));
                _s.SponsorOffers.Add(new SponsorOfferResponse
                {
                    Id = NewId(), LeagueTeamId = team.Id, SponsorId = brand.Id, Name = brand.Name, Sector = brand.Sector, Prestige = brand.Prestige,
                    Slot = name, Upfront = (long)(t.Upfront * (Has(team, Facility.Offices, "UPFRONT") ? 1.6 : 1)), PerRace = t.PerRace, Bonus = t.Bonus, Objective = t.Objective.ToString(), Races = t.Races, Round = round,
                });
            }
        }
    }

    private SponsorsResponse SponsorsOf(LeagueResponse league, LeagueTeamResponse team)
    {
        EnsureOffers(league, team);
        int place = ConstructorsPlace(league, team);
        return new SponsorsResponse
        {
            Contracts = ContractsOf(team.Id).ToList(),
            Offers = _s.SponsorOffers.Where(o => o.LeagueTeamId == team.Id).ToList(),
            Standing = place,
            MaxPrestige = Sponsors.MaxPrestige(place),
            Balance = team.Finances.Balance,
            TargetId = TargetOf(league, team, place)?.Id,
            TargetChosen = ContractsOf(team.Id).Any(c => c.Id == team.SponsorTarget),
        };
    }

    /// <summary>
    /// The contract the team races for in the next Grand Prix: the one it chose, the easiest if it hasn't, and for a
    /// computer-run team the one worth the most for what it can do.
    /// </summary>
    private SponsorContractResponse? TargetOf(LeagueResponse league, LeagueTeamResponse team, int? place = null)
    {
        var contracts = ContractsOf(team.Id).ToList();
        if (contracts.FirstOrDefault(c => c.Id == team.SponsorTarget) is { } chosen) return chosen;
        var goals = contracts.Select(c => (Enum.TryParse<SponsorObjective>(c.Objective, out var o) ? o : default, c.Bonus)).ToList();
        int i = IsAiTeam(team) ? Sponsors.Best(goals, place ?? ConstructorsPlace(league, team)) : Sponsors.Safest(goals);
        return i < 0 ? null : contracts[i];
    }

    /// <summary>Chooses the sponsor whose objective counts in the next Grand Prix (until its weekend starts).</summary>
    public Task<ApiResult<SponsorsResponse>> SetSponsorTarget(string leagueId, string leagueTeamId, SponsorTargetRequest req)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<SponsorsResponse>("Liga"));
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (team == null) return Done(NotFound<SponsorsResponse>("Equipo"));
        if (ContractsOf(team.Id).All(c => c.Id != req.ContractId)) return Done(NotFound<SponsorsResponse>("Patrocinador"));
        if (LiveRunning(leagueId, RacesOf(leagueId).Count + 1)) return Done(Conflict<SponsorsResponse>("El Gran Premio ya ha empezado: el objetivo no se puede cambiar"));
        team.SponsorTarget = req.ContractId;
        Commit();
        Publish(leagueId, "WeekendPlanChanged", new { leagueTeamId });
        return Done(ApiResult<SponsorsResponse>.Ok(SponsorsOf(league, team)));
    }

    public Task<ApiResult<SponsorsResponse>> GetSponsors(string leagueId, string leagueTeamId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<SponsorsResponse>("Liga"));
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (team == null) return Done(NotFound<SponsorsResponse>("Equipo"));
        RunAiSponsors(league);
        var r = SponsorsOf(league, team);
        Commit();
        return Done(ApiResult<SponsorsResponse>.Ok(r));
    }

    public Task<ApiResult<SponsorsResponse>> SignSponsor(string leagueId, string leagueTeamId, SignSponsorRequest req)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<SponsorsResponse>("Liga"));
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (team == null) return Done(NotFound<SponsorsResponse>("Equipo"));
        var offer = _s.SponsorOffers.FirstOrDefault(o => o.Id == req.OfferId && o.LeagueTeamId == team.Id);
        if (offer == null) return Done(NotFound<SponsorsResponse>("Oferta"));
        if (!Enum.TryParse<SponsorDeal>(req.Deal, out var deal)) return Done(Invalid<SponsorsResponse>("Tipo de acuerdo no válido"));
        if (Sign(team, offer, deal) is { } error) return Done(Conflict<SponsorsResponse>(error));
        Commit();
        Publish(leagueId, "SponsorSigned", new { leagueTeamId = team.Id, sponsor = offer.Name, slot = offer.Slot });
        return Done(ApiResult<SponsorsResponse>.Ok(SponsorsOf(league, team)));
    }

    private string? Sign(LeagueTeamResponse team, SponsorOfferResponse offer, SponsorDeal deal)
    {
        if (ContractsOf(team.Id).Any(c => c.Slot == offer.Slot)) return "Ese hueco ya tiene patrocinador";
        var terms = Sponsors.Negotiate(new SponsorTerms(Enum.Parse<SponsorSlot>(offer.Slot), offer.Upfront, offer.PerRace, offer.Bonus,
            Enum.Parse<SponsorObjective>(offer.Objective), offer.Races), deal);
        team.Finances.Balance += terms.Upfront;
        _s.SponsorContracts.Add(new SponsorContractResponse
        {
            Id = NewId(), LeagueTeamId = team.Id, SponsorId = offer.SponsorId, Name = offer.Name, Sector = offer.Sector, Prestige = offer.Prestige,
            Slot = offer.Slot, PerRace = terms.PerRace, Bonus = terms.Bonus, Objective = offer.Objective, Races = offer.Races, RacesLeft = offer.Races,
            Paid = terms.Upfront,
        });
        // The place is taken, and a brand goes on the car only once: its offers for other places go too.
        _s.SponsorOffers.RemoveAll(o => o.LeagueTeamId == team.Id && (o.Slot == offer.Slot || o.SponsorId == offer.SponsorId));
        return null;
    }

    /// <summary>Computer-run teams fill every free place with the offer worth the most.</summary>
    private void RunAiSponsors(LeagueResponse league)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t)))
        {
            EnsureOffers(league, team);
            foreach (var slot in Sponsors.Slots.Select(s => s.ToString()))
            {
                var best = _s.SponsorOffers.Where(o => o.LeagueTeamId == team.Id && o.Slot == slot)
                    .OrderByDescending(o => o.Upfront + (o.PerRace + o.Bonus * 0.2) * o.Races).FirstOrDefault();
                if (best != null) Sign(team, best, SponsorDeal.Balanced);
            }
        }
    }

    /// <summary>
    /// A race's sponsor money for a team: each contract's fee, and the bonus of the one it raced for if its objective
    /// was met; each contract has one race fewer (finished ones free their place). The next race starts with nothing chosen.
    /// </summary>
    private List<RaceEconomy.Line> SponsorRace(LeagueResponse league, LeagueTeamResponse team, int place, IReadOnlyList<RaceEntry> cars)
    {
        var target = TargetOf(league, team, place);
        team.SponsorTarget = null;
        var lines = new List<RaceEconomy.Line>();
        var result = cars.Select(c => (c.Position, c.Retired)).ToList();
        foreach (var c in ContractsOf(team.Id).ToList())
        {
            // The commercial centre's specialty: more a race, or more when they meet the goal.
            long fixedPay = (long)(c.PerRace * (Has(team, Facility.Offices, "FIXED") ? 1.15 : 1)), bonus = (long)(c.Bonus * (Has(team, Facility.Offices, "BONUS") ? 1.5 : 1));
            lines.Add(new RaceEconomy.Line($"Patrocinio: {c.Name}", fixedPay));
            c.Paid += fixedPay;
            if (c == target && Enum.TryParse<SponsorObjective>(c.Objective, out var o))
            {
                c.Chosen++;
                if (Sponsors.Met(o, result))
                {
                    lines.Add(new RaceEconomy.Line($"Bonus {c.Name}: {Sponsors.ObjectiveName(o).ToLowerInvariant()}", bonus));
                    c.Paid += bonus;
                    c.BonusesWon++;
                }
                else lines.Add(new RaceEconomy.Line($"Objetivo de {c.Name} sin cumplir: {Sponsors.ObjectiveName(o).ToLowerInvariant()}", 0));
            }
            if (--c.RacesLeft == 0) NotifySponsorEnded(team, c);
        }
        return lines;
    }
}

public sealed partial class LocalGameApi
{
    /// <summary>Paint the team's cars: a layout and three colours (null: back to the team's real livery).</summary>
    public Task<ApiResult<LeagueTeamResponse>> SetLivery(string leagueId, string leagueTeamId, SetLiveryRequest req)
    {
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (team == null) return Done(NotFound<LeagueTeamResponse>("Equipo"));
        if (req.Livery is { } l)
        {
            if (!Enum.TryParse<LiveryTemplate>(l.Template, out _)) return Done(Invalid<LeagueTeamResponse>("Diseño no válido"));
            if (!Liveries.IsColour(l.Primary) || !Liveries.IsColour(l.Secondary) || !Liveries.IsColour(l.Accent))
                return Done(Invalid<LeagueTeamResponse>("Los colores van en formato #RRGGBB"));
            team.Livery = new LiveryResponse { Template = l.Template, Primary = l.Primary.ToLowerInvariant(), Secondary = l.Secondary.ToLowerInvariant(), Accent = l.Accent.ToLowerInvariant() };
        }
        else team.Livery = null;
        Commit();
        Publish(leagueId, "LiveryChanged", new { leagueTeamId = team.Id });
        return Done(ApiResult<LeagueTeamResponse>.Ok(team));
    }
}
