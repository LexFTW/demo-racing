using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;

namespace DemoRacing.Online;

/// <summary>
/// The preseason: five days, always the same shape.
/// <list type="number">
/// <item>Day 1, the car launch (none, online, a big event): it costs money and builds hype, which makes the season's
/// sponsors pay more. The car concept is picked with it (downforce, low drag, balanced: car points move between
/// corners and straights all season).</item>
/// <item>Days 2–4, the test at Bahrain, two sessions a day, looking for the new car's hidden problems (see
/// <see cref="PreseasonTest"/> and LocalGameApi.PreseasonTest.cs). Each day ends with a public timesheet, and the
/// pace may be hidden. Preseasons under way when this came in end with the older test (programmes on days 1–3,
/// launch on day 4).</item>
/// <item>Day 5, the board meeting: from the test it proposes an objective in the constructors' (title, top 3,
/// top 5, top 8); the manager takes it or goes one bolder or one safer. The board advances money for the factory
/// when the season starts, pays a bonus if the objective is met and fines the team if it isn't.</item>
/// </list>
/// What isn't decided goes by default; the AI decides too. Sede › Junta follows the objective all season.
/// </summary>
public sealed partial class LocalGameApi
{
    public const int MaxTestDays = 3;
    public const string TestTrackId = "bahrain-circuit";
    /// <summary>Lap of reference of the test (Bahrain, an average car with low fuel).</summary>
    private const double TestLapSeconds = 92.0;

    public static (long Cost, int Hype) LaunchTerms(string launch) => launch switch
    {
        CarLaunch.Grand => (2_000_000, 2),
        CarLaunch.Online => (300_000, 1),
        _ => (0, 0),
    };

    /// <summary>Sponsors pay this much more in a season with hype (each point of the launch: +10 %).</summary>
    public static double HypeFactor(int hype) => 1 + 0.10 * hype;

    public static (int Place, long Advance, long Bonus, long Penalty) ObjectiveTerms(string objective) => objective switch
    {
        BoardObjective.Title => (1, 6_000_000, 25_000_000, 10_000_000),
        BoardObjective.Podium => (3, 4_000_000, 12_000_000, 6_000_000),
        BoardObjective.Top5 => (5, 2_000_000, 6_000_000, 3_000_000),
        _ => (8, 0, 3_000_000, 0),
    };

    /// <summary>What a concept does to the car's points (straights against corners).</summary>
    public static Dictionary<CarStat, double> ConceptShift(string concept) => concept switch
    {
        CarConcept.Downforce => new() { [CarStat.HighSpeedCorners] = 1.5, [CarStat.LowSpeedCorners] = 1.5, [CarStat.TopSpeed] = -1.5, [CarStat.Acceleration] = -0.5 },
        CarConcept.LowDrag => new() { [CarStat.TopSpeed] = 1.5, [CarStat.Acceleration] = 1.0, [CarStat.HighSpeedCorners] = -1.25, [CarStat.LowSpeedCorners] = -1.25 },
        _ => new(),
    };

    private static double ProgramOffset(string program) => program switch
    {
        TestProgram.RaceSim => 1.6,
        TestProgram.Reliability => 0.8,
        _ => 0,
    };

    /// <summary>The car's points with the team's concept for this season and its fuel supplier's power.</summary>
    private Dictionary<CarStat, double> WithConcept(LeagueTeamResponse team, IReadOnlyDictionary<CarStat, double> stats)
    {
        var s = new Dictionary<CarStat, double>(stats);
        if (SupplierOf(team).Power is var power and > 0)
        {
            s[CarStat.TopSpeed] = s.GetValueOrDefault(CarStat.TopSpeed) + power;
            s[CarStat.Acceleration] = s.GetValueOrDefault(CarStat.Acceleration) + power;
        }
        var league = _s.Leagues.FirstOrDefault(l => l.Id == team.LeagueId);
        // What the test hasn't found (or the factory hasn't solved yet).
        foreach (var (issue, scale) in ActiveIssues(team))
            foreach (var (stat, d) in issue.Stats) s[stat] = s.GetValueOrDefault(stat) - d * scale;
        if (league == null || team.Preseason is not { } plan || plan.Season != league.SeasonNumber) return s;
        foreach (var (stat, d) in ConceptShift(plan.Concept)) s[stat] = s.GetValueOrDefault(stat) + d;
        return s;
    }

