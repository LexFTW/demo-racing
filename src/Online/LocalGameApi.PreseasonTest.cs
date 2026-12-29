using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;

namespace DemoRacing.Online;

/// <summary>A team's preseason test as it is kept (the hidden problems never leave the server as they are).</summary>
public sealed class TeamTest
{
    public string LeagueId { get; set; } = "";
    public string LeagueTeamId { get; set; } = "";
    public int Season { get; set; }
    public List<CarIssueState> Issues { get; set; } = new();
    /// <summary>Area → evidence gathered (0–100).</summary>
    public Dictionary<string, double> Evidence { get; set; } = new();
    public List<TestSessionResponse> Sessions { get; set; } = new();
    /// <summary>How much the rivals have been looked at.</summary>
    public double Scouting { get; set; }
    /// <summary>The car's points in Bahrain when the last sheet came out: what the rivals can have seen of it.</summary>
    public double? SheetPoints { get; set; }
}

public sealed class CarIssueState
{
    public string Id { get; set; } = "";
    public int Severity { get; set; } = 2;
    /// <summary>The evidence in its area that finds it.</summary>
    public double Need { get; set; }
    public bool Found { get; set; }
    /// <summary>A race has shown what it is.</summary>
    public bool Known { get; set; }
    /// <summary>Grands Prix it still lasts (null = the season hasn't started).</summary>
    public int? RacesLeft { get; set; }
}

