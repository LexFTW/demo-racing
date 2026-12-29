using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// The teams' academies (<see cref="Academy"/>). A cadet is a league driver like the others, kept off the market by
/// <see cref="LeagueDriverResponse.AcademyTeamId"/>; on loan he has a seat elsewhere and
/// <see cref="LeagueDriverResponse.LoanFrom"/> says where he goes back to.
/// </summary>
public sealed partial class LocalGameApi
{
    private static int AcademyLevel(LeagueTeamResponse team) => Level(team, Facility.YouthAcademy);
    /// <summary>He can be signed, or given an offer: not retired, in an academy or on loan from one.</summary>
    private static bool OnMarket(LeagueDriverResponse d) => d.RetiredSeason == 0 && d.AcademyTeamId == null && d.LoanFrom == null;

    private List<LeagueDriverResponse> CadetsOf(LeagueTeamResponse team) =>
        _s.Drivers.Where(d => d.LeagueId == team.LeagueId && d.AcademyTeamId == team.Id && d.RetiredSeason == 0).ToList();
    private List<LeagueDriverResponse> LoanedBy(LeagueTeamResponse team) =>
        _s.Drivers.Where(d => d.LeagueId == team.LeagueId && d.LoanFrom == team.Id).ToList();
    private int FreePlaces(LeagueTeamResponse team) => Academy.Slots(AcademyLevel(team)) - CadetsOf(team).Count - LoanedBy(team).Count;
    /// <summary>What the academy costs a team each Grand Prix.</summary>
    private long AcademyCost(LeagueTeamResponse team) => CadetsOf(team).Count * Academy.PerRace;

    /// <summary>This season's candidates (they come once a season; the ones signed leave the list).</summary>
    private void EnsureCandidates(LeagueResponse league, LeagueTeamResponse team)
    {
        if (team.AcademySeason == league.SeasonNumber) return;
        int level = AcademyLevel(team);
        team.AcademySeason = league.SeasonNumber;
        team.AcademyCandidates = new();
        for (int i = 0; i < Academy.Candidates(level) + (Has(team, Facility.YouthAcademy, "TALENT") ? 1 : 0); i++)
        {
            string roll = $"{league.Id}|{league.SeasonNumber}|{team.Id}|cadet{i}";
            // The pearl: the first of the list is the best of six.
            if (i == 0 && Has(team, Facility.YouthAcademy, "STAR"))
                roll += Enumerable.Range(0, 6).OrderByDescending(k => Generations.Create(Generations.KeyFor(Roll(roll + k), "pace"))!.Potential).First();
            string key = Generations.KeyFor(Roll(roll), DriverStatKeys[(int)(Roll(roll + "s") * DriverStatKeys.Length)]);
            if (!team.AcademyCandidates.Contains(key)) team.AcademyCandidates.Add(key);
        }
    }

    /// <summary>A candidate as a league driver: he comes a year younger than he would to the free agents.</summary>
    private static LeagueDriverResponse? Candidate(string key, string leagueId, LeagueTeamResponse team)
    {
        if (Generations.Create(key) is not { } y) return null;
        var d = ToLeagueDriver(y, leagueId);
        d.Age = y.Age - 1;
        d.XpRate = DriverProgression.XpRate(d.Age, Roll(key + "xp"));
        int rough = Academy.Rough(AcademyLevel(team)) - (Has(team, Facility.YouthAcademy, "TALENT") ? 2 : 0);
        foreach (string k in DriverStatKeys) d.PotentialStats[k] = Math.Max(d.Stats[k] + 1, d.PotentialStats[k] - rough);
        d.Potential = Math.Max(d.Overall + 1, d.Potential - rough);
        return d;
    }

    private (int Low, int High) ReadPotential(LeagueResponse league, LeagueTeamResponse team, LeagueDriverResponse d) =>
        Academy.Range(d.Overall, d.Potential, AcademyLevel(team), d.Junior is { } j ? league.SeasonNumber - j.Since : 0, Roll(d.DriverId + "low"), Roll(d.DriverId + "high"));

