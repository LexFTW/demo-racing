using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// Staff auctions, Top Eleven style. A free staff member goes under the hammer with the first bid:
/// <see cref="StaffAuctionHours"/> hours of open bidding (everyone sees the top bid and whose it is; a bid in
/// the last <see cref="SnipeMinutes"/> minutes pushes the end back that much). A bid has to reach the top one:
/// matching it is allowed, and equal bids are settled by the «Cronómetro a ciegas» (closest to the target
/// first, then the earlier bid), which a team plays once before its first bid on that member. When the
/// auction ends the bidders negotiate the contract in that order, alone, <see cref="TurnHours"/> each; a turn
/// passes early if that team's negotiation breaks, it has no room for him or can no longer pay its bid.
/// After the last turn anyone can negotiate. The bid is a signing fee, paid from the transfer budget on
/// signing; signing ends the auction (free again, he gets a new one). The computer-run teams bid too
/// (<see cref="RunStaffAi"/>); with a single manager in the league (offline) they answer his bid at once and,
/// if he is still on top, the auction ends there.
/// </summary>
public sealed partial class LocalGameApi
{
    public const double StaffAuctionHours = 12, TurnHours = 12;
    public const double SnipeMinutes = 5;
    /// <summary>Error name when a manager has to play the «Cronómetro a ciegas» before bidding.</summary>
    public const string BlindTimerRequired = "BlindTimerRequired";
    /// <summary>Error name when a free member has to be won at auction before negotiating.</summary>
    public const string StaffAuctionRequired = "StaffAuctionRequired";

    private const string IsoFormat = "yyyy-MM-ddTHH:mm:ss.fff";
    private static string Iso(DateTime t) => t.ToString(IsoFormat, CultureInfo.InvariantCulture);
    private static DateTime FromIso(string s) => DateTime.ParseExact(s, IsoFormat, CultureInfo.InvariantCulture);

    private enum ContestPhase { None, Bidding, Turns, Open, Closed }

    private sealed record ContestState(ContestPhase Phase, BlindTimerChallenge? Challenge, List<StaffBidResponse> Order,
        DateTime? EndsAt, string? CurrentTeamId, DateTime? TurnEnds);

    /// <summary>Opening bid for a member: four weeks of the salary he asks for.</summary>
    public static long StaffMinBid(LeagueStaffMarketItemResponse staff) =>
        Math.Max(10_000, (long)Math.Round(SuggestedWeeklySalary(StaffOverall(staff.Role, staff.Stats)) * 4 / 10_000.0) * 10_000);

    /// <summary>The bidders, best first: highest bid, then the stopwatch (closest), then the earlier bid.</summary>
    private List<StaffBidResponse> StaffBidOrder(LeagueStaffMarketItemResponse staff, bool showTimer)
    {
        string id = staff.ContestId;
        // Switched off, the stopwatch plays no part: equal bids go to the earlier one.
        var timer = FeatureFlags.BlindTimer
            ? BlindTimerAttemptsOf(staff.LeagueId, id).ToDictionary(a => a.LeagueTeamId, a => a.DiffMs)
            : new Dictionary<string, int>();
        var list = _s.StaffBids.Where(b => b.LeagueId == staff.LeagueId && b.ContestId == id)
            .GroupBy(b => b.LeagueTeamId)
            .Select(g => g.OrderByDescending(b => b.Amount).ThenBy(b => b.Seq).First())
            .OrderByDescending(b => b.Amount)
            .ThenBy(b => timer.TryGetValue(b.LeagueTeamId, out var d) ? d : int.MaxValue)
            .ThenBy(b => b.Seq)
            .Select(b => new StaffBidResponse
            {
                Id = b.Id, LeagueId = b.LeagueId, ContestId = b.ContestId, LeagueStaffId = b.LeagueStaffId, LeagueTeamId = b.LeagueTeamId,
                Amount = b.Amount, CreatedAt = b.CreatedAt, Seq = b.Seq,
                TimerDiffMs = showTimer && timer.TryGetValue(b.LeagueTeamId, out var diff) ? diff : null,
            })
            .ToList();
        for (int i = 0; i < list.Count; i++) list[i].Priority = i + 1;
        return list;
    }

