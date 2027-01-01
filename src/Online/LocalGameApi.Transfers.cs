using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// The driver market, open once the starting auction is over (it never comes back):
/// <list type="bullet">
/// <item>Free agents (drivers without a seat: those the auction left unsold, and anyone let go) are signed
/// at once for a signing fee.</item>
/// <item>Drivers of other teams are bought with an offer: a computer-run team accepts if the fee reaches
/// what it asks, another player accepts or rejects it. Offers lapse at the next race.</item>
/// </list>
/// A team with both seats taken names who leaves (he becomes a free agent, and letting him go costs part
/// of his salary). A seat left empty is filled with the best free agent before the next race.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>Signing a free agent: a quarter of his market value, once.</summary>
    public const double SigningShare = 0.25;
    /// <summary>Letting a driver go: half his season salary.</summary>
    public const double ReleaseShare = 0.5;

    public static long DriverSalary(LeagueDriverResponse d) => RoundTo(d.MarketValue / 5, 10_000);
    public static long SigningFee(LeagueDriverResponse d) => Math.Max(100_000, RoundTo((long)(d.MarketValue * SigningShare), 100_000));
    public static long ReleaseCost(LeagueDriverResponse d) => RoundTo((long)(d.Salary * ReleaseShare), 10_000);

    private static bool MarketOpen(LeagueResponse league) =>
        league.Status is LeagueStatus.StaffNegotiations or LeagueStatus.Preseason or LeagueStatus.Season or LeagueStatus.Offseason;

    private LeagueDriverResponse LeagueDriver(string leagueId, string driverId) =>
        _s.Drivers.First(d => d.LeagueId == leagueId && d.DriverId == driverId);

    private IEnumerable<LeagueDriverResponse> FreeAgents(string leagueId)
    {
        var seated = _s.LeagueTeams.Where(t => t.LeagueId == leagueId).SelectMany(t => t.DriverIds).ToHashSet();
        return _s.Drivers.Where(d => d.LeagueId == leagueId && OnMarket(d) && !seated.Contains(d.DriverId));
    }

    /// <summary>What a computer-run team wants for one of its drivers: more for its better one.</summary>
    private long AskingFee(LeagueTeamResponse team, LeagueDriverResponse d)
    {
        bool best = team.DriverIds.Select(id => LeagueDriver(team.LeagueId, id)).OrderByDescending(x => x.Overall).First().DriverId == d.DriverId;
        return Math.Max(500_000, RoundTo((long)(d.MarketValue * (best ? 1.6 : 1.3)), 100_000));
    }

    private string? Locked(LeagueDriverResponse d, int round) =>
        d.LoanFrom != null ? "Está cedido: vuelve con su equipo al acabar la temporada" :
        d.MovedAtRound == round ? "Acaba de cambiar de equipo: no puede volver a moverse hasta la próxima carrera" : null;

    /// <summary>Offers made before the last race lapse.</summary>
    private void ExpireTransfers(string leagueId, int round)
    {
        foreach (var t in _s.Transfers.Where(t => LeagueOf(t) == leagueId && t.Status == TransferStatus.Pending && t.Round != round))
            t.Status = TransferStatus.Expired;
        _s.Transfers.RemoveAll(t => LeagueOf(t) == leagueId && t.Status != TransferStatus.Pending && t.Round < round - 1);
    }

    private string? LeagueOf(DriverTransferResponse t) => _s.LeagueTeams.FirstOrDefault(x => x.Id == t.ToLeagueTeamId)?.LeagueId;

    private DriverMarketResponse MarketView(LeagueResponse league, LeagueTeamResponse team)
    {
        int round = RacesOf(league.Id).Count;
        ExpireTransfers(league.Id, round);
        var others = _s.LeagueTeams.Where(t => t.LeagueId == league.Id && t.Id != team.Id).ToList();
        return new DriverMarketResponse
        {
            Open = MarketOpen(league),
            ReleaseShare = ReleaseShare,
            FreeAgents = FreeAgents(league.Id).OrderByDescending(d => d.Overall)
                .Select(d => new FreeAgentResponse { DriverId = d.DriverId, SigningFee = SigningFee(d), Salary = DriverSalary(d) }).ToList(),
            Listed = others.SelectMany(t => t.DriverIds.Select(id => (t, d: LeagueDriver(league.Id, id))))
                .OrderByDescending(x => x.d.Overall)
                .Select(x => new ListedDriverResponse
                {
                    DriverId = x.d.DriverId, LeagueTeamId = x.t.Id, Salary = x.d.Salary,
                    AskingFee = IsAiTeam(x.t) ? AskingFee(x.t, x.d) : null,
                    Locked = Locked(x.d, round),
                }).ToList(),
            Incoming = _s.Transfers.Where(t => t.FromLeagueTeamId == team.Id && t.Round == round).ToList(),
            Outgoing = _s.Transfers.Where(t => t.ToLeagueTeamId == team.Id && t.Round == round).ToList(),
        };
    }

    private (LeagueResponse? League, LeagueTeamResponse? Team, string? Error) MarketTeam(string leagueId, string leagueTeamId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return (null, null, "Liga");
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        return team == null ? (league, null, "Equipo") : (league, team, null);
    }

    public Task<ApiResult<DriverMarketResponse>> GetDriverMarket(string leagueId, string leagueTeamId)
    {
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<DriverMarketResponse>(missing));
        var view = MarketView(league!, team!);
        Commit();
        return Done(ApiResult<DriverMarketResponse>.Ok(view));
    }

    /// <summary>Checks the driver who would leave to make room (null when there is a free seat).</summary>
    private string? CheckRelease(LeagueTeamResponse team, string? releaseId, long cost, out long releaseCost)
    {
        releaseCost = 0;
        if (team.DriverIds.Count < 2) return releaseId != null && !team.DriverIds.Contains(releaseId) ? "Ese piloto no es tuyo" : null;
        if (releaseId == null) return "Tienes los dos asientos ocupados: elige qué piloto deja el equipo";
        if (!team.DriverIds.Contains(releaseId)) return "Ese piloto no es tuyo";
        releaseCost = ReleaseCost(LeagueDriver(team.LeagueId, releaseId));
        if (team.Finances.Balance < cost + releaseCost) return $"No tienes caja suficiente ({Money(cost + releaseCost)} con la rescisión)";
        return null;
    }

    private static string Money(long amount) => $"{amount / 1_000_000.0:0.#} M";

    /// <summary>Lets a driver go: he becomes a free agent, the team pays the rescission and stops paying his salary.</summary>
    private void Release(LeagueTeamResponse team, string driverId)
    {
        var d = LeagueDriver(team.LeagueId, driverId);
        team.Finances.Balance -= ReleaseCost(d);
        team.Finances.DriverPayroll.Committed = Math.Max(0, team.Finances.DriverPayroll.Committed - d.Salary);
        d.Salary = 0;
        ClearContract(d);
        team.DriverIds.Remove(driverId);
        BackFromLoan(d);
    }

    private static void ClearContract(LeagueDriverResponse d)
    {
        d.ContractUntil = 0;
        d.Role = 0;
        d.Leaving = false;
    }

    /// <summary>Takes a driver off a team (sold): his salary goes with him.</summary>
    private void Unseat(LeagueTeamResponse team, string driverId)
    {
        var d = LeagueDriver(team.LeagueId, driverId);
        team.Finances.DriverPayroll.Committed = Math.Max(0, team.Finances.DriverPayroll.Committed - d.Salary);
        d.Salary = 0;
        ClearContract(d);
        int seat = team.DriverIds.IndexOf(driverId);
        team.DriverIds.RemoveAt(seat);
        BackFromLoan(d);
    }

    /// <summary>Seats a driver where another left (same car), or in the free seat.</summary>
    private void SeatAt(LeagueTeamResponse team, string driverId, int seat)
    {
        Seat(team, driverId);
        if (seat >= 0 && seat < team.DriverIds.Count - 1)
        {
            team.DriverIds.Remove(driverId);
            team.DriverIds.Insert(seat, driverId);
        }
    }

    public Task<ApiResult<DriverMarketResponse>> SignFreeAgent(string leagueId, string leagueTeamId, SignFreeAgentRequest req)
    {
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<DriverMarketResponse>(missing));
        if (!MarketOpen(league!)) return Done(Conflict<DriverMarketResponse>("El mercado de pilotos abre al acabar la subasta"));
        if (league!.Status == LeagueStatus.Offseason)
            return Done(Conflict<DriverMarketResponse>("En la ventana de contratos, a los agentes libres también se les hace una oferta"));
        var d = FreeAgents(leagueId).FirstOrDefault(x => x.DriverId == req.DriverId);
        if (d == null) return Done(Conflict<DriverMarketResponse>("Ese piloto ya no está libre"));
        long fee = SigningFee(d);
        if (CheckRelease(team!, req.ReleaseDriverId, fee, out _) is { } error) return Done(Conflict<DriverMarketResponse>(error));
        if (team!.Finances.Balance < fee) return Done(Conflict<DriverMarketResponse>($"No tienes caja suficiente ({Money(fee)})"));
        int seat = req.ReleaseDriverId != null ? team.DriverIds.IndexOf(req.ReleaseDriverId) : -1;
        if (req.ReleaseDriverId != null && team.DriverIds.Count >= 2) Release(team, req.ReleaseDriverId);
        team.Finances.Balance -= fee;
        SeatAt(team, d.DriverId, seat);
        d.MovedAtRound = RacesOf(leagueId).Count;
        Commit();
        Publish(leagueId, "DriverSigned", new { leagueTeamId = team.Id, driverId = d.DriverId, fee });
        return Done(ApiResult<DriverMarketResponse>.Ok(MarketView(league!, team)));
    }

    public Task<ApiResult<DriverMarketResponse>> OfferForDriver(string leagueId, string leagueTeamId, TransferOfferRequest req)
    {
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<DriverMarketResponse>(missing));
        if (!MarketOpen(league!)) return Done(Conflict<DriverMarketResponse>("El mercado de pilotos abre al acabar la subasta"));
        // Drivers under contract change team only in the contract window (MakeDriverOffer).
        if (league!.Status is LeagueStatus.Preseason or LeagueStatus.Season or LeagueStatus.StaffNegotiations or LeagueStatus.Offseason)
            return Done(Conflict<DriverMarketResponse>("Los pilotos con contrato se fichan en la ventana de contratos, al acabar la temporada"));
        var seller = _s.LeagueTeams.FirstOrDefault(t => t.LeagueId == leagueId && t.Id != team!.Id && t.DriverIds.Contains(req.DriverId));
        if (seller == null) return Done(Conflict<DriverMarketResponse>("Ese piloto no está en otro equipo"));
        if (req.Fee <= 0) return Done(Invalid<DriverMarketResponse>("La oferta tiene que tener un importe"));
        int round = RacesOf(leagueId).Count;
        var d = LeagueDriver(leagueId, req.DriverId);
        if (Locked(d, round) is { } locked) return Done(Conflict<DriverMarketResponse>(locked));
        if (CheckRelease(team!, req.ReleaseDriverId, req.Fee, out _) is { } error) return Done(Conflict<DriverMarketResponse>(error));
        if (team!.Finances.Balance < req.Fee) return Done(Conflict<DriverMarketResponse>($"No tienes caja suficiente ({Money(req.Fee)})"));
        if (_s.Transfers.Any(t => t.ToLeagueTeamId == team.Id && t.DriverId == d.DriverId && t.Status == TransferStatus.Pending))
            return Done(Conflict<DriverMarketResponse>("Ya tienes una oferta en curso por este piloto"));

        var offer = new DriverTransferResponse
        {
            Id = NewId(), DriverId = d.DriverId, FromLeagueTeamId = seller.Id, ToLeagueTeamId = team.Id,
            Fee = RoundTo(req.Fee, 10_000), ReleaseDriverId = team.DriverIds.Count >= 2 ? req.ReleaseDriverId : null, Round = round,
        };
        _s.Transfers.Add(offer);
        if (IsAiTeam(seller))
        {
            long ask = AskingFee(seller, d);
            if (offer.Fee >= ask) Complete(offer);
            else
            {
                offer.Status = TransferStatus.Rejected;
                offer.Message = $"No vendemos por menos de {Money(ask)}";
            }
        }
        else
        {
            Publish(leagueId, "TransferOffered", new { transferId = offer.Id, sellerTeamId = seller.Id, buyerTeamId = team.Id, driverId = d.DriverId, fee = offer.Fee });
            Push(seller, PushKind.Market, $"{TeamName(team)} quiere a {DriverName(d)}", $"Ofrece {Ui(offer.Fee)}. Acepta o rechaza la oferta en el mercado.", "contracts");
        }
        Commit();
        return Done(ApiResult<DriverMarketResponse>.Ok(MarketView(league!, team)));
    }

    public Task<ApiResult<DriverMarketResponse>> RespondTransfer(string leagueId, string leagueTeamId, string transferId, RespondTransferRequest req)
    {
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<DriverMarketResponse>(missing));
        ExpireTransfers(leagueId, RacesOf(leagueId).Count);
        var offer = _s.Transfers.FirstOrDefault(t => t.Id == transferId && t.FromLeagueTeamId == team!.Id);
        if (offer == null) return Done(NotFound<DriverMarketResponse>("Oferta"));
        if (offer.Status != TransferStatus.Pending) return Done(Conflict<DriverMarketResponse>("Esa oferta ya no está en pie"));
        if (!req.Accept)
        {
            offer.Status = TransferStatus.Rejected;
            offer.Message = "Rechazada";
        }
        else
        {
            var buyer = _s.LeagueTeams.First(t => t.Id == offer.ToLeagueTeamId);
            if (!team!.DriverIds.Contains(offer.DriverId)) { offer.Status = TransferStatus.Expired; return Done(Conflict<DriverMarketResponse>("El piloto ya no está en tu equipo")); }
            long releaseCost = offer.ReleaseDriverId != null && buyer.DriverIds.Contains(offer.ReleaseDriverId) ? ReleaseCost(LeagueDriver(leagueId, offer.ReleaseDriverId)) : 0;
            bool buyerFull = buyer.DriverIds.Count >= 2 && (offer.ReleaseDriverId == null || !buyer.DriverIds.Contains(offer.ReleaseDriverId));
            if (buyerFull || buyer.Finances.Balance < offer.Fee + releaseCost)
            {
                offer.Status = TransferStatus.Expired;
                offer.Message = "El comprador ya no puede pagarlo o no tiene asiento libre";
                Commit();
                return Done(Conflict<DriverMarketResponse>(offer.Message));
            }
            Complete(offer);
        }
        Commit();
        Publish(leagueId, "TransferAnswered", new { transferId = offer.Id, buyerTeamId = offer.ToLeagueTeamId, status = offer.Status });
        if (_s.LeagueTeams.FirstOrDefault(t => t.Id == offer.ToLeagueTeamId) is { } to)
            Push(to, PushKind.Market, $"{TeamName(team!)} {(req.Accept ? "acepta" : "rechaza")} tu oferta por {DriverName(LeagueDriver(leagueId, offer.DriverId)!)}", req.Accept ? "Ya es piloto tuyo." : "Puedes mejorarla en el mercado.", "contracts");
        return Done(ApiResult<DriverMarketResponse>.Ok(MarketView(league!, team!)));
    }

    public Task<ApiResult<DriverMarketResponse>> WithdrawTransfer(string leagueId, string leagueTeamId, string transferId)
    {
        var (league, team, missing) = MarketTeam(leagueId, leagueTeamId);
        if (missing != null) return Done(NotFound<DriverMarketResponse>(missing));
        var offer = _s.Transfers.FirstOrDefault(t => t.Id == transferId && t.ToLeagueTeamId == team!.Id && t.Status == TransferStatus.Pending);
        if (offer == null) return Done(NotFound<DriverMarketResponse>("Oferta"));
        offer.Status = TransferStatus.Withdrawn;
        Commit();
        return Done(ApiResult<DriverMarketResponse>.Ok(MarketView(league!, team!)));
    }

    /// <summary>
    /// The deal: the buyer pays the fee to the seller and lets go of the driver he named; the driver changes
    /// team (into the car of the one who left). A computer-run seller fills the seat with a free agent at once;
    /// a player has until the next race (then the best free agent takes it).
    /// </summary>
    private void Complete(DriverTransferResponse offer)
    {
        var buyer = _s.LeagueTeams.First(t => t.Id == offer.ToLeagueTeamId);
        var seller = _s.LeagueTeams.First(t => t.Id == offer.FromLeagueTeamId);
        string leagueId = buyer.LeagueId;
        int seat = offer.ReleaseDriverId != null ? buyer.DriverIds.IndexOf(offer.ReleaseDriverId) : -1;
        if (offer.ReleaseDriverId != null && buyer.DriverIds.Contains(offer.ReleaseDriverId)) Release(buyer, offer.ReleaseDriverId);
        buyer.Finances.Balance -= offer.Fee;
        seller.Finances.Balance += offer.Fee;
        Unseat(seller, offer.DriverId);
        SeatAt(buyer, offer.DriverId, seat);
        LeagueDriver(leagueId, offer.DriverId).MovedAtRound = RacesOf(leagueId).Count;
        offer.Status = TransferStatus.Accepted;
        offer.Message = null;
        // Other offers for him, and any by the buyer that counted on the driver he let go, are off.
        foreach (var t in _s.Transfers.Where(t => t != offer && t.Status == TransferStatus.Pending
                     && (t.DriverId == offer.DriverId || (t.ToLeagueTeamId == buyer.Id && t.ReleaseDriverId == offer.ReleaseDriverId && offer.ReleaseDriverId != null))))
        {
            t.Status = TransferStatus.Expired;
            t.Message = "Ya no es posible";
        }
        if (IsAiTeam(seller)) FillEmptySeats(_s.Leagues.First(l => l.Id == leagueId), seller);
        Publish(leagueId, "DriverTransferred", new { driverId = offer.DriverId, fromTeamId = seller.Id, toTeamId = buyer.Id, fee = offer.Fee });
    }

    /// <summary>Every empty seat (or only <paramref name="only"/>'s) gets the best free agent, at no signing fee. True if any did.</summary>
    private bool FillEmptySeats(LeagueResponse league, LeagueTeamResponse? only = null)
    {
        if (!MarketOpen(league)) return false;
        bool any = false;
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && (only == null || t == only)))
            while (team.DriverIds.Count < 2 && FreeAgents(league.Id).Concat(IsAiTeam(team) ? CadetsOf(team).Where(c => c.Age >= Academy.DebutAge) : Array.Empty<LeagueDriverResponse>()).OrderByDescending(Prospect).FirstOrDefault() is { } d)
            {
                Seat(team, d.DriverId);
                d.MovedAtRound = RacesOf(league.Id).Count;
                Publish(league.Id, "DriverSigned", new { leagueTeamId = team.Id, driverId = d.DriverId, fee = 0 });
                any = true;
            }
        return any;
    }
}