    private CadetView ViewOf(LeagueResponse league, LeagueTeamResponse team, LeagueDriverResponse d)
    {
        var (low, high) = ReadPotential(league, team, d);
        bool home = d.AcademyTeamId == team.Id, ready = d.Age >= Academy.DebutAge;
        var buyer = home && ready ? BuyerFor(league, team, d) : null;
        var host = home && ready ? HostFor(league, d) : null;
        return new CadetView
        {
            DriverId = d.DriverId, FirstName = d.Identity.FirstName, LastName = d.Identity.LastName, Country = d.Identity.Country.Name, Age = d.Age,
            Overall = d.Overall, PotentialLow = low, PotentialHigh = high, Stats = new(d.Stats), Junior = d.Junior,
            LoanedTo = d.LoanFrom == team.Id ? TeamOfDriver(league.Id, d.DriverId)?.TeamId : null,
            Buyer = buyer?.TeamId, Price = buyer != null ? PriceOf(team, d.Overall, low, high) : 0, LoanTo = host?.TeamId, LoanFee = host != null ? LoanFeeOf(team, d, host) : 0,
        };
    }

    private AcademyResponse AcademyOf(LeagueResponse league, LeagueTeamResponse team) => new()
    {
        Level = AcademyLevel(team), Slots = Academy.Slots(AcademyLevel(team)), Season = league.SeasonNumber, Balance = team.Finances.Balance,
        Cadets = CadetsOf(team).Concat(LoanedBy(team)).OrderByDescending(d => d.Age).Select(d => ViewOf(league, team, d)).ToList(),
        Candidates = team.AcademyCandidates.Select(k => Candidate(k, league.Id, team)).OfType<LeagueDriverResponse>().Select(d => ViewOf(league, team, d))
            .OrderByDescending(c => c.PotentialLow + c.PotentialHigh).ToList(),
    };

