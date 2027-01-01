using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

public sealed partial class LocalGameApi
{
    // ---------- League drivers (the game's grid: real roster + stand-ins) ----------

    /// <summary>Roster-scale rating (≈70-97) from a simulation ability (50 = average F1 driver).</summary>
    private static int RosterScale(int ability) => (int)Math.Round(Math.Clamp(RosterEntry.GridAverage + (ability - 50) / RosterEntry.Spread, 40, 99));

    public static readonly string[] DriverStatKeys = { "pace", "braking", "racecraft", "defending", "consistency", "tyreManagement", "starts" };

    public static LeagueDriverResponse ToLeagueDriver(Driver d, string leagueId)
    {
        var a = d.Abilities;
        var stats = new Dictionary<string, int>
        {
            ["pace"] = RosterScale(a.Pace), ["braking"] = RosterScale(a.Braking), ["racecraft"] = RosterScale(a.Racecraft),
            ["defending"] = RosterScale(a.Defending), ["consistency"] = RosterScale(a.Consistency),
            ["tyreManagement"] = RosterScale(a.TyreManagement), ["starts"] = RosterScale(a.Starts),
        };
        int overall = d.Overall > 0 ? d.Overall : (int)Math.Round(stats["pace"] * 0.4 + stats.Values.Average() * 0.6);
        string key = Drivers.KeyOf(d);
        // His real age if the roster knows it.
        int age = d.BirthYear > 0 ? Generations.FirstYear - d.BirthYear : 19 + (int)(Roll(key + "age") * 18);
        var parts = d.Name.Split(' ', 2);
        // Stand-in drivers have no nationality in the grid: give them one, stable per driver.
        string[] fallback = { "ES", "IT", "GB", "DE", "FR", "BR", "JP", "AU", "NL", "US", "MX", "CA" };
        string country = d.Country.Length > 0 ? d.Country : fallback[(int)(Roll(key + "country") * fallback.Length)];
        return new LeagueDriverResponse
        {
            Id = $"{leagueId}:{key}",
            DriverId = key,
            LeagueId = leagueId,
            Identity = new DriverIdentity
            {
                FirstName = parts[0],
                LastName = parts.Length > 1 ? parts[1] : "",
                Country = new Country { Code = country, Name = country },
                DateOfBirth = $"{Generations.FirstYear - age}-06-01",
            },
            Age = age,
            Stats = stats,
            PotentialStats = stats.ToDictionary(kv => kv.Key, kv => Math.Min(99, kv.Value + Room(age, Roll(key + kv.Key + "room")))),
            Overall = overall,
            BaseOverall = overall,
            Potential = Math.Min(99, overall + Room(age, 0.5)),
            XpRate = DriverProgression.XpRate(age, Roll(key + "xp")),
            Form = stats.Keys.ToDictionary(k => k, _ => 0),
            MarketValue = MarketValue(overall),
            SeasonBonus = d.SeasonBonus,
            SeasonBonusReason = d.SeasonBonus > 0 ? "Por su última temporada" : null,
        };
    }

    /// <summary>How far a stat can still grow with training: ~8 under 23, ~6 to 27, ~4 to 31, ~2 to 35, 1 after.</summary>
    private static int Room(int age, double roll) =>
        Math.Max(1, (age < 23 ? 8 : age < 28 ? 6 : age < 32 ? 4 : age < 36 ? 2 : 1) + (int)Math.Round((roll - 0.5) * 2));

    /// <summary>A 93 is worth ~16.8 M, a 75 ~6 M, stand-ins the 0.5 M floor.</summary>
    public static long MarketValue(int overall) => Math.Max(500_000, (overall - 65) * 600_000L);

    private void SeedLeagueDrivers(LeagueResponse league)
    {
        if (_s.Drivers.Any(d => d.LeagueId == league.Id)) return;
        // The grid's drivers and the free agents: more drivers than seats, so the auction leaves some unsold.
        foreach (var d in Drivers.All.Concat(Drivers.Reserves).Concat(Drivers.Pool).DistinctBy(Drivers.KeyOf)) _s.Drivers.Add(ToLeagueDriver(d, league.Id));
    }

