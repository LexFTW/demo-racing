using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;

namespace DemoRacing.Online;

/// <summary>
/// Real-time league calendar (<see cref="LeagueSchedule"/>): one real day is one day of the game. Every
/// call that reads a league first catches it up to today, day by day: the first season's auction rounds
/// (one a day) and market, the preseason, the race days (a Grand Prix nobody raced is simulated the next
/// day), parts and works that take days, the Wednesday sponsor event, Monday's staff wages, the AI
/// factories, and the winter break into the next season. Local leagues can skip days by hand.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>The clock (local time). Tests replace it.</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DateOnly ParseDate(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private DateOnly StartOf(LeagueResponse l) => string.IsNullOrEmpty(l.StartDate) ? DateOnly.FromDateTime(Clock()) : ParseDate(l.StartDate);

    /// <summary>Today as a day index of the league (0 = the day it started).</summary>
    private int TodayOf(LeagueResponse l) => LeagueSchedule.DayIndex(StartOf(l), DateOnly.FromDateTime(Clock())) + l.DayOffset;

    private void UpdateGameDate(LeagueResponse l) =>
        l.CurrentDate = Iso(LeagueSchedule.GameDate(l.SeasonNumber, l.SeasonStartDay, TodayOf(l)));

    /// <summary>
    /// When the auction's current round closes: rounds move on at the start of a league day (midnight),
    /// round r ending on day ceil(r · AuctionDays / 4) of the auction (the same rule as ProcessDay).
    /// </summary>
    private DateTime? RoundEndsAt(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null || league.Status != LeagueStatus.DriverAuction) return null;
        int round = Math.Clamp(Extra(leagueId).AuctionRound, 1, 4);
        int days = Math.Max(1, league.AuctionDays);
        int rel = (round * days + 3) / 4;
        int day = league.SeasonStartDay + rel - league.DayOffset;
        return StartOf(league).AddDays(day).ToDateTime(TimeOnly.MinValue);
    }

    /// <summary>Catches the league up to today (processing every day in between).</summary>
    private void CatchUp(LeagueResponse league)
    {
        if (league.Status == LeagueStatus.Waiting || string.IsNullOrEmpty(league.StartDate)) return;
        int today = TodayOf(league);
        bool changed = false;
        while (league.ProcessedDay < today)
        {
            ProcessDay(league, ++league.ProcessedDay);
            changed = true;
        }
        string date = league.CurrentDate;
        UpdateGameDate(league);
        // The computer-run teams in the staff market: sign on their turn, answer bids, fill empty seats.
        RunStaffAi(league);
        // Messages that ran out take their default option.
        int open = _s.Messages.Count(m => m.Message.LeagueId == league.Id && m.Message.AnsweredOptionId == null);
        if (open > 0) ExpireMessages(league);
        if (open != _s.Messages.Count(m => m.Message.LeagueId == league.Id && m.Message.AnsweredOptionId == null)) changed = true;
        if (changed || date != league.CurrentDate) Commit();
    }

    /// <summary>Catches a league up before reading it.</summary>
    private void Sync(string leagueId)
    {
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is { } l) CatchUp(l);
    }

    private void CatchUpAll() { foreach (var l in _s.Leagues.ToList()) CatchUp(l); }

    /// <summary>Starts the calendar when the league starts (day 0 = today, the season's 1 January).</summary>
    private void StartCalendar(LeagueResponse league)
    {
        league.StartDate = Iso(DateOnly.FromDateTime(Clock()));
        league.DayOffset = 0;
        league.SeasonStartDay = 0;
        league.ProcessedDay = 0;
        UpdateGameDate(league);
    }

    /// <summary>The season's racing part starts on <paramref name="day"/>: its race days from there.</summary>
    private void EnterSeason(LeagueResponse league, int day)
    {
        // A new season: every team starts it with at least 16 tunnel hours.
        foreach (var t in _s.LeagueTeams.Where(t => t.LeagueId == league.Id)) t.TunnelHours = Math.Max(t.TunnelHours, 16);
        // The preseason closes: the rest of the test runs; the launch and the board's advance are paid.
        if (league.Status == LeagueStatus.Preseason) SettlePreseason(league);
        league.Status = LeagueStatus.Season;
        league.RaceDays = LeagueSchedule.RaceDays(StartOf(league), day, league.Calendar.Count, league.RaceWeekdays);
        Publish(league.Id, "LeagueStageChanged", new { status = league.Status });
        int until = league.RaceDays[0] - day;
        PushAll(league, PushKind.Race, $"Empieza la temporada {league.SeasonNumber}", _ => $"Primera carrera: {LeagueCalendar.Get(league.Calendar[0]).Name}, {(until <= 0 ? "hoy" : until == 1 ? "mañana" : $"en {until} días")} a las {league.RaceHour}:00.");
    }

    private void ProcessDay(LeagueResponse league, int day)
    {
        var start = StartOf(league);
        int rel = day - league.SeasonStartDay;
        bool first = league.SeasonNumber == 1;

        // A Grand Prix whose day has passed without being raced is simulated (the AI runs every team).
        // (Not one being raced live right now: its result comes at the flag.)
        while (league.Status == LeagueStatus.Season && RacesOf(league.Id).Count is var done && done < league.RaceDays.Count && league.RaceDays[done] < day
               && !LiveRunning(league.Id, done + 1))
            AutoRace(league);

        switch (league.Status)
        {
            case LeagueStatus.DriverAuction:
                int target = Math.Min(4, 1 + rel * 4 / Math.Max(1, league.AuctionDays));
                while (league.Status == LeagueStatus.DriverAuction && Extra(league.Id).AuctionRound < target) AdvanceRound(league);
                if (rel >= league.AuctionDays) while (league.Status == LeagueStatus.DriverAuction) AdvanceRound(league);
                break;
            case LeagueStatus.StaffNegotiations:
                if (rel >= league.AuctionDays + league.StaffDays) EnterPreseason(league);
                break;
            case LeagueStatus.Preseason:
                // The preseason: three test days, the car launch, the board meeting.
                AdvancePreseason(league, day);
                if (day >= LeagueSchedule.Opening(league.SeasonStartDay, first, league.AuctionDays, league.StaffDays, league.PreseasonDays)) EnterSeason(league, day);
                break;
            case LeagueStatus.Offseason:
                // The contract window: drivers choose among their offers every midnight; it closes into the next season.
                if (league.RaceDays.Count > 0 && day > league.RaceDays[^1] + league.ContractDays) NextSeason(league, day);
                else { ResolveDriverOffers(league); RunAiContracts(league); }
                break;
        }

        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        if (league.Status is LeagueStatus.Waiting or LeagueStatus.DriverAuction) return;
        // A seat left empty by a sale is filled on race day (the team had until then to sign someone).
        if (league.Status == LeagueStatus.Season && league.RaceDays.Contains(day)) FillEmptySeats(league);
        BuildDay(league);
        if (league.Status is LeagueStatus.Preseason or LeagueStatus.Season && LeagueSchedule.IsSponsorDay(start, day, league.RaceWeekdays))
        {
            foreach (var t in teams) t.Finances.Balance += (long)Math.Round(LeagueCalendar.SponsorEventFee * Eras.EventFactor(Level(t, Facility.Offices), Eras.Get(league.EraId)) * (Has(t, Facility.Offices, "EVENT") ? 3 : 1));
            Publish(league.Id, "SponsorEvent", new { day, fee = LeagueCalendar.SponsorEventFee });
        }
        if (LeagueSchedule.RealDate(start, day).DayOfWeek == LeagueSchedule.PayrollWeekday)
            foreach (var t in teams) t.Finances.Balance -= t.Finances.StaffPayroll.Committed;
        foreach (var t in teams.Where(IsAiTeam)) RunAiFactory(t, league.Id);
        MaybePreRaceMessages(league, day);
    }

    private void EnterPreseason(LeagueResponse league)
    {
        league.Status = LeagueStatus.Preseason;
        FinishAiStaff(league);
        foreach (var t in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t)).ToList()) RunAiFactory(t, league.Id);
        Publish(league.Id, "LeagueStageChanged", new { status = league.Status });
        PushAll(league, PushKind.Decisions, "Empieza la pretemporada", _ => "Tests, presentación del coche y reunión con la junta: prepara la temporada.", "preseason");
    }

    /// <summary>A day at the factories: designs and works get a day closer; finished ones arrive.</summary>
    private void BuildDay(LeagueResponse league)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList())
        {
            EnsureParts(team);
            if (!DesignsMoveToday(team, league)) continue;
            foreach (var project in _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id).ToList())
            {
                if (--project.Public.DaysLeft > 0) continue;
                _s.Projects.Remove(project);
                var type = Enum.Parse<CarPartType>(project.Public.Type);
                var same = PartsOf(team.Id).Where(p => p.Type == project.Public.Type).ToList();
                int best = same.Select(p => p.Performance).DefaultIfEmpty(0).Max();
                int generation = same.Select(p => p.Generation).DefaultIfEmpty(1).Max() + 1;
                string partName = $"{CarDevelopment.Name(type)} Mk{generation}";
                for (int u = 0; u < project.Public.Units; u++)
                    _s.Parts.Add(new CarPartResponse
                    {
                        Id = NewId(), LeagueTeamId = team.Id, Type = project.Public.Type, Name = partName,
                        Generation = generation, Performance = best + project.Gain, Condition = 1,
                        Reliability = Math.Min(0.98, project.Reliability + Eras.TestTrackReliability(Level(team, Facility.TestTrack), Eras.Get(league.EraId)) + (Has(team, Facility.TestTrack, "RELIABLE") ? 0.04 : 0)),
                    });
                Publish(league.Id, "PartsBuilt", new { leagueTeamId = team.Id, parts = new[] { $"{partName} (+{project.Gain})" } });
                NotifyPartBuilt(team, partName, project.Public.Units, project.Gain, project.Public);
            }
            if (team.Works is { } works && --works.DaysLeft <= 0)
            {
                team.Works = null;
                if (works.Specialty is { } special && Enum.TryParse<Facility>(works.Facility, out var changed))
                {
                    team.Specialties[Specialties.Key(changed, works.Tier)] = special;
                    NotifySpecialty(team, changed, works.Tier);
                    continue;
                }
                team.Facilities[works.Facility] = works.TargetLevel;
                Publish(league.Id, "FacilityUpgraded", new { leagueTeamId = team.Id, facility = works.Facility, level = works.TargetLevel });
                if (Enum.TryParse<Facility>(works.Facility, out var built)) NotifyWorksDone(team, built, works.TargetLevel);
            }
        }
    }

    /// <summary>Simulates a Grand Prix nobody raced (every car run by the AI) and records it.</summary>
    /// <summary>The tyres of a weekend nobody watched: a rubbered track and every team with some practice data.</summary>
    private static TyreWeekend WeekendNobodyWatched(int round, double tyreEnergy, IEnumerable<string> teamIds)
    {
        var tyres = new TyreWeekend(LeagueRaceSetup.Seed(round), tyreEnergy, 0.7);
        foreach (var id in teamIds) tyres.GiveData(id, 6);
        return tyres;
    }

    private void AutoRace(LeagueResponse league)
    {
        // Whatever the managers didn't decide before the start goes with its default.
        ExpireMessages(league, preOfNextRace: true);
        int round = RacesOf(league.Id).Count + 1;
        string trackId = league.Calendar[round - 1];
        FillEmptySeats(league);
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        var lineup = teams.ToDictionary(t => t.TeamId, t => t.DriverIds.ToList());
        var era = Eras.Get(league.EraId);
        var track = TrackLibrary.Get(trackId);
        var cars = new List<(string, IReadOnlyDictionary<CarStat, double>, int)>();
        foreach (var t in teams)
        {
            EnsureParts(t);
            foreach (int slot in new[] { 1, 2 })
                cars.Add(($"{t.TeamId}-{slot}", WithConcept(t, CarDevelopment.CarStats(PartsOf(t.Id).Where(p => p.FittedTo == slot).Select(Fitted))), Level(t, Facility.Simulator)));
        }
        var (prevCars, prevSkill, prevTraits, prevGrid) = (Teams.CarOverride, Drivers.SkillScale, Teams.Traits, Drivers.Save());
        List<RaceEntry> entries;
        try
        {
            Drivers.UseLineup(lineup, TrainedOf(league.Id));
            var pace = CarDevelopment.GridPace(cars, CarDevelopment.EraWeights(track.SpeedKmh, era), era);
            Teams.CarOverride = pace;
            var leagueCars = GetLeagueCars(league.Id).Result.Value ?? new();
            Teams.Traits = LeagueRaceSetup.Traits(leagueCars, era);
            Drivers.SkillScale = era.DriverScale;
            var crew = teams.SelectMany(t => new[] { 1, 2 }.Select(slot => (Id: $"{t.TeamId}-{slot}", C: CrewOf(t, slot)))).ToDictionary(x => x.Id, x => x.C);
            // The sets as they come out of a practice and qualifying nobody watched.
            var sets = leagueCars.ToDictionary(c => c.CarId, c => (IReadOnlyList<TyreSet>)TyreAllocation.AfterQualifying(LeagueRaceSetup.TyreSplit(c, track.TyreEnergy)));
            uint seed = (uint)(Roll(league.Id + league.SeasonNumber + round) * 1e9);
            var engine = new RaceEngine(new RaceSimulationConfig(seed, trackId, track.RaceLaps, teams[0].TeamId, TyreSets: sets, Crew: crew, Tyres: WeekendNobodyWatched(round, track.TyreEnergy, teams.Select(t => t.TeamId)),
                // Cars break down here too, as in a race somebody watches.
                Failures: LeagueRaceSetup.Failures(leagueCars, seed, track.RaceLaps),
                FuelEfficiency: LeagueRaceSetup.FuelEfficiency(leagueCars), Rules: era.Race), track);
            engine.SimulateToEnd();
            entries = engine.LastSnapshot!.Cars.OrderBy(c => c.Position).Select((c, i) =>
            {
                var parts = c.CarId.Split('-');
                string team = string.Join('-', parts[..^1]);
                int slot = int.TryParse(parts[^1], out var s) ? s : 1;
                string key = lineup.TryGetValue(team, out var ds) && ds.Count >= slot ? ds[slot - 1] : Drivers.KeyOf(Drivers.Get(c.DriverId));
                return new RaceEntry { CarId = c.CarId, TeamId = c.TeamId, DriverId = key, Position = i + 1, Retired = c.Retired, PitStops = c.PitStopCount, FailedPart = c.Retired ? c.FailedPart : null }.WithStats(c);
            }).ToList();
        }
        finally
        {
            Teams.CarOverride = prevCars;
            Drivers.SkillScale = prevSkill;
            Teams.Traits = prevTraits;
            Drivers.Restore(prevGrid);
        }
        // Keys must be unique: a driver missing from the lineup could repeat; fall back to the car id.
        foreach (var dup in entries.GroupBy(e => e.DriverId).Where(g => g.Count() > 1).SelectMany(g => g.Skip(1))) dup.DriverId = "car-" + dup.CarId;
        SubmitRaceResult(league.Id, new RaceResultRequest { Round = round, TrackId = trackId, Entries = entries }).Wait();
        Publish(league.Id, "RaceSimulated", new { round });
    }

    // ---------- Timeline ----------

    public Task<ApiResult<TimelineResponse>> GetTimeline(string leagueId, string? leagueTeamId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<TimelineResponse>("Liga"));
        CatchUp(league);
        return Done(ApiResult<TimelineResponse>.Ok(Timeline(league, leagueTeamId)));
    }

    private TimelineResponse Timeline(LeagueResponse league, string? leagueTeamId)
    {
        var start = StartOf(league);
        int today = TodayOf(league);
        var r = new TimelineResponse
        {
            LeagueId = league.Id, Today = league.CurrentDate, Day = today, RaceHour = league.RaceHour, CanSkip = !Online || league.TestMode, LiveRace = Online,
            Weekday = (int)LeagueSchedule.RealDate(start, today).DayOfWeek,
        };
        if (league.Status == LeagueStatus.Waiting) return r;
        var entries = new List<(int Day, int Order, TimelineEntry Entry)>();
        void Add(int day, string kind, string title, string detail = "", int order = 1) => entries.Add((day, order, new TimelineEntry
        {
            Date = Iso(LeagueSchedule.GameDate(league.SeasonNumber, league.SeasonStartDay, day)), Weekday = (int)LeagueSchedule.RealDate(start, day).DayOfWeek,
            InDays = day - today, Kind = kind, Title = title, Detail = detail,
        }));

        bool first = league.SeasonNumber == 1;
        int opening = LeagueSchedule.Opening(league.SeasonStartDay, first, league.AuctionDays, league.StaffDays, league.PreseasonDays);
        var raceDays = league.Status == LeagueStatus.Season || league.Status == LeagueStatus.Offseason ? league.RaceDays
            : LeagueSchedule.RaceDays(start, opening, league.Calendar.Count, league.RaceWeekdays);
        int done = RacesOf(league.Id).Count;
        if (league.Status == LeagueStatus.DriverAuction) Add(league.SeasonStartDay + league.AuctionDays, TimelineKind.Phase, "Se cierran las subastas", "Mercado de personal");
        if (league.Status is LeagueStatus.DriverAuction or LeagueStatus.StaffNegotiations && first)
            Add(league.SeasonStartDay + league.AuctionDays + league.StaffDays, TimelineKind.Phase, "Empieza la pretemporada");
        if (league.Status is not (LeagueStatus.Season or LeagueStatus.Offseason)) Add(opening, TimelineKind.Phase, "Empieza la temporada");
        var vote = VoteOf(league);
        for (int round = done + 1; round <= raceDays.Count; round++)
        {
            int d = raceDays[round - 1];
            Add(d, TimelineKind.GrandPrix, LeagueCalendar.Get(league.Calendar[round - 1]).Name.ToUpperInvariant(), $"Ronda {round} de {raceDays.Count} · {(d == today ? RaceStart(league, round).ToString("HH:mm", CultureInfo.InvariantCulture) : $"{league.RaceHour:00}:00")}", 0);
            if (vote is { Winner: null } && vote.ClosesAfterRound == round) Add(d, TimelineKind.Vote, "Se cierra la votación de la era", "Tras la carrera");
            if (round == raceDays.Count)
            {
                Add(d + 1, TimelineKind.SeasonEnd, "Fin de temporada", $"Se abre la ventana de contratos · {league.ContractDays} días");
                Add(d + 1 + league.ContractDays, TimelineKind.Phase, "Se cierra la ventana de contratos", "Empieza la pretemporada");
            }
        }
        if (league.Status == LeagueStatus.Offseason && raceDays.Count > 0 && RuleVoteOf(league) is { Approved: null } rule)
            Add(raceDays[^1] + 1 + league.ContractDays, TimelineKind.Vote, "Se cierra la votación de normas", rule.Norm.Name);
        if (league.Status == LeagueStatus.Offseason && raceDays.Count > 0)
            Add(raceDays[^1] + 1 + league.ContractDays, TimelineKind.Phase, "Se cierra la ventana de contratos", "Empieza la pretemporada");
        if (done < raceDays.Count && league.Status == LeagueStatus.Season)
        {
            r.NextGpRound = done + 1;
            r.NextGpInDays = raceDays[done] - today;
            r.NextGpDate = Iso(LeagueSchedule.GameDate(league.SeasonNumber, league.SeasonStartDay, raceDays[done]));
            r.RaceToday = raceDays[done] == today;
            if (r.RaceToday)
            {
                // Live at the race hour for everyone, with the lobby open its last minutes; local leagues
                // can race any time of the race day.
                var at = RaceStart(league, done + 1);
                r.RaceStartsIn = (int)Math.Floor((at - Clock()).TotalSeconds);
                r.RaceStartsAt = at.ToString("HH:mm", CultureInfo.InvariantCulture);
                r.LiveNow = LiveRunning(league.Id, done + 1);
                r.RaceOpen = !Online || r.RaceStartsIn <= 0 || r.LiveNow;
                r.LobbyOpen = Online && r.RaceStartsIn <= LobbyMinutes * 60;
            }
        }
        int horizon = today + 14;
        for (int d = today; d <= horizon; d++)
        {
            if (league.Status is LeagueStatus.Preseason or LeagueStatus.Season && LeagueSchedule.IsSponsorDay(start, d, league.RaceWeekdays) && d > today - 1)
                Add(d, TimelineKind.Sponsor, "Acto de patrocinador", $"+{LeagueCalendar.SponsorEventFee / 1000} K para cada equipo");
            if (LeagueSchedule.RealDate(start, d).DayOfWeek == LeagueSchedule.PayrollWeekday && d > today)
                Add(d, TimelineKind.Payroll, "Nómina del personal", "Se paga cada lunes", 2);
        }
        if (_s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId) is { } team)
        {
            foreach (var p in _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id))
                Add(today + p.Public.DaysLeft, TimelineKind.Design, $"Llega: {CarDevelopment.Name(Enum.Parse<CarPartType>(p.Public.Type)).ToLowerInvariant()}", $"{p.Public.Units} unidad{(p.Public.Units > 1 ? "es" : "")}");
            if (team.Works is { } w)
                Add(today + w.DaysLeft, TimelineKind.Works, $"Terminan las obras: {Eras.Name(Enum.Parse<Facility>(w.Facility)).ToLowerInvariant()}", $"Nivel {w.TargetLevel}");
        }
        r.Entries = entries.Where(e => e.Day >= today).OrderBy(e => e.Day).ThenBy(e => e.Order).Take(8).Select(e => e.Entry).ToList();
        return r;
    }

    /// <summary>Local leagues: skips to the next day (not past a Grand Prix still to race today).</summary>
    public Task<ApiResult<TimelineResponse>> AdvanceTime(string leagueId, string? leagueTeamId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<TimelineResponse>("Liga"));
        if (league.Status == LeagueStatus.Waiting) return Done(Conflict<TimelineResponse>("La liga todavía no ha empezado"));
        CatchUp(league);
        var t = Timeline(league, leagueTeamId);
        if (t.RaceToday) return Done(Conflict<TimelineResponse>("Hoy hay Gran Premio: córrelo para seguir"));
        // The staff auctions run on the real clock (12 h, and 12 h a turn): a skipped day counts for them too.
        HurryStaffAuctions(league, null, passTurns: true);
        league.DayOffset++;
        CatchUp(league);
        Commit();
        return Done(ApiResult<TimelineResponse>.Ok(Timeline(league, leagueTeamId)));
    }
}
