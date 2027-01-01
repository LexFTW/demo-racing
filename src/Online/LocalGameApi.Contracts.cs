using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// Driver contracts, as in Motorsport Manager. Every driver with a seat has a contract to the end of a season
/// (one to three), a salary and a role (number one or two). During the season only free agents can be signed;
/// after the last Grand Prix the contract window opens for <see cref="LeagueResponse.ContractDays"/> days:
/// <list type="bullet">
/// <item>Drivers whose contract ends (or who rescinded) can be renewed by their team or signed by anyone.</item>
/// <item>Drivers still under contract can be signed by paying their release clause to their team.</item>
/// <item>Offers aren't signed on the spot: every midnight each driver takes the best of his offers, if it
/// reaches what he wants (<see cref="OfferScore"/>), and the others hear they lost him.</item>
/// </list>
/// When it closes, drivers whose contract ended leave their team and empty seats go to the best free agents.
/// Mid-season, a driver who earns more than he is paid may ask for a raise: a negotiation in his message,
/// and if no deal is struck he rescinds at the end of the season.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>The score (0..100) an offer needs for a driver to take it.</summary>
    public const int OfferThreshold = 70;
    public const int RaisePatience = 3;

    /// <summary>
    /// How much a driver likes an offer: salary 65 points (none at 75% of his ask, all at 100%) plus up to
    /// 10 more for paying above it (all at 130%), the contract length 15 (8 one season off), the role 10 (none
    /// if he wants to lead and isn't offered it) and the team's appeal (0..10).
    /// </summary>
    public static int OfferScore(DriverAsk ask, long salary, int seasons, int role, int appeal)
    {
        double ratio = ask.Salary <= 0 ? 1 : (double)salary / ask.Salary;
        double pay = 65 * Math.Clamp((ratio - 0.75) / 0.25, 0, 1) + 10 * Math.Clamp((ratio - 1) / 0.3, 0, 1);
        int diff = Math.Abs(seasons - ask.Seasons);
        double length = diff == 0 ? 15 : diff == 1 ? 8 : 0;
        double lead = ask.WantsLead && role != 1 ? 0 : 10;
        return (int)Math.Round(Math.Clamp(pay + length + lead + appeal, 0, 100));
    }

    public static long Clause(LeagueDriverResponse d) => Math.Max(1_000_000, RoundTo((long)(d.MarketValue * 1.5), 100_000));

    public static int AgeOf(LeagueDriverResponse d) => d.Age > 0 ? d.Age
        : int.TryParse(d.Identity.DateOfBirth.Length >= 4 ? d.Identity.DateOfBirth[..4] : "", out int y) ? Generations.FirstYear - y : 27;

    private LeagueTeamResponse? TeamOfDriver(string leagueId, string driverId) =>
        _s.LeagueTeams.FirstOrDefault(t => t.LeagueId == leagueId && t.DriverIds.Contains(driverId));

    /// <summary>His contract ends this season, he retires, or he rescinded: he is free to sign anywhere in the window.</summary>
    private static bool Expiring(LeagueResponse league, LeagueDriverResponse d) =>
        d.Salary > 0 && (d.ContractUntil <= league.SeasonNumber || d.Leaving || d.Retiring);

    /// <summary>Drivers who stay with the team next season (contract beyond this one, not leaving).</summary>
    private List<LeagueDriverResponse> Committed(LeagueResponse league, LeagueTeamResponse team) =>
        team.DriverIds.Select(id => LeagueDriver(league.Id, id)).Where(d => !Expiring(league, d)).ToList();

    /// <summary>
    /// What a driver asks of a team this season: around his usual salary (more after a good season, more
    /// again from the team he rescinded with, a little less from his own team), a length by his age, and the
    /// lead if he is good enough or wants it anyway.
    /// </summary>
    private DriverAsk AskOf(LeagueResponse league, LeagueDriverResponse d, LeagueTeamResponse? team)
    {
        string key = $"{league.Id}|{league.SeasonNumber}|{d.DriverId}";
        int points = RacesOf(league.Id).SelectMany(r => r.Classification).Where(e => e.DriverId == d.DriverId).Sum(e => e.Points);
        double factor = 0.95 + Roll(key + "s") * 0.2 + Math.Min(0.25, points / 400.0);
        var own = TeamOfDriver(league.Id, d.DriverId);
        if (team != null && own?.Id == team.Id) factor *= d.Leaving ? 1.15 : 0.95;
        int age = AgeOf(d);
        int seasons = age >= 36 ? 1 : age >= 32 ? 1 + (int)(Roll(key + "y") * 2) : 2 + (int)(Roll(key + "y") * 2);
        return new DriverAsk
        {
            Salary = Math.Max(300_000, RoundTo((long)(DriverSalary(d) * factor), 50_000)),
            Seasons = Math.Clamp(seasons, 1, 3),
            WantsLead = d.Overall >= 86 || Roll(key + "lead") < 0.25,
        };
    }

    /// <summary>How a team appeals to drivers (0..10): by its place in the constructors' table.</summary>
    private int Appeal(LeagueResponse league, LeagueTeamResponse team)
    {
        if (RacesOf(league.Id).Count == 0) return 5;
        var table = BuildSeason(league).Teams;
        var row = table.FirstOrDefault(t => t.Id == team.TeamId);
        if (row == null || table.Count < 2) return 5;
        return (int)Math.Round(10.0 * (table.Count - row.Position) / (table.Count - 1));
    }

    private int Score(LeagueResponse league, LeagueDriverResponse d, LeagueTeamResponse team, long salary, int seasons, int role) =>
        OfferScore(AskOf(league, d, team), salary, seasons, role, Appeal(league, team));

    private string DriverName(LeagueDriverResponse d) => $"{d.Identity.FirstName} {d.Identity.LastName}";
    private string TeamName(LeagueTeamResponse t) => Teams.All.FirstOrDefault(x => x.Id == t.TeamId)?.Name ?? t.TeamId;

    // ---------- The screen ----------

    private DateTime WindowClosesAt(LeagueResponse league) =>
        StartOf(league).AddDays(league.RaceDays[^1] + league.ContractDays + 1 - league.DayOffset).ToDateTime(TimeOnly.MinValue);

    private ContractDriverResponse ContractView(LeagueResponse league, LeagueTeamResponse viewer, LeagueDriverResponse d, int appeal, bool window)
    {
        var team = TeamOfDriver(league.Id, d.DriverId);
        bool expiring = team != null && Expiring(league, d);
        var mine = window ? _s.DriverOffers.FirstOrDefault(o => o.LeagueTeamId == viewer.Id && o.DriverId == d.DriverId && o.Status == DriverOfferStatus.Pending) : null;
        return new ContractDriverResponse
        {
            DriverId = d.DriverId, LeagueTeamId = team?.Id, Salary = d.Salary, ContractUntil = d.ContractUntil, Role = d.Role,
            Leaving = d.Leaving, Expiring = expiring, Free = team == null,
            Clause = team != null && !expiring && team.Id != viewer.Id ? Clause(d) : 0,
            SigningFee = team == null ? SigningFee(d) : 0,
            Ask = window || team == null ? AskOf(league, d, viewer) : new DriverAsk { Salary = d.Salary },
            Appeal = appeal,
            Offers = window ? _s.DriverOffers.Count(o => o.LeagueId == league.Id && o.DriverId == d.DriverId && o.Status == DriverOfferStatus.Pending) : 0,
            MyOfferId = mine?.Id,
        };
    }

    private ContractsResponse ContractsOf(LeagueResponse league, LeagueTeamResponse team)
    {
        bool window = league.Status == LeagueStatus.Offseason && league.RaceDays.Count > 0;
        int appeal = Appeal(league, team);
        var now = Clock();
        var r = new ContractsResponse
        {
            Window = window, Season = league.SeasonNumber, ContractDays = league.ContractDays, Threshold = OfferThreshold,
            Balance = team.Finances.Balance,
            RacesToWindow = league.Status == LeagueStatus.Season ? Math.Max(0, league.Calendar.Count - RacesOf(league.Id).Count) : 0,
            DecidesInSeconds = (long)(now.Date.AddDays(1) - now).TotalSeconds,
        };
        if (window)
        {
            var closes = WindowClosesAt(league);
            r.ClosesAt = closes.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            r.ClosesInSeconds = Math.Max(0, (long)(closes - now).TotalSeconds);
        }
        r.Mine = team.DriverIds.Select(id => ContractView(league, team, LeagueDriver(league.Id, id), appeal, window)).ToList();
        var others = _s.Drivers.Where(d => d.LeagueId == league.Id && !team.DriverIds.Contains(d.DriverId) && OnMarket(d) && !(window && d.Retiring));
        // During the season only free agents are on the market; in the window, everyone.
        r.Market = others.Select(d => ContractView(league, team, d, appeal, window))
            .Where(c => window || c.Free)
            .OrderByDescending(c => c.Expiring || c.Free).ThenByDescending(c => LeagueDriver(league.Id, c.DriverId).Overall).ToList();
        r.Offers = _s.DriverOffers.Where(o => o.LeagueTeamId == team.Id && o.Season == league.SeasonNumber && o.Status != DriverOfferStatus.Withdrawn)
            .OrderBy(o => o.Status == DriverOfferStatus.Pending ? 0 : 1).ThenByDescending(o => o.Day).ToList();
        return r;
    }

    public Task<ApiResult<ContractsResponse>> GetContracts(string leagueId, string leagueTeamId)
    {
        Sync(leagueId);
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<ContractsResponse>(missing));
        return Done(ApiResult<ContractsResponse>.Ok(ContractsOf(league!, team!)));
    }

    // ---------- Offers ----------

    public Task<ApiResult<ContractsResponse>> MakeDriverOffer(string leagueId, string leagueTeamId, DriverOfferRequest req)
    {
        Sync(leagueId);
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<ContractsResponse>(missing));
        if (league!.Status != LeagueStatus.Offseason || league.RaceDays.Count == 0)
            return Done(Conflict<ContractsResponse>("Las ofertas a pilotos se hacen en la ventana de contratos, al acabar la temporada"));
        var d = _s.Drivers.FirstOrDefault(x => x.LeagueId == leagueId && x.DriverId == req.DriverId);
        if (d == null) return Done(NotFound<ContractsResponse>("Piloto"));
        if (d.AcademyTeamId != null || d.LoanFrom != null) return Done(Conflict<ContractsResponse>($"{DriverName(d)} pertenece a la Academia de otro equipo"));
        if (d.Retiring || d.RetiredSeason > 0) return Done(Conflict<ContractsResponse>($"{DriverName(d)} se retira: no busca equipo"));
        var holder = TeamOfDriver(leagueId, d.DriverId);
        bool renewal = holder?.Id == team!.Id;
        if (renewal && !Expiring(league, d)) return Done(Conflict<ContractsResponse>("Ya tiene contrato contigo para la próxima temporada"));
        if (req.Seasons is < 1 or > 3) return Done(Invalid<ContractsResponse>("El contrato debe ser de 1 a 3 temporadas"));
        if (req.Role is not (1 or 2)) return Done(Invalid<ContractsResponse>("Elige si será el piloto nº 1 o el nº 2"));
        if (req.Salary < 100_000) return Done(Invalid<ContractsResponse>("El salario es demasiado bajo"));
        long clause = holder != null && !renewal && !Expiring(league, d) ? Clause(d) : 0;
        if (clause > team.Finances.Balance) return Done(Conflict<ContractsResponse>($"Su cláusula es de {Ui(clause)} y no tienes caja suficiente"));
        string? release = null;
        if (!renewal)
        {
            var committed = Committed(league, team);
            if (committed.Count >= 2)
            {
                if (req.ReleaseDriverId == null || committed.All(c => c.DriverId != req.ReleaseDriverId))
                    return Done(Conflict<ContractsResponse>("Tienes los dos asientos ocupados la próxima temporada: elige quién deja su sitio"));
                release = req.ReleaseDriverId;
            }
        }
        // A new offer for the same driver replaces the last one.
        foreach (var old in _s.DriverOffers.Where(o => o.LeagueTeamId == team.Id && o.DriverId == d.DriverId && o.Status == DriverOfferStatus.Pending))
            old.Status = DriverOfferStatus.Withdrawn;
        _s.DriverOffers.Add(new DriverOfferResponse
        {
            Id = NewId(), LeagueId = leagueId, LeagueTeamId = team.Id, DriverId = d.DriverId, Salary = RoundTo(req.Salary, 10_000),
            Seasons = req.Seasons, Role = req.Role, ReleaseDriverId = release, Clause = clause, Day = league.ProcessedDay, Season = league.SeasonNumber,
        });
        Commit();
        Publish(leagueId, "DriverOfferMade", new { leagueTeamId = team.Id, driverId = d.DriverId });
        return Done(ApiResult<ContractsResponse>.Ok(ContractsOf(league, team)));
    }

    public Task<ApiResult<ContractsResponse>> WithdrawDriverOffer(string leagueId, string leagueTeamId, string offerId)
    {
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<ContractsResponse>(missing));
        var offer = _s.DriverOffers.FirstOrDefault(o => o.Id == offerId && o.LeagueTeamId == team!.Id && o.Status == DriverOfferStatus.Pending);
        if (offer == null) return Done(NotFound<ContractsResponse>("Oferta"));
        offer.Status = DriverOfferStatus.Withdrawn;
        Commit();
        return Done(ApiResult<ContractsResponse>.Ok(ContractsOf(league!, team!)));
    }

    /// <summary>Why an offer can't go through now (no seat, no cash), or null.</summary>
    private string? Blocked(LeagueResponse league, DriverOfferResponse o, LeagueTeamResponse buyer, LeagueDriverResponse d)
    {
        var holder = TeamOfDriver(league.Id, d.DriverId);
        if (holder?.Id == buyer.Id) return Expiring(league, d) ? null : "Ya había renovado";
        long clause = holder != null && !Expiring(league, d) ? Clause(d) : 0;
        if (clause > buyer.Finances.Balance) return "No tenías caja para pagar su cláusula";
        var committed = Committed(league, buyer);
        if (committed.Count >= 2 && (o.ReleaseDriverId == null || committed.All(c => c.DriverId != o.ReleaseDriverId)))
            return "Ya no tenías asiento libre para él";
        return null;
    }

    /// <summary>
    /// Midnight in the window: each driver with offers takes the best one that reaches what he wants (the
    /// best drivers choose first); the rest hear the news.
    /// </summary>
    private void ResolveDriverOffers(LeagueResponse league)
    {
        // Offers made today wait for the next midnight.
        var pending = _s.DriverOffers.Where(o => o.LeagueId == league.Id && o.Status == DriverOfferStatus.Pending && o.Day < league.ProcessedDay).ToList();
        foreach (var group in pending.GroupBy(o => o.DriverId).OrderByDescending(g => LeagueDriver(league.Id, g.Key).Overall))
        {
            var d = LeagueDriver(league.Id, group.Key);
            var scored = new List<(DriverOfferResponse O, LeagueTeamResponse T, int S)>();
            foreach (var o in group)
            {
                var buyer = _s.LeagueTeams.First(t => t.Id == o.LeagueTeamId);
                if (Blocked(league, o, buyer, d) is { } why) { Close(o, DriverOfferStatus.Lost, why); continue; }
                scored.Add((o, buyer, Score(league, d, buyer, o.Salary, o.Seasons, o.Role)));
            }
            var best = scored.OrderByDescending(x => x.S).ThenByDescending(x => x.O.Salary).ThenBy(x => x.O.Day).FirstOrDefault();
            bool signs = best.O != null && best.S >= OfferThreshold;
            if (signs) SignOffer(league, best.O, best.T, d);
            foreach (var (o, t, s) in scored.Where(x => x.O != best.O || !signs))
            {
                if (signs) Close(o, DriverOfferStatus.Lost, $"Ha firmado con {TeamName(best.T)}");
                else
                {
                    var ask = AskOf(league, d, t);
                    Close(o, DriverOfferStatus.Rejected, $"No le convence: pide unos {Ui(ask.Salary)} por {ask.Seasons} temporada{(ask.Seasons > 1 ? "s" : "")}{(ask.WantsLead ? " y ser el nº 1" : "")}");
                }
            }
        }
    }

    private void Close(DriverOfferResponse o, string status, string message)
    {
        o.Status = status;
        o.Message = message;
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == o.LeagueTeamId);
        var d = _s.Drivers.FirstOrDefault(x => x.LeagueId == o.LeagueId && x.DriverId == o.DriverId);
        if (team == null || d == null) return;
        string name = DriverName(d);
        if (status == DriverOfferStatus.Rejected)
            Notify(team, "driver", name, $"{name} rechaza tu oferta", $"{o.Message}. Puedes mejorarla antes de la próxima medianoche.", "contracts");
        else if (status == DriverOfferStatus.Lost)
            Notify(team, "driver", name, $"Tu oferta por {name} no ha salido", $"{o.Message}.", "contracts");
    }

    /// <summary>He takes the offer: renewal, or he moves (his team gets the clause, the buyer's leaver makes room).</summary>
    private void SignOffer(LeagueResponse league, DriverOfferResponse o, LeagueTeamResponse buyer, LeagueDriverResponse d)
    {
        var holder = TeamOfDriver(league.Id, d.DriverId);
        int until = league.SeasonNumber + o.Seasons;
        string name = DriverName(d);
        if (holder?.Id == buyer.Id)
        {
            SeatOnContract(buyer, d, o.Salary, until, o.Role);
            o.Status = DriverOfferStatus.Accepted;
            o.Message = "Renovado";
            Notify(buyer, "driver", name, $"{name} renueva", $"Sigue contigo hasta la T{until}: {Ui(o.Salary)} por temporada, como piloto nº {o.Role}.", "contracts");
            return;
        }
        if (holder != null)
        {
            bool expiring = Expiring(league, d);
            long clause = expiring ? 0 : Clause(d);
            buyer.Finances.Balance -= clause;
            holder.Finances.Balance += clause;
            Unseat(holder, d.DriverId);
            Notify(holder, "driver", name, $"{name} se marcha a {TeamName(buyer)}",
                clause > 0 ? $"{TeamName(buyer)} ha pagado su cláusula de {Ui(clause)}. Tienes un asiento libre para la próxima temporada." : "Acababa contrato y ha firmado con ellos. Tienes un asiento libre para la próxima temporada.",
                "contracts");
            o.Clause = clause;
        }
        // Room in the buyer's car: the driver he named, else one whose contract ends.
        int seat = -1;
        if (buyer.DriverIds.Count >= 2)
        {
            string? leaving = o.ReleaseDriverId != null && buyer.DriverIds.Contains(o.ReleaseDriverId) ? o.ReleaseDriverId
                : buyer.DriverIds.Select(id => LeagueDriver(league.Id, id)).Where(x => Expiring(league, x)).OrderBy(x => x.Overall).FirstOrDefault()?.DriverId;
            if (leaving != null)
            {
                seat = buyer.DriverIds.IndexOf(leaving);
                var l = LeagueDriver(league.Id, leaving);
                if (Expiring(league, l)) Unseat(buyer, leaving); else Release(buyer, leaving);
                seat = Math.Min(seat, buyer.DriverIds.Count);
            }
        }
        SeatOnContract(buyer, d, o.Salary, until, o.Role, seat);
        d.MovedAtRound = RacesOf(league.Id).Count;
        o.Status = DriverOfferStatus.Accepted;
        o.Message = "Firmado";
        Notify(buyer, "driver", name, $"{name} firma contigo", $"Correrá contigo desde la T{league.SeasonNumber + 1} hasta la T{until}: {Ui(o.Salary)} por temporada, como piloto nº {o.Role}.", "contracts");
        Publish(league.Id, "DriverSigned", new { leagueTeamId = buyer.Id, driverId = d.DriverId, fee = o.Clause });
    }

    // ---------- The window ----------

    /// <summary>After the last Grand Prix: the window opens (each manager hears who is out of contract).</summary>
    private void OpenContractWindow(LeagueResponse league)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            var ending = team.DriverIds.Select(id => LeagueDriver(league.Id, id)).Where(d => Expiring(league, d)).Select(DriverName).ToList();
            Notify(team, "hq", "Dirección deportiva", "Se abre la ventana de contratos",
                $"Tienes {league.ContractDays} días para renovar a los tuyos y fichar pilotos de otros equipos. Cada medianoche, los pilotos eligen entre sus ofertas. "
                + (ending.Count == 0 ? "Tus dos pilotos tienen contrato para la próxima temporada." : $"Acaban contrato: {string.Join(" y ", ending)}.")
                + (Eras.Dividend(team.Finances.Balance) is > 0 and var dividend ? $" Ojo: con la caja de hoy, la junta se llevaría {Ui(dividend)} al empezar la temporada (la mitad de lo que pase de {Ui(Eras.CashKept)}). Inviértelo antes." : ""),
                "contracts");
        }
        RunAiContracts(league);
    }

    /// <summary>Two Grands Prix from the end: who will be out of contract.</summary>
    private void NotifyExpiringSoon(LeagueResponse league)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            var ending = team.DriverIds.Select(id => LeagueDriver(league.Id, id)).Where(d => Expiring(league, d) && !d.Retiring).ToList();
            if (ending.Count == 0) continue;
            Notify(team, "hq", "Dirección deportiva", $"Acaba{(ending.Count > 1 ? "n" : "")} contrato: {string.Join(" y ", ending.Select(DriverName))}",
                $"Al acabar la temporada se abre la ventana de contratos ({league.ContractDays} días). Allí podrás renovar{(ending.Count > 1 ? "los" : "lo")}, pero otros equipos también podrán hacerle{(ending.Count > 1 ? "s" : "")} ofertas.",
                "contracts");
        }
    }

    /// <summary>
    /// The window closes (the new season has begun): drivers whose contract ended leave their team, pending
    /// offers lapse, and empty seats go to the best free agents (on a one-season contract).
    /// </summary>
    private void CloseContractWindow(LeagueResponse league)
    {
        foreach (var o in _s.DriverOffers.Where(o => o.LeagueId == league.Id && o.Status == DriverOfferStatus.Pending))
        {
            o.Status = DriverOfferStatus.Lost;
            o.Message = "Se cerró la ventana";
        }
        _s.DriverOffers.RemoveAll(o => o.LeagueId == league.Id && o.Season < league.SeasonNumber - 1);
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        var gone = new Dictionary<string, List<string>>();
        foreach (var team in teams)
            foreach (var d in team.DriverIds.Select(id => LeagueDriver(league.Id, id)).Where(d => d.ContractUntil < league.SeasonNumber || d.Leaving || d.Retiring).ToList())
            {
                Unseat(team, d.DriverId);
                (gone.TryGetValue(team.Id, out var l) ? l : gone[team.Id] = new()).Add(DriverName(d));
            }
        var before = teams.ToDictionary(t => t.Id, t => t.DriverIds.ToList());
        TurnOfTheYear(league);
        FillEmptySeats(league);
        foreach (var team in teams)
        {
            var arrived = team.DriverIds.Except(before[team.Id]).Select(id => DriverName(LeagueDriver(league.Id, id))).ToList();
            if (!gone.TryGetValue(team.Id, out var left) && arrived.Count == 0) continue;
            Notify(team, "hq", "Dirección deportiva", "Se cierra la ventana de contratos",
                (left is { Count: > 0 } ? $"{string.Join(" y ", left)} deja{(left.Count > 1 ? "n" : "")} el equipo al acabar su contrato. " : "")
                + (arrived.Count > 0 ? $"Para el asiento libre llega {string.Join(" y ", arrived)}, agente libre, con contrato de una temporada." : ""),
                "contracts");
        }
    }

    /// <summary>
    /// Computer-run teams in the window: they renew the drivers they want to keep at what they ask and, for
    /// each seat they will have free, make an offer to the best driver they can get (one at a time).
    /// </summary>
    private void RunAiContracts(LeagueResponse league)
    {
        if (league.Status != LeagueStatus.Offseason) return;
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t)).ToList())
        {
            bool Pending(string driverId) => _s.DriverOffers.Any(o => o.LeagueTeamId == team.Id && o.DriverId == driverId && o.Status == DriverOfferStatus.Pending);
            void Offer(LeagueDriverResponse d, double over, string? release = null)
            {
                var ask = AskOf(league, d, team);
                _s.DriverOffers.Add(new DriverOfferResponse
                {
                    Id = NewId(), LeagueId = league.Id, LeagueTeamId = team.Id, DriverId = d.DriverId, Salary = RoundTo((long)(ask.Salary * over), 10_000),
                    Seasons = ask.Seasons, Role = ask.WantsLead || Committed(league, team).All(c => c.Overall < d.Overall) ? 1 : 2,
                    ReleaseDriverId = release, Day = league.ProcessedDay, Season = league.SeasonNumber,
                });
            }
            foreach (var d in team.DriverIds.Select(id => LeagueDriver(league.Id, id)).Where(d => Expiring(league, d) && !d.Retiring && d.LoanFrom == null && !Pending(d.DriverId)).ToList())
                if (!_s.DriverOffers.Any(o => o.LeagueTeamId == team.Id && o.DriverId == d.DriverId && o.Season == league.SeasonNumber) // once: a no is a no
                    && (d.Overall >= 80 || Roll($"{league.Id}{league.SeasonNumber}{d.DriverId}keep") < 0.5))
                    Offer(d, 1.0);
            int free = 2 - Committed(league, team).Count - _s.DriverOffers.Count(o => o.LeagueTeamId == team.Id && o.Status == DriverOfferStatus.Pending);
            // A seat for the best of its academy, if he is ready for it.
            free -= CadetsOf(team).Count(d => d.Age >= Academy.DebutAge && Prospect(d) >= 82);
            if (free <= 0) continue;
            var wanted = _s.Drivers.Where(d => d.LeagueId == league.Id && OnMarket(d) && !d.Retiring && !team.DriverIds.Contains(d.DriverId) && !Pending(d.DriverId)
                    && (TeamOfDriver(league.Id, d.DriverId) == null || Expiring(league, d))
                    && !_s.DriverOffers.Any(o => o.LeagueTeamId == team.Id && o.DriverId == d.DriverId && o.Season == league.SeasonNumber))
                .OrderByDescending(Prospect).ThenBy(d => Roll(team.Id + d.DriverId)).Take(3).ToList();
            if (wanted.Count == 0) continue;
            var pick = wanted[(int)(Roll($"{team.Id}{league.ProcessedDay}pick") * wanted.Count) % wanted.Count];
            if (AskOf(league, pick, team).Salary <= Math.Max(team.Finances.Balance / 4, 2_000_000)) Offer(pick, 1.05);
        }
    }

    // ---------- A raise, mid-season ----------

    /// <summary>
    /// After a Grand Prix (from the third, not in the last two): a driver of a manager's team who earns
    /// clearly less than he is worth, under contract beyond this season, may ask for a raise (once a season,
    /// one per team).
    /// </summary>
    private void RaiseRequests(LeagueResponse league, int round)
    {
        if (round < 3 || round > league.Calendar.Count - 2) return;
        var races = RacesOf(league.Id).OrderByDescending(r => r.Round).Take(4).ToList();
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && !IsAiTeam(t)))
        {
            if (_s.Messages.Any(m => m.Message.LeagueTeamId == team.Id && m.Message.Kind == "raise" && m.Message.AnsweredOptionId == null)) continue;
            foreach (var d in team.DriverIds.Select(id => LeagueDriver(league.Id, id)).OrderByDescending(d => d.Overall))
            {
                if (d.ContractUntil <= league.SeasonNumber || d.Leaving || d.Retiring || d.RaiseSeason == league.SeasonNumber || d.Salary <= 0) continue;
                int podiums = races.SelectMany(r => r.Classification).Count(e => e.DriverId == d.DriverId && !e.Retired && e.Position <= 3);
                long worth = (long)(DriverSalary(d) * (1 + 0.12 * podiums));
                if (worth < d.Salary * 1.25) continue;
                if (Roll($"{league.Id}{round}{d.DriverId}raise") > 0.45) continue;
                d.RaiseSeason = league.SeasonNumber;
                var ask = AskOf(league, d, team);
                long askSalary = Math.Max(RoundTo(worth, 50_000), RoundTo((long)(d.Salary * 1.25), 50_000));
                string name = DriverName(d);
                var msg = new TeamMessageResponse
                {
                    Id = NewId(), LeagueId = league.Id, LeagueTeamId = team.Id, TemplateId = "raise", Kind = "raise", Round = round,
                    TrackId = league.Calendar[round - 1], Sender = "driver", SenderName = name, DriverId = d.DriverId, Day = league.ProcessedDay,
                    Subject = "«Creo que valgo más»",
                    Body = (podiums > 0 ? $"«{(podiums == 1 ? "Un podio" : $"{podiums} podios")} en las últimas carreras. " : "«Estoy rindiendo por encima de lo que cobro. ")
                        + $"Cobro {Ui(d.Salary)} y en el paddock se habla de mucho más. Quiero que el contrato refleje lo que aporto, o el año que viene buscaré equipo.»",
                    Raise = new RaiseNegotiation
                    {
                        CurrentSalary = d.Salary, CurrentUntil = d.ContractUntil, CurrentRole = d.Role,
                        AskSalary = askSalary, AskUntil = Math.Min(league.SeasonNumber + 3, Math.Max(d.ContractUntil, league.SeasonNumber + ask.Seasons)), WantsLead = ask.WantsLead,
                        MinUntil = d.ContractUntil, MaxUntil = Math.Max(d.ContractUntil, league.SeasonNumber + 3),
                        Patience = RaisePatience, MaxPatience = RaisePatience,
                    },
                };
                _s.Messages.Add(new StoredMessage { Message = msg, Expires = StartOf(league).AddDays(TodayOf(league) + 2 - league.DayOffset).ToDateTime(TimeOnly.MinValue) });
                Publish(league.Id, "MessageReceived", new { leagueTeamId = team.Id, messageId = msg.Id });
                Push(team, PushKind.Decisions, $"{name} quiere renegociar", $"Pide {Ui(askSalary)} por temporada. Si no llegáis a un acuerdo, buscará equipo.", "messages", msg.Id);
                break;
            }
        }
    }

    /// <summary>How he scores a raise proposal: as an offer, the contract length counted to the season asked.</summary>
    public static int RaiseScore(RaiseNegotiation n, long salary, int until, int role) =>
        OfferScore(new DriverAsk { Salary = n.AskSalary, Seasons = n.AskUntil, WantsLead = n.WantsLead }, salary, until, role, 5);

    public Task<ApiResult<TeamMessageResponse>> ProposeRaise(string leagueId, string leagueTeamId, string messageId, RaiseProposalRequest req)
    {
        Sync(leagueId);
        var stored = _s.Messages.FirstOrDefault(m => m.Message.Id == messageId && m.Message.LeagueTeamId == leagueTeamId && m.Message.LeagueId == leagueId);
        if (stored?.Message.Raise is not { } n) return Done(NotFound<TeamMessageResponse>("Negociación"));
        if (stored.Message.AnsweredOptionId != null) return Done(Conflict<TeamMessageResponse>("La negociación ya se cerró"));
        if (req.Until < n.MinUntil || req.Until > n.MaxUntil) return Done(Invalid<TeamMessageResponse>($"El contrato puede ir hasta la T{n.MinUntil}–T{n.MaxUntil}"));
        if (req.Role is not (1 or 2)) return Done(Invalid<TeamMessageResponse>("Elige si será el piloto nº 1 o el nº 2"));
        if (req.Salary < n.CurrentSalary) return Done(Invalid<TeamMessageResponse>("Te pide una subida: no puedes ofrecerle menos de lo que cobra"));
        var team = _s.LeagueTeams.First(t => t.Id == leagueTeamId);
        var d = _s.Drivers.FirstOrDefault(x => x.LeagueId == leagueId && x.DriverId == stored.Message.DriverId);
        if (d == null || !team.DriverIds.Contains(d.DriverId)) return Done(Conflict<TeamMessageResponse>("Ya no está en tu equipo"));
        int score = RaiseScore(n, req.Salary, req.Until, req.Role);
        n.LastScore = score;
        var m = stored.Message;
        if (score >= OfferThreshold)
        {
            SeatOnContract(team, d, RoundTo(req.Salary, 10_000), req.Until, req.Role);
            m.AnsweredOptionId = "accepted";
            m.Reply = $"«Trato hecho. {Ui(req.Salary)} hasta la T{req.Until}: seguimos.»";
            n.LastReply = m.Reply;
            foreach (var k in new[] { "pace", "consistency" }) d.Form[k] = Math.Clamp(d.Form.GetValueOrDefault(k) + 1, -FormCap, FormCap);
        }
        else if (--n.Patience <= 0)
        {
            Rescind(d, m);
            m.Reply = "«No nos entendemos. Cumpliré el contrato hasta final de temporada y luego me iré.»";
            n.LastReply = m.Reply;
        }
        else
        {
            var wants = new List<string>();
            if (req.Salary < n.AskSalary * 0.97) wants.Add($"por debajo de {Ui(RoundTo((long)(n.AskSalary * 0.95), 50_000))} no hay trato");
            if (Math.Abs(req.Until - n.AskUntil) > 0) wants.Add($"quiero firmar hasta la T{n.AskUntil}");
            if (n.WantsLead && req.Role != 1) wants.Add("quiero ser el nº 1");
            n.LastReply = $"«{Ui(req.Salary)} se queda corto. {Cap(string.Join(", y ", wants.DefaultIfEmpty("Mejóralo un poco")))}.»";
        }
        Commit();
        return Done(ApiResult<TeamMessageResponse>.Ok(View(stored, Clock())));
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>No deal: he rescinds and leaves at the end of the season (he is free in the window).</summary>
    private void Rescind(LeagueDriverResponse d, TeamMessageResponse m)
    {
        d.Leaving = true;
        foreach (var k in new[] { "pace", "consistency" }) d.Form[k] = Math.Clamp(d.Form.GetValueOrDefault(k) - 1, -FormCap, FormCap);
        m.AnsweredOptionId = "refused";
    }

    // ---------- The season bonus ----------

    /// <summary>
    /// After the last Grand Prix of a season: this season's bonuses go, and the new ones are earned by the final drivers'
    /// table: the champion +2 on every stat for the next season, second and third +1, and the best-placed
    /// young driver (23 or under) outside them +1. Each manager hears about his.
    /// </summary>
    private void AwardSeasonBonuses(LeagueResponse league, SeasonResponse season)
    {
        foreach (var d in _s.Drivers.Where(d => d.LeagueId == league.Id))
        {
            d.SeasonBonus = 0;
            d.SeasonBonusReason = null;
        }
        if (season.Races.Count == 0) return;
        void Give(string driverId, int points, string reason)
        {
            if (_s.Drivers.FirstOrDefault(d => d.LeagueId == league.Id && d.DriverId == driverId) is not { } d || d.Retiring || d.SeasonBonus >= points) return;
            d.SeasonBonus = points;
            d.SeasonBonusReason = reason;
            if (TeamOfDriver(league.Id, d.DriverId) is { } team)
                Notify(team, "hq", "Dirección deportiva", $"{DriverName(d)}: +{points} la próxima temporada",
                    $"{reason}: correrá toda la T{league.SeasonNumber + 1} con +{points} en todas sus estadísticas, aparte de la forma.", null);
        }
        var table = season.Drivers.OrderBy(r => r.Position).Where(r => r.Points > 0).ToList();
        if (table.Count > 0) Give(table[0].Id, 2, $"Campeón de la T{league.SeasonNumber}");
        foreach (var r in table.Skip(1).Take(2)) Give(r.Id, 1, $"{r.Position}.º en el Mundial de la T{league.SeasonNumber}");
        var young = table.Skip(3).FirstOrDefault(r => _s.Drivers.FirstOrDefault(d => d.LeagueId == league.Id && d.DriverId == r.Id) is { } d && AgeOf(d) <= 23);
        if (young != null) Give(young.Id, 1, $"Mejor joven de la T{league.SeasonNumber}");
    }

    /// <summary>Gives seated drivers of leagues saved before contracts a contract and a role.</summary>
    private void EnsureContracts()
    {
        foreach (var l in _s.Leagues)
            foreach (var t in _s.LeagueTeams.Where(t => t.LeagueId == l.Id))
            {
                var ds = t.DriverIds.Select(id => _s.Drivers.FirstOrDefault(d => d.LeagueId == l.Id && d.DriverId == id)).OfType<LeagueDriverResponse>().ToList();
                foreach (var d in ds.Where(d => d.ContractUntil == 0))
                    d.ContractUntil = l.SeasonNumber + (int)(Roll(l.Id + d.DriverId + "contract") * 2);
                if (ds.Count > 0 && ds.Count(d => d.Role == 1) != 1)
                {
                    var lead = ds.OrderByDescending(d => d.Overall).First();
                    foreach (var d in ds) d.Role = d == lead ? 1 : 2;
                }
            }
    }
}