    /// <summary>
    /// Drivers the roster has and a league doesn't (added to the backend since it started) join that league
    /// as free agents; each manager hears who arrived. Returns how many joined, over all leagues.
    /// </summary>
    public int SyncRoster()
    {
        int added = 0;
        var roster = Drivers.All.Concat(Drivers.Reserves).Concat(Drivers.Pool)
            .Where(d => d.RosterId.Length > 0).DistinctBy(Drivers.KeyOf).ToList();
        foreach (var league in _s.Leagues.Where(l => l.Status != LeagueStatus.Closed))
        {
            var have = _s.Drivers.Where(d => d.LeagueId == league.Id).Select(d => d.DriverId).ToHashSet();
            if (have.Count == 0) continue; // not started: it takes the whole roster when it does
            var joined = new List<LeagueDriverResponse>();
            foreach (var d in roster.Where(d => !have.Contains(Drivers.KeyOf(d))))
            {
                var ld = ToLeagueDriver(d, league.Id);
                _s.Drivers.Add(ld);
                joined.Add(ld);
            }
            if (joined.Count == 0) continue;
            added += joined.Count;
            string names = string.Join(", ", joined.OrderByDescending(d => d.Overall).Take(5).Select(d => $"{d.Identity.FirstName} {d.Identity.LastName} ({d.Overall})"));
            foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
                Notify(team, "hq", "Dirección deportiva", joined.Count == 1 ? "Nuevo piloto en el mercado" : $"{joined.Count} pilotos nuevos en el mercado",
                    $"Han llegado como agentes libres: {names}{(joined.Count > 5 ? " y más" : "")}.", "contracts");
            Publish(league.Id, "DriversAdded", new { count = joined.Count });
        }
        if (added > 0) Commit();
        return added;
    }

    public Task<ApiResult<List<LeagueDriverResponse>>> GetLeagueDrivers(string leagueId)
    {
        if (!_s.Leagues.Any(l => l.Id == leagueId)) return Done(NotFound<List<LeagueDriverResponse>>("Liga"));
        var list = _s.Drivers.Where(d => d.LeagueId == leagueId).ToList();
        foreach (var d in list) { EnsureAge(d); EnsureProgression(d); }
        return Done(ApiResult<List<LeagueDriverResponse>>.Ok(list));
    }

    // ---------- Driver progression (DriverProgression: XP from races, points to train stats) ----------

    /// <summary>Saves from before driver progression: give their drivers a learning rate and a base overall.</summary>
    private static void EnsureProgression(LeagueDriverResponse d)
    {
        if (d.BaseOverall == 0) d.BaseOverall = d.Overall;
        if (d.XpRate == 0)
        {
            d.XpRate = DriverProgression.XpRate(AgeOf(d), Roll(d.DriverId + "xp"));
        }
    }

    /// <summary>Points trained by each driver of a league that has trained any (driver key → stat → points).</summary>
    public Dictionary<string, Dictionary<string, int>> TrainedOf(string leagueId) =>
        RaceAdjustments(_s.Drivers.Where(d => d.LeagueId == leagueId));

    /// <summary>Spends one of the driver's improvement points on a stat (+1, up to its potential).</summary>
    private static string? Train(LeagueDriverResponse d, string stat)
    {
        if (!DriverStatKeys.Contains(stat)) return "Esa estadística no existe";
        if (d.ImprovementPoints <= 0) return "No le quedan puntos de mejora";
        if (DriverProgression.Headroom(d.Stats, d.PotentialStats, stat) <= 0) return "Ya está en su potencial";
        EnsureProgression(d);
        d.ImprovementPoints--;
        d.Stats[stat] = d.Stats.GetValueOrDefault(stat) + 1;
        d.Trained[stat] = d.Trained.GetValueOrDefault(stat) + 1;
        d.Overall = DriverProgression.Overall(d.BaseOverall, d.Trained, DriverStatKeys);
        d.Potential = Math.Max(d.Potential, d.Overall);
        d.MarketValue = MarketValue(d.Overall);
        return null;
    }