    private static int TestDaysOf(LeagueResponse league) => MaxTestDays;
    public const int LaunchDay = 1, BoardDay = 5;

    /// <summary>The preseason's first day.</summary>
    private int PreseasonStart(LeagueResponse league) => OpeningOf(league) - LeagueSchedule.DefaultPreseasonDays;

    private int OpeningOf(LeagueResponse league) =>
        LeagueSchedule.Opening(league.SeasonStartDay, league.SeasonNumber == 1, league.AuctionDays, league.StaffDays, league.PreseasonDays);

    /// <summary>The team's plan for this season (a fresh one, or the AI's choice, when there is none).</summary>
    private PreseasonPlan PlanOf(LeagueTeamResponse team, LeagueResponse league)
    {
        if (team.Preseason is { } p && p.Season == league.SeasonNumber) return p;
        // Last season's concept carries over until it is changed; the rest starts again.
        var plan = new PreseasonPlan { Season = league.SeasonNumber, Concept = team.Preseason?.Concept ?? CarConcept.Balanced };
        if (IsAiTeam(team))
        {
            double r = Roll(team.Id + league.SeasonNumber + "pre");
            plan.Launch = r < 0.25 ? CarLaunch.Grand : r < 0.8 ? CarLaunch.Online : CarLaunch.None;
            // Dealt out in a different order each season, so the grid always has cars of every kind.
            double Order(string id) => Roll(id + league.SeasonNumber + "concept");
            plan.Concept = CarConcept.All[_s.LeagueTeams.Count(t => t.LeagueId == league.Id && IsAiTeam(t) && Order(t.Id) < Order(team.Id)) % 3];
            for (int d = 1; d <= MaxTestDays; d++) plan.Programs[d] = TestProgram.All[(d - 1) % 3];
            plan.HidePace = Roll(team.Id + league.SeasonNumber + "hide") < 0.3;
        }
        team.Preseason = plan;
        return plan;
    }

    /// <summary>
    /// The preseason as the days pass: the launch is paid at the end of its day, each test day closes at midnight
    /// (what its manager didn't run goes on its own), and the board makes its proposal as day 5 begins.
    /// </summary>
    private void AdvancePreseason(LeagueResponse league, int day)
    {
        if (league.Status != LeagueStatus.Preseason) return;
        int start = PreseasonStart(league);
        bool old = OldTest(league);
        if (day >= start + LaunchDayOf(league)) LaunchCars(league);
        for (int k = 1; k <= MaxTestDays; k++)
        {
            if (start + k + (old ? 0 : LaunchDay) > day) break;
            if (_s.TestLaps.Any(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber && l.Day == k)) continue;
            if (old) RunTestDay(league, k);
            else CloseTestDay(league, k);
        }
        if (day >= start + BoardDay - 1) BoardMeeting(league);
    }

    /// <summary>Where the test put a team: the average of its places on each day (null before the test).</summary>
    private double? TestPlace(LeagueResponse league, LeagueTeamResponse team)
    {
        var laps = _s.TestLaps.Where(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber).ToList();
        if (laps.Count == 0) return null;
        return laps.GroupBy(l => l.Day).Average(g => g.Count(l => l.LapMs < g.First(x => x.LeagueTeamId == team.Id).LapMs) + 1.0);
    }

    /// <summary>The board's proposal from the test: title, top 3, top 5 or top 8.</summary>
    private static string ProposalFor(double? place) => place switch
    {
        null => BoardObjective.Top8,
        <= 1.5 => BoardObjective.Title,
        <= 3.5 => BoardObjective.Podium,
        <= 6 => BoardObjective.Top5,
        _ => BoardObjective.Top8,
    };

    /// <summary>What the board accepts: its proposal, one bolder and one safer.</summary>
    public static List<string> AcceptedObjectives(string proposed)
    {
        int i = Array.IndexOf(BoardObjective.All, proposed);
        return BoardObjective.All.Where((_, k) => Math.Abs(k - i) <= 1).ToList();
    }