/// <summary>
/// The test in Bahrain (preseason days 2–4), session by session: the rules are in <see cref="PreseasonTest"/>. A session
/// runs the moment its manager sends the car out and stops if something comes up, until it is answered; at midnight
/// whatever is left runs on its own (with less to show for it) and the day's sheet is out. The computer's teams do the
/// same. What isn't found goes with the car to the first races (<see cref="IssuesAfterRace"/>).
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>What the engineers get out of a session nobody was at.</summary>
    private const double AutoReading = 0.6;

    /// <summary>A preseason that began with the older test (days 1–3 of programmes, launch on day 4) ends with it.</summary>
    private bool OldTest(LeagueResponse league) =>
        !_s.Tests.Any(t => t.LeagueId == league.Id && t.Season == league.SeasonNumber)
        && _s.TestLaps.Any(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber);

    private int LaunchDayOf(LeagueResponse league) => OldTest(league) ? 4 : LaunchDay;

    /// <summary>The team's test this season (its car's problems are drawn the first time); null with the older one.</summary>
    private TeamTest? TestOf(LeagueTeamResponse team, LeagueResponse league)
    {
        if (_s.Tests.FirstOrDefault(t => t.LeagueTeamId == team.Id && t.Season == league.SeasonNumber) is { } known) return known;
        if (league.Status != LeagueStatus.Preseason || OldTest(league)) return null;
        // Last season's are of no more use.
        _s.Tests.RemoveAll(t => t.LeagueTeamId == team.Id);
        var test = new TeamTest
        {
            LeagueId = league.Id, LeagueTeamId = team.Id, Season = league.SeasonNumber,
            Issues = PreseasonTest.Draw(k => Roll($"{league.Id}|{team.Id}|{league.SeasonNumber}|{k}"))
                .Select(i => new CarIssueState { Id = i.Id, Severity = i.Severity, Need = i.Need }).ToList(),
        };
        // The shakedown leaves one clue: where the worst of them is.
        if (test.Issues.OrderByDescending(i => i.Severity).ThenBy(i => i.Need).FirstOrDefault() is { } worst)
            test.Evidence[PreseasonTest.Get(worst.Id).Area] = Math.Ceiling(PreseasonTest.SymptomAt(worst.Need));
        _s.Tests.Add(test);
        return test;
    }

    /// <summary>The problems on the car today: not found, and not solved yet by the factory.</summary>
    private IEnumerable<(PreseasonTest.Issue Issue, double Scale)> ActiveIssues(LeagueTeamResponse team)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == team.LeagueId);
        var test = league == null ? null : _s.Tests.FirstOrDefault(t => t.LeagueTeamId == team.Id && t.Season == league.SeasonNumber);
        if (test == null) yield break;
        foreach (var i in test.Issues.Where(i => !i.Found && i.RacesLeft is null or > 0))
            yield return (PreseasonTest.Get(i.Id), PreseasonTest.Scale(i.Severity));
    }

    /// <summary>What those problems multiply (tyre wear, fuel, breakdowns).</summary>
    private double IssueFactor(LeagueTeamResponse team, Func<PreseasonTest.Issue, double> of) =>
        ActiveIssues(team).Aggregate(1.0, (f, x) => f * (1 + (of(x.Issue) - 1) * x.Scale));

    /// <summary>Every team's best lap in Bahrain with little fuel, as its car is today (seconds).</summary>
    private Dictionary<string, double> TestPaces(LeagueResponse league)
    {
        var era = Eras.Get(league.EraId);
        var cars = new List<(string, IReadOnlyDictionary<CarStat, double>, int)>();
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        foreach (var t in teams)
        {
            EnsureParts(t);
            foreach (int slot in new[] { 1, 2 })
                cars.Add(($"{t.Id}-{slot}", WithConcept(t, CarDevelopment.CarStats(PartsOf(t.Id).Where(p => p.FittedTo == slot).Select(Fitted))), Level(t, Facility.Simulator)));
        }
        var pace = CarDevelopment.GridPace(cars, CarDevelopment.EraWeights(TrackLibrary.Get(TestTrackId).SpeedKmh, era), era);
        return teams.ToDictionary(t => t.Id, t => TestLapSeconds / new[] { 1, 2 }.Max(slot => pace.GetValueOrDefault($"{t.Id}-{slot}", 1)));
    }

    /// <summary>Each team's best car in points on the circuit of the test (its own, whatever the rest of the grid does).</summary>
    private Dictionary<string, double> TestPoints(LeagueResponse league)
    {
        var weights = CarDevelopment.EraWeights(TrackLibrary.Get(TestTrackId).SpeedKmh, Eras.Get(league.EraId));
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        foreach (var t in teams) EnsureParts(t);
        return teams.ToDictionary(t => t.Id, t => new[] { 1, 2 }.Max(slot =>
            CarDevelopment.Points(WithConcept(t, CarDevelopment.CarStats(PartsOf(t.Id).Where(p => p.FittedTo == slot).Select(Fitted))), weights)));
    }

    // ---------- A session ----------

    /// <summary>The next session still to run on a test day (0 = both done).</summary>
    private static int NextSession(TeamTest test, int day) =>
        Enumerable.Range(1, PreseasonTest.SessionsPerDay).FirstOrDefault(n => !test.Sessions.Any(s => s.Day == day && s.Number == n && s.Done));

    /// <summary>The car goes out. If something comes up, the session stops there until it is answered.</summary>
    private void StartSession(LeagueResponse league, LeagueTeamResponse team, TeamTest test, int day, string focus, int slot, bool auto)
    {
        int n = NextSession(test, day);
        string key = $"{league.Id}|{team.Id}|{league.SeasonNumber}|{day}|{n}";
        var s = new TestSessionResponse
        {
            Day = day, Number = n, Focus = focus, Slot = slot, DriverId = DriverIn(team, slot) ?? "", Auto = auto,
            Before = test.Evidence.GetValueOrDefault(focus), After = test.Evidence.GetValueOrDefault(focus),
        };
        test.Sessions.Add(s);
        if (!auto)
        {
            string? hidden = HiddenArea(test, focus);
            if (PreseasonTest.Draw(Roll(key + "event"), hidden) is { } id && !test.Sessions.Any(x => x.EventId == id && x.Day == day))
            {
                var e = PreseasonTest.Get(id, hidden ?? focus);
                (s.EventId, s.EventTitle, s.EventText) = (id, e.Title, e.Text);
                s.Answers = new[] { e.A, e.B }.Select(a => new TestAnswerResponse { Name = a.Name, Text = a.Text, Cost = a.Cost }).ToList();
                return;
            }
        }
        FinishSession(league, team, test, s, null);
    }

    /// <summary>An area, other than the one being looked at, with a problem still hidden.</summary>
    private static string? HiddenArea(TeamTest test, string focus) =>
        test.Issues.Where(i => !i.Found && PreseasonTest.Get(i.Id).Area != focus).OrderBy(i => i.Need).Select(i => PreseasonTest.Get(i.Id).Area).FirstOrDefault();

    /// <summary>The session ends: laps, a time, evidence, and what comes out of it.</summary>
    private void FinishSession(LeagueResponse league, LeagueTeamResponse team, TeamTest test, TestSessionResponse s, int? answer)
    {
        string key = $"{league.Id}|{team.Id}|{league.SeasonNumber}|{s.Day}|{s.Number}";
        var plan = PreseasonTest.Focus(s.Focus);
        var fitted = PartsOf(team.Id).Where(p => p.FittedTo != null).ToList();
        double factor = 1;
        s.Done = true;
        void News(string kind, string title, string text = "") => s.News.Add(new TestNewsResponse { Kind = kind, Title = title, Text = text });

        var gains = new Dictionary<string, double>();
        void Learn(string area, double evidence) { if (evidence > 0) gains[area] = gains.GetValueOrDefault(area) + evidence; }
        if (s.EventId != null)
        {
            s.Answer = answer ?? 0;
            var e = PreseasonTest.Get(s.EventId, HiddenArea(test, s.Focus) ?? s.Focus);
            var a = s.Answer == 0 ? e.A : e.B;
            factor = a.Factor;
            team.Finances.Balance -= a.Cost;
            if (a.Wear > 0) foreach (var p in fitted) p.Reliability = Math.Max(0.3, p.Reliability - a.Wear);
            if (a.Area != null) Learn(a.Area, a.Evidence);
            test.Scouting += a.Scouting;
            if (a.Risk > 0)
            {
                if (Roll(key + "risk") < a.Risk)
                {
                    factor = 0.4;
                    // It broke, but at least they saw what.
                    Learn(PreseasonTest.Reliability, 10);
                    News(TestNewsResponse.Break, "Se ha roto", "El coche se paró en pista y la tanda acabó ahí.");
                }
                else News(TestNewsResponse.Info, "Ha aguantado", "El riesgo salió bien: tanda completa.");
            }
        }

        // How good the driver is at what the plan asks for, and how well his engineer reads it.
        var driver = _s.Drivers.FirstOrDefault(d => d.LeagueId == league.Id && d.DriverId == s.DriverId);
        var engineer = EngineerOf(team, s.Slot);
        double reading = PreseasonTest.Reading(driver?.Stats.GetValueOrDefault(PreseasonTest.StatFor(s.Focus), 75) ?? 65, engineer != null ? Stat(engineer, "setup") : 40)
            * (s.Auto && !IsAiTeam(team) ? AutoReading : 1);
        s.Laps = (int)Math.Round((plan.Laps + Roll(key + "laps") * 14 - 7) * factor);
        foreach (var area in PreseasonTest.Areas)
            Learn(area, area == s.Focus ? PreseasonTest.MainEvidence * reading * factor * (0.9 + 0.2 * Roll(key + "luck")) : PreseasonTest.SideEvidence * factor);

        foreach (var (area, gain) in gains)
        {
            double before = test.Evidence.GetValueOrDefault(area), after = Math.Min(100, before + gain);
            test.Evidence[area] = Math.Round(after, 1);
            foreach (var i in test.Issues.Where(i => !i.Found && PreseasonTest.Get(i.Id).Area == area))
            {
                var issue = PreseasonTest.Get(i.Id);
                if (after >= i.Need)
                {
                    i.Found = true;
                    News(TestNewsResponse.Found, issue.Name, $"{issue.Fix}: arreglado antes del primer GP.");
                }
                else if (after >= PreseasonTest.SymptomAt(i.Need) && before < PreseasonTest.SymptomAt(i.Need))
                    News(TestNewsResponse.Symptom, issue.Symptom, $"Hay que seguir mirando {PreseasonTest.TheArea(area)} para saber qué es.");
            }
            if (before < PreseasonTest.Clean && after >= PreseasonTest.Clean)
                News(TestNewsResponse.Clean, $"{PreseasonTest.AreaName(area)}: todo revisado", "Aquí ya no queda nada escondido.");
        }

        // Its lap: the car as it is (what was found today is already fixed tomorrow), the plan's fuel, a bit of luck.
        s.LapMs = (long)Math.Round((TestPaces(league)[team.Id] + plan.Offset + (Roll(key + "noise") - 0.5) * 0.4 + (PlanOf(team, league).HidePace ? 0.4 + Roll(key + "hide") * 0.8 : 0)) * 1000);
        switch (s.Focus)
        {
            case PreseasonTest.Reliability:
                foreach (var p in fitted) p.Reliability = Math.Min(0.98, p.Reliability + 0.01);
                News(TestNewsResponse.Bonus, "+1 % de fiabilidad", "En todas las piezas montadas.");
                break;
            case PreseasonTest.Aero:
                var designs = _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id && p.Public.DaysLeft > 1).ToList();
                foreach (var p in designs) p.Public.DaysLeft--;
                if (designs.Count > 0) News(TestNewsResponse.Bonus, designs.Count == 1 ? "Un diseño llega un día antes" : $"{designs.Count} diseños llegan un día antes");
                break;
            case PreseasonTest.Race when engineer != null && s.DriverId != "":
                if (engineer.ChemistryDriver != s.DriverId) { engineer.ChemistryDriver = s.DriverId; engineer.ChemistryRaces = 0; }
                engineer.ChemistryRaces++;
                News(TestNewsResponse.Bonus, "Más química", $"{driver?.Identity.LastName} y su ingeniero ya se entienden mejor.");
                break;
            case PreseasonTest.Rivals:
                test.Scouting += 2 * factor;
                News(TestNewsResponse.Bonus, "Rivales medidos", "Las estimaciones de su ritmo son más finas.");
                break;
        }
        s.After = test.Evidence.GetValueOrDefault(s.Focus);
    }

    /// <summary>What nobody ran of a test day: a session waiting for an answer takes the first; the rest follow the clues.</summary>
    private void RunLeftSessions(LeagueResponse league, LeagueTeamResponse team, TeamTest test, int day)
    {
        if (test.Sessions.FirstOrDefault(s => s.Day == day && !s.Done) is { } waiting) FinishSession(league, team, test, waiting, 0);
        while (NextSession(test, day) is var n and > 0)
        {
            string key = $"{team.Id}{league.SeasonNumber}{day}{n}";
            string focus = IsAiTeam(team)
                ? PreseasonTest.Focuses[(int)(Roll(key + "aifocus") * PreseasonTest.Focuses.Length)]
                : PreseasonTest.Areas.OrderByDescending(a => test.Issues.Any(i => !i.Found && PreseasonTest.Get(i.Id).Area == a && Suspected(test, i))).ThenBy(a => test.Evidence.GetValueOrDefault(a)).First();
            StartSession(league, team, test, day, focus, n, auto: true);
        }
    }

    /// <summary>The end of a test day: every team finishes its sessions and its best lap goes on the public sheet.</summary>
    private void CloseTestDay(LeagueResponse league, int day)
    {
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        foreach (var team in teams)
        {
            var test = TestOf(team, league)!;
            RunLeftSessions(league, team, test, day);
            test.Scouting += 0.5;
            var best = test.Sessions.Where(s => s.Day == day).OrderBy(s => s.LapMs).First();
            _s.TestLaps.Add(new TestLapResponse
            {
                LeagueId = league.Id, Season = league.SeasonNumber, Day = day, LeagueTeamId = team.Id, TeamId = team.TeamId,
                Program = best.Focus, LapMs = best.LapMs, Laps = test.Sessions.Where(s => s.Day == day).Sum(s => s.Laps),
            });
            // Nobody reads the computer's: only its evidence counts.
            if (IsAiTeam(team)) foreach (var s in test.Sessions) s.News.Clear();
        }
        var points = TestPoints(league);
        foreach (var team in teams) TestOf(team, league)!.SheetPoints = points[team.Id];
        var sheet = _s.TestLaps.Where(l => l.LeagueId == league.Id && l.Season == league.SeasonNumber && l.Day == day).OrderBy(l => l.LapMs).ToList();
        foreach (var team in teams.Where(t => !IsAiTeam(t)))
        {
            int at = sheet.FindIndex(l => l.LeagueTeamId == team.Id);
            var found = TestOf(team, league)!.Sessions.Where(s => s.Day == day).SelectMany(s => s.News).Where(n => n.Kind == TestNewsResponse.Found).Select(n => n.Title.ToLowerInvariant()).ToList();
            Notify(team, "chief", "Ingeniería de pista", $"Test de pretemporada · día {day}: {at + 1}.º",
                $"El más rápido fue {TeamName(teams.First(t => t.Id == sheet[0].LeagueTeamId))} ({LapText(sheet[0].LapMs)}). Nosotros, {LapText(sheet[at].LapMs)} en {sheet[at].Laps} vueltas. "
                + (found.Count > 0 ? $"Problemas arreglados hoy: {string.Join(", ", found)}." : "Hoy no hemos dado con ningún problema."), "preseason");
        }
        Publish(league.Id, "PreseasonTestDay", new { day });
    }

    // ---------- Into the season ----------

    /// <summary>The season starts: what the test didn't find goes with the car (less time if it showed a symptom).</summary>
    private void CarryIssues(LeagueResponse league)
    {
        // Short calendars suffer it less.
        int most = Math.Max(1, league.Calendar.Count / 3);
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            if (_s.Tests.FirstOrDefault(t => t.LeagueTeamId == team.Id && t.Season == league.SeasonNumber) is not { } test) continue;
            foreach (var i in test.Issues.Where(i => !i.Found && i.RacesLeft == null))
                i.RacesLeft = Math.Min(most, Suspected(test, i) ? PreseasonTest.RacesSuspected : PreseasonTest.RacesUnknown);
            var left = test.Issues.Where(i => !i.Found).ToList();
            int solved = test.Issues.Count - left.Count;
            Notify(team, "chief", "Ingeniería de pista", left.Count == 0 ? "El coche llega limpio a la primera carrera" : "Nos llevamos algo sin resolver a la primera carrera",
                (solved > 0 ? $"El test sirvió para arreglar {solved} problema{(solved == 1 ? "" : "s")}. " : "") + (left.Count == 0 ? "No queda nada pendiente."
                    : left.Where(i => Suspected(test, i)).Select(i => PreseasonTest.Get(i.Id).Symptom.ToLowerInvariant()).ToList() is { Count: > 0 } hints
                        ? $"Tenemos una pista: {string.Join("; ", hints)}. Con los datos del primer GP sabremos qué es."
                        : "Algo no cuadra en el coche y no sabemos qué es: los datos del primer GP lo dirán."), "preseason");
        }
    }

    private static bool Suspected(TeamTest test, CarIssueState i) => test.Evidence.GetValueOrDefault(PreseasonTest.Get(i.Id).Area) >= PreseasonTest.SymptomAt(i.Need);

    /// <summary>After a Grand Prix: the race shows what was wrong, and the factory gets closer to solving it.</summary>
    private void IssuesAfterRace(LeagueResponse league)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
        {
            if (_s.Tests.FirstOrDefault(t => t.LeagueTeamId == team.Id && t.Season == league.SeasonNumber) is not { } test) continue;
            var on = test.Issues.Where(i => !i.Found && i.RacesLeft > 0).ToList();
            if (on.Count == 0) continue;
            var shown = on.Where(i => !i.Known).ToList();
            foreach (var i in on) { i.Known = true; i.RacesLeft--; }
            var solved = on.Where(i => i.RacesLeft == 0).ToList();
            if (shown.Count == 0 && solved.Count == 0) continue;
            string Name(CarIssueState i) => PreseasonTest.Get(i.Id).Name;
            var lines = shown.Where(i => i.RacesLeft > 0).Select(i => $"{Name(i)}: {PreseasonTest.Get(i.Id).Effect.ToLowerInvariant()}. La solución estará en {i.RacesLeft} GP.")
                .Concat(solved.Select(i => $"{Name(i)}: solucionado ({PreseasonTest.Get(i.Id).Fix.ToLowerInvariant()}).")).ToList();
            Notify(team, "chief", "Ingeniería de pista", shown.Any(i => i.RacesLeft > 0) ? "Ya sabemos qué le pasa al coche" : "Problema del coche solucionado", string.Join(" ", lines), "report");
        }
    }

    // ---------- What its manager sees ----------

    private PreseasonTestResponse? TestView(LeagueResponse league, LeagueTeamResponse team, int day)
    {
        if (TestOf(team, league) is not { } test) return null;
        bool testing = league.Status == LeagueStatus.Preseason && day >= 1 && day <= MaxTestDays;
        CarIssueResponse Show(CarIssueState i, bool named)
        {
            var issue = PreseasonTest.Get(i.Id);
            return new CarIssueResponse
            {
                Area = issue.Area, Id = named ? i.Id : null, Found = i.Found, Severity = named ? i.Severity : 0, RacesLeft = i.RacesLeft ?? 0,
                Name = named ? issue.Name : issue.Symptom, Text = i.Found ? issue.Fix : named ? issue.Effect : "",
            };
        }
        var r = new PreseasonTestResponse
        {
            Day = testing ? day : 0,
            NextSession = testing ? NextSession(test, day) : 0,
            Sessions = test.Sessions,
            Areas = PreseasonTest.Areas.Select(a => new TestAreaResponse
            {
                Id = a, Evidence = test.Evidence.GetValueOrDefault(a), Clean = test.Evidence.GetValueOrDefault(a) >= PreseasonTest.Clean,
                Issues = test.Issues.Where(i => PreseasonTest.Get(i.Id).Area == a && (i.Found || i.Known || Suspected(test, i))).Select(i => Show(i, i.Found || i.Known)).ToList(),
            }).ToList(),
            Carried = test.Issues.Where(i => !i.Found && i.RacesLeft > 0 && (i.Known || Suspected(test, i))).Select(i => Show(i, i.Known)).ToList(),
            Scouting = (int)Math.Round(100 * (1 - 1 / (1 + 0.45 * test.Scouting))),
        };
        // From the first day's sheet, or once somebody has looked at them.
        if (league.Status == LeagueStatus.Preseason && test.Scouting > 0)
        {
            // A rival is judged by the car it has run: what it has fitted since the last sheet, nobody has seen.
            var now = TestPoints(league);
            var seen = now.ToDictionary(kv => kv.Key, kv => kv.Key == team.Id ? kv.Value
                : _s.Tests.FirstOrDefault(t => t.LeagueTeamId == kv.Key && t.Season == league.SeasonNumber)?.SheetPoints ?? kv.Value);
            double perPoint = Eras.Get(league.EraId).PacePerPoint, mean = seen.Values.Average();
            foreach (var other in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
            {
                bool mine = other.Id == team.Id, hides = PlanOf(other, league).HidePace;
                double doubt = mine ? 0.12 : PreseasonTest.Doubt(test.Scouting, hides);
                // Off to one side, always the same: more looking narrows it, asking again doesn't.
                double middle = TestLapSeconds / (1 + perPoint * (seen[other.Id] - mean))
                    + (mine ? 0 : (Roll($"{team.Id}{other.Id}{league.SeasonNumber}est") - 0.5) * doubt * 0.9 + (hides ? doubt * 0.15 : 0));
                r.Estimates.Add(new PaceEstimateResponse
                {
                    TeamId = other.TeamId, Player = IsAiTeam(other) ? "" : _s.Users.FirstOrDefault(u => u.Id == other.AssignedPlayerId)?.FullName ?? "Jugador",
                    LowMs = (long)((middle - doubt / 2) * 1000), HighMs = (long)((middle + doubt / 2) * 1000),
                });
            }
            if (test.SheetPoints is { } then) r.SinceSheetMs = (long)((then - now[team.Id]) * perPoint * TestLapSeconds * 1000);
            r.Estimates = r.Estimates.OrderBy(e => e.LowMs + e.HighMs).ToList();
        }
        return r;
    }

    /// <summary>The manager's orders on a test day (null = done).</summary>
    private ApiResult<PreseasonResponse>? TestOrder(LeagueResponse league, LeagueTeamResponse team, PreseasonRequest request, int day)
    {
        if (request.RunFocus == null && request.Answer == null) return null;
        if (TestOf(team, league) is not { } test || day < 1 || day > MaxTestDays) return Conflict<PreseasonResponse>("Hoy no hay test");
        var waiting = test.Sessions.FirstOrDefault(s => s.Day == day && !s.Done);
        if (request.Answer is { } answer)
        {
            if (waiting == null) return Conflict<PreseasonResponse>("No hay nada que decidir en pista");
            if (answer is < 0 or > 1) return Invalid<PreseasonResponse>("Respuesta desconocida");
            if (waiting.Answers[answer].Cost > team.Finances.Balance) return Conflict<PreseasonResponse>("No hay dinero en caja para eso");
            FinishSession(league, team, test, waiting, answer);
            return null;
        }
        if (waiting != null) return Conflict<PreseasonResponse>("Hay una tanda parada esperando tu decisión");
        if (!PreseasonTest.Focuses.Contains(request.RunFocus)) return Invalid<PreseasonResponse>("Plan desconocido");
        if (NextSession(test, day) == 0) return Conflict<PreseasonResponse>("Hoy ya habéis rodado las dos tandas");
        int slot = request.RunSlot ?? 1;
        if (slot is < 1 or > 2 || DriverIn(team, slot) == null) return Invalid<PreseasonResponse>("Ese coche no tiene piloto");
        StartSession(league, team, test, day, request.RunFocus!, slot, auto: false);
        return null;
    }
}