    public Task<ApiResult<LeagueDriverResponse>> TrainDriver(string leagueId, string driverId, TrainDriverRequest req)
    {
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == req.LeagueTeamId && t.LeagueId == leagueId);
        if (team == null) return Done(NotFound<LeagueDriverResponse>("Equipo"));
        if (!team.DriverIds.Contains(driverId)) return Done(Conflict<LeagueDriverResponse>("Ese piloto no corre para tu equipo"));
        var d = _s.Drivers.FirstOrDefault(x => x.LeagueId == leagueId && x.DriverId == driverId);
        if (d == null) return Done(NotFound<LeagueDriverResponse>("Piloto"));
        if (Train(d, req.Stat) is { } error) return Done(Conflict<LeagueDriverResponse>(error));
        Commit();
        Publish(leagueId, "DriverTrained", new { driverId, stat = req.Stat });
        return Done(ApiResult<LeagueDriverResponse>.Ok(d));
    }

    /// <summary>
    /// After a Grand Prix every driver racing for a team learns from it: XP by result × his rate × his team's
    /// simulator; every 100 XP is a point to train. Computer-run teams spend theirs at once.
    /// </summary>
    private void AwardExperience(LeagueResponse league, List<RaceEntry> classification)
    {
        var era = Eras.Get(league.EraId);
        foreach (var e in classification)
        {
            var team = _s.LeagueTeams.FirstOrDefault(t => t.LeagueId == league.Id && t.TeamId == e.TeamId);
            if (team == null || !team.DriverIds.Contains(e.DriverId)) continue;
            var d = _s.Drivers.FirstOrDefault(x => x.LeagueId == league.Id && x.DriverId == e.DriverId);
            if (d == null) continue;
            EnsureProgression(d);
            int earned = DriverProgression.Earned(DriverProgression.RaceXp(e.Position, e.Retired, classification.Count), d.XpRate, Eras.SimulatorXp(Level(team, Facility.Simulator), era) * (Has(team, Facility.Simulator, "XP") ? 1.3 : 1));
            d.LastXp = earned;
            d.Xp += earned;
            d.ImprovementPoints += d.Xp / DriverProgression.XpPerPoint;
            d.Xp %= DriverProgression.XpPerPoint;
            if (IsAiTeam(team))
                while (d.ImprovementPoints > 0 && DriverProgression.AiPick(d.Stats, d.PotentialStats) is { } stat) Train(d, stat);
        }
    }

    // ---------- Driver auctions: four rounds that reveal the driver bit by bit ----------

    private void CreateAuctions(LeagueResponse league)
    {
        if (_s.Auctions.Any(a => a.LeagueId == league.Id)) return;
        int i = 0;
        foreach (var d in _s.Drivers.Where(d => d.LeagueId == league.Id).OrderBy(d => Roll(league.Id + d.DriverId)))
        {
            i++;
            _s.Auctions.Add(new Auction
            {
                Id = NewId(),
                LeagueId = league.Id,
                DriverId = d.DriverId,
                MaskedCode = $"{(char)('A' + i % 26)}{10 + (int)(Roll(league.Id + d.DriverId + "m") * 89)}",
            });
        }
        Extra(league.Id).AuctionRound = 1;
    }

    public Task<ApiResult<List<DriverAuctionResponse>>> GetDriverAuctions(string leagueId, string? leagueTeamId)
    {
        if (!_s.Leagues.Any(l => l.Id == leagueId)) return Done(NotFound<List<DriverAuctionResponse>>("Liga"));
        Sync(leagueId);
        return Done(ApiResult<List<DriverAuctionResponse>>.Ok(_s.Auctions.Where(a => a.LeagueId == leagueId).Select(a => View(a, leagueTeamId)).ToList()));
    }

    public Task<ApiResult<List<DriverAuctionResponse>>> GenerateDriverAuctions(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<List<DriverAuctionResponse>>("Liga"));
        if (league.Status != LeagueStatus.DriverAuction) return Done(Conflict<List<DriverAuctionResponse>>("La liga no está en fase de subastas"));
        SeedLeagueDrivers(league);
        CreateAuctions(league);
        Commit();
        return GetDriverAuctions(leagueId, null);
    }

    private static long RoundTo(long value, long step) => (long)Math.Round(value / (double)step) * step;

    /// <summary>
    /// The minimum bid of a round, from what everyone can see of the driver then (so it gives nothing away):
    /// a flat floor while he is hidden, then a share of the value of the middle of his public range.
    /// </summary>
    private long MinBid(Auction a, int round)
    {
        round = Math.Clamp(round, 1, 4);
        if (round == 1) return FirstRoundMinBid;
        var d = _s.Drivers.First(x => x.LeagueId == a.LeagueId && x.DriverId == a.DriverId);
        return Math.Max(100_000, RoundTo((long)(MarketValue(PublicOverall(a, d, round)) * PhaseMinBid[round - 1]), 100_000));
    }

    /// <summary>Minimum bid of the first round, the same for every hidden driver.</summary>
    public const long FirstRoundMinBid = 500_000;

    /// <summary>A stat's public range in a round (the same for every team: it depends on the auction only).</summary>
    private static (int Min, int Max) RangeOf(string key, int value, int spread, string salt)
    {
        int offset = (int)Math.Round((Roll(key + salt) - 0.5) * spread);
        return (Math.Max(0, value - spread / 2 + offset), Math.Min(99, value + spread / 2 + offset));
    }

    /// <summary>What a driver's overall looks like to everyone in a round: the middle of his range (exact in round 4).</summary>
    private static int PublicOverall(Auction a, LeagueDriverResponse d, int round) => round switch
    {
        <= 1 => 80,
        2 => Mid(RangeOf(a.Id, d.Overall, 14, "ovr")),
        3 => Mid(RangeOf(a.Id, d.Overall, 6, "ovr")),
        _ => d.Overall,
    };

    private static int Mid((int Min, int Max) r) => (r.Min + r.Max) / 2;

    private static string Interest(int bids) => bids switch { 0 => "NONE", <= 2 => "LOW", <= 4 => "MEDIUM", _ => "HIGH" };

    /// <summary>The auction as one team sees it: what this round reveals, plus that team's own bid.</summary>
    private DriverAuctionResponse View(Auction a, string? leagueTeamId)
    {
        int round = Math.Min(Extra(a.LeagueId).AuctionRound, 4);
        var d = _s.Drivers.First(x => x.LeagueId == a.LeagueId && x.DriverId == a.DriverId);
        bool closed = a.Status == "CLOSED";
        int phase = closed ? 4 : round;
        string key = a.Id;

        StatReveal Range(int value, int spread, string salt)
        {
            var (min, max) = RangeOf(key, value, spread, salt);
            return new StatReveal { State = "range", Min = min, Max = max };
        }

        var stats = new Dictionary<string, StatReveal>();
        for (int i = 0; i < DriverStatKeys.Length; i++)
        {
            string k = DriverStatKeys[i];
            int v = d.Stats[k];
            stats[k] = phase switch
            {
                1 => new StatReveal { State = "hidden" },
                2 => i < 3 ? Range(v, 12, k) : new StatReveal { State = "hidden" },
                3 => Range(v, 6, k),
                _ => new StatReveal { State = "exact", Value = v },
            };
        }
        var overallState = phase switch
        {
            1 => new StatReveal { State = "hidden" },
            2 => Range(d.Overall, 14, "ovr"),
            3 => Range(d.Overall, 6, "ovr"),
            _ => new StatReveal { State = "exact", Value = d.Overall },
        };
        int age = AgeOf(d);
        var mine = leagueTeamId == null ? null : a.Bids.Where(b => b.LeagueTeamId == leagueTeamId).OrderByDescending(b => b.Amount).FirstOrDefault();
        bool revealed = phase >= 4;
        DateTime? ends = closed ? null : RoundEndsAt(a.LeagueId);
        return new DriverAuctionResponse
        {
            PhaseEndsAt = ends?.ToString("yyyy-MM-ddTHH:mm:ss"),
            PhaseEndsInSeconds = ends is { } e ? Math.Max(0, (long)(e - Clock()).TotalSeconds) : null,
            Id = a.Id,
            LeagueId = a.LeagueId,
            DriverId = revealed ? a.DriverId : "",
            Status = a.Status,
            CurrentPhase = phase,
            PhaseName = PhaseNames[phase - 1],
            MinBid = closed ? null : a.Dispute is { } dp ? Math.Max(MinBid(a, phase), dp.Amount + MinRaise) : MinBid(a, phase),
            MaskedCode = a.MaskedCode,
            PublicInfo = new AuctionPublicInfo
            {
                Country = phase >= 2 ? d.Identity.Country : null,
                Age = phase >= 2 ? age : null,
                OverallState = overallState,
            },
            IdentityRevealed = revealed,
            DriverName = revealed ? $"{d.Identity.FirstName} {d.Identity.LastName}" : null,
            Overall = revealed ? d.Overall : null,
            Stats = stats,
            BidCount = a.Bids.Count,
            InterestLevel = Interest(a.Bids.Count),
            YourBid = mine?.Amount,
            Winner = a.Winner,
            Disputed = !closed && a.Dispute != null,
            TopBid = closed ? null : a.Dispute?.Amount,
            TopTeamId = closed ? null : a.Dispute?.TeamId,
        };
    }

    /// <summary>Money a team has promised in its highest bid on every open auction (excluding one).</summary>
    private long Pledged(string leagueTeamId, string leagueId, string? exceptAuction = null) =>
        _s.Auctions.Where(a => a.LeagueId == leagueId && a.Status == "OPEN" && a.Id != exceptAuction)
            .Sum(a => a.Bids.Where(b => b.LeagueTeamId == leagueTeamId).Select(b => b.Amount).DefaultIfEmpty(0).Max());

    public Task<ApiResult<DriverAuctionResponse>> PlaceBid(string leagueId, string leagueTeamId, string auctionId, long amount)
    {
        var r = PlaceBidCore(leagueId, leagueTeamId, auctionId, amount);
        if (r.IsSuccess) Commit();
        return Done(r);
    }

    private ApiResult<DriverAuctionResponse> PlaceBidCore(string leagueId, string leagueTeamId, string auctionId, long amount, bool publish = true)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return ApiResult<DriverAuctionResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus);
        var (league, team) = t.Value;
        if (league.Status != LeagueStatus.DriverAuction) return Conflict<DriverAuctionResponse>("Las subastas están cerradas");
        var a = _s.Auctions.FirstOrDefault(x => x.Id == auctionId && x.LeagueId == leagueId);
        if (a == null) return NotFound<DriverAuctionResponse>("Subasta");
        if (a.Status != "OPEN") return Conflict<DriverAuctionResponse>("La subasta está cerrada");
        if (team.DriverIds.Count >= 2) return Conflict<DriverAuctionResponse>("Ya tienes dos pilotos");
        int round = Extra(leagueId).AuctionRound;
        long min = MinBid(a, round);
        long yours = a.Bids.Where(b => b.LeagueTeamId == leagueTeamId).Select(b => b.Amount).DefaultIfEmpty(0).Max();
        if (amount < min) return Invalid<DriverAuctionResponse>($"La puja mínima de esta ronda es {min:N0} $");
        if (yours > 0 && amount < yours + MinRaise) return Invalid<DriverAuctionResponse>($"Debes subir al menos {MinRaise:N0} $ tu puja anterior");
        // A disputed driver: the top bid is public and only a better one changes anything.
        if (a.Dispute is { } dispute)
        {
            if (dispute.TeamId == leagueTeamId) return Conflict<DriverAuctionResponse>("Ya tienes la puja más alta: si nadie la supera esta ronda, es tuyo");
            if (amount < dispute.Amount + MinRaise) return Invalid<DriverAuctionResponse>($"Está en disputa: para superarla tienes que pujar al menos {dispute.Amount + MinRaise:N0} $");
        }
        if (Pledged(leagueTeamId, leagueId, auctionId) + amount > team.Finances.TransferBudget)
            return Conflict<DriverAuctionResponse>("Tus pujas superarían el presupuesto de fichajes");
        var extra = Extra(leagueId);
        a.Bids.Add(new Bid { LeagueTeamId = leagueTeamId, Amount = amount, Seq = ++extra.BidSeq });
        // In a dispute the top bid is live: beating it makes it yours at once (the one beaten can answer this
        // same round) and keeps the dispute open past this round's close.
        string? beaten = null;
        if (a.Dispute is { } live)
        {
            beaten = live.TeamId;
            live.TeamId = leagueTeamId;
            live.Amount = amount;
            live.Round = round;
        }
        if (beaten != null && beaten != leagueTeamId && _s.LeagueTeams.FirstOrDefault(t => t.Id == beaten) is { } loser && _s.Drivers.FirstOrDefault(d => d.LeagueId == leagueId && d.DriverId == a.DriverId) is { } wanted)
            Push(loser, PushKind.Market, $"Te han superado por {DriverName(wanted)}", $"La puja va por {Ui(amount)}. Puedes contestar en esta misma ronda.", null);
        if (publish) Publish(leagueId, "DriverBidPlaced", new { auction = View(a, null), bidderTeamId = leagueTeamId, beatenTeamId = beaten });
        return ApiResult<DriverAuctionResponse>.Ok(View(a, leagueTeamId));
    }

    public Task<ApiResult<List<DriverAuctionResponse>>> AdvanceAuctionRound(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<List<DriverAuctionResponse>>("Liga"));
        if (league.Status != LeagueStatus.DriverAuction) return Done(Conflict<List<DriverAuctionResponse>>("La liga no está en fase de subastas"));
        AdvanceRound(league);
        Commit();
        return GetDriverAuctions(leagueId, null);
    }

    /// <summary>
    /// Closes the current round: the AI teams bid with what they can see, then every driver with bids goes
    /// to the best of them (sealed bids: highest first). Bidding early is cheap but blind; waiting shows more
    /// of the driver, but someone may take him first. The next round starts, or after the fourth (or once
    /// every seat is taken) the rest are handed out and the auction ends.
    /// </summary>
    private void AdvanceRound(LeagueResponse league)
    {
        var extra = Extra(league.Id);
        BotBids(league, extra.AuctionRound);
        var disputed = new List<object>();
        var awarded = AwardBids(league, extra.AuctionRound, disputed);
        bool full = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).All(t => t.DriverIds.Count >= 2);
        // Only the last round is news on the phone.
        _s.Pushes.RemoveAll(p => p.LeagueId == league.Id && p.Title.StartsWith("Subasta de pilotos", StringComparison.Ordinal));
        if (extra.AuctionRound < 4 && !full)
        {
            extra.AuctionRound++;
            Publish(league.Id, "DriverAuctionRoundChanged", new { round = extra.AuctionRound, awarded, disputed });
            PushAll(league, PushKind.Market, $"Subasta de pilotos: ronda {extra.AuctionRound} de 4",
                t => t.DriverIds.Count >= 2 ? "Ya tienes a tus dos pilotos." : $"Ya se sabe más de cada piloto. Te {(t.DriverIds.Count == 1 ? "queda un asiento" : "quedan dos asientos")} por cubrir.");
            return;
        }
        Resolve(league);
        extra.AuctionRound = 5;
        // The auction never comes back: what is left of the transfer budget goes into the team's cash,
        // which pays for the driver market from now on.
        foreach (var t in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            t.Finances.Balance += t.Finances.TransferBudget;
            t.Finances.TransferBudget = 0;
        }
        league.Status = LeagueStatus.StaffNegotiations;
        Publish(league.Id, "DriverAuctionsResolved", new { leagueId = league.Id });
        PushAll(league, PushKind.Market, "Se cierra la subasta de pilotos", t => $"Correrán contigo {string.Join(" y ", _s.Drivers.Where(d => d.LeagueId == league.Id && t.DriverIds.Contains(d.DriverId)).Select(DriverName))}. Ahora toca fichar al personal.");
    }

    /// <summary>
    /// The AI teams bid like the managers: on what they can see this round (their scouts included), more of
    /// them and closer to the driver's value as he is revealed; a team with seats to fill late in the
    /// auction bids for sure. Sealed bids: they don't see each other's.
    /// </summary>
    private void BotBids(LeagueResponse league, int round)
    {
        long amountFloor(Auction a) => a.Dispute is { } dp ? Math.Max(MinBid(a, round), dp.Amount + MinRaise) : MinBid(a, round);
        var open = _s.Auctions.Where(a => a.LeagueId == league.Id && a.Status == "OPEN").ToList();
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t)))
        {
            int seats = 2 - team.DriverIds.Count;
            if (seats <= 0) continue;
            int sees = Math.Min(4, round);
            // Each AI team chases the drivers that look best to it, a few per round.
            var targets = open
                .Select(a => (a, d: _s.Drivers.First(x => x.LeagueId == league.Id && x.DriverId == a.DriverId)))
                .Select(x => (x.a, x.d, looks: sees <= 1 ? 70 + Roll(team.Id + x.a.Id + "blind") * 20 : PublicOverall(x.a, x.d, sees) + Roll(team.Id + x.a.Id + round) * 4))
                .OrderByDescending(x => x.looks)
                .Take(1 + seats + round)
                .ToList();
            double chance = round switch { 1 => 0.12, 2 => 0.28, 3 => 0.45, _ => 0.8 };
            // Share of what the driver looks worth that the team would pay now (more as it knows more).
            double share = round switch { 1 => 0.35, 2 => 0.55, 3 => 0.8, _ => 1.0 };
            // Disputes it is in and not on top of: it raises if he still looks worth it.
            foreach (var a in open.Where(a => a.Dispute is { } dp && dp.TeamId != team.Id && a.Bids.Any(b => b.LeagueTeamId == team.Id)))
            {
                var d = _s.Drivers.First(x => x.LeagueId == league.Id && x.DriverId == a.DriverId);
                double looks = sees <= 1 ? 70 + Roll(team.Id + a.Id + "blind") * 20 : PublicOverall(a, d, sees);
                long ceiling = (long)(MarketValue((int)Math.Round(looks)) * (0.9 + Roll(team.Id + a.Id + "ceil") * 0.4));
                long raise = RoundTo(a.Dispute!.Amount + MinRaise + (long)(Roll(team.Id + a.Id + "r" + round) * 1_000_000), 100_000);
                raise = Math.Max(raise, a.Dispute.Amount + MinRaise);
                if (raise > ceiling || Pledged(team.Id, league.Id, a.Id) + raise > team.Finances.TransferBudget) continue;
                PlaceBidCore(league.Id, team.Id, a.Id, raise, publish: false);
            }
            foreach (var (a, d, looks) in targets)
            {
                if (a.Bids.Any(b => b.LeagueTeamId == team.Id)) continue;
                // A disputed driver: only a bid above the public top counts.
                if (a.Dispute is { } top && amountFloor(a) is var floor && floor > MarketValue((int)Math.Round(looks)) * share * 1.3) continue;
                if (Roll(team.Id + a.Id + "go" + round) > chance) continue;
                long value = MarketValue((int)Math.Round(looks));
                long amount = RoundTo((long)(value * share * (0.85 + Roll(team.Id + a.Id + "c" + round) * 0.5)), 100_000);
                amount = Math.Max(amount, amountFloor(a));
                if (Pledged(team.Id, league.Id, a.Id) + amount > team.Finances.TransferBudget) continue;
                // AI bids land together at the end of the round: announced once, by the round change.
                PlaceBidCore(league.Id, team.Id, a.Id, amount, publish: false);
            }
        }
    }

    /// <summary>
    /// End of a round. A driver only one team bid on goes to it. Two or more teams: he is in dispute, not
    /// awarded, and his top bid goes public for the next round; at the end of a round in which nobody beat
    /// it, he goes to that bid (a raise reopens it for another round). Only bids from teams that still have
    /// a seat and the money count; a driver none of his bidders could take stays, his bids dropped.
    /// Returns what went where, for the round's news; disputes are announced too.
    /// </summary>
    private List<object> AwardBids(LeagueResponse league, int round, List<object> disputed)
    {
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToDictionary(t => t.Id);
        var awarded = new List<object>();
        var withBids = _s.Auctions.Where(a => a.LeagueId == league.Id && a.Status == "OPEN" && a.Bids.Count > 0)
            .OrderByDescending(a => a.Bids.Max(b => b.Amount)).ThenBy(a => a.Bids.Min(b => b.Seq)).ToList();
        foreach (var a in withBids)
        {
            var best = a.Bids
                .GroupBy(b => b.LeagueTeamId)
                .Select(g => g.OrderByDescending(b => b.Amount).ThenBy(b => b.Seq).First())
                .Where(b => teams[b.LeagueTeamId].DriverIds.Count < 2 && teams[b.LeagueTeamId].Finances.TransferBudget >= b.Amount)
                .OrderByDescending(b => b.Amount).ThenBy(b => b.Seq)
                .ToList();
            var d = _s.Drivers.First(x => x.LeagueId == league.Id && x.DriverId == a.DriverId);
            string name = $"{d.Identity.FirstName} {d.Identity.LastName}";
            if (best.Count == 0)
            {
                // Nobody who bid could take him: his bids are dropped and he stays in the auction.
                a.Bids.Clear();
                a.Dispute = null;
                continue;
            }
            var top = best[0];
            // Several teams want him and the top bid is new (first dispute, or it was beaten this round): one more round.
            bool settled = best.Count == 1 || a.Dispute is { } prev && prev.Round < round && prev.TeamId == top.LeagueTeamId && prev.Amount == top.Amount;
            if (!settled)
            {
                a.Dispute = new AuctionDispute { TeamId = top.LeagueTeamId, Amount = top.Amount, Round = round };
                disputed.Add(new { auctionId = a.Id, teamId = top.LeagueTeamId, amount = top.Amount, bidders = best.Count });
                continue;
            }
            var team = teams[top.LeagueTeamId];
            team.Finances.TransferBudget -= top.Amount;
            // Starting contracts run one to three seasons (the league's dice).
            Seat(team, a.DriverId, league.SeasonNumber + (int)(Roll(league.Id + a.DriverId + "contract") * 3));
            a.Winner = new AuctionWinner { TeamId = team.Id, Amount = top.Amount };
            a.Status = "CLOSED";
            a.Dispute = null;
            awarded.Add(new { auctionId = a.Id, teamId = team.Id, driver = name, amount = top.Amount });
        }
        return awarded;
    }

    /// <summary>
    /// Highest bids first: each driver goes to the best bidder who still has a free seat and the money
    /// (a team that loses a driver it bid on keeps that money). Seats still empty at the end get the
    /// unsold drivers, best car first, at no cost.
    /// </summary>
    private void Resolve(LeagueResponse league)
    {
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToDictionary(t => t.Id);
        var auctions = _s.Auctions.Where(a => a.LeagueId == league.Id && a.Status == "OPEN")
            .OrderByDescending(a => a.Bids.Select(b => b.Amount).DefaultIfEmpty(0).Max()).ToList();
        foreach (var a in auctions)
        {
            var best = a.Bids
                .GroupBy(b => b.LeagueTeamId)
                .Select(g => g.OrderByDescending(b => b.Amount).ThenBy(b => b.Seq).First())
                .OrderByDescending(b => b.Amount).ThenBy(b => b.Seq);
            foreach (var bid in best)
            {
                var team = teams[bid.LeagueTeamId];
                if (team.DriverIds.Count >= 2 || team.Finances.TransferBudget < bid.Amount) continue;
                team.Finances.TransferBudget -= bid.Amount;
                // Starting contracts run one to three seasons (the league's dice).
                Seat(team, a.DriverId, league.SeasonNumber + (int)(Roll(league.Id + a.DriverId + "contract") * 3));
                a.Winner = new AuctionWinner { TeamId = team.Id, Amount = bid.Amount };
                break;
            }
            a.Status = "CLOSED";
        }
        var unsold = auctions.Where(a => a.Winner == null)
            .Select(a => _s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == a.DriverId))
            .OrderByDescending(d => d.Overall).ToList();
        // Free seats go round the teams in a league-specific order (every car is equal); whoever is still
        // unsold after that is a free agent on the driver market.
        var order = teams.Values.OrderBy(t => Roll(league.Id + t.TeamId)).ToList();
        foreach (var d in unsold)
        {
            var team = order.Where(t => t.DriverIds.Count < 2).OrderBy(t => t.DriverIds.Count).FirstOrDefault();
            if (team == null) break;
            Seat(team, d.DriverId, league.SeasonNumber + (int)(Roll(league.Id + d.DriverId + "contract") * 3));
            var a = auctions.First(x => x.DriverId == d.DriverId);
            a.Winner = new AuctionWinner { TeamId = team.Id, Amount = 0 };
        }
    }

    /// <summary>
    /// Seats a driver at the usual salary (a fifth of his market value, from the driver payroll), on a contract
    /// to the end of <paramref name="until"/> (default: this season). The better of the two leads the team.
    /// </summary>
    private void Seat(LeagueTeamResponse team, string driverId, int? until = null)
    {
        var d = _s.Drivers.First(x => x.LeagueId == team.LeagueId && x.DriverId == driverId);
        SeatOnContract(team, d, DriverSalary(d), until ?? SeasonOf(team.LeagueId), 0);
    }

    private int SeasonOf(string leagueId) => _s.Leagues.FirstOrDefault(l => l.Id == leagueId)?.SeasonNumber ?? 1;

    /// <summary>Seats a driver on the given terms (role 0: by overall against his teammate).</summary>
    private void SeatOnContract(LeagueTeamResponse team, LeagueDriverResponse d, long salary, int until, int role, int seat = -1)
    {
        if (!team.DriverIds.Contains(d.DriverId))
        {
            if (seat >= 0 && seat <= team.DriverIds.Count) team.DriverIds.Insert(seat, d.DriverId);
            else team.DriverIds.Add(d.DriverId);
        }
        team.Finances.DriverPayroll.Committed += salary - d.Salary;
        d.AcademyTeamId = null;
        d.Salary = salary;
        d.ContractUntil = until;
        d.Leaving = false;
        var mate = team.DriverIds.Where(id => id != d.DriverId).Select(id => LeagueDriver(team.LeagueId, id)).FirstOrDefault();
        if (role == 0) role = mate == null || d.Overall > mate.Overall || mate.Role != 1 && d.Overall == mate.Overall ? 1 : 2;
        d.Role = role;
        if (mate != null) mate.Role = role == 1 ? 2 : 1;
    }

    /// <summary>Each team's two drivers (league driver ids = <see cref="Drivers.KeyOf"/>) for the race (an empty seat gets a free agent first).</summary>
    public Dictionary<string, List<string>> Lineup(string leagueId)
    {
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is { } league && FillEmptySeats(league)) Commit();
        return _s.LeagueTeams.Where(t => t.LeagueId == leagueId).ToDictionary(t => t.TeamId, t => t.DriverIds.ToList());
    }
}