    /// <summary>End of the launch day: every team's launch is paid and its hype starts counting.</summary>
    private void LaunchCars(LeagueResponse league)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            var plan = PlanOf(team, league);
            if (plan.Launched) continue;
            plan.Launched = true;
            team.Finances.Balance -= LaunchTerms(plan.Launch).Cost;
        }
    }

    /// <summary>The board meets (day 5): it proposes an objective from the test; the AI takes it.</summary>
    private void BoardMeeting(LeagueResponse league)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            var plan = PlanOf(team, league);
            if (plan.Proposed != null) continue;
            double? at = TestPlace(league, team);
            plan.Proposed = ProposalFor(at);
            plan.Objective = plan.Proposed;
            if (!IsAiTeam(team))
                Notify(team, "board", "Junta directiva", $"Reunión de la junta: proponemos {ObjectiveName(plan.Proposed).ToLowerInvariant()}",
                    (at is { } p ? $"En el test fuimos {p:0.#}.º de media. " : "") + "Puedes aceptarlo o ir un paso más allá o más prudente, en Sede › Junta. Hoy es el día.", "board");
        }
    }

    /// <summary>One day of the older test: every team runs its programme and leaves a time on the sheet.</summary>
    private void RunTestDay(LeagueResponse league, int k)
    {
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        var era = Eras.Get(league.EraId);
        var track = TrackLibrary.Get(TestTrackId);
        var cars = new List<(string, IReadOnlyDictionary<CarStat, double>, int)>();
        foreach (var t in teams)
        {
            EnsureParts(t);
            foreach (int slot in new[] { 1, 2 })
                cars.Add(($"{t.Id}-{slot}", WithConcept(t, CarDevelopment.CarStats(PartsOf(t.Id).Where(p => p.FittedTo == slot).Select(Fitted))), Level(t, Facility.Simulator)));
        }
        var pace = CarDevelopment.GridPace(cars, CarDevelopment.EraWeights(track.SpeedKmh, era), era);
        foreach (var team in teams)
        {
            var plan = PlanOf(team, league);
            string program = plan.Programs.GetValueOrDefault(k) ?? TestProgram.Reliability;
            plan.Programs[k] = program;
            string key = $"{league.Id}|{team.Id}|{league.SeasonNumber}|{k}";
            switch (program)
            {
                case TestProgram.Reliability:
                    foreach (var part in PartsOf(team.Id).Where(p => p.FittedTo != null)) part.Reliability = Math.Min(0.98, part.Reliability + 0.01);
                    break;
                case TestProgram.Performance:
                    foreach (var p in _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id && p.Public.DaysLeft > 1)) p.Public.DaysLeft--;
                    break;
                case TestProgram.RaceSim:
                    foreach (int slot in new[] { 1, 2 })
                    {
                        if (EngineerOf(team, slot) is not { } eng || DriverIn(team, slot) is not { } driver) continue;
                        if (eng.ChemistryDriver != driver) { eng.ChemistryDriver = driver; eng.ChemistryRaces = 0; }
                        eng.ChemistryRaces++;
                    }
                    break;
            }
            double best = new[] { 1, 2 }.Max(slot => pace.GetValueOrDefault($"{team.Id}-{slot}", 1));
            double lap = TestLapSeconds / best + ProgramOffset(program) + (Roll(key + "noise") - 0.5) * 0.5
                + (plan.HidePace ? 0.4 + Roll(key + "hide") * 0.8 : 0);
            int laps = program switch { TestProgram.Reliability => 120, TestProgram.RaceSim => 105, _ => 80 } + (int)(Roll(key + "laps") * 30);
            _s.TestLaps.Add(new TestLapResponse
            {
                LeagueId = league.Id, Season = league.SeasonNumber, Day = k, LeagueTeamId = team.Id, TeamId = team.TeamId,
                Program = program, LapMs = (long)Math.Round(lap * 1000), Laps = laps,
            });
        }
        var fastest = _s.TestLaps.Where(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber && l.Day == k).OrderBy(l => l.LapMs).First();
        var top = teams.First(t => t.Id == fastest.LeagueTeamId);
        foreach (var team in teams.Where(t => !IsAiTeam(t)))
        {
            var mine = _s.TestLaps.First(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber && l.Day == k && l.LeagueTeamId == team.Id);
            int pos = _s.TestLaps.Where(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber && l.Day == k).Count(l => l.LapMs < mine.LapMs) + 1;
            Notify(team, "chief", "Ingeniería de pista", $"Test de pretemporada · día {k}: {pos}.º",
                $"El más rápido fue {TeamName(top)} ({LapText(fastest.LapMs)}). Nosotros, {LapText(mine.LapMs)} en {mine.Laps} vueltas de {ProgramName(mine.Program).ToLowerInvariant()}.", "preseason");
        }
        Publish(league.Id, "PreseasonTestDay", new { day = k });
    }

    public static string LapText(long ms) => $"{ms / 60000}:{ms % 60000 / 1000.0:00.000}".Replace(',', '.');

    public static string ProgramName(string program) => program switch
    {
        TestProgram.Reliability => "Fiabilidad",
        TestProgram.Performance => "Rendimiento",
        _ => "Simulación de carrera",
    };

    /// <summary>The season starts: whatever is left of the preseason happens, and the board's advance is paid.</summary>
    private void SettlePreseason(LeagueResponse league)
    {
        AdvancePreseason(league, int.MaxValue);
        CarryIssues(league);
        RunAiFuel(league, seasonStarts: true);
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            var plan = PlanOf(team, league);
            if (plan.Settled) continue;
            plan.Settled = true;
            team.Finances.DevelopmentBudget += TermsWith(plan.Objective, plan.Condition).Advance;
        }
    }

    /// <summary>The end of the season: the board pays the bonus if the objective was met, or fines the team.</summary>
    private void JudgeObjectives(LeagueResponse league, SeasonResponse season)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            if (team.Preseason is not { Settled: true, Judged: false } plan || plan.Season != league.SeasonNumber) continue;
            plan.Judged = true;
            var terms = TermsView(league, team, plan.Objective, plan.Condition, season);
            int place = season.Teams.FirstOrDefault(t => t.Id == team.TeamId)?.Position ?? 99;
            bool met = place <= terms.Place;
            team.Finances.Balance += met ? terms.Bonus : -terms.Penalty;
            if (terms.ChallengeMet) team.Finances.Balance += terms.ChallengePrize;
            string extra = terms.Challenge == "" ? "" : terms.ChallengeMet ? $" El reto extra ({terms.Challenge.ToLowerInvariant()}) también: {Ui(terms.ChallengePrize)} más." : $" El reto extra ({terms.Challenge.ToLowerInvariant()}) no ha salido.";
            if (!IsAiTeam(team))
                Notify(team, "board", "Junta directiva", met ? "Objetivo cumplido" : "Objetivo no cumplido",
                    (met ? $"Terminamos {place}.º en constructores y el objetivo era {ObjectiveName(plan.Objective).ToLowerInvariant()}: la junta paga {Ui(terms.Bonus)}."
                        : $"Terminamos {place}.º en constructores y el objetivo era {ObjectiveName(plan.Objective).ToLowerInvariant()}" + (terms.Penalty > 0 ? $": la junta retira {Ui(terms.Penalty)}." : "."))
                        + extra,
                    "finances");
        }
    }

    public static string ObjectiveName(string objective) => objective switch
    {
        BoardObjective.Title => "Ganar el título",
        BoardObjective.Podium => "Top 3",
        BoardObjective.Top5 => "Top 5",
        _ => "Top 8",
    };

    /// <summary>The hype of the team's launch this season (0 without one).</summary>
    private int HypeOf(LeagueTeamResponse team)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == team.LeagueId);
        return league != null && team.Preseason is { Launched: true } p && p.Season == league.SeasonNumber ? LaunchTerms(p.Launch).Hype : 0;
    }

    // ---------- API ----------

    public Task<ApiResult<PreseasonResponse>> GetPreseason(string leagueId, string leagueTeamId)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<PreseasonResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var (league, team) = t.Value;
        Sync(leagueId);
        return Done(ApiResult<PreseasonResponse>.Ok(PreseasonView(league, team)));
    }

    private PreseasonResponse PreseasonView(LeagueResponse league, LeagueTeamResponse team)
    {
        bool open = league.Status == LeagueStatus.Preseason;
        var plan = open || team.Preseason?.Season == league.SeasonNumber ? PlanOf(team, league) : team.Preseason ?? new PreseasonPlan();
        int today = TodayOf(league), opening = OpeningOf(league), days = TestDaysOf(league);
        int day = Math.Clamp(today - PreseasonStart(league) + 1, 1, LeagueSchedule.DefaultPreseasonDays);
        var laps = _s.TestLaps.Where(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber).ToList();
        var r = new PreseasonResponse
        {
            Open = open,
            Day = day,
            Phase = day == LaunchDayOf(league) ? PreseasonPhase.Launch : day >= BoardDay ? PreseasonPhase.Board : PreseasonPhase.Test,
            Test = TestView(league, team, day - LaunchDay),
            Proposed = plan.Proposed,
            TestPlace = TestPlace(league, team),
            Season = league.SeasonNumber,
            DaysLeft = open ? Math.Max(0, opening - today) : 0,
            TestDays = days,
            TestDaysDone = laps.Select(l => l.Day).DefaultIfEmpty(0).Max(),
            DaysToTest = 0,
            Plan = plan,
            Laps = laps,
            TestTrackId = TestTrackId,
            Launches = CarLaunch.All.Select(id => new PreseasonOptionResponse
            {
                Id = id, Cost = LaunchTerms(id).Cost,
                Name = id switch { CarLaunch.Grand => "Gran presentación", CarLaunch.Online => "Presentación online", _ => "Sin presentación" },
                Description = id switch
                {
                    CarLaunch.Grand => "Un evento con prensa y patrocinadores: la expectación hace que los patrocinadores paguen un 20 % más toda la temporada.",
                    CarLaunch.Online => "Un vídeo y las redes: los patrocinadores pagan un 10 % más toda la temporada.",
                    _ => "El coche sale a pista sin más: no cuesta nada.",
                },
            }).ToList(),
            // At the meeting: its proposal, one bolder, one safer. Before it: all of them, to read.
            Objectives = (plan.Proposed != null ? AcceptedObjectives(plan.Proposed) : BoardObjective.All.ToList()).Select(id =>
            {
                var o = ObjectiveTerms(id);
                return new PreseasonOptionResponse
                {
                    Id = id, Name = ObjectiveName(id), Place = o.Place, Advance = o.Advance, Bonus = o.Bonus, Penalty = o.Penalty,
                    Description = $"Terminar {(o.Place == 1 ? "1.º" : $"entre los {o.Place} primeros")} en constructores.",
                };
            }).ToList(),
            Concepts = CarConcept.All.Select(id => new PreseasonOptionResponse
            {
                Id = id,
                Name = id switch { CarConcept.Downforce => "Mucha carga", CarConcept.LowDrag => "Poca resistencia", _ => "Equilibrado" },
                Description = id switch
                {
                    CarConcept.Downforce => "Más rápido en curva y más lento en recta: brilla en circuitos lentos y revirados (Mónaco, Hungría).",
                    CarConcept.LowDrag => "Más punta y tracción, menos agarre en curva: brilla en circuitos rápidos (Monza, Spa, Baréin).",
                    _ => "Ni gana ni pierde en ningún sitio.",
                },
            }).ToList(),
            Programs = TestProgram.All.Select(id => new PreseasonOptionResponse
            {
                Id = id, Name = ProgramName(id),
                Description = id switch
                {
                    TestProgram.Reliability => "Muchas vueltas buscando fallos: las piezas montadas ganan un 1 % de fiabilidad.",
                    TestProgram.Performance => "Correlación con la fábrica: los diseños en marcha llegan un día antes.",
                    _ => "Tandas largas con el piloto: cada ingeniero gana química con su piloto (una carrera más).",
                },
            }).ToList(),
        };
        // The computer's cars are out from the first morning; a manager's, once he presents it (or at midnight).
        if (open) r.Launched = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).Select(t => (Team: t, Plan: PlanOf(t, league))).Where(x => x.Plan.Launched || IsAiTeam(x.Team) && !OldTest(league))
            .Select(x => new CarLaunchResponse { TeamId = x.Team.TeamId, Launch = x.Plan.Launch, Concept = x.Plan.Concept }).ToList();
        if (open && plan.Proposed != null) r.Conditions = ConditionsView(league, team, plan);
        r.AsksLeft = open ? AsksLeft(plan) : 0;
        r.Agreed = TermsView(league, team, plan.Objective, plan.Condition, open ? null : BuildSeason(league));
        if (!open && plan.Season == league.SeasonNumber && plan.Settled)
        {
            r.CurrentObjective = plan.Objective;
            int place = ConstructorsPlace(league, team);
            r.CurrentPlace = place > 0 ? place : null;
        }
        return r;
    }

    public Task<ApiResult<PreseasonResponse>> SetPreseason(string leagueId, string leagueTeamId, PreseasonRequest request)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<PreseasonResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var (league, team) = t.Value;
        Sync(leagueId);
        if (league.Status != LeagueStatus.Preseason) return Done(Conflict<PreseasonResponse>("La pretemporada ha terminado"));
        var plan = PlanOf(team, league);
        bool old = OldTest(league);
        bool tested = _s.TestLaps.Any(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber) || TestOf(team, league)?.Sessions.Count > 0;
        int preDay = TodayOf(league) - PreseasonStart(league) + 1;
        if (request.Launch != null)
        {
            if (!CarLaunch.All.Contains(request.Launch)) return Done(Invalid<PreseasonResponse>("Presentación desconocida"));
            if (plan.Launched) return Done(Conflict<PreseasonResponse>("El coche ya se ha presentado"));
            if (preDay < LaunchDayOf(league)) return Done(Conflict<PreseasonResponse>("La presentación es el día 4, tras el test"));
            plan.Launch = request.Launch;
        }
        if (request.Present == true)
        {
            if (old || preDay != LaunchDay) return Done(Conflict<PreseasonResponse>("Hoy no es la presentación"));
            if (plan.Launched) return Done(Conflict<PreseasonResponse>("El coche ya se ha presentado"));
            if (LaunchTerms(plan.Launch).Cost > team.Finances.Balance) return Done(Conflict<PreseasonResponse>("No hay dinero en caja para ese evento"));
            plan.Launched = true;
            team.Finances.Balance -= LaunchTerms(plan.Launch).Cost;
            Publish(leagueId, "CarPresented", new { teamId = team.TeamId });
        }
        if (request.Objective != null)
        {
            if (plan.Proposed == null) return Done(Conflict<PreseasonResponse>("La junta se reúne el día 5"));
            if (!AcceptedObjectives(plan.Proposed).Contains(request.Objective))
                return Done(Invalid<PreseasonResponse>("La junta solo acepta su propuesta, una más ambiciosa o una más prudente"));
            if (plan.Condition != BoardCondition.None) return Done(Conflict<PreseasonResponse>("El trato con la junta ya está cerrado"));
            plan.Objective = request.Objective;
        }
        if (request.Condition != null && AskBoard(league, team, plan, request.Condition) is { } no) return Done(no);
        if (request.Concept != null)
        {
            if (!CarConcept.All.Contains(request.Concept)) return Done(Invalid<PreseasonResponse>("Concepto desconocido"));
            if (tested) return Done(Conflict<PreseasonResponse>("El concepto se decide antes del test"));
            plan.Concept = request.Concept;
        }
        if (request.TestDay is { } day)
        {
            if (!old || day < 1 || day > TestDaysOf(league) || request.Program == null || !TestProgram.All.Contains(request.Program))
                return Done(Invalid<PreseasonResponse>("Día o programa de test no válido"));
            if (_s.TestLaps.Any(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber && l.Day == day))
                return Done(Conflict<PreseasonResponse>("Ese día de test ya se ha rodado"));
            plan.Programs[day] = request.Program;
        }
        if (request.HidePace is { } hide)
        {
            if (preDay > MaxTestDays + (old ? 0 : LaunchDay)) return Done(Conflict<PreseasonResponse>("El test ha terminado"));
            plan.HidePace = hide;
        }
        if (TestOrder(league, team, request, preDay - LaunchDay) is { } refused) return Done(refused);
        Commit();
        return Done(ApiResult<PreseasonResponse>.Ok(PreseasonView(league, team)));
    }
}