    public Task<ApiResult<AcademyResponse>> GetAcademy(string leagueId, string leagueTeamId)
    {
        Sync(leagueId);
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<AcademyResponse>(missing));
        if (MarketOpen(league!) && team!.AcademySeason != league!.SeasonNumber) { EnsureCandidates(league, team); Commit(); }
        return Done(ApiResult<AcademyResponse>.Ok(AcademyOf(league!, team!)));
    }

    public Task<ApiResult<AcademyResponse>> AcademyAction(string leagueId, string leagueTeamId, AcademyActionRequest req)
    {
        Sync(leagueId);
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<AcademyResponse>(missing));
        if (!MarketOpen(league!)) return Done(Conflict<AcademyResponse>("La Academia abre al acabar la subasta de pilotos"));
        string? error;
        if (req.Action == AcademyActions.Sign) error = SignCadet(league!, team!, req.DriverId);
        else
        {
            var d = CadetsOf(team!).FirstOrDefault(x => x.DriverId == req.DriverId);
            if (d == null) return Done(NotFound<AcademyResponse>("Juvenil"));
            error = req.Action switch
            {
                AcademyActions.Focus => SetFocus(d, req.Focus),
                AcademyActions.Release => LetGo(d),
                AcademyActions.Promote or AcademyActions.Loan or AcademyActions.Sell when d.Age < Academy.DebutAge => $"Todavía tiene {d.Age} años: hasta los {Academy.DebutAge} se queda en la Academia",
                AcademyActions.Promote => Promote(league!, team!, d, req.ReleaseDriverId),
                AcademyActions.Loan => Loan(league!, team!, d),
                AcademyActions.Sell => Sell(league!, team!, d),
                _ => "Acción desconocida",
            };
        }
        if (error != null) return Done(Conflict<AcademyResponse>(error));
        Commit();
        Publish(leagueId, "AcademyChanged", new { leagueTeamId = team!.Id, action = req.Action });
        return Done(ApiResult<AcademyResponse>.Ok(AcademyOf(league!, team)));
    }

    private string? SignCadet(LeagueResponse league, LeagueTeamResponse team, string key)
    {
        EnsureCandidates(league, team);
        if (!team.AcademyCandidates.Contains(key)) return "Ya no está disponible";
        if (FreePlaces(team) <= 0) return "No quedan plazas en la Academia";
        if (team.Finances.Balance < Academy.SignFee) return "No tienes caja suficiente";
        if (_s.Drivers.Any(d => d.LeagueId == league.Id && d.DriverId == key) || Candidate(key, league.Id, team) is not { } young) return "Ya no está disponible";
        team.Finances.Balance -= Academy.SignFee;
        team.AcademyCandidates.Remove(key);
        young.AcademyTeamId = team.Id;
        young.Junior = new JuniorRecord { Since = league.SeasonNumber };
        _s.Drivers.Add(young);
        return null;
    }

    private static string? SetFocus(LeagueDriverResponse d, string focus)
    {
        if (Academy.Focuses.All(f => f.Id != focus)) return "Ese plan no existe";
        (d.Junior ??= new()).Focus = focus;
        return null;
    }

    private static string? LetGo(LeagueDriverResponse d)
    {
        d.AcademyTeamId = null;
        return null;
    }

    private string? Promote(LeagueResponse league, LeagueTeamResponse team, LeagueDriverResponse d, string? releaseId)
    {
        int seat = -1;
        if (team.DriverIds.Count >= 2)
        {
            if (releaseId == null || !team.DriverIds.Contains(releaseId)) return "Tienes los dos asientos ocupados: elige qué piloto deja el equipo";
            var leaving = LeagueDriver(league.Id, releaseId);
            // Once the season is over, who has no contract for the next one goes for free.
            bool free = league.Status == LeagueStatus.Offseason && Expiring(league, leaving);
            if (!free && team.Finances.Balance < ReleaseCost(leaving)) return "No tienes caja para la rescisión";
            seat = team.DriverIds.IndexOf(releaseId);
            if (free) Unseat(team, releaseId); else Release(team, releaseId);
        }
        SeatOnContract(team, d, DriverSalary(d), league.SeasonNumber + 2, 0, Math.Min(seat, team.DriverIds.Count));
        d.MovedAtRound = RacesOf(league.Id).Count;
        Publish(league.Id, "DriverSigned", new { leagueTeamId = team.Id, driverId = d.DriverId, fee = 0 });
        return null;
    }

    /// <summary>The computer-run team that would give him a car: the one that asks least for it, then the one furthest back.</summary>
    private LeagueTeamResponse? HostFor(LeagueResponse league, LeagueDriverResponse d)
    {
        if (league.Status == LeagueStatus.Offseason) return null;
        var table = BuildSeason(league).Teams.ToDictionary(t => t.Id, t => t.Position);
        return _s.LeagueTeams.Where(t => t.LeagueId == league.Id && t.Id != d.AcademyTeamId && IsAiTeam(t) && t.DriverIds.Count == 2 && WorseOf(t) is { LoanFrom: null } worse && Academy.LoanFee(d.Overall, worse.Overall) != null)
            .OrderBy(t => Academy.LoanFee(d.Overall, WorseOf(t).Overall)).ThenByDescending(t => table.GetValueOrDefault(t.TeamId)).ThenBy(t => t.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    private static long PriceOf(LeagueTeamResponse seller, int overall, int low, int high) =>
        Academy.Price(overall, low, high, Has(seller, Facility.YouthAcademy, "VALUE") ? 1.4 : 1);
    private long LoanFeeOf(LeagueTeamResponse owner, LeagueDriverResponse d, LeagueTeamResponse host) =>
        Has(owner, Facility.YouthAcademy, "VALUE") ? 0 : Academy.LoanFee(d.Overall, WorseOf(host).Overall) ?? 0;

    private LeagueDriverResponse WorseOf(LeagueTeamResponse t) => t.DriverIds.Select(id => LeagueDriver(t.LeagueId, id)).OrderBy(x => x.Overall).First();

    /// <summary>On loan to the end of the season: he races there, they pay him, and he comes back.</summary>
    private string? Loan(LeagueResponse league, LeagueTeamResponse team, LeagueDriverResponse d)
    {
        if (HostFor(league, d) is not { } host) return "Ahora mismo nadie tiene un coche para él";
        var out_ = WorseOf(host);
        long fee = LoanFeeOf(team, d, host);
        if (team.Finances.Balance < fee) return $"{TeamName(host)} pide {Ui(fee)} por el asiento y no tienes caja suficiente";
        team.Finances.Balance -= fee;
        host.Finances.Balance += fee;
        int seat = host.DriverIds.IndexOf(out_.DriverId);
        Unseat(host, out_.DriverId);
        d.LoanFrom = team.Id;
        SeatOnContract(host, d, DriverSalary(d), league.SeasonNumber, 0, seat);
        Publish(league.Id, "DriverSigned", new { leagueTeamId = host.Id, driverId = d.DriverId, fee = 0 });
        return null;
    }

    /// <summary>The richest computer-run team with a place in its academy and the money for him.</summary>
    private LeagueTeamResponse? BuyerFor(LeagueResponse league, LeagueTeamResponse seller, LeagueDriverResponse d)
    {
        var (low, high) = ReadPotential(league, seller, d);
        long price = PriceOf(seller, d.Overall, low, high);
        return _s.LeagueTeams.Where(t => t.LeagueId == league.Id && t.Id != seller.Id && IsAiTeam(t) && FreePlaces(t) > 0 && t.Finances.Balance >= price + 4_000_000)
            .OrderByDescending(t => t.Finances.Balance).FirstOrDefault();
    }

    private string? Sell(LeagueResponse league, LeagueTeamResponse team, LeagueDriverResponse d)
    {
        if (BuyerFor(league, team, d) is not { } buyer) return "Ahora mismo nadie puede pagarlo";
        var (low, high) = ReadPotential(league, team, d);
        long price = PriceOf(team, d.Overall, low, high);
        buyer.Finances.Balance -= price;
        team.Finances.Balance += price;
        d.AcademyTeamId = buyer.Id;
        return null;
    }

    /// <summary>He leaves a seat he had on loan: back to the academy he came from.</summary>
    private static void BackFromLoan(LeagueDriverResponse d)
    {
        if (d.LoanFrom == null) return;
        d.AcademyTeamId = d.LoanFrom;
        d.LoanFrom = null;
    }

    // ---------- Through the season ----------

    /// <summary>After each Grand Prix: the cadets race in their own categories and train; computer-run teams fill their places.</summary>
    private void RunAcademies(LeagueResponse league, int round)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList())
        {
            EnsureCandidates(league, team);
            if (IsAiTeam(team))
                while (FreePlaces(team) > 0 && team.Finances.Balance > 5_000_000 && AcademyOf(league, team).Candidates.FirstOrDefault() is { PotentialHigh: >= 86 } best)
                    if (SignCadet(league, team, best.DriverId) != null) break;
            foreach (var d in CadetsOf(team))
            {
                EnsureProgression(d);
                var j = d.Junior ??= new JuniorRecord { Since = league.SeasonNumber };
                int place = Academy.JuniorPosition(d.Overall, d.Age, Roll($"{league.Id}|{league.SeasonNumber}|{round}|{d.DriverId}|junior"));
                j.Last = place; j.Races++; j.Points += ChampionshipPoints.For(place, false);
                if (place == 1) j.Wins++;
                if (place <= 3) j.Podiums++;
                d.LastXp = DriverProgression.Earned(Academy.JuniorXp(place), d.XpRate, Academy.Training(AcademyLevel(team)) * (Has(team, Facility.YouthAcademy, "TRAIN") ? 1.3 : 1));
                d.Xp += d.LastXp;
                d.ImprovementPoints += d.Xp / DriverProgression.XpPerPoint;
                d.Xp %= DriverProgression.XpPerPoint;
                while (d.ImprovementPoints > 0 && Academy.Pick(j.Focus, d.Stats, d.PotentialStats) is { } stat) Train(d, stat);
            }
        }
        if (round == Math.Max(1, league.Calendar.Count - 2))
            foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
                foreach (var d in CadetsOf(team).Where(d => d.Age == Academy.LeaveAge - 1))
                    Notify(team, "hq", "Academia", $"{DriverName(d)}: hora de decidir",
                        $"La próxima temporada cumple {Academy.LeaveAge} años y dejará la Academia. Si no lo subes al equipo o lo vendes antes, quedará libre para cualquiera.", "academy");
    }

    /// <summary>A new season for the academies: the oldest leave, the junior championship starts again and new candidates come.</summary>
    private void NewAcademyYear(LeagueResponse league, IReadOnlyDictionary<string, string> news)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            var lines = new List<string>();
            foreach (var d in CadetsOf(team))
            {
                if (news.TryGetValue(d.DriverId, out var what)) lines.Add(what);
                if (d.Age >= Academy.LeaveAge)
                {
                    d.AcademyTeamId = null;
                    lines.Add($"{DriverName(d)} deja la Academia y queda libre.");
                }
                else if (d.Age == Academy.DebutAge) lines.Add($"{DriverName(d)} ya puede debutar: súbelo, cédelo, véndelo o déjalo madurar.");
                if (d.Junior is { } j) { j.Points = j.Wins = j.Podiums = j.Races = j.Last = 0; }
            }
            EnsureCandidates(league, team);
            int free = FreePlaces(team);
            lines.Add($"Hay {team.AcademyCandidates.Count} candidatos nuevos{(free > 0 ? $" y {free} plaza{(free > 1 ? "s" : "")} libre{(free > 1 ? "s" : "")}" : ", pero no quedan plazas")}.");
            Notify(team, "hq", "Academia", "Empieza el curso en la Academia", string.Join(" ", lines), "academy");
        }
    }
}