    /// <summary>Where a free staff member's auction stands (moving the turns on with the clock).</summary>
    private ContestState Contest(LeagueStaffMarketItemResponse staff)
    {
        var c = FindBlindTimer(staff.LeagueId, staff.ContestId);
        if (staff.LeagueTeamId != null) return new(ContestPhase.Closed, c, StaffBidOrder(staff, true), null, null, null);
        if (c?.PlayUntil == null) return new(ContestPhase.None, c, new(), null, null, null);
        var now = Clock();
        var ends = FromIso(c.PlayUntil);
        if (now < ends) return new(ContestPhase.Bidding, c, StaffBidOrder(staff, false), ends, null, null);
        var order = StaffBidOrder(staff, true);
        // The turns: whoever's turn is over (time up, a broken negotiation, no room, no money) passes it on.
        var start = c.TurnStartedAt == null ? ends : FromIso(c.TurnStartedAt);
        bool moved = false;
        while (c.TurnIndex < order.Count)
        {
            var bid = order[c.TurnIndex];
            var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == bid.LeagueTeamId);
            var turnEnds = start.AddHours(TurnHours);
            bool gaveUp = team == null
                || _s.Negotiations.Any(n => n.LeagueTeamId == team.Id && n.LeagueStaffId == staff.Id && n.ContestId == staff.ContestId && n.Status == "REJECTED")
                || _s.Staff.Count(x => x.LeagueTeamId == team.Id && x.Role == staff.Role) >= MaxSlots(staff.Role)
                || team.Finances.Balance < bid.Amount;
            if (!gaveUp && now < turnEnds) break;
            start = gaveUp && now < turnEnds ? now : turnEnds;
            c.TurnIndex++;
            moved = true;
        }
        if (c.TurnStartedAt == null || moved)
        {
            c.TurnStartedAt = Iso(start);
            if (c.TurnIndex < order.Count && _s.LeagueTeams.FirstOrDefault(t => t.Id == order[c.TurnIndex].LeagueTeamId) is { } next)
                Push(next, PushKind.Market, $"Te toca negociar con {StaffName(staff)}", $"Tienes {TurnHours:0} horas para cerrar su contrato antes de que pase el turno.", "staff", until: start.AddHours(TurnHours));
            Commit();
        }
        if (c.TurnIndex >= order.Count) return new(ContestPhase.Open, c, order, ends, null, null);
        return new(ContestPhase.Turns, c, order, ends, order[c.TurnIndex].LeagueTeamId, start.AddHours(TurnHours));
    }

    private static string StaffName(LeagueStaffMarketItemResponse staff) =>
        StaffCatalog().FirstOrDefault(m => m.Id == staff.StaffId) is { } m ? $"{m.FirstName} {m.LastName}" : "un miembro del personal";

    private static string Lasts(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min" : $"{Math.Max(1, (int)Math.Ceiling(t.TotalMinutes))} min";

    /// <summary>
    /// May this team negotiate with this free staff member now? Null if so; otherwise why not
    /// (<see cref="StaffAuctionRequired"/> when nobody has bid yet).
    /// </summary>
    private ApiError? StaffGate(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff)
    {
        var st = Contest(staff);
        var now = Clock();
        switch (st.Phase)
        {
            case ContestPhase.None:
                return new ApiError { Name = StaffAuctionRequired, HttpStatus = 409,
                    Message = $"Para ficharlo hay que ganarlo en subasta: la primera puja abre {StaffAuctionHours:0} h de pujas y el que más ofrezca negocia primero." };
            case ContestPhase.Bidding:
                return new ApiError { Name = StaffAuctionRequired, HttpStatus = 409,
                    Message = $"Está en subasta: acaba en {Lasts(st.EndsAt!.Value - now)}. Luego negocia el que más haya pujado." };
            case ContestPhase.Turns:
                if (st.CurrentTeamId == team.Id) return null;
                var current = _s.LeagueTeams.FirstOrDefault(t => t.Id == st.CurrentTeamId);
                int place = st.Order.FindIndex(o => o.LeagueTeamId == team.Id) + 1;
                return new ApiError { Name = "Conflict", HttpStatus = 409,
                    Message = $"Ahora negocia {(current == null ? "otro equipo" : TeamName(current))} en exclusiva ({Lasts(st.TurnEnds!.Value - now)} más). "
                        + (place > 0 ? $"Tú vas {place}.º." : "No pujaste: podrás negociar si nadie lo ficha.") };
            default:
                return null;
        }
    }

    private int Players(ContestState st) => st.Order.Count(o => _s.LeagueTeams.FirstOrDefault(t => t.Id == o.LeagueTeamId) is { } t && !IsAiTeam(t));

    /// <summary>The auction of one member, as a team sees it.</summary>
    private StaffAuctionResponse StaffAuction(LeagueStaffMarketItemResponse staff, string? leagueTeamId)
    {
        var st = Contest(staff);
        var now = Clock();
        var top = st.Order.FirstOrDefault();
        long min = StaffMinBid(staff);
        var r = new StaffAuctionResponse
        {
            LeagueStaffId = staff.Id,
            ContestId = staff.ContestId,
            Phase = st.Phase.ToString().ToUpperInvariant(),
            EndsInSeconds = st.Phase == ContestPhase.Bidding ? (long)Math.Ceiling((st.EndsAt!.Value - now).TotalSeconds) : null,
            TopBid = top?.Amount,
            TopTeamId = top?.LeagueTeamId,
            Bidders = st.Order.Count,
            Managers = Players(st),
            MinBid = min,
            MinNextBid = Math.Max(min, top?.Amount ?? 0),
            CurrentTeamId = st.CurrentTeamId,
            TurnEndsInSeconds = st.TurnEnds is { } te ? Math.Max(0, (long)(te - now).TotalSeconds) : null,
            Order = st.Order,
        };
        if (leagueTeamId != null)
        {
            r.YourBid = st.Order.FirstOrDefault(o => o.LeagueTeamId == leagueTeamId)?.Amount;
            r.TimerRequired = FeatureFlags.BlindTimer;
            r.YouPlayed = BlindTimerAttemptsOf(staff.LeagueId, staff.ContestId).Any(a => a.LeagueTeamId == leagueTeamId);
            int i = st.Order.FindIndex(o => o.LeagueTeamId == leagueTeamId);
            if (i >= 0) r.YourPlace = i + 1;
            // Your own bid can't be matched by yourself: the next one must go higher.
            if (top?.LeagueTeamId == leagueTeamId) r.MinNextBid = top.Amount + BidStep(top.Amount);
        }
        return r;
    }

    /// <summary>Smallest raise over a bid: 5 %, at least 10 k.</summary>
    public static long BidStep(long amount) => Math.Max(10_000, (long)Math.Round(amount * 0.05 / 10_000.0) * 10_000);

    /// <summary>Auctions of every free member of the league (and of those who signed off one recently).</summary>
    public Task<ApiResult<List<StaffAuctionResponse>>> GetStaffAuctions(string leagueId, string? leagueTeamId)
    {
        if (!_s.Leagues.Any(l => l.Id == leagueId)) return Done(NotFound<List<StaffAuctionResponse>>("Liga"));
        var list = _s.Staff.Where(x => x.LeagueId == leagueId && x.LeagueTeamId == null).Select(x => StaffAuction(x, leagueTeamId)).ToList();
        return Done(ApiResult<List<StaffAuctionResponse>>.Ok(list));
    }

    /// <summary>
    /// A bid on a free member: at least the opening bid and the top one (matching it is a tie for the
    /// stopwatch), above your own previous bid, within the transfer budget, with a place free for him, and
    /// with this member's «Cronómetro a ciegas» played (<see cref="BlindTimerRequired"/> otherwise).
    /// </summary>
    public Task<ApiResult<StaffAuctionResponse>> PlaceStaffBid(string leagueId, string leagueTeamId, string leagueStaffId, StaffBidRequest request)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<StaffAuctionResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var team = t.Value.Team;
        var staff = _s.Staff.FirstOrDefault(x => x.Id == leagueStaffId && x.LeagueId == leagueId);
        if (staff == null) return Done(NotFound<StaffAuctionResponse>("Miembro del personal"));
        if (staff.LeagueTeamId != null) return Done(Conflict<StaffAuctionResponse>("Ese miembro ya tiene equipo"));
        var st = Contest(staff);
        if (st.Phase is not (ContestPhase.None or ContestPhase.Bidding)) return Done(Conflict<StaffAuctionResponse>("La subasta ya ha terminado"));
        if (_s.Staff.Count(x => x.LeagueTeamId == team.Id && x.Role == staff.Role) >= MaxSlots(staff.Role))
            return Done(Conflict<StaffAuctionResponse>("No te quedan plazas para ese puesto"));
        if (FeatureFlags.BlindTimer && !BlindTimerAttemptsOf(leagueId, staff.ContestId).Any(a => a.LeagueTeamId == team.Id))
            return Done(ApiResult<StaffAuctionResponse>.Fail(BlindTimerRequired, "Antes de tu primera puja juega al Cronómetro a ciegas: desempata las pujas iguales.", 409));
        if (PlaceStaffBidCore(team, staff, request.Amount) is { } error) return Done(Invalid<StaffAuctionResponse>(error));
        var league = _s.Leagues.First(l => l.Id == leagueId);
        // The computer-run teams answer at once; with a single manager (offline) the auction then ends if he is
        // still on top (nobody else can bid), and goes on if the AI went higher.
        RunStaffAi(league, staff);
        if (_s.LeagueTeams.Count(x => x.LeagueId == leagueId && !IsAiTeam(x)) <= 1 && Contest(staff) is { Phase: ContestPhase.Bidding } now1
            && now1.Order.FirstOrDefault()?.LeagueTeamId == team.Id && FindBlindTimer(leagueId, staff.ContestId) is { } ch)
            ch.PlayUntil = Iso(Clock());
        Commit();
        return Done(ApiResult<StaffAuctionResponse>.Ok(StaffAuction(staff, team.Id)));
    }

    /// <summary>
    /// The bid itself (managers and the AI): at least the next minimum, above your own last bid, within the cash.
    /// Opens the auction or pushes a late one back, stores it and tells the league. Null if placed, else why not.
    /// </summary>
    private string? PlaceStaffBidCore(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff, long amount)
    {
        string leagueId = staff.LeagueId;
        var view = StaffAuction(staff, team.Id);
        if (amount < view.MinNextBid)
            return view.TopTeamId == team.Id ? $"Ya vas primero; para subir, al menos {view.MinNextBid / 1000:0} k" : $"La puja mínima es {view.MinNextBid / 1000:0} k";
        if (view.YourBid is { } yours && amount <= yours) return "Tienes que superar tu puja anterior";
        if (amount > team.Finances.Balance) return "No tienes caja para esa puja";
        var request = new StaffBidRequest { Amount = amount };
        var now = Clock();
        var c = FindBlindTimer(leagueId, staff.ContestId);
        if (c == null) _s.BlindTimers.Add(c = new BlindTimerChallenge { LeagueId = leagueId, NegotiationId = staff.ContestId, TargetMs = DefaultBlindTimerTargetMs });
        // The first bid opens the auction; a late one pushes the end back.
        if (c.PlayUntil == null) { c.OpenedAt = Iso(now); c.PlayUntil = Iso(now.AddHours(StaffAuctionHours)); }
        else if (FromIso(c.PlayUntil) - now < TimeSpan.FromMinutes(SnipeMinutes)) c.PlayUntil = Iso(now.AddMinutes(SnipeMinutes));
        if (view.TopTeamId is { } lost && lost != team.Id && _s.LeagueTeams.FirstOrDefault(t => t.Id == lost) is { } beaten)
            Push(beaten, PushKind.Market, $"Te han superado por {StaffName(staff)}", $"La puja va por {Ui(amount)}.", "staff", until: FromIso(c.PlayUntil));
        _s.StaffBids.Add(new StaffBidResponse
        {
            Id = NewId(), LeagueId = leagueId, ContestId = staff.ContestId, LeagueStaffId = staff.Id, LeagueTeamId = team.Id,
            Amount = request.Amount, CreatedAt = Iso(now),
            Seq = _s.StaffBids.Where(b => b.ContestId == staff.ContestId).Select(b => b.Seq).DefaultIfEmpty(0).Max() + 1,
        });
        Publish(leagueId, "StaffBidPlaced", new { leagueStaffId = staff.Id, leagueTeamId = team.Id, amount = request.Amount });
        return null;
    }

    /// <summary>Ends a member's auction now (tests and tools; the bids stand).</summary>
    public void CloseStaffAuction(string leagueId, string leagueStaffId)
    {
        var staff = _s.Staff.First(x => x.Id == leagueStaffId && x.LeagueId == leagueId);
        if (FindBlindTimer(leagueId, staff.ContestId) is { PlayUntil: not null } c && FromIso(c.PlayUntil) > Clock()) { c.PlayUntil = Iso(Clock()); Commit(); }
    }

    /// <summary>
    /// Local and test leagues: doesn't wait for the staff auctions. One member's (<paramref name="leagueStaffId"/>)
    /// ends now or, if he is being negotiated, the turn passes on; without him, every open auction a
    /// player has bid in ends (the others go on: ending them would hand the best to the computer's teams).
    /// </summary>
    public Task<ApiResult<List<StaffAuctionResponse>>> CloseStaffAuctions(string leagueId, string? leagueTeamId, string? leagueStaffId)
    {
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is not { } league) return Done(NotFound<List<StaffAuctionResponse>>("Liga"));
        if (Online && !league.TestMode) return Done(Conflict<List<StaffAuctionResponse>>("Solo en las ligas de pruebas"));
        CatchUp(league);
        if (HurryStaffAuctions(league, leagueStaffId, passTurns: leagueStaffId != null) == 0) return Done(Conflict<List<StaffAuctionResponse>>("No hay ninguna subasta abierta con pujas de jugadores"));
        // The AI signs at once if it is its turn.
        RunStaffAi(league);
        Commit();
        Publish(leagueId, "StaffAuctionsClosed", new { leagueStaffId });
        return GetStaffAuctions(leagueId, leagueTeamId);
    }

    /// <summary>Open auctions with a player in them end now and, if asked, the turn being negotiated passes on (one member's or all). How many moved.</summary>
    private int HurryStaffAuctions(LeagueResponse league, string? leagueStaffId, bool passTurns)
    {
        int moved = 0;
        foreach (var staff in _s.Staff.Where(x => x.LeagueId == league.Id && x.LeagueTeamId == null && (leagueStaffId == null || x.Id == leagueStaffId)).ToList())
        {
            var st = Contest(staff);
            if (st.Challenge == null || leagueStaffId == null && Players(st) == 0) continue;
            if (st.Phase == ContestPhase.Bidding) st.Challenge.PlayUntil = Iso(Clock());
            else if (st.Phase == ContestPhase.Turns && passTurns)
            {
                st.Challenge.TurnIndex++;
                st.Challenge.TurnStartedAt = Iso(Clock());
            }
            else continue;
            moved++;
        }
        return moved;
    }

    /// <summary>The signing fee a team owes for a member it won at auction (its bid), charged on signing.</summary>
    private void ChargeStaffBid(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff)
    {
        var bid = _s.StaffBids.Where(b => b.ContestId == staff.ContestId && b.LeagueTeamId == team.Id).OrderByDescending(b => b.Amount).FirstOrDefault();
        if (bid != null) team.Finances.Balance -= bid.Amount;
    }
}
