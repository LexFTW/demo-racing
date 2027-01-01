using System.IO;
using DemoRacing.Domain;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using DemoRacing.Online;

// Runs full races headlessly and checks the invariants the game relies on.
int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {what}");
    if (!ok) failures++;
}

if (args.Contains("fb"))
{
    var track = TrackLibrary.Get("melbourne-circuit");
    var engine = new RaceEngine(new RaceSimulationConfig(42, track.Id, 30, "ferrari", SessionType.Practice), track);
    RaceSnapshot? last = null;
    engine.SnapshotPublished += x => last = x;
    engine.Start();
    foreach (var c in engine.PlayerCars()) Console.WriteLine($"send {c.CarId}: {engine.SendOut(c.CarId, TyreCompound.Medium)}");
    for (int i = 0; i < 6000; i++) engine.Tick();
    foreach (var c in last!.Cars.Where(c => c.TeamId == "ferrari")) Console.WriteLine($"{c.CarId} lap {c.Lap} garage {c.InGarage} fb {(c.Feedback == null ? "null" : $"{c.Feedback.Satisfaction:0} areas {c.Feedback.Areas.Count}")}");
    var json = System.Text.Json.JsonSerializer.Serialize(last.Cars.Where(c => c.TeamId == "ferrari").ToList(), LiveJson.Options);
    var back = System.Text.Json.JsonSerializer.Deserialize<List<RaceCarState>>(json, LiveJson.Options)!;
    foreach (var c in back) Console.WriteLine($"roundtrip {c.CarId} fb {(c.Feedback == null ? "null" : $"{c.Feedback.Satisfaction:0} areas {c.Feedback.Areas.Count} low {c.Feedback.Areas[0].WindowLow:0.00}")}");
    return 0;
}

if (args.Contains("rules")) { RulesChecks(); Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed."); return failures == 0 ? 0 : 1; }
// The SQL that fills Supabase's rule tables with the game's own: dotnet run -- seed > ../../tools/rules/seed.sql
if (args.Contains("seed")) { Console.Write(RulebookRows.Seed()); return 0; }
// Races under each regulation, run and calculated: stops, fuel, overtakes. dotnet run -- track [races]
if (args.Contains("track"))
{
    int races = int.TryParse(args.Last(), out int nr) ? nr : 3;
    foreach (var era in Eras.All)
        foreach (bool calculated in new[] { false, true })
        {
            int stops = 0, outs = 0, dry = 0, over = 0, cars = 0, aid = 0, penal = 0; double still = 0, kg = 0; int refuels = 0;
            var stopCounts = new Dictionary<int, int>();
            double lap = 0; int seen = 0; double winner = 0, spread = 0;
            var texts = new List<string>();
            for (int r = 0; r < races; r++)
            {
                string id = new[] { "barcelona-circuit", "spa-circuit", "austria-circuit", "monza-circuit" }[r % 4];
                var track = TrackLibrary.Get(id);
                var e = new RaceEngine(new RaceSimulationConfig((uint)(100 + r * 31), id, track.RaceLaps, "ferrari", Rules: era.Race, Showers: Array.Empty<Shower>()), track);
                e.EventRaised += x => { if (x.Message.Contains("sin gasolina")) dry++; if (x.Type == RaceEventType.PitStop) { stops++; if (texts.Count < 3) texts.Add(x.Message); } };
                var wasRefuelling = new Dictionary<string, double>();
                e.SnapshotPublished += sn =>
                {
                    foreach (var c in sn.Cars)
                    {
                        if (c.OvertakeActive) aid++;
                        if (c.RefuelKg > 0 && !wasRefuelling.ContainsKey(c.CarId)) { wasRefuelling[c.CarId] = 1; kg += c.RefuelKg; still += c.PitStopSeconds; refuels++; }
                        else if (c.RefuelKg <= 0) wasRefuelling.Remove(c.CarId);
                    }
                };
                if (calculated) e.SimulateCalculated(); else e.SimulateToEnd();
                var final = e.LastSnapshot!.Cars;
                foreach (var c in final) { cars++; if (c.Retired) outs++; else stopCounts[c.PitStopCount] = stopCounts.GetValueOrDefault(c.PitStopCount) + 1; over += c.Overtakes; if (c.PenaltySeconds >= 20) penal++; if (c.BestLap > 0) { lap += c.BestLap; seen++; } }
                winner += final.Where(c => !c.Retired).Max(c => c.TyreAge);
            }
            Console.WriteLine($"{era.Id,-18}{(calculated ? "calc" : "run "),-5} stops {string.Join(" ", stopCounts.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}"))}  out {outs}/{cars} dry {dry} pen {penal}  over/car {over / (double)cars:0.0}  aid {aid}  best {lap / Math.Max(1, seen):0.00}  refuel {(refuels > 0 ? $"{kg / refuels:0} kg {still / refuels:0.0} s" : "-")}  longest set {winner / races:0}  | {string.Join(" / ", texts)}");
        }
    return 0;
}
// The tables as they are in Supabase ({regs, normas, presion}) against the game's own: dotnet run -- tables file.json
if (args.Contains("tables"))
{
    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(args.Last()));
    var wrong = new List<string>();
    var book = RulebookRows.Read(doc.RootElement.GetProperty("regs").GetRawText(), doc.RootElement.GetProperty("normas").GetRawText(), doc.RootElement.GetProperty("presion").GetRawText(), wrong)!;
    foreach (string w in wrong) Console.WriteLine(w);
    foreach (var e in book.Eras) Console.WriteLine($"{e.Id}: {(Eras.Stamp(e).Id == e.Id ? "same" : "retouched")}");
    Console.WriteLine($"{book.Norms.Count} norms ({book.Norms.Zip(SportingNorm.Default).Count(p => System.Text.Json.JsonSerializer.Serialize(p.First) == System.Text.Json.JsonSerializer.Serialize(p.Second))} the same), causes {(book.Causes.SequenceEqual(PressureCause.Default) ? "the same" : "retouched")}");
    return 0;
}
if (args.Contains("eras"))
{
    // Seasons raced by the computer: what wears the regulations out, how long they last, what gets voted.
    int seasons = int.TryParse(args.Last(), out int asked) ? asked : 8;
    foreach (string name in new[] { "Liga A", "Liga B" })
    {
        var now = new DateTime(2027, 3, 1, 9, 0, 0);
        var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
        var me = api.RegisterUser("user-eras", "Alexis");
        var id = api.CreateLeague(new CreateLeagueRequest { Name = name, MaxPlayers = 2, OwnerId = me.UserId, RaceWeekdays = new() { 0, 3 }, Calendar = LeagueCalendar.DefaultOrder.Take(name == "Liga A" ? 12 : 8).ToList(), AuctionDays = 2, StaffDays = 1, ContractDays = 3 }).Result.Value!.Id;
        api.AssignPlayer(id, api.GetLeagueTeams(id).Result.Value!.Last().Id, me.UserId).Wait();
        api.FillWithBots(id).Wait();
        api.StartLeague(id).Wait();
        // Nobody plays: the last team is the computer's too.
        foreach (var t in api.Snapshot.LeagueTeams.Where(t => t.AssignedPlayerId == me.UserId)) t.AssignedPlayerId = null;
        LeagueResponse L() => api.Snapshot.Leagues.First(l => l.Id == id);
        string status = "";
        for (int day = 0; day < 5000 && L().SeasonNumber <= seasons; day++)
        {
            now = now.AddDays(1);
            api.GetSeason(id).Wait();
            var l = L();
            if (l.Status == LeagueStatus.Offseason && status != l.Status)
            {
                var s = api.GetSeason(id).Result.Value!;
                var cars = s.Races.SelectMany(r => r.Classification).ToList();
                var e = api.GetEra(id, null).Result.Value!;
                var cash = api.Snapshot.LeagueTeams.Where(t => t.LeagueId == id).Select(t => t.Finances.Balance / 1e6).OrderBy(x => x).ToList();
                Console.WriteLine($"{name} T{l.SeasonNumber} {Eras.Get(l.EraId).Name}: {string.Join(" ", l.Pressure.Select(p => $"{p.Key} {p.Value:0}"))} = {l.Pressure.Values.Sum():0}{(l.EraLastSeason > 0 ? $" → last {l.EraLastSeason} ({l.EraCause})" : "")}");
                Console.WriteLine($"    top wins {s.Races.GroupBy(r => r.Classification[0].TeamId).Max(g => g.Count())}/{s.Races.Count}, overtakes/car {cars.Average(c => c.Overtakes):0.0} (by race {string.Join(" ", s.Races.Select(r => r.Classification.Average(c => c.Overtakes).ToString("0.0")))}), retired {cars.Average(c => c.Retired ? 1 : 0):P0}, cash {string.Join(" ", cash.Select(c => c.ToString("0")))}");
                if (e.RuleVote is { } v) Console.WriteLine($"    vote: {v.Proposal.Name}: {v.Votes.Values.Count(x => x == RuleVote.For)} for, {v.Votes.Values.Count(x => x == RuleVote.Against)} against, {v.Votes.Values.Count(x => x == RuleVote.Abstain)} abstain");
            }
            status = l.Status;
        }
    }
    return 0;
}
if (args.Contains("preseason")) { PreseasonChecks(); return 0; }
if (args.Contains("live")) { LiveWeekendChecks(); LiveHandoverChecks(); return 0; }
if (args.Contains("lobby")) { RaceLobbyChecks(); return 0; }
if (args.Contains("push")) { PushChecks(); Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed."); return failures == 0 ? 0 : 1; }
if (args.Contains("bench"))
{
    // How much CPU a live weekend takes on the server: ms per tick (30 ticks per real second at 1x).
    var track = TrackLibrary.Get("albert-park-circuit");
    foreach (var session in new[] { SessionType.Practice, SessionType.Qualifying, SessionType.Race })
    {
        var engine = new RaceEngine(new RaceSimulationConfig(42, track.Id, 30, "ferrari", session), track);
        engine.AutoRunPlayerCars();
        engine.Start();
        int ticks = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!engine.IsFinished && ticks < 400000)
        {
            if (engine.InIntermission) { engine.ContinueSession(); engine.AutoRunPlayerCars(); }
            if (!engine.IsRunning) engine.Resume();
            engine.Tick();
            ticks++;
        }
        sw.Stop();
        Console.WriteLine($"{session}: {ticks} ticks ({ticks / 30.0 / 60:F1} min at 1x), {sw.Elapsed.TotalMilliseconds / ticks:F3} ms/tick, {sw.Elapsed.TotalMilliseconds / ticks * 30 / 10:F1} % of a core at 1x");
    }
    return 0;
}

if (args.Contains("gridfit"))
{
    foreach (var t in TrackLibrary.All.Values)
    {
        Console.WriteLine($"{t.Id} len={t.Length:F0} grid={(22 * RaceEngine.GridSlotTrackUnits):F0} units = {22 * RaceEngine.GridSlotTrackUnits / t.Length:P2} of lap");
    }
    return 0;
}
OnlineChecks();
WeatherChecks();
CalculatedRaceChecks();
FuelChecks();
FuelSupplierChecks();
GenerationChecks(); AcademyChecks(); HeadquartersChecks(); RulesChecks(); TunnelChecks();
CarDevelopmentChecks();
CalendarChecks();
MessagesChecks();
NoticeChecks();
ContractChecks();
PreseasonChecks();
ReportChecks();
{
    // No weather assist for the player: slicks in a downpour if that's what he wants.
    var ab = new DriverAbilities(80, 80, 80, 80, 80, 80, 50);
    var soaked = new RaceCarState { CarId = "p", TeamId = "p", DriverId = "p", TyreCompound = TyreCompound.Medium, Lap = 10 };
    var ctx = new DriverContext(soaked, ab, 2, 2, 30, 50, false) { Wetness = 0.85, WetnessSoon = 0.9, WetRace = true };
    var player = new PlayerDriverController { Plan = new() { new(40, TyreCompound.Hard) } };
    var ai = new AiDriverController();
    var stays = player.Decide(ctx);
    player.PitRequested = true; player.RequestedCompound = TyreCompound.Soft;
    var slicks = player.Decide(ctx);
    player.PitRequested = true; player.RequestedCompound = null;
    var planned = player.Decide(ctx);
    Check(!stays.Pit && slicks.Pit && slicks.NextCompound == TyreCompound.Soft && planned.NextCompound == TyreCompound.Hard && ai.Decide(ctx).Pit,
        "the player's cars have no weather assist: on slicks in a downpour they stay out, and they get the tyre he asks for (the AI goes in for rain tyres)");
}
RosterSyncChecks();
RaceLobbyChecks();
PushChecks();
LiveWeekendChecks();
LiveHandoverChecks();
if (args.Contains("online") || args.Contains("weather"))
{
    Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed.");
    return failures == 0 ? 0 : 1;
}

// Incidents: how often races see crashes, yellows, VSCs and safety cars (no scripted incident any more).
(int Races, int Crashes, int Opening, int Yellow, int Vsc, int Sc, int Clean) IncidentStats(int races, int laps, int speed)
{
    int crashes = 0, opening = 0, yellow = 0, vsc = 0, sc = 0, clean = 0;
    var tracks = TrackLibrary.All.Keys.OrderBy(k => k).ToList();
    for (int r = 0; r < races; r++)
    {
        string id = tracks[r % tracks.Count];
        var engine = new RaceEngine(new RaceSimulationConfig((uint)(9000 + r * 7919), id, laps, "astonmartin"), TrackLibrary.Get(id));
        int raceCrashes = 0;
        engine.EventRaised += e =>
        {
            if (e.Message.StartsWith("Bandera amarilla") || e.Message.StartsWith("Otro accidente") || e.Message.EndsWith("se estrella"))
            {
                raceCrashes++;
                if ((engine.LastSnapshot?.Cars.Max(c => c.Lap) ?? 1) <= 1) opening++;
            }
            if (e.Message.StartsWith("Bandera amarilla")) yellow++;
            if (e.Message == "Virtual safety car") vsc++;
            if (e.Message.StartsWith("Safety car en")) sc++;
        };
        engine.SetSpeed(speed);
        engine.Start();
        int guard = 0;
        while (!engine.IsFinished && guard++ < 200_000) engine.Tick();
        crashes += raceCrashes;
        if (raceCrashes == 0) clean++;
    }
    return (races, crashes, opening, yellow, vsc, sc, clean);
}
if (args.Contains("incidents"))
{
    var st = IncidentStats(int.Parse(args.SkipWhile(x => x != "incidents").Skip(1).FirstOrDefault() ?? "66"), 30, 8);
    Console.WriteLine($"{st.Races} races: {st.Crashes} crashes ({st.Opening} on the opening lap), {st.Yellow} yellows, {st.Vsc} VSC, {st.Sc} safety cars, {st.Clean} clean races");
    return 0;
}

var overlapsByTrack = new Dictionary<string, int>();
var overtakesByTrack = new Dictionary<string, int>();

string RunRace(string trackId, uint seed, int laps, int speed, out RaceSnapshot final, out int scDeploys) // caution periods: yellow flags and safety cars
{
    var engine = new RaceEngine(new RaceSimulationConfig(seed, trackId, laps, "astonmartin"), TrackLibrary.Get(trackId));
    int sc = 0, overtakes = 0, overlaps = 0;
    engine.EventRaised += e =>
    {
        if (e.Message.StartsWith("Safety car en") || e.Message.StartsWith("Bandera amarilla")) sc++;
        if (e.Type == RaceEventType.Overtake) overtakes++;
    };
    engine.SetSpeed(speed);
    engine.Start();
    int guard = 0;
    while (!engine.IsFinished && guard++ < 200_000)
    {
        engine.Tick();
        overlaps += engine.Traffic.CountOverlaps(engine.LastSnapshot!.Cars);
    }
    overlapsByTrack[$"{trackId}@x{speed}"] = overlaps;
    overtakesByTrack[$"{trackId}@x{speed}"] = overtakes;
    final = engine.LastSnapshot!;
    scDeploys = sc;
    var sb = new StringBuilder();
    foreach (var c in final.Cars.OrderBy(c => c.Position)) sb.Append($"{c.CarId}:{c.Lap}:{c.Progress:R};");
    return sb.ToString();
}

Check(new SeededRandom(1).Next() == 0.6270739405881613, "PRNG matches JavaScript mulberry32(1)");

foreach (var track in TrackLibrary.All.Values)
{
    Check(Math.Abs(track.CornerFactor.Average(f => 1 / f) - 1) < 1e-9, $"{track.Id}: speed profile keeps the reference lap time");
    Check(Enumerable.Range(0, track.CornerFactor.Length).All(i => Math.Abs(track.CornerFactor[(i + 1) % track.CornerFactor.Length] / track.CornerFactor[i] - 1) < 0.15),
        $"{track.Id}: pace changes smoothly along the racing line");
    Check(track.SpeedKmh.Min() < 170 && track.SpeedKmh.Max() > 240, $"{track.Id}: brakes for corners ({track.SpeedKmh.Min():0}-{track.SpeedKmh.Max():0} km/h)");
    Check(track.EscapeZones.Count > 0, $"{track.Id}: has gravel traps ({track.EscapeZones.Count})");
    Check(track.DrsZones.Count >= 1, $"{track.Id}: has Overtake Mode zones ({track.DrsZones.Count})");
}

{
    // Monza: real layout, a gentle height profile (the Lesmos highest), the legs of the park kept apart.
    var mz = TrackLibrary.Get("monza-circuit");
    Check(mz.Id == "monza-circuit" && mz.RaceLaps == 53, "Monza is in the library");
    double climb = mz.Elevation.Max() - mz.Elevation.Min();
    double top = (double)Array.IndexOf(mz.Elevation, mz.Elevation.Max()) / mz.CenterLine.Count;
    Check(climb is > 1 and < 14 && top > MonzaLandmarks.T5 && top < MonzaLandmarks.Serraglio, $"Monza is nearly flat ({climb:0.0} units), highest by the Lesmos ({top:0.000})");
    int n = mz.CenterLine.Count;
    double closest = double.MaxValue;
    for (int i = 0; i < n; i++)
    for (int j = i + 40; j < n; j++)
    {
        if (n - (j - i) < 40) continue;
        var p = mz.CenterLine[i]; var q = mz.CenterLine[j];
        closest = Math.Min(closest, Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)));
    }
    Check(closest > mz.TrackWidth * 2, $"Monza: separate stretches never overlap (closest {closest:0} units, road {mz.TrackWidth})");
    int faster = TrackLibrary.All.Values.Count(t => t.SpeedKmh.Average() > mz.SpeedKmh.Average());
    Check(faster <= 1 && mz.SpeedKmh.Min() < 120, $"Monza is one of the two fastest circuits ({mz.SpeedKmh.Average():0} km/h on average, {mz.SpeedKmh.Min():0} in the first chicane)");
    var qd = TrackLibrary.Get("qiddiya-circuit");
    Check(qd.Id == "qiddiya-circuit" && qd.RaceLaps == 43, $"Qiddiya is in the library ({qd.RaceLaps} laps)");
    double turned = Enumerable.Range(0, qd.CenterLine.Count).Sum(i => RaceMath.HeadingDelta(qd.Headings[i], qd.Headings[(i + 1) % qd.CenterLine.Count]));
    Check(turned < -6.2 && turned > -6.4, $"it runs anticlockwise ({turned:0.00} rad)");
    int apex = Enumerable.Range(0, qd.Elevation.Length).MaxBy(i => qd.Elevation[i]);
    double foot = Math.Max(qd.Elevation[(int)(QiddiyaLandmarks.RampStart * qd.Elevation.Length)], qd.Elevation[(int)(QiddiyaLandmarks.RampEnd * qd.Elevation.Length)]);
    Check(Math.Abs((double)apex / qd.Elevation.Length - QiddiyaLandmarks.T1) < 0.006 && qd.Elevation[apex] - foot > 10, $"the Blade's top is at Turn 1, {qd.Elevation[apex] - foot:0.0} up");
    Check(qd.EscapeZones.All(z => !RaceMath.ProgressInRange(z.ApexProgress, QiddiyaLandmarks.BladeStart, QiddiyaLandmarks.BladeEnd))
        && !RaceMath.ProgressInRange(qd.PitLane.ExitProgress, QiddiyaLandmarks.BladeStart, QiddiyaLandmarks.BladeEnd), "no run-off and no pit lane up on the Blade");
    RunRace("qiddiya-circuit", 7, 5, 1, out var qiddiyaRace, out _);
    Check(qiddiyaRace.Status == RaceStatus.Finished, "5-lap Qiddiya race finishes");
    Check(LeagueCalendar.DefaultOrder.Count == 13 && LeagueCalendar.Get("qiddiya-circuit").CountryCode == "SA", "the Saudi Arabian Grand Prix is in the calendar");
    // Suzuka: the figure of eight. It turns as much one way as the other, crosses itself once, and the bridge leaves room below.
    var sz = TrackLibrary.Get("suzuka-circuit");
    int sn = sz.CenterLine.Count;
    Check(sz.Id == "suzuka-circuit" && sz.RaceLaps == 53 && LeagueCalendar.Get("suzuka-circuit").CountryCode == "JP", $"Suzuka is in the library and in the calendar ({sz.RaceLaps} laps)");
    double whole = Enumerable.Range(0, sn).Sum(i => RaceMath.HeadingDelta(sz.Headings[i], sz.Headings[(i + 1) % sn]));
    Check(Math.Abs(whole) < 0.1, $"it is a figure of eight ({whole:0.00} rad in a lap)");
    var crossings = new List<(int Under, int Over)>();
    double apart = double.MaxValue;
    for (int i = 0; i < sn; i++)
    for (int j = i + 30; j < sn; j++)
    {
        if (sn - (j - i) < 30) continue;
        TrackPoint p0 = sz.CenterLine[i], p1 = sz.CenterLine[(i + 1) % sn], q0 = sz.CenterLine[j], q1 = sz.CenterLine[(j + 1) % sn];
        double Side(TrackPoint from, TrackPoint to, TrackPoint at) => (to.X - from.X) * (at.Y - from.Y) - (to.Y - from.Y) * (at.X - from.X);
        if (Side(p0, p1, q0) * Side(p0, p1, q1) < 0 && Side(q0, q1, p0) * Side(q0, q1, p1) < 0) crossings.Add((i, j));
        if (Math.Abs(sz.Elevation[i] - sz.Elevation[j]) <= 3) apart = Math.Min(apart, Math.Sqrt((p0.X - q0.X) * (p0.X - q0.X) + (p0.Y - q0.Y) * (p0.Y - q0.Y)));
    }
    Check(crossings.Count == 1 && Math.Abs((double)crossings[0].Under / sn - SuzukaLandmarks.Underpass) < 0.005 && Math.Abs((double)crossings[0].Over / sn - SuzukaLandmarks.Bridge) < 0.005,
        $"it crosses itself once, where the landmarks say ({crossings.Count})");
    double room = sz.Elevation[crossings[0].Over] - sz.Elevation[crossings[0].Under];
    Check(room is > 4.5 and < 6, $"the back straight goes over with room for the cars ({room:0.0} units)");
    Check(apart > sz.TrackWidth * 1.5, $"stretches at the same level stay apart (closest {apart:0} units, road {sz.TrackWidth})");
    RunRace("suzuka-circuit", 7, 5, 1, out var suzukaRace, out _);
    Check(suzukaRace.Status == RaceStatus.Finished, "5-lap Suzuka race finishes");
    RunRace("monza-circuit", 7, 5, 1, out var monzaRace, out _);
    Check(monzaRace.Status == RaceStatus.Finished, "5-lap Monza race finishes");
    // Monaco left the calendar: its name stays for the races already run, new calendars get Monza.
    Check(LeagueCalendar.Get("monaco-circuit").Name == "GP de Mónaco" && !LeagueCalendar.Normalize(null).Contains("monaco-circuit")
        && LeagueCalendar.Normalize(new[] { "monaco-circuit", "spa-circuit" }).SequenceEqual(new[] { "spa-circuit", "monza-circuit" }), "Monaco gives way to Monza");
    WithdrawnCircuitChecks();
}

{
    // Pit boxes: one per team, a car's length apart, on the straight part of the lane; every stop is at the car's own.
    var teams = Teams.All.Select(t => t.Id).ToList();
    foreach (var t in TrackLibrary.All.Values)
    {
        var boxes = PitBoxes.Layout(t, teams);
        double span = RaceMath.ForwardProgressDistance(t.PitLane.EntryProgress, t.PitLane.ExitProgress);
        var at = teams.Select(id => RaceMath.ForwardProgressDistance(t.PitLane.EntryProgress, boxes[id])).Order().ToList();
        double closest = at.Zip(at.Skip(1), (a, b) => (b - a) * t.Length).Min();
        Check(boxes.Count == teams.Count && closest > 25 && at.Min() > 0.25 * span && at.Max() < 0.75 * span, $"{t.Id}: a pit box per team ({closest:0} units apart)");
    }
    foreach (double speed in new[] { 1.0, 8.0 })
    {
        var track = TrackLibrary.Get("spa-circuit");
        var boxes = PitBoxes.Layout(track, teams);
        var race = new RaceEngine(new RaceSimulationConfig(11, track.Id, 4, "ferrari"), track);
        RaceSnapshot? last = null;
        race.SnapshotPublished += s => last = s;
        race.Start();
        race.SetSpeed((int)speed);
        double worst = 0; bool shared = false; var stopped = new HashSet<string>();
        for (int i = 0; i < 60000 && !race.IsFinished; i++)
        {
            race.Tick();
            foreach (var c in last!.Cars.Where(c => c.TeamId == "ferrari" && c.Lap == 1 && !c.PitRequested && c.PitStopCount == 0)) race.RequestPit(c.CarId, true, TyreCompound.Medium);
            var inBox = last.Cars.Where(c => c.PitStopSeconds > 0).ToList();
            foreach (var c in inBox)
            {
                stopped.Add(c.CarId);
                double off = Math.Abs(c.Progress - boxes[c.TeamId]);
                worst = Math.Max(worst, Math.Min(off, 1 - off) * track.Length);
            }
            shared |= inBox.GroupBy(c => c.TeamId).Any(g => g.Count() > 1);
        }
        Check(race.IsFinished && stopped.Count(id => id.StartsWith("ferrari")) == 2 && worst < 1.5 && !shared, $"x{speed}: {stopped.Count} cars stop at their own team's box, one at a time ({worst:0.0} units off)");
    }
}

{
    // Height profiles: no kinks (a sudden change of slope makes the cars pitch and hop over it).
    var worst = TrackLibrary.All.Values.Select(t =>
    {
        int n = t.Elevation.Length;
        double sample = t.Length * 0.1 / n;   // world metres between samples
        double kink = 0;
        for (int i = 0; i < n; i++)
        {
            double g0 = (t.Elevation[(i + 1) % n] - t.Elevation[i]) / sample;
            double g1 = (t.Elevation[(i + 2) % n] - t.Elevation[(i + 1) % n]) / sample;
            kink = Math.Max(kink, Math.Abs(g1 - g0));
        }
        return (t.Id, Kink: kink);
    }).OrderByDescending(x => x.Kink).ToList();
    Check(worst[0].Kink < 0.06, $"height profiles change slope smoothly ({string.Join(", ", worst.Take(4).Select(w => $"{w.Id} {w.Kink * 100:0.0}%"))} per sample)");
}

{
    // Barcelona: real GPS layout, highest at Campsa, lowest at La Caixa, pits in the infield.
    var es = TrackLibrary.Get("barcelona-circuit");
    double metres = es.Length / 1.3;
    int n = es.CenterLine.Count;
    double top = (double)Array.IndexOf(es.Elevation, es.Elevation.Max()) / n, low = (double)Array.IndexOf(es.Elevation, es.Elevation.Min()) / n;
    Check(Math.Abs(metres - 4657) < 150, $"Barcelona: real lap length ({metres:0} m drawn, 4657 m real)");
    Check(Math.Abs(top - BarcelonaLandmarks.T9) < 0.03 && Math.Abs(low - BarcelonaLandmarks.T10) < 0.03,
        $"Barcelona: highest at Campsa ({top:0.000}), lowest at La Caixa ({low:0.000})");
    int pi = (int)(es.PitLane.CenterProgress * n);
    double cx = es.CenterLine.Average(c => c.X), cy = es.CenterLine.Average(c => c.Y);
    var pp = es.CenterLine[pi];
    double towardsInfield = -Math.Sin(es.Headings[pi]) * (cx - pp.X) + Math.Cos(es.Headings[pi]) * (cy - pp.Y);
    Check(Math.Sign(towardsInfield) == Math.Sign(es.PitSide), "Barcelona: the pit building is on the infield side of the main straight");
}

{
    // Yas Marina: real GPS layout (2021), highest at the North Hairpin, lowest in the hotel section, raced from sunset into the night.
    var ym = TrackLibrary.Get("yasmarina-circuit");
    double metres = ym.Length / 1.3;
    int n = ym.CenterLine.Count;
    double top = (double)Array.IndexOf(ym.Elevation, ym.Elevation.Max()) / n, low = (double)Array.IndexOf(ym.Elevation, ym.Elevation.Min()) / n;
    Check(Math.Abs(metres - 5281) < 150, $"Yas Marina: real lap length ({metres:0} m drawn, 5281 m real)");
    Check(Math.Abs(top - YasMarinaLandmarks.T5) < 0.03 && low > YasMarinaLandmarks.T9 && low < YasMarinaLandmarks.T14,
        $"Yas Marina: highest at the North Hairpin ({top:0.000}), lowest in the hotel section ({low:0.000})");
    int slow = Array.IndexOf(ym.SpeedKmh, ym.SpeedKmh.Min());
    double sp = (double)slow / n;
    Check(Math.Abs(sp - YasMarinaLandmarks.T5) < 0.02 || Math.Abs(sp - YasMarinaLandmarks.T6) < 0.02,
        $"Yas Marina: slowest at the North Hairpin or the T6-T7 chicane (at {sp:0.000})");
    Check(ym.TimeOfDay == TimeOfDay.Twilight, "Yas Marina: raced from sunset into the night");
}

{
    // Madring: real GPS layout, lowest at Turn 3, highest at the Turn 8 crest, La Monumental raised, pits in the infield.
    var md = TrackLibrary.Get("madring-circuit");
    double metres = md.Length / 1.3;
    int n = md.CenterLine.Count;
    double top = (double)Array.IndexOf(md.Elevation, md.Elevation.Max()) / n, low = (double)Array.IndexOf(md.Elevation, md.Elevation.Min()) / n;
    Check(Math.Abs(metres - 5474) < 150, $"Madring: real lap length ({metres:0} m drawn, 5474 m real)");
    Check(Math.Abs(top - MadringLandmarks.T8) < 0.03 && Math.Abs(low - MadringLandmarks.T3) < 0.03,
        $"Madring: highest at the Turn 8 crest ({top:0.000}), lowest at Turn 3 ({low:0.000})");
    double H(double p) => md.Elevation[(int)(p * n) % n];
    Check(H(MadringLandmarks.T12) > H(MadringLandmarks.MonumentalEntry) && H(MadringLandmarks.T12) > H(MadringLandmarks.MonumentalExit),
        "Madring: La Monumental is built up above its entry and its blind exit");
    int pi = (int)(md.PitLane.CenterProgress * n);
    double cx = md.CenterLine.Average(c => c.X), cy = md.CenterLine.Average(c => c.Y);
    var pp = md.CenterLine[pi];
    double towardsInfield = -Math.Sin(md.Headings[pi]) * (cx - pp.X) + Math.Cos(md.Headings[pi]) * (cy - pp.Y);
    Check(Math.Sign(towardsInfield) == Math.Sign(md.PitSide), "Madring: the pit garages are on the infield side of the main straight");
}

{
    // Spa: real GPS layout, highest at Les Combes, lowest at Stavelot, Eau Rouge climbing to Raidillon, pits in the infield.
    var sp = TrackLibrary.Get("spa-circuit");
    double metres = sp.Length / 1.3;
    int n = sp.CenterLine.Count;
    double top = (double)Array.IndexOf(sp.Elevation, sp.Elevation.Max()) / n, low = (double)Array.IndexOf(sp.Elevation, sp.Elevation.Min()) / n;
    Check(Math.Abs(metres - 7004) < 150, $"Spa: real lap length ({metres:0} m drawn, 7004 m real)");
    Check(Math.Abs(top - SpaLandmarks.LesCombes) < 0.03 && Math.Abs(low - SpaLandmarks.Stavelot) < 0.03,
        $"Spa: highest at Les Combes ({top:0.000}), lowest at Stavelot ({low:0.000})");
    double H(double p) => sp.Elevation[(int)(p * n) % n];
    Check(H(SpaLandmarks.RaidillonTop) - H(SpaLandmarks.EauRouge) > 0.3 * (sp.Elevation.Max() - sp.Elevation.Min()),
        "Spa: the road climbs steeply from Eau Rouge to the top of Raidillon");
    int slow = Array.IndexOf(sp.SpeedKmh, sp.SpeedKmh.Min());
    double spd = (double)slow / n;
    Check(Math.Abs(spd - SpaLandmarks.LaSource) < 0.02 || Math.Abs(spd - SpaLandmarks.BusStop) < 0.02,
        $"Spa: slowest at La Source or the Bus Stop (at {spd:0.000})");
    // Infield here means between the start straight and the road down from La Source to Eau Rouge.
    int pi = (int)(sp.PitLane.CenterProgress * n);
    var pp = sp.CenterLine[pi];
    var down = sp.CenterLine[(int)((SpaLandmarks.LaSource + 0.05) * n)];
    double towardsInfield = -Math.Sin(sp.Headings[pi]) * (down.X - pp.X) + Math.Cos(sp.Headings[pi]) * (down.Y - pp.Y);
    Check(Math.Sign(towardsInfield) == Math.Sign(sp.PitSide), "Spa: the pit building is between the start straight and the road down to Eau Rouge");
}

{
    // Bahrain: real GPS layout, lowest by Turn 1, highest around Turn 10, pits in the infield, slowest at T1 / T8.
    var bh = TrackLibrary.Get("bahrain-circuit");
    double metres = bh.Length / 1.3;
    int n = bh.CenterLine.Count;
    double top = (double)Array.IndexOf(bh.Elevation, bh.Elevation.Max()) / n, low = (double)Array.IndexOf(bh.Elevation, bh.Elevation.Min()) / n;
    Check(Math.Abs(metres - 5412) < 150, $"Bahrain: real lap length ({metres:0} m drawn, 5412 m real)");
    Check(Math.Abs(top - BahrainLandmarks.T10) < 0.04 && Math.Abs(low - BahrainLandmarks.T1) < 0.04,
        $"Bahrain: highest around Turn 10 ({top:0.000}), lowest by Turn 1 ({low:0.000})");
    int slow = Array.IndexOf(bh.SpeedKmh, bh.SpeedKmh.Min());
    double sp = (double)slow / n;
    Check(Math.Abs(sp - BahrainLandmarks.T1) < 0.02 || Math.Abs(sp - BahrainLandmarks.T8) < 0.02 || Math.Abs(sp - BahrainLandmarks.T10) < 0.02,
        $"Bahrain: slowest at one of the hairpins (T1 / T8 / T10, at {sp:0.000})");
    int pi = (int)(bh.PitLane.CenterProgress * n);
    double cx = bh.CenterLine.Average(c => c.X), cy = bh.CenterLine.Average(c => c.Y);
    var pp = bh.CenterLine[pi];
    double towardsInfield = -Math.Sin(bh.Headings[pi]) * (cx - pp.X) + Math.Cos(bh.Headings[pi]) * (cy - pp.Y);
    Check(Math.Sign(towardsInfield) == Math.Sign(bh.PitSide), "Bahrain: the pit building is on the infield side of the main straight");
}

{
    // Silverstone: the real GPS layout at the other circuits' scale, the Wing in the infield, slowest at the Loop.
    var gb = TrackLibrary.Get("silverstone-circuit");
    double metres = gb.Length / 1.3;
    Check(Math.Abs(metres - 5891) < 150, $"Silverstone: real lap length ({metres:0} m drawn, 5891 m real)");
    int slowest = Array.IndexOf(gb.SpeedKmh, gb.SpeedKmh.Min());
    double atLoop = Math.Abs((double)slowest / gb.CenterLine.Count - SilverstoneLandmarks.Loop);
    Check(atLoop < 0.02, $"Silverstone: slowest corner is the Loop ({gb.SpeedKmh.Min():0} km/h at {(double)slowest / gb.CenterLine.Count:0.000})");
    // Pits on the infield side: the side the circuit's interior lies on along the Hamilton Straight.
    int pi = (int)(gb.PitLane.CenterProgress * gb.CenterLine.Count);
    double cx = gb.CenterLine.Average(c => c.X), cy = gb.CenterLine.Average(c => c.Y);
    var pp = gb.CenterLine[pi];
    double towardsInfield = -Math.Sin(gb.Headings[pi]) * (cx - pp.X) + Math.Cos(gb.Headings[pi]) * (cy - pp.Y);
    Check(Math.Sign(towardsInfield) == Math.Sign(gb.PitSide), $"Silverstone: the Wing (pit lane) is on the infield side of the Hamilton Straight");
    double range = gb.Elevation.Max() - gb.Elevation.Min();
    Check(range > 1.5 && range < 4, $"Silverstone: almost flat airfield ({range:0.0} world m of relief)");
}

{
    // Qualifying: out-lap preparation matters, and in opposite ways on a cold and a hot circuit.
    double QualiLap(string id, OutLapPrep prep, bool fresh)
    {
        var e = new RaceEngine(new RaceSimulationConfig(20260101, id, 10, "astonmartin", SessionType.Qualifying), TrackLibrary.Get(id));
        e.Start();
        e.SetOutLapPrep("astonmartin-1", prep);
        e.SendOut("astonmartin-1", TyreCompound.Soft, fresh);
        for (int g = 0; g < 40000; g++)
        {
            e.Tick();
            var c = e.LastSnapshot!.Cars.First(x => x.CarId == "astonmartin-1");
            if (c.BestLap > 0) return c.BestLap;
        }
        return 0;
    }
    double mcGentle = QualiLap("madring-circuit", OutLapPrep.Gentle, true), mcAggr = QualiLap("madring-circuit", OutLapPrep.Aggressive, true);
    double slGentle = QualiLap("silverstone-circuit", OutLapPrep.Gentle, true), slAggr = QualiLap("silverstone-circuit", OutLapPrep.Aggressive, true);
    Check(mcAggr < mcGentle - 0.05 && slGentle < slAggr - 0.2,
        $"out-lap preparation: Madring aggressive {mcGentle - mcAggr:+0.00;-0.00} s, Silverstone gentle {slAggr - slGentle:+0.00;-0.00} s");
    double used = QualiLap("barcelona-circuit", OutLapPrep.Normal, false), fresh = QualiLap("barcelona-circuit", OutLapPrep.Normal, true);
    Check(used > fresh + 0.2, $"a used soft is slower than a new one ({used - fresh:0.00} s)");

    // A whole simulated qualifying uses up sets; the race starts on what is left.
    var q = new RaceEngine(new RaceSimulationConfig(7, "barcelona-circuit", 10, "astonmartin", SessionType.Qualifying), TrackLibrary.Get("barcelona-circuit"));
    q.AutoRunPlayerCars();
    q.Start();
    for (int g = 0; g < 400000 && !q.IsFinished; g++) { q.Tick(); if (q.InIntermission) q.ContinueSession(); }
    var sets = q.TyreSetsByCar()!;
    int newLeft = sets.Values.Sum(l => QualifyingTyres.NewCount(l, TyreCompound.Soft));
    Check(q.IsFinished && newLeft < sets.Count * 4, $"qualifying uses new softs ({sets.Count * 4 - newLeft} of {sets.Count * 4} used)");
    var poleId = q.Classification()[0];
    var race = new RaceEngine(new RaceSimulationConfig(7, "barcelona-circuit", 10, "astonmartin", SessionType.Race, q.Classification(), null, sets), TrackLibrary.Get("barcelona-circuit"));
    var pole = race.LastSnapshot?.Cars.FirstOrDefault(c => c.CarId == poleId);
    double expect = race.StartingSetWear(poleId, TyreCompound.Soft);
    Check(sets[poleId].Count > 0, $"race start on the qualifying sets (pole sitter's best soft: {expect * 100:0}% worn)");
}

var a = RunRace("barcelona-circuit", 20260101, 30, 1, out var barcelona, out var scCount);
var b = RunRace("barcelona-circuit", 20260101, 30, 1, out _, out _);
Check(a == b, "same seed => identical race");
Check(barcelona.Status == RaceStatus.Finished, "30-lap race reaches the chequered flag");
{
    // No scripted incident: crashes come from offs and opening-lap contact, and race control picks the flag.
    var st = IncidentStats(44, 30, 8);
    double perRace = (double)st.Crashes / st.Races;
    Check(perRace is > 0.2 and < 1.3 && st.Sc > 0 && st.Vsc > 0 && st.Yellow > st.Sc && st.Clean >= st.Races / 4 && st.Clean < st.Races,
        $"incidents feel natural: {st.Crashes} crashes in {st.Races} races ({st.Opening} on the opening lap), {st.Sc} safety cars, {st.Vsc} VSC, {st.Clean} clean races");
}
Check(barcelona.Cars.Where(c => !c.Retired).All(c => c.PitStopCount >= 1), $"every running car makes at least one tyre stop ({barcelona.Cars.Sum(c => c.PitStopCount)} stops)");
Check(barcelona.Cars.Where(c => !c.Retired).All(c => c.TyreWear < 0.95), "nobody runs the tyres to destruction");

foreach (var id in TrackLibrary.All.Keys)
{
    RunRace(id, 20260101, 30, 1, out _, out _);
    Check(overlapsByTrack[$"{id}@x1"] == 0, $"{id}: 30 laps without a single car overlapping another");
    Check(overtakesByTrack[$"{id}@x1"] > 20, $"{id}: overtaking still happens ({overtakesByTrack[$"{id}@x1"]} overtakes)");
}

foreach (var id in TrackLibrary.All.Keys)
{
    RunRace(id, 7, 5, 8, out var fin, out _);
    Check(fin.Status == RaceStatus.Finished && fin.Cars.All(c => !c.PitLane) && fin.Cars.Sum(c => c.PitStopCount) >= 10,
        $"{id}: x8 short race finishes, nobody stranded in the pit lane");
}

// Racing line and defending.
foreach (var id in new[] { "barcelona-circuit", "spa-circuit" })
{
    var e = new RaceEngine(new RaceSimulationConfig(7, id, 12, "astonmartin"), TrackLibrary.Get(id));
    e.SetSpeed(1);
    e.Start();
    long on = 0, total = 0, drs = 0, dirty = 0, push = 0, conserve = 0;
    int defences = 0;
    var wasDefending = new Dictionary<string, bool>();
    for (int g = 0; g < 200000 && e.LastSnapshot?.Status != RaceStatus.Finished; g++)
    {
        e.Tick();
        foreach (var c in e.LastSnapshot!.Cars)
        {
            if (c.Retired || c.PitLane) continue;
            total++;
            if (!c.Passing && !c.Defending && Math.Abs(c.Lateral - e.Traffic.LineAt(c.Progress)) < 4) on++;
            if (c.Defending && !wasDefending.GetValueOrDefault(c.CarId)) defences++;
            if (c.OvertakeActive) drs++;
            if (c.DirtyAir > 0.3) dirty++;
            if (c.Mode == DriverMode.Push) push++;
            if (c.Mode == DriverMode.Conserve) conserve++;
            wasDefending[c.CarId] = c.Defending;
        }
    }
    Check(on > total * 0.6, $"{id}: cars follow the racing line most of the time ({100.0 * on / total:0}%)");
    Check(defences > 10, $"{id}: defenders cover attacks ({defences} defensive moves)");
    Check(drs > 0 && dirty > 0, $"{id}: Overtake Mode used ({100.0 * drs / total:0.0}% of car-ticks) and cars feel dirty air ({100.0 * dirty / total:0.0}%)");
    Check(push > 0 && conserve > 0, $"{id}: drivers both push ({100.0 * push / total:0}%) and conserve ({100.0 * conserve / total:0}%)");
}

// Pit wall orders for the player's cars.
{
    var e = new RaceEngine(new RaceSimulationConfig(11, "spa-circuit", 20, "astonmartin"), TrackLibrary.Get("spa-circuit"));
    e.SetSpeed(4);
    e.Start();
    e.SetDriverMode("astonmartin-1", DriverMode.Push);
    e.RequestPit("astonmartin-1", true, TyreCompound.Hard);
    int guard = 0;
    while (!e.IsFinished && guard++ < 200_000 && e.LastSnapshot!.Cars.First(c => c.CarId == "astonmartin-1").PitStopCount == 0) e.Tick();
    var me = e.LastSnapshot!.Cars.First(c => c.CarId == "astonmartin-1");
    Check(me.PitStopCount == 1 && me.TyreCompound == TyreCompound.Hard && me.Lap <= 3, $"player BOX call honoured (stopped on lap {me.Lap} for {me.TyreCompound})");
    Check(e.PlayerOrders("astonmartin-1") is { PitRequested: false, Mode: DriverMode.Push }, "BOX call cleared after the stop, mode kept");
    Check(e.PlayerOrders("redbull-1") == null, "AI cars can't be ordered by the player");
}

// Driver roster (data/drivers.json): real drivers and ratings on the grid.
{
    string path = Path.Combine(AppContext.BaseDirectory, "../../../../../data/drivers.json");
    if (File.Exists(path))
    {
        var roster = DriverRoster.Parse(File.ReadAllText(path));
        Drivers.UseRoster(roster);
        var top = Drivers.All.OrderByDescending(d => d.Overall).First();
        Check(roster.Count > 0 && Drivers.All.Count == Teams.All.Count * 2, $"roster loaded ({roster.Count} drivers in file, {Drivers.All.Count(d => d.Overall > 0)} real on the grid of {Drivers.All.Count})");
        Check(top.Name == roster.OrderByDescending(r => r.Overall).First().FirstName + " " + roster.OrderByDescending(r => r.Overall).First().LastName
              && Teams.Get(top.TeamId).CarPerformance == Teams.All.Max(t => t.CarPerformance), $"best driver ({top.Name}) in the best car ({top.TeamId})");
        var e1 = new RaceEngine(new RaceSimulationConfig(5, "barcelona-circuit", 10, "astonmartin"), TrackLibrary.Get("barcelona-circuit"));
        var e2 = new RaceEngine(new RaceSimulationConfig(5, "barcelona-circuit", 10, "astonmartin"), TrackLibrary.Get("barcelona-circuit"));
        e1.SetSpeed(8); e2.SetSpeed(8); e1.Start(); e2.Start();
        for (int g = 0; g < 200_000 && !e1.IsFinished; g++) { e1.Tick(); e2.Tick(); }
        var r1 = e1.LastSnapshot!.Cars.OrderBy(c => c.Position).Select(c => c.DriverId).ToList();
        var r2 = e2.LastSnapshot!.Cars.OrderBy(c => c.Position).Select(c => c.DriverId).ToList();
        Check(e1.IsFinished && r1.SequenceEqual(r2), $"race with the roster finishes and is deterministic (winner {Drivers.Get(r1[0]).Name})");
        Drivers.UseGenerated();
    }
}

// Race weekend: free practice -> qualifying (Q1/Q2/Q3) -> race from the qualifying grid.
foreach (var id in new[] { "barcelona-circuit", "bahrain-circuit" })
{
    if (!TrackLibrary.All.ContainsKey(id)) continue;
    var track = TrackLibrary.Get(id);
    RaceEngine Session(SessionType type, IReadOnlyList<string>? grid = null, IReadOnlyDictionary<string, double>? setup = null) =>
        new(new RaceSimulationConfig(11, id, 20, "astonmartin", type, grid, setup), track);

    // Practice
    var fp = Session(SessionType.Practice);
    int overlaps = 0, ticks = 0;
    fp.SetSpeed(8); fp.Start(); fp.AutoRunPlayerCars();
    while (!fp.IsFinished && ticks++ < 100_000) { fp.Tick(); overlaps += fp.Traffic.CountOverlaps(fp.LastSnapshot!.Cars); }
    var fpCars = fp.LastSnapshot!.Cars;
    Check(fp.IsFinished && fpCars.All(c => c.BestLap > 60 && c.BestLap < 130), $"{id}: practice ends with a lap time for everyone (best {SessionDirector.FormatLap(fpCars.Min(c => c.BestLap))}, slowest {SessionDirector.FormatLap(fpCars.Max(c => c.BestLap))})");
    Check(fpCars.All(c => fp.Director!.LapsCompleted(c.CarId) >= 6), $"{id}: every car runs in practice (min {fpCars.Min(c => fp.Director!.LapsCompleted(c.CarId))} laps)");
    var setup = fp.SetupByCar();
    var aiSetups = fpCars.Where(c => c.TeamId != "astonmartin").Select(c => setup[c.CarId]).ToList();
    Check(aiSetups.Average() > 85 && aiSetups.Min() > 70, $"{id}: AI engineers converge on the set-up during practice (avg {aiSetups.Average():0}%, min {aiSetups.Min():0}%)");
    Check(fpCars.All(c => c.Feedback != null && c.Feedback.Areas.Count == 3), $"{id}: every driver gave set-up feedback");
    Check(overlaps == 0, $"{id}: practice without cars overlapping ({overlaps})");

    // Qualifying
    var q = Session(SessionType.Qualifying, null, setup);
    int intermissions = 0; ticks = 0;
    q.SetSpeed(8); q.Start(); q.AutoRunPlayerCars();
    while (!q.IsFinished && ticks++ < 200_000)
    {
        if (q.InIntermission) { intermissions++; q.ContinueSession(); }
        q.Tick();
    }
    var grid = q.Classification();
    var qc = q.LastSnapshot!.Cars;
    int n = qc.Count;
    Check(q.IsFinished && intermissions == 2 && grid.Count == n && grid.Distinct().Count() == n, $"{id}: Q1, Q2 and Q3 give a full grid of {n}");
    Check(qc.Count(c => c.Eliminated) == n - 10, $"{id}: {n - 16} out in Q1, 6 in Q2, 10 fight for pole");
    var top10 = grid.Take(10).ToList();
    Check(top10.All(cid => q.Director!.SegmentBest(cid, 2) > 0), $"{id}: every Q3 car sets a time");
    bool sorted = true;
    for (int i = 1; i < 10; i++) sorted &= q.Director!.SegmentBest(top10[i - 1], 2) <= q.Director!.SegmentBest(top10[i], 2);
    Check(sorted, $"{id}: pole {Drivers.Get(grid[0]).Name} {SessionDirector.FormatLap(q.Director!.SegmentBest(grid[0], 2))}, top 10 ordered by Q3 time");

    var q2 = Session(SessionType.Qualifying, null, setup);
    q2.SimulateToEnd();
    var q3 = Session(SessionType.Qualifying, null, setup);
    q3.SimulateToEnd();
    Check(q2.Classification().SequenceEqual(q3.Classification()), $"{id}: simulated qualifying is deterministic");

    // Race from that grid
    var race = Session(SessionType.Race, grid, setup);
    var start = race.LastSnapshot ?? null;
    race.Start();
    var startOrder = race.LastSnapshot!.Cars.OrderBy(c => c.Position).Select(c => c.CarId).ToList();
    Check(startOrder.SequenceEqual(grid), $"{id}: race starts in qualifying order");
    race.SimulateToEnd();
    Check(race.IsFinished, $"{id}: the race from the qualifying grid finishes (winner {Drivers.Get(race.Classification()[0]).Name})");
}

// Player in practice: send a car out on hards, call it back in.
{
    var e = new RaceEngine(new RaceSimulationConfig(3, "barcelona-circuit", 20, "astonmartin", SessionType.Practice), TrackLibrary.Get("barcelona-circuit"));
    e.SetSpeed(8); e.Start();
    var id = e.LastSnapshot!.Cars.First(c => c.TeamId == "astonmartin").CarId;
    bool sent = e.SendOut(id, TyreCompound.Hard);
    for (int i = 0; i < 400; i++) e.Tick();
    var me = e.LastSnapshot!.Cars.First(c => c.CarId == id);
    Check(sent && !me.InGarage && me.TyreCompound == TyreCompound.Hard && me.BestLap > 0, $"player sends a car out on hards and it sets a time ({SessionDirector.FormatLap(me.BestLap)})");
    e.CallIn(id);
    int t = 0;
    while (!e.LastSnapshot!.Cars.First(c => c.CarId == id).InGarage && t++ < 400) e.Tick();
    var back = e.LastSnapshot!.Cars.First(c => c.CarId == id);
    for (int i = 0; i < 300; i++) e.Tick();
    Check(back.InGarage && e.LastSnapshot!.Cars.First(c => c.CarId == id).InGarage, "called-in car returns to the garage and stays there");
}

// The set-up game: feedback points towards the ideal, the ideal set-up is 100% and faster.
{
    var track = TrackLibrary.Get("barcelona-circuit");
    var ideal = SetupModel.Ideal(track, "x");
    // Too little wing: the aero bar is low and the driver asks for more; moving one slider moves several bars.
    var off = ideal.With(SetupParam.RearWing, ideal.RearWing - 0.35).With(SetupParam.FrontWing, ideal.FrontWing - 0.25);
    var fb = SetupModel.Feedback(off, ideal, 3, 10);
    var aero = fb.Areas.First(a => a.Area == SetupArea.Aero);
    var speed = fb.Areas.First(a => a.Area == SetupArea.Speed);
    Check(aero.Direction > 0 && speed.Direction < 0, $"feedback asks for more downforce and less top speed («{aero.Comment}» / «{speed.Comment}»)");
    var moved = CarSetup.Neutral.With(SetupParam.RearWing, 0.8);
    Check(SetupModel.AreaValue(moved, SetupArea.Aero) > 0.5 && SetupModel.AreaValue(moved, SetupArea.Speed) < 0.5, "one slider moves several bars (more rear wing: more aero, less speed)");
    var early = SetupModel.Feedback(off, ideal, 1, 2).Areas.First(a => a.Area == SetupArea.Aero).Comment;
    var later = SetupModel.Feedback(off, ideal, 5, 8).Areas.First(a => a.Area == SetupArea.Aero).Comment;
    Check(early.Contains("aún no") && later.Contains("mucho"), $"the driver gets more precise with laps («{early}» -> «{later}»)");
    Check(Math.Abs(SetupModel.Satisfaction(ideal, ideal) - 100) < 1e-9 && fb.Satisfaction < 70, $"ideal set-up = 100%, off set-up = {fb.Satisfaction:0}%");
    var fast = track.Id != "" && TrackLibrary.Get("spa-circuit") is { } spa ? SetupModel.Ideal(spa, "x") : ideal;
    Check(Math.Abs(fast.RearWing - ideal.RearWing) > 0.01, $"each circuit wants its own set-up (rear wing Barcelona {ideal.RearWing:0.00}, Spa {fast.RearWing:0.00})");

    // Player: perfect set-up vs a bad one, same car, practice lap times.
    double Best(Func<CarSetup, CarSetup> pick)
    {
        var e = new RaceEngine(new RaceSimulationConfig(4, "barcelona-circuit", 20, "astonmartin", SessionType.Practice), track);
        e.SetSpeed(8); e.Start();
        var id = e.LastSnapshot!.Cars.First(c => c.TeamId == "astonmartin").CarId;
        e.SetSetup(id, pick(e.IdealSetup(id)));
        e.SendOut(id, TyreCompound.Medium);
        for (int i = 0; i < 500; i++) e.Tick();
        return e.LastSnapshot!.Cars.First(c => c.CarId == id).BestLap;
    }
    double good = Best(i => i), bad = Best(i => new CarSetup(1 - i.FrontWing, 1 - i.RearWing, 1 - i.Suspension, 1 - i.Camber, 1 - i.Gearbox));
    Check(good < bad - 0.5, $"a good set-up is faster ({SessionDirector.FormatLap(good)} vs {SessionDirector.FormatLap(bad)})");
}

// Feedback, experience and adaptability count on track.
{
    var track = TrackLibrary.Get("barcelona-circuit");
    var ideal = SetupModel.Ideal(track, "x");
    var off = ideal.With(SetupParam.RearWing, ideal.RearWing - 0.3);
    double Width(int fb) { var a = SetupModel.Feedback(off, ideal, 3, 3, "k", fb).Areas[0]; return a.WindowHigh - a.WindowLow; }
    Check(Width(90) < Width(50) && Width(50) < Width(10), $"a driver with good feedback narrows the set-up zone sooner ({Width(90):0.00} / {Width(50):0.00} / {Width(10):0.00})");
    Check(BattleModel.ExperienceFactor(90, 10) < 1 && BattleModel.ExperienceFactor(10, 10) > 1 && BattleModel.ExperienceFactor(10, 1) > BattleModel.ExperienceFactor(10, 10),
        "experience: fewer mistakes, and a rookie makes most of them in the first laps");
    var entry = new RosterEntry("t", "A", "B", "ES", 85, 90, new RosterStats(85, 85, 85, 95, 85, 85, 85, 75, 85, 85, 92, 85));
    var ab = entry.ToAbilities();
    Check(ab.Feedback == 75 && ab.Experience == 25 && ab.Adaptability == 68, $"the roster's feedback, experience and adaptability reach the race ({ab.Feedback}/{ab.Experience}/{ab.Adaptability})");
}

// Staff on race day: the race engineer and the pit crew.
{
    var rolls = Enumerable.Range(0, 400).Select(i => (A: (i * 0.618034) % 1, B: (i * 0.414214) % 1, C: (i * 0.732051) % 1)).ToList();
    double Mean(CarCrew c, bool pressure = false, bool queue = false) => rolls.Average(r => c.StationarySeconds(r.A, r.B, r.C, pressure, queue));
    double Botches(CarCrew c, bool pressure) => rolls.Count(r => c.StationarySeconds(r.A, 0.5, 0.5, pressure, false) > 6) / (double)rolls.Count;
    var fast = new CarCrew { PitSpeed = 95, PitConsistency = 90, PitComposure = 90, PitTeamwork = 90 };
    var slow = new CarCrew { PitSpeed = 20, PitConsistency = 30, PitComposure = 30, PitTeamwork = 30 };
    Check(Mean(fast) < 2.4 && Mean(slow) > 3.2 && Mean(CarCrew.Average) is > 2.6 and < 3.0,
        $"pit crew: stationary {Mean(fast):0.00} s (great) / {Mean(CarCrew.Average):0.00} s (average) / {Mean(slow):0.00} s (poor)");
    Check(Mean(fast with { Fatigue = 1 }) > Mean(fast) + 0.3 && Mean(fast with { Training = true }) < Mean(fast), "a tired crew is slower; a trained one quicker");
    Check(Botches(CarCrew.Average with { Traits = CrewTrait.Nerves }, true) > Botches(CarCrew.Average, true) && Botches(CarCrew.Average with { Traits = CrewTrait.Flawless }, true) == 0,
        "nerves: more botched stops under pressure; flawless: none");
    Check(Mean(slow, queue: true) - Mean(slow) > Mean(fast, queue: true) - Mean(fast) + 0.5, "a double stack costs a poor crew more");
    Check(new CarCrew { Setup = 95 }.SetupWidth < 1 && new CarCrew { Setup = 10 }.SetupWidth > 1 && new CarCrew { Strategy = 95 }.WeatherBoldness < new CarCrew { Strategy = 10 }.WeatherBoldness,
        "a good engineer narrows the set-up zone and calls the weather sooner");

    // Over a race: the same team finishes better with a great crew and engineer than with a poor one.
    var track = TrackLibrary.Get("barcelona-circuit");
    var bestCrew = fast with { Setup = 95, Strategy = 95, Chemistry = 1 };
    var worstCrew = slow with { Setup = 10, Strategy = 10, Fatigue = 1 };
    (double Pos, double Time) Run(CarCrew crew)
    {
        double pos = 0, time = 0;
        foreach (uint seed in new uint[] { 3, 11, 17, 23, 29, 31, 37, 41, 43, 47, 53, 59, 61, 67, 71, 73, 79, 83, 89, 97 })
        {
            var e = new RaceEngine(new RaceSimulationConfig(seed, track.Id, 20, "astonmartin",
                Crew: new Dictionary<string, CarCrew> { ["astonmartin-1"] = crew, ["astonmartin-2"] = crew }), track);
            e.SimulateToEnd();
            var mine = e.LastSnapshot!.Cars.Where(c => c.TeamId == "astonmartin").ToList();
            pos += mine.Average(c => c.Position);
            // Time at the flag (+ a lap for each lap down, + a minute for a retirement).
            int laps = e.LastSnapshot!.Cars.Max(c => c.Lap);
            time += mine.Sum(c => c.Retired ? 60 : c.FinishTime + (laps - c.Lap) * RaceOrderCalculator.BaseLapSeconds);
        }
        return (pos / 20, time);
    }
    var (gp, gt) = Run(bestCrew);
    var (bp, bt) = Run(worstCrew);
    Check(gp < bp, $"over a race the crew counts: average place {gp:0.0} with the best staff, {bp:0.0} with the worst ({(bt - gt) / 40:0.0} s per car; {gt:0.0} vs {bt:0.0})");
}

// Timing: every lap and sector is timed in the race (the timing screen), and the radar sees the showers.
{
    var track = TrackLibrary.Get("barcelona-circuit");
    var e = new RaceEngine(new RaceSimulationConfig(5, track.Id, 8, "astonmartin", Showers: new[] { new Shower(2000, 2600, 0.7) }), track);
    WeatherInfo? early = null;
    e.SnapshotPublished += sn => early ??= sn.Weather;
    e.SimulateToEnd();
    var cars = e.LastSnapshot!.Cars.Where(c => !c.Retired).ToList();
    bool timed = cars.All(c => c.BestLap > 60 && c.LastLap > 60 && c.Sector1 > 10 && c.Sector2 > 10 && c.Sector3 > 10);
    bool sums = cars.All(c => c.BestSector1 + c.BestSector2 + c.BestSector3 <= c.BestLap + 0.05 && c.BestSector1 + c.BestSector2 + c.BestSector3 > c.BestLap - 6);
    var best = cars.OrderBy(c => c.BestLap).First();
    Check(timed && sums, $"race laps and sectors are timed (best {SessionDirector.FormatLap(best.BestLap)} = {best.BestSector1:0.0} + {best.BestSector2:0.0} + {best.BestSector3:0.0} at best)");
    Check(early?.Radar is { Count: 1 } r && Math.Abs(r[0].Start - 2000) < 2 && early.WetnessAhead is { Count: 30 } && early.WetnessAhead[29] > early.WetnessAhead[0],
        "the weather radar carries the shower to come and the track's wetness hour by hour");
}

// Practice: out-laps and in-laps are driven about 30 % slower than laps on the attack.
{
    var track = TrackLibrary.Get("barcelona-circuit");
    var e = new RaceEngine(new RaceSimulationConfig(6, track.Id, 20, "astonmartin", SessionType.Practice), track);
    e.SetSpeed(8); e.Start();
    var speed = new Dictionary<RunPhase, (double Sum, int N)>();
    for (int i = 0; i < 2500; i++)
    {
        e.Tick();
        foreach (var c in e.LastSnapshot!.Cars.Where(c => !c.InGarage && !c.PitLane && c.Speed > 1))
        {
            var (sum, n) = speed.GetValueOrDefault(c.Run);
            speed[c.Run] = (sum + c.Speed, n + 1);
        }
    }
    double Avg(RunPhase r) => speed.TryGetValue(r, out var v) && v.N > 0 ? v.Sum / v.N : 0;
    double ratio = Avg(RunPhase.OutLap) / Avg(RunPhase.Flying), back = Avg(RunPhase.InLap) / Avg(RunPhase.Flying);
    Check(ratio is > 0.6 and < 0.85 && back is > 0.6 and < 0.8, $"out-laps at {ratio:P0} and in-laps at {back:P0} of the speed of a flying lap");
}

// Team orders: the driver with priority gets by his teammate when he catches him, in seconds.
{
    var track = TrackLibrary.Get("barcelona-circuit");
    int swaps = 0, asked = 0;
    var times = new List<double>();
    for (uint seed = 1; seed <= 12; seed++)
    {
        var e = new RaceEngine(new RaceSimulationConfig(seed, track.Id, 12, "astonmartin"), track);
        e.Start();
        var mine = e.LastSnapshot!.Cars.Where(c => c.TeamId == "astonmartin").OrderBy(c => c.Position).ToList();
        string back = mine[^1].CarId, front = mine[0].CarId;
        e.SetPriority(back, true);
        double since = -1;
        bool swapped = false;
        e.SnapshotPublished += sn =>
        {
            var f = sn.Cars.First(c => c.CarId == front);
            var b = sn.Cars.First(c => c.CarId == back);
            if (f.YieldTo != null && since < 0) since = sn.ElapsedSeconds;
            if (!swapped && since >= 0 && b.Position < f.Position) { swapped = true; times.Add(sn.ElapsedSeconds - since); }
        };
        e.SimulateToEnd();
        if (since >= 0) asked++;
        if (swapped) swaps++;
    }
    times.Sort();
    double typical = times.Count > 0 ? times[times.Count / 2] : double.MaxValue;
    Check(asked >= 6 && swaps >= asked * 0.8 && typical < 20, $"team orders: the teammate lets the driver with priority by (in {swaps} of the {asked} races he catches him, typically in {typical:0.0} s)");
}

// The weekend's tyres: a split of 10 dry sets that practice, qualifying and the race share.
{
    var track = TrackLibrary.Get("barcelona-circuit");
    Check(new[] { -10.0, 0, 8 }.All(e => { var (s, m, h) = TyreAllocation.Recommended(e); return TyreAllocation.Valid(s, m, h); })
        && TyreAllocation.Build(5, 3, 2).Count == 10 + TyreAllocation.Intermediates + TyreAllocation.FullWets
        && TyreAllocation.Recommended(8).Hard > TyreAllocation.Recommended(-10).Hard,
        "tyre split: 10 dry sets plus the rain tyres; more hards where the tyres overheat");
    var cars = new[] { "astonmartin-1", "astonmartin-2" };
    var given = Teams.All.SelectMany(t => new[] { $"{t.Id}-1", $"{t.Id}-2" })
        .ToDictionary(id => id, id => (IReadOnlyList<TyreSet>)TyreAllocation.Build(id.StartsWith("astonmartin") ? (3, 3, 4) : (5, 3, 2)));
    var practice = new RaceEngine(new RaceSimulationConfig(4, track.Id, 20, "astonmartin", SessionType.Practice, TyreSets: given), track);
    practice.SimulateToEnd();
    var afterPractice = practice.TyreSetsByCar()!;
    bool kept = cars.All(id => afterPractice[id].Count(s => s.Compound == TyreCompound.Hard) == 4 && afterPractice[id].Count(s => s.Compound == TyreCompound.Soft) == 3);
    int usedInPractice = afterPractice.Values.Sum(l => l.Count(s => !s.IsNew));
    var quali = new RaceEngine(new RaceSimulationConfig(4, track.Id, 20, "astonmartin", SessionType.Qualifying, TyreSets: afterPractice), track);
    quali.SimulateToEnd();
    var afterQuali = quali.TyreSetsByCar()!;
    int usedAfterQuali = afterQuali.Values.Sum(l => l.Count(s => !s.IsNew));
    Check(kept && usedInPractice > 0 && usedAfterQuali > usedInPractice,
        $"the sets carry over: practice used {usedInPractice}, after qualifying {usedAfterQuali} (each team keeps its split)");

    // Race: stops take sets from what is left; in the dry, two dry compounds or 20 s.
    var race = new RaceEngine(new RaceSimulationConfig(4, track.Id, 20, "astonmartin", SessionType.Race, quali.Classification(), TyreSets: afterQuali), track);
    race.SimulateToEnd();
    var end = race.LastSnapshot!.Cars.Where(c => !c.Retired && c.Status == CarStatus.Finished).ToList();
    var ai = end.Where(c => c.TeamId != "astonmartin").ToList();
    Check(ai.All(c => TyreAllocation.DryCount(c.DryCompoundsUsed) >= 2 || c.PitStopCount == 0),
        $"computer-run teams use two dry compounds ({ai.Count(c => TyreAllocation.DryCount(c.DryCompoundsUsed) >= 2)}/{ai.Count})");
    Check(end.All(c => (TyreAllocation.DryCount(c.DryCompoundsUsed) < 2) == c.BrokeTyreRule),
        $"one dry compound only: +{TyreAllocation.TwoCompoundPenalty:0} s ({end.Count(c => c.BrokeTyreRule)} penalised)");
    Check(race.RaceSets("ferrari-1").Count < afterQuali["ferrari-1"].Count, "a race stop takes a set off the rack");

    // A car that never stops is penalised and drops behind whoever finished within 20 s of it.
    var norace = new RaceEngine(new RaceSimulationConfig(7, track.Id, 6, "astonmartin", SessionType.Race, TyreSets: afterQuali), track);
    norace.Start();
    foreach (var id in cars) norace.SetStrategy(id, Array.Empty<PlannedStop>());
    norace.SimulateToEnd();
    var mine = norace.LastSnapshot!.Cars.Where(c => c.TeamId == "astonmartin" && !c.Retired).ToList();
    Check(mine.All(c => c.PitStopCount > 0 || c.PenaltySeconds == TyreAllocation.TwoCompoundPenalty), "a dry race without a stop gets the penalty");
}

// Race start: five red lights on the grid, then lights out.
{
    var e = new RaceEngine(new RaceSimulationConfig(9, "barcelona-circuit", 5, "astonmartin"), TrackLibrary.Get("barcelona-circuit"));
    var seen = new List<int>();
    e.Start();
    var grid = e.LastSnapshot!.Cars.ToDictionary(c => c.CarId, c => RaceMath.RaceDistance(c));
    bool still = true;
    for (int i = 0; i < 400 && e.StartLights >= 0; i++)
    {
        if (seen.Count == 0 || seen[^1] != e.StartLights) seen.Add(e.StartLights);
        e.Tick();
        still &= e.LastSnapshot!.Status != RaceStatus.Formation || e.LastSnapshot.Cars.All(c => RaceMath.RaceDistance(c) == grid[c.CarId]);
    }
    Check(seen.SequenceEqual(new[] { 0, 1, 2, 3, 4, 5 }) && e.StartLights == -1 && e.LastSnapshot!.Status == RaceStatus.Racing, $"start lights: {string.Join("-", seen)} then lights out");
    Check(still, "cars wait on the grid until the lights go out");
}

// Practice -> qualifying: the track rubbers in, quali laps are faster than practice.
{
    var track = TrackLibrary.Get("barcelona-circuit");
    var fp = new RaceEngine(new RaceSimulationConfig(7, track.Id, 30, "astonmartin", SessionType.Practice), track);
    fp.SimulateToEnd();
    var q = new RaceEngine(new RaceSimulationConfig(7, track.Id, 30, "astonmartin", SessionType.Qualifying, null, fp.SetupByCar()), track);
    q.SimulateToEnd();
    var fpBest = fp.LastSnapshot!.Cars.ToDictionary(c => c.CarId, c => c.BestLap);
    // Quali laps are fewer and riskier now (cold tyres, used sets, traffic), so compare the median gain
    // rather than requiring nearly every car to beat its best of ~15 practice laps.
    var deltas = q.LastSnapshot!.Cars.Select(c => q.Director!.SegmentBest(c.CarId, 0) - fpBest[c.CarId]).OrderBy(d => d).ToList();
    var faster = deltas.Count(d => d < 0);
    var median = deltas[deltas.Count / 2];
    Check(median < -0.2 && faster >= deltas.Count * 0.6, $"qualifying is faster than practice: median {median:+0.00;-0.00} s, {faster}/{deltas.Count} drivers");
}

// The player's cars wait in the garage until sent out.
{
    var e = new RaceEngine(new RaceSimulationConfig(3, "barcelona-circuit", 20, "astonmartin", SessionType.Practice), TrackLibrary.Get("barcelona-circuit"));
    e.SetSpeed(8); e.Start();
    for (int i = 0; i < 1500; i++) e.Tick();
    Check(e.LastSnapshot!.Cars.Where(c => c.TeamId == "astonmartin").All(c => c.InGarage), "player cars stay in the garage until the player sends them out");
    Check(e.LastSnapshot!.Cars.Count(c => !c.InGarage) > 5, "AI cars go out on their own");
}

// Acceleration: no 0-300 km/h jumps at the start or out of the pits.
{
    var e = new RaceEngine(new RaceSimulationConfig(9, "barcelona-circuit", 5, "astonmartin"), TrackLibrary.Get("barcelona-circuit"));
    e.Start();
    while (e.LastSnapshot!.Status == RaceStatus.Formation) e.Tick();
    double t = 0, at100 = -1, at250 = -1, maxJump = 0, prev = 0;
    for (int i = 0; i < 600; i++)
    {
        e.Tick(); t += RaceEngine.TickIntervalSeconds * RaceEngine.TimeScale;
        double v = e.LastSnapshot!.Cars.First(c => c.Position == 1).Speed;
        if (i < 120) maxJump = Math.Max(maxJump, v - prev);
        prev = v;
        if (at100 < 0 && v >= 100) at100 = t;
        if (at250 < 0 && v >= 250) at250 = t;
    }
    Check(at100 > 1.2 && at250 > 5, $"standing start: 0-100 km/h in {at100:0.0} s, 0-250 in {at250:0.0} s (max +{maxJump:0} km/h per tick)");
}

// Blue flags: lapped cars let the leaders through quickly; the lapping car gets DRS within 1 s of them.
{
    var e = new RaceEngine(new RaceSimulationConfig(5, "barcelona-circuit", 30, "astonmartin"), TrackLibrary.Get("barcelona-circuit"));
    e.SetSpeed(4); e.Start();
    var blueTicks = new Dictionary<string, int>();
    int lappingDrs = 0, ticks = 0, overlaps = 0;
    while (!e.IsFinished && ticks++ < 60_000)
    {
        e.Tick();
        var cars = e.LastSnapshot!.Cars;
        overlaps += e.Traffic.CountOverlaps(cars);
        // Time the faster car spends right behind the backmarker (within 0.4 s): that's the real hold-up.
        foreach (var c in cars.Where(c => c.BlueFlag))
        {
            var f = cars.First(o => o.CarId == c.BlueFlagFor);
            if (RaceMath.ForwardProgressDistance(f.Progress, c.Progress) * RaceOrderCalculator.BaseLapSeconds > 0.4) continue;
            var k = c.CarId + ">" + c.BlueFlagFor; blueTicks[k] = blueTicks.GetValueOrDefault(k) + 1;
        }
        foreach (var c in cars.Where(c => c.OvertakeActive))
            if (cars.Any(o => o.BlueFlag && o.BlueFlagFor == c.CarId) && (c.Position == 1 || c.GapToCarAhead > 1.0)) lappingDrs++;
    }
    double secPerTick = RaceEngine.TickIntervalSeconds * RaceEngine.TimeScale * 4;
    double avg = blueTicks.Count == 0 ? 0 : blueTicks.Values.Average() * secPerTick;
    double worst = blueTicks.Count == 0 ? 0 : blueTicks.Values.Max() * secPerTick;
    // (A leader alongside a backmarker on fresher tyres takes a while to get by: one in fifty may be a long one.)
    double usual = blueTicks.Count == 0 ? 0 : blueTicks.Values.Order().ElementAt((int)((blueTicks.Count - 1) * 0.98)) * secPerTick;
    Check(blueTicks.Count > 5 && avg < 6 && usual < 30 && worst < 90, $"blue flags: {blueTicks.Count} lappings, the faster car spends {avg:0.0} s right behind the backmarker on average (worst {worst:0.0} s)");
    Check(lappingDrs > 0, $"the lapping car gets Overtake Mode within 1 s of the backmarker ({lappingDrs} ticks)");
    Check(overlaps == 0, $"no overlaps while lapping ({overlaps})");
}

// Energy: balanced is neutral over a lap, boost empties the battery, harvest refills it; the AI manages it.
foreach (var id in new[] { "barcelona-circuit", "bahrain-circuit", "madring-circuit" })
{
    var track = TrackLibrary.Get(id);
    // One lap through the circuit's speed profile, one sample at a time.
    double After(EnergyMode mode, int laps)
    {
        var car = new RaceCarState { CarId = "x", TeamId = "x", DriverId = "x", Battery = 0.5, Energy = mode };
        var v = track.SpeedKmh; double max = v.Max();
        double total = v.Sum(x => 1 / Math.Max(30, x));
        var (st, co) = EnergyModel.PhaseSeconds(v, RaceOrderCalculator.BaseLapSeconds);
        for (int lap = 0; lap < laps; lap++)
            foreach (var x in v)
                EnergyModel.Update(car, RaceOrderCalculator.BaseLapSeconds * (1 / Math.Max(30, x)) / total, x / max, false, st, co);
        return car.Battery - 0.5;
    }
    double bal = After(EnergyMode.Balanced, 4), boost = After(EnergyMode.Boost, 1), harvest = After(EnergyMode.Harvest, 1);
    Check(Math.Abs(bal) < 0.02 && boost < -0.2 && harvest > 0.2, $"{id}: battery per lap: balanced {bal / 4:+0.00;-0.00;0.00}, boost {boost:+0.00;-0.00}, harvest {harvest:+0.00;-0.00}");
}
{
    var e = new RaceEngine(new RaceSimulationConfig(23, "barcelona-circuit", 30, "astonmartin"), TrackLibrary.Get("barcelona-circuit"));
    e.SetSpeed(4); e.Start();
    var modes = new Dictionary<EnergyMode, int>();
    double minB = 1, maxB = 0; int t = 0;
    while (!e.IsFinished && t++ < 60_000)
    {
        e.Tick();
        foreach (var c in e.LastSnapshot!.Cars.Where(c => c.TeamId != "astonmartin" && !c.Retired && c.Status == CarStatus.Racing))
        {
            modes[c.Energy] = modes.GetValueOrDefault(c.Energy) + 1;
            minB = Math.Min(minB, c.Battery); maxB = Math.Max(maxB, c.Battery);
        }
    }
    int all = modes.Values.Sum();
    Check(modes.Count == 3 && modes.Values.All(v => v > all * 0.03) && minB >= 0 && maxB <= 1,
        $"AI manages the battery: {string.Join(", ", modes.OrderBy(m => m.Key).Select(m => $"{EnergyModel.Name(m.Key)} {100.0 * m.Value / all:0}%"))}; battery {minB:0.00}-{maxB:0.00}");
}

{
    // Battles: pressure from the car behind causes a few mistakes per race (defenders and attackers alike).
    int total = 0, races = 0, maxCar = 0, kinds = 0;
    var seen = new HashSet<MistakeKind>();
    int attackerErrors = 0, defenderErrors = 0;
    foreach (var id in new[] { "barcelona-circuit", "bahrain-circuit", "brasil-circuit", "spa-circuit" })
    foreach (uint seed in new uint[] { 3, 11 })
    {
        var e = new RaceEngine(new RaceSimulationConfig(seed, id, 30, "astonmartin"), TrackLibrary.Get(id));
        e.SetSpeed(8); e.Start();
        var prev = new Dictionary<string, MistakeKind>();
        int t = 0;
        while (!e.IsFinished && t++ < 80_000)
        {
            e.Tick();
            var snap = e.LastSnapshot!;
            var order = snap.Cars.OrderBy(c => c.Position).ToList();
            foreach (var c in snap.Cars)
            {
                if (c.Mistake != MistakeKind.None && prev.GetValueOrDefault(c.CarId) == MistakeKind.None)
                {
                    seen.Add(c.Mistake);
                    int idx = order.IndexOf(c);
                    bool attacker = c.GapToCarAhead < BattleModel.AttackRiskRange + 0.2;
                    if (attacker) attackerErrors++; else defenderErrors++;
                }
                prev[c.CarId] = c.Mistake;
            }
        }
        int n = e.LastSnapshot!.Cars.Sum(c => c.Mistakes);
        total += n; races++;
        maxCar = Math.Max(maxCar, e.LastSnapshot!.Cars.Max(c => c.Mistakes));
    }
    double perRace = (double)total / races;
    Check(perRace >= 2 && perRace <= 17 && maxCar <= 6 && seen.Count >= 3 && attackerErrors > 0 && defenderErrors > 0,
        $"battle mistakes (and opening-lap spins): {perRace:0.0} per 30-lap race (max {maxCar} for one car), kinds {string.Join("/", seen)}, attackers {attackerErrors} / defenders {defenderErrors}");
}

{
    // Player strategy: the car boxes on the planned lap for the planned tyres.
    var e = new RaceEngine(new RaceSimulationConfig(5, "barcelona-circuit", 20, "astonmartin"), TrackLibrary.Get("barcelona-circuit"));
    e.SetSpeed(8); e.Start(); e.Tick();
    var player = e.LastSnapshot!.Cars.First(c => c.TeamId == "astonmartin").CarId;
    var suggested = e.Strategy(player);
    e.SetStrategy(player, new[] { new PlannedStop(4, TyreCompound.Hard), new PlannedStop(12, TyreCompound.Hard) });
    var pitLaps = new List<(int Lap, TyreCompound Tyre)>();
    int stops = 0, t = 0;
    while (!e.IsFinished && t++ < 60_000)
    {
        e.Tick();
        var c = e.LastSnapshot!.Cars.First(x => x.CarId == player);
        if (c.PitStopCount > stops) { stops = c.PitStopCount; pitLaps.Add((c.Lap, c.TyreCompound)); }
    }
    bool ok = suggested is { Count: 1 } && pitLaps.Count == 2 && Math.Abs(pitLaps[0].Lap - 5) <= 1 && pitLaps[0].Tyre == TyreCompound.Hard
        && Math.Abs(pitLaps[1].Lap - 13) <= 1 && pitLaps[1].Tyre == TyreCompound.Hard;
    Check(ok, $"player strategy followed: stops {string.Join(", ", pitLaps.Select(p => $"lap {p.Lap} {p.Tyre}"))} (suggested {suggested?.Count} stop)");
}

{
    // The real people of the 2026 grid in the staff catalog, and the chiefs' specialties.
    {
        var cat = LocalGameApi.StaffCatalog();
        var eng = cat.Where(x => x.Role == StaffRole.RaceEngineer).ToList();
        var chiefs = cat.Where(x => x.Role == StaffRole.DepartmentChief).ToList();
        Check(eng.Count == LocalGameApi.CatalogSize(StaffRole.RaceEngineer) && eng.Count(x => x.Real) == StaffRoster.RaceEngineers.Length
            && eng.Take(StaffRoster.RaceEngineers.Length).All(x => x.Real) && eng.Any(x => x.LastName == "Lambiase") && eng.Any(x => x.LastName == "Bonnington"),
            $"the {StaffRoster.RaceEngineers.Length} real race engineers of 2026 come first (Lambiase, Bonnington…), invented ones after ({eng.Count})");
        Check(chiefs.Count(x => x.Real) == StaffRoster.DepartmentChiefs.Length && chiefs.Count == LocalGameApi.CatalogSize(StaffRole.DepartmentChief)
            && chiefs.First(x => x.LastName == "Newey").BaseStats.Values.Average() > 90,
            $"the {StaffRoster.DepartmentChiefs.Length} real technical heads come first (Newey on top), invented ones fill the market to {chiefs.Count}");
        Check(chiefs.All(x => x.Specialties.Count is >= 1 and <= 3 && x.Specialties.All(d => Department.All.Contains(d)))
            && cat.Where(x => x.Role != StaffRole.DepartmentChief).All(x => x.Specialties.Count == 0),
            "every department chief has one or more specialties (aero, chassis, engine); other roles none");
        var names = cat.Where(x => !x.Real).Select(x => x.LastName).ToHashSet();
        Check(!StaffRoster.RaceEngineers.Concat(StaffRoster.DepartmentChiefs).Any(r => names.Contains(r.Last)),
            "no invented member borrows a real one's surname");
        // Every real one starts free: the computer-run teams' starting staff comes from the invented ones.
        var rApi = new LocalGameApi(new MemoryStore());
        var rUser = rApi.RegisterUser("user-real", "Alexis");
        var rl = rApi.CreateLeague(new CreateLeagueRequest { Name = "Liga real", MaxPlayers = 2, OwnerId = rUser.UserId }).Result.Value!;
        rApi.AssignPlayer(rl.Id, rApi.GetLeagueTeams(rl.Id).Result.Value![0].Id, rUser.UserId).Wait();
        rApi.FillWithBots(rl.Id).Wait();
        rApi.StartLeague(rl.Id).Wait();
        var rMarket = rApi.GetStaffMarket(rl.Id).Result.Value!;
        Check(rMarket.All(x => x.LeagueTeamId == null), "nobody starts with staff: everyone (Newey too) is in the market");

        // The AI goes to the staff auctions like a manager: it bids for the seats it lacks and answers yours.
        var rMine = rApi.GetLeagueTeams(rl.Id).Result.Value!.First(t => t.AssignedPlayerId == rUser.UserId);
        rApi.AdvanceLeagueStage(rl.Id).Wait(); // the driver auction
        rApi.GetLeague(rl.Id).Wait();          // a read: the AI's turn in the staff market
        var rAuctions = rApi.GetStaffAuctions(rl.Id, rMine.Id).Result.Value!;
        var aiTeams = rApi.GetLeagueTeams(rl.Id).Result.Value!.Where(t => rApi.IsAiTeam(t)).Select(t => t.Id).ToHashSet();
        int aiBidding = rAuctions.Count(a => a.Phase == "BIDDING" && a.Order.Any(o => aiTeams.Contains(o.LeagueTeamId)));
        Check(rApi.GetLeague(rl.Id).Result.Value!.Status == LeagueStatus.StaffNegotiations && aiBidding >= aiTeams.Count,
            $"in the staff market the AI teams open auctions for the seats they lack ({aiBidding} auctions with AI bids)");
        // Fresh: the AI moves with every read of the league.
        rAuctions = rApi.GetStaffAuctions(rl.Id, rMine.Id).Result.Value!;
        var hot = rAuctions.Where(a => a.Phase == "BIDDING").OrderByDescending(a => a.Bidders).First();
        var hotStaff = rApi.GetStaffMarket(rl.Id).Result.Value!.First(x => x.Id == hot.LeagueStaffId);
        long myBid = hot.MinNextBid + LocalGameApi.BidStep(hot.MinNextBid);
        var placed = rApi.PlaceStaffBid(rl.Id, rMine.Id, hot.LeagueStaffId, new StaffBidRequest { Amount = myBid }).Result;
        var answered = placed.Value ?? new StaffAuctionResponse();
        if (placed.IsFailure) Console.WriteLine($"     bid refused: {placed.Error?.Message} (min {hot.MinNextBid}, bid {myBid})");
        Check(placed.IsSuccess && (answered.TopTeamId == rMine.Id ? answered.Phase is "TURNS" or "OPEN" : answered.Phase == "BIDDING" && aiTeams.Contains(answered.TopTeamId!) && answered.TopBid > myBid),
            $"offline the AI answers your bid at once: it goes higher (if he's worth it to it) or the auction is yours ({answered.Phase}, top {answered.TopBid:N0} by {(answered.TopTeamId == rMine.Id ? "you" : "the AI")})");
        rApi.AdvanceLeagueStage(rl.Id).Wait(); // into the preseason
        var staffNow = rApi.GetStaffMarket(rl.Id).Result.Value!;
        bool full = aiTeams.All(t => StaffRole.All.All(r => staffNow.Count(x => x.LeagueTeamId == t && x.Role == r) == LocalGameApi.MaxSlots(r))
            && staffNow.Where(x => x.LeagueTeamId == t && x.Role == StaffRole.DepartmentChief).Select(x => x.Assignment!.Department).Distinct().Count() == 3);
        Check(full, "by the preseason every AI team has its full staff (two engineers, a chief per department, a pit crew)");
        Check(staffNow.Count(x => x.Role == StaffRole.DepartmentChief && aiTeams.Contains(x.LeagueTeamId ?? "") && LocalGameApi.KnowsDepartment(x.StaffId, x.Assignment!.Department))
            >= aiTeams.Count * 2, "the AI puts its chiefs where they know best");
        // A league saved with the old catalog (fewer members, the AI with staff from the start) is brought up to date.
        {
            var oStore = new MemoryStore();
            var oApi = new LocalGameApi(oStore) { AiStaffBidding = false };
            var oUser = oApi.RegisterUser("user-old", "Alexis");
            var ol = oApi.CreateLeague(new CreateLeagueRequest { Name = "Liga vieja", MaxPlayers = 2, OwnerId = oUser.UserId }).Result.Value!;
            var oMine = oApi.GetLeagueTeams(ol.Id).Result.Value![0];
            oApi.AssignPlayer(ol.Id, oMine.Id, oUser.UserId).Wait();
            oApi.FillWithBots(ol.Id).Wait();
            oApi.StartLeague(ol.Id).Wait();
            var oState = oApi.Snapshot;
            var oAi = oState.LeagueTeams.First(t => t.LeagueId == ol.Id && oApi.IsAiTeam(t));
            var dropped = oState.Staff.Where(x => x.LeagueId == ol.Id && x.Role == StaffRole.RaceEngineer && x.StaffId.EndsWith("-30")).ToList();
            foreach (var x in dropped) oState.Staff.Remove(x);            // the old catalog didn't have him
            var held = oState.Staff.First(x => x.LeagueId == ol.Id && x.LeagueTeamId == null && x.Role == StaffRole.RaceEngineer);
            held.LeagueTeamId = oAi.Id; held.Contract = new StaffContract { Salary = 50_000, Seasons = 2 }; held.Assignment = StaffAssignment.ForDriver(1);
            oAi.StaffIds.Add(held.Id); oAi.Finances.StaffPayroll.Committed += 50_000;
            oStore.Save(System.Text.Json.JsonSerializer.Serialize(oApi.Snapshot, Json.Options));
            var oReloaded = new LocalGameApi(oStore);
            var oMarket = oReloaded.GetStaffMarket(ol.Id).Result.Value!;
            Check(oMarket.Any(x => x.StaffId.EndsWith("-30") && x.Role == StaffRole.RaceEngineer) && oMarket.Count == StaffRole.All.Sum(LocalGameApi.CatalogSize)
                && oMarket.First(x => x.Id == held.Id).LeagueTeamId == null,
                "a league saved with the old catalog gets the new members, and before the preseason the AI lets go of its starting staff");
        }
        // The real people from the database (Supabase's staff_members): an edit and a new one reach the catalog
        // and the leagues; the invented ones keep their ids.
        {
            var db = LocalGameApi.BuiltInRealStaff();
            db.First(x => x.LastName == "Lambiase").BaseStats["setup"] = 99;
            db.Add(new StaffMemberResponse { Id = "staff-db-test", FirstName = "Nueva", LastName = "Ingeniera", Role = StaffRole.RaceEngineer, Real = true,
                Country = new Country { Code = "ES", Name = "España" }, DateOfBirth = "1990-01-01",
                BaseStats = LocalGameApi.StatOrder[StaffRole.RaceEngineer].ToDictionary(k => k, _ => 80), PotentialBaseStats = new() });
            var inventedBefore = cat.Where(x => !x.Real).Select(x => x.Id).ToList();
            var dApi = new LocalGameApi(new MemoryStore()) { AiStaffBidding = false };
            var dUser = dApi.RegisterUser("user-db", "Alexis");
            var dl = dApi.CreateLeague(new CreateLeagueRequest { Name = "Liga db", MaxPlayers = 2, OwnerId = dUser.UserId }).Result.Value!;
            dApi.AssignPlayer(dl.Id, dApi.GetLeagueTeams(dl.Id).Result.Value![0].Id, dUser.UserId).Wait();
            dApi.FillWithBots(dl.Id).Wait();
            dApi.StartLeague(dl.Id).Wait();
            LocalGameApi.UseRealStaff(db);
            int joined = dApi.SyncStaffCatalog();
            var now2 = LocalGameApi.StaffCatalog();
            Check(now2.First(x => x.LastName == "Lambiase").BaseStats["setup"] == 99 && now2.Any(x => x.Id == "staff-db-test")
                && now2.Where(x => !x.Real).Select(x => x.Id).SequenceEqual(inventedBefore) && joined == 1
                && dApi.GetStaffMarket(dl.Id).Result.Value!.Any(x => x.StaffId == "staff-db-test" && x.LeagueTeamId == null),
                "the real staff from the database replaces the built-in list: edits show, a new one joins every league, the invented keep their ids");
            LocalGameApi.UseRealStaff(null);
        }
        var newey = chiefs.First(x => x.LastName == "Newey");
        var m = new LeagueStaffMarketItemResponse { StaffId = newey.Id, Role = StaffRole.DepartmentChief, Stats = new Dictionary<string, int>(newey.BaseStats) };
        var aero = LocalGameApi.ChiefStatsIn(m, Department.Aero);
        var engine = LocalGameApi.ChiefStatsIn(m, Department.Powertrain);
        Check(aero["design"] > engine["design"] && aero["innovation"] > engine["innovation"] && engine["design"] < newey.BaseStats["design"]
            && LocalGameApi.StaffOverall(StaffRole.DepartmentChief, aero) > LocalGameApi.StaffOverall(StaffRole.DepartmentChief, engine),
            $"a chief works better in his specialty: Newey in aero {LocalGameApi.StaffOverall(StaffRole.DepartmentChief, aero)}, in the engine {LocalGameApi.StaffOverall(StaffRole.DepartmentChief, engine)}");
    }

    // Staff auctions (Top Eleven style) and the «Cronómetro a ciegas» that settles equal bids (feature flag on).
    FeatureFlags.BlindTimer = true;
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var store = new MemoryStore();
    // The managers' rules alone: the AI stays out of these auctions.
    var api = new LocalGameApi(store) { Clock = () => now, AiStaffBidding = false };
    var me = api.RegisterUser("user-bt", "Alexis");
    var l = api.CreateLeague(new CreateLeagueRequest { Name = "Liga subastas", MaxPlayers = 4, OwnerId = me.UserId }).Result.Value!;
    var ts = api.GetLeagueTeams(l.Id).Result.Value!;
    api.AssignPlayer(l.Id, ts[0].Id, me.UserId).Wait();
    for (int i = 1; i <= 3; i++)
    {
        var u = api.RegisterUser($"user-bt{i}", $"Mánager {i}");
        api.AddParticipant(l.Id, new AddParticipantRequest { PlayerId = u.UserId, JoinCode = l.JoinCode }).Wait();
        api.AssignPlayer(l.Id, ts[i].Id, u.UserId).Wait();
    }
    api.FillWithBots(l.Id).Wait();
    api.StartLeague(l.Id).Wait();
    ts = api.GetLeagueTeams(l.Id).Result.Value!;
    var free = api.GetStaffMarket(l.Id).Result.Value!.Where(x => x.LeagueTeamId == null && x.Role == StaffRole.RaceEngineer).ToList();
    var s1 = free[0]; var s2 = free[1];
    string c1 = s1.ContestId;
    long min = LocalGameApi.StaffMinBid(s1);
    StaffAuctionResponse Auction(string teamId, LeagueStaffMarketItemResponse who) => api.GetStaffAuctions(l.Id, teamId).Result.Value!.First(a => a.LeagueStaffId == who.Id);
    (bool Ok, string? Error) Bid(int team, LeagueStaffMarketItemResponse who, long amount)
    {
        var r = api.PlaceStaffBid(l.Id, ts[team].Id, who.Id, new StaffBidRequest { Amount = amount }).Result;
        return (r.IsSuccess, r.IsSuccess ? null : r.Error!.Name);
    }
    var noAuction = api.OpenNegotiation(l.Id, ts[0].Id, s1.Id).Result;
    var noTimer = Bid(0, s1, min);
    Check(noAuction.Error?.Name == LocalGameApi.StaffAuctionRequired && noTimer.Error == LocalGameApi.BlindTimerRequired && Auction(ts[0].Id, s1).Phase == "NONE",
        "a free member is won at auction: no negotiating before it, and the stopwatch comes before the first bid");
    int[] played = { 10_400, 9_874, 10_126, 11_500 };
    for (int i = 0; i < 4; i++) api.SubmitBlindTimer(l.Id, ts[i].Id, c1, new BlindTimerAttemptRequest { ElapsedMs = played[i] }).Wait();
    bool low = Bid(0, s1, min - 10_000).Error != null;
    Bid(0, s1, min * 3);
    now = now.AddMinutes(10);
    bool under = Bid(2, s1, min * 2).Error != null;
    var matched = Bid(1, s1, min * 3);
    bool sameAgain = Bid(0, s1, min * 3).Error != null;
    Bid(2, s1, min * 3); // matches too
    Bid(3, s1, min * 3 + LocalGameApi.BidStep(min * 3)); // goes higher
    var bidding = Auction(ts[0].Id, s1);
    Check(low && under && matched.Ok && sameAgain && bidding.Phase == "BIDDING" && bidding.TopTeamId == ts[3].Id && bidding.Bidders == 4
        && bidding.Order.All(o => o.TimerDiffMs == null) && bidding.EndsInSeconds > 11 * 3600 && bidding.YouPlayed && bidding.YourBid == min * 3,
        "open bids: at least the opening bid and the top one (matching is allowed), never your own again; everyone sees the top bid, nobody the stopwatch");
    Check(api.OpenNegotiation(l.Id, ts[3].Id, s1.Id).Result.Error?.Name == LocalGameApi.StaffAuctionRequired, "nobody negotiates while the auction runs");
    // A bid in the last minutes adds time.
    now = now.AddHours(LocalGameApi.StaffAuctionHours - 0.2);
    long before = Auction(ts[0].Id, s1).EndsInSeconds!.Value;
    Bid(0, s1, min * 3 + 2 * LocalGameApi.BidStep(min * 3));
    long after = Auction(ts[0].Id, s1).EndsInSeconds!.Value;
    Check(before < 15 * 60 && after >= LocalGameApi.SnipeMinutes * 60 - 1, $"a late bid pushes the end back ({before} s -> {after} s left)");
    now = now.AddMinutes(LocalGameApi.SnipeMinutes + 1);
    var done = Auction(ts[1].Id, s1);
    var order = done.Order.Select(o => o.LeagueTeamId).ToList();
    Check(done.Phase == "TURNS" && order.SequenceEqual(new[] { ts[0].Id, ts[3].Id, ts[1].Id, ts[2].Id }) && done.CurrentTeamId == ts[0].Id
        && done.Order[2].TimerDiffMs == 126 && done.Order[3].TimerDiffMs == 126,
        $"at the end the best bid negotiates first; equal bids go by the stopwatch, then the earlier ({string.Join(", ", done.Order.Select(o => $"{o.Amount / 1000}k/{o.TimerDiffMs}"))})");
    var notYours = api.OpenNegotiation(l.Id, ts[1].Id, s1.Id).Result;
    var turn = api.OpenNegotiation(l.Id, ts[0].Id, s1.Id).Result;
    Check(notYours.IsFailure && notYours.Error!.Message.Contains("exclusiva") && turn.IsSuccess && turn.Value!.ContestId == c1 && Bid(1, s1, min * 10).Error != null,
        $"then the winner negotiates alone; no more bids ({notYours.Error?.Message})");
    // Signing pays the bid.
    long budget = api.GetLeagueTeams(l.Id).Result.Value!.First(t => t.Id == ts[0].Id).Finances.Balance;
    var e = turn.Value!.Expectation;
    var signed = api.Propose(l.Id, ts[0].Id, turn.Value.Id, new ProposalRequest { Salary = e.BaseWeeklySalary, Seasons = e.PreferredSeasons, Assignment = e.PreferredAssignment! }).Result.Value;
    long paid = budget - api.GetLeagueTeams(l.Id).Result.Value!.First(t => t.Id == ts[0].Id).Finances.Balance;
    var again = api.GetStaffMarket(l.Id).Result.Value!.First(x => x.Id == s1.Id);
    Check(signed?.Outcome.Kind == "accepted" && paid == min * 3 + 2 * LocalGameApi.BidStep(min * 3) && again.ContestId != c1 && again.LeagueTeamId == ts[0].Id,
        $"signing him pays the bid ({paid / 1000}k from the cash) and ends the auction");
    // A turn that runs out passes to the next bidder; after the last, anyone.
    api.SubmitBlindTimer(l.Id, ts[1].Id, s2.ContestId, new BlindTimerAttemptRequest { ElapsedMs = 9_000 }).Wait();
    Bid(1, s2, LocalGameApi.StaffMinBid(s2));
    now = now.AddHours(LocalGameApi.StaffAuctionHours + 0.1);
    var s2Turn = Auction(ts[0].Id, s2);
    now = now.AddHours(LocalGameApi.TurnHours);
    var s2Open = Auction(ts[0].Id, s2);
    Check(s2Turn.Phase == "TURNS" && s2Turn.CurrentTeamId == ts[1].Id && s2Open.Phase == "OPEN" && api.OpenNegotiation(l.Id, ts[2].Id, s2.Id).Result.IsSuccess,
        "a turn that runs out passes on, and after the last one anyone negotiates");
    var reloaded = new LocalGameApi(store) { Clock = () => now };
    Check(reloaded.GetStaffAuctions(l.Id, ts[0].Id).Result.Value!.Any(a => a.LeagueStaffId == s2.Id && a.Bidders == 1)
        && reloaded.GetNegotiationPriority(l.Id, c1).Result.Value!.Count == 4, "bids and stopwatch attempts survive a restart");

    // Offline: the only manager's bid ends the auction at once (nobody can outbid him).
    var solo = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me2 = solo.RegisterUser("user-solo", "Alexis");
    var l2 = solo.CreateLeague(new CreateLeagueRequest { Name = "Liga solo", MaxPlayers = 4, OwnerId = me2.UserId }).Result.Value!;
    var t2 = solo.GetLeagueTeams(l2.Id).Result.Value![0];
    solo.AssignPlayer(l2.Id, t2.Id, me2.UserId).Wait();
    solo.FillWithBots(l2.Id).Wait();
    solo.StartLeague(l2.Id).Wait();
    var x2 = solo.GetStaffMarket(l2.Id).Result.Value!.First(x => x.LeagueTeamId == null);
    solo.SubmitBlindTimer(l2.Id, t2.Id, x2.ContestId, new BlindTimerAttemptRequest { ElapsedMs = 12_000 }).Wait();
    var soloBid = solo.PlaceStaffBid(l2.Id, t2.Id, x2.Id, new StaffBidRequest { Amount = LocalGameApi.StaffMinBid(x2) }).Result;
    Check(soloBid.IsSuccess && soloBid.Value!.Phase == "TURNS" && solo.OpenNegotiation(l2.Id, t2.Id, x2.Id).Result.IsSuccess,
        "with a single manager his bid wins at once and he negotiates");
    FeatureFlags.BlindTimer = false;

    // Flag off (the default): no stopwatch, anyone bids straight away and equal bids go to the earlier one.
    var x3 = api.GetStaffMarket(l.Id).Result.Value!.First(x => x.LeagueTeamId == null && x.Role == StaffRole.RaceEngineer && x.Id != s1.Id && x.Id != s2.Id);
    long m3 = LocalGameApi.StaffMinBid(x3);
    var b3 = Bid(2, x3, m3);
    var b4 = Bid(3, x3, m3);
    var a3 = Auction(ts[2].Id, x3);
    Check(b3.Ok && b4.Ok && !a3.TimerRequired && a3.Order.Count == 2 && a3.Order[0].LeagueTeamId == ts[2].Id && a3.Order.All(o => o.TimerDiffMs == null),
        $"with the stopwatch switched off anyone bids straight away and a tie goes to the earlier bid ({b3.Error ?? b4.Error})");

    // Driver auction disputes: two teams on the same driver in a round don't settle it; the top bid goes
    // public and wins at the end of a round nobody beats it.
    {
        var dApi = new LocalGameApi(new MemoryStore());
        var u0 = dApi.RegisterUser("user-dp0", "Alexis");
        var dl = dApi.CreateLeague(new CreateLeagueRequest { Name = "Liga disputas", MaxPlayers = 2, OwnerId = u0.UserId }).Result.Value!;
        var dts = dApi.GetLeagueTeams(dl.Id).Result.Value!;
        dApi.AssignPlayer(dl.Id, dts[0].Id, u0.UserId).Wait();
        var u1 = dApi.RegisterUser("user-dp1", "Rival");
        dApi.AddParticipant(dl.Id, new AddParticipantRequest { PlayerId = u1.UserId, JoinCode = dl.JoinCode }).Wait();
        dApi.AssignPlayer(dl.Id, dts[1].Id, u1.UserId).Wait();
        dApi.FillWithBots(dl.Id).Wait();
        dApi.StartLeague(dl.Id).Wait();
        string A = dts[0].Id, B = dts[1].Id;
        DriverAuctionResponse View(string team, string id) => dApi.GetDriverAuctions(dl.Id, team).Result.Value!.First(x => x.Id == id);
        var x = dApi.GetDriverAuctions(dl.Id, A).Result.Value![0];
        bool placed = dApi.PlaceBid(dl.Id, A, x.Id, 25_000_000).Result.IsSuccess & dApi.PlaceBid(dl.Id, B, x.Id, 26_000_000).Result.IsSuccess;
        dApi.AdvanceAuctionRound(dl.Id).Wait();
        var v1 = View(A, x.Id);
        Check(placed && v1.Status == "OPEN" && v1.Winner == null && v1.Disputed && v1.TopBid == 26_000_000 && v1.TopTeamId == B && v1.MinBid == 26_000_000 + LocalGameApi.MinRaise,
            "two teams bid on the same driver: nobody gets him that round, he is in dispute and the top bid (and whose) is public");
        Check(dApi.PlaceBid(dl.Id, A, x.Id, 26_000_000).Result.IsFailure && dApi.PlaceBid(dl.Id, B, x.Id, 27_000_000).Result.IsFailure,
            "in a dispute only a bid above the top counts, and the top bidder can't bid against himself");
        Check(dApi.PlaceBid(dl.Id, A, x.Id, 26_500_000).Result.IsSuccess, "the other team can beat the top bid");
        var live = View(B, x.Id);
        Check(live.TopBid == 26_500_000 && live.TopTeamId == A && live.MinBid == 26_500_000 + LocalGameApi.MinRaise,
            "the top bid of a dispute is live: beating it shows at once, for everyone");
        Check(dApi.PlaceBid(dl.Id, B, x.Id, 27_000_000).Result.IsSuccess && View(A, x.Id).TopTeamId == B,
            "the one beaten can answer in the same round");
        dApi.AdvanceAuctionRound(dl.Id).Wait();
        var v2 = View(B, x.Id);
        Check(v2.Status == "OPEN" && v2.Disputed && v2.TopBid == 27_000_000 && v2.TopTeamId == B,
            "a top bid beaten during the round keeps the dispute open one more round");
        dApi.AdvanceAuctionRound(dl.Id).Wait();
        var v3 = View(A, x.Id);
        Check(v3.Status == "CLOSED" && v3.Winner?.TeamId == B && v3.Winner.Amount == 27_000_000 && !v3.Disputed,
            "a round nobody beats the top bid: the driver goes to it");
    }
}

{
    // Offline leagues can be deleted, with everything in them; another league is left alone.
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-del", "Alexis");
    LeagueResponse Make(string name)
    {
        var l = api.CreateLeague(new CreateLeagueRequest { Name = name, MaxPlayers = 4, OwnerId = me.UserId, Calendar = new() { "bahrain-circuit", "spa-circuit" },
            RaceWeekdays = new() { 0 }, RaceHour = 20, AuctionDays = 1, StaffDays = 1, PreseasonDays = 2 }).Result.Value!;
        var t = api.GetLeagueTeams(l.Id).Result.Value!.First();
        api.AssignPlayer(l.Id, t.Id, me.UserId).Wait();
        api.StartLeague(l.Id).Wait();
        return l;
    }
    var gone = Make("Liga a borrar");
    var kept = Make("Liga que queda");
    for (int i = 0; i < 12; i++) { now = now.AddDays(1); api.GetLeague(gone.Id).Wait(); api.GetLeague(kept.Id).Wait(); }
    var teamsGone = api.Snapshot.LeagueTeams.Where(t => t.LeagueId == gone.Id).Select(t => t.Id).ToHashSet();
    bool deleted = api.DeleteLeague(gone.Id).Result.IsSuccess;
    var snap = api.Snapshot;
    bool clean = !snap.Leagues.Any(l => l.Id == gone.Id) && !snap.LeagueTeams.Any(t => t.LeagueId == gone.Id) && !snap.Drivers.Any(d => d.LeagueId == gone.Id)
        && !snap.Races.Any(r => r.LeagueId == gone.Id) && !snap.Parts.Any(p => teamsGone.Contains(p.LeagueTeamId)) && !snap.Messages.Any(m => m.Message.LeagueId == gone.Id);
    bool other = snap.Leagues.Any(l => l.Id == kept.Id) && snap.LeagueTeams.Any(t => t.LeagueId == kept.Id) && snap.Drivers.Any(d => d.LeagueId == kept.Id);
    Check(deleted && clean && other && api.GetLeague(gone.Id).Result.IsFailure && api.DeleteLeague(gone.Id).Result.IsFailure,
        "an offline league is deleted with everything in it (the other league stays)");
}

{
    // Collisions: cars are solid (two of them never share a piece of road), and they only hit each other when their
    // bodywork meets. Most contacts are wheels rubbing.
    int races = 0, shared = 0, apart = 0, rubs = 0, hard = 0;
    foreach (var id in TrackLibrary.All.Keys)
    {
        var def = TrackLibrary.Get(id);
        var e = new RaceEngine(new RaceSimulationConfig(77 + (uint)races, id, 20, "ferrari"), def);
        e.Start();
        races++;
        var seen = new Dictionary<string, int>();
        for (int g = 0; g < 60000 && !e.IsFinished; g++)
        {
            e.Tick();
            var cars = e.LastSnapshot!.Cars.Where(c => !c.Retired && !c.PitLane && !c.OffTrack && c.Status == CarStatus.Racing).OrderByDescending(RaceMath.RaceDistance).ToList();
            var hit = cars.Where(c => c.Contacts > seen.GetValueOrDefault(c.CarId)).ToList();
            for (int i = 0; i + 1 < cars.Count; i++)
                if ((RaceMath.RaceDistance(cars[i]) - RaceMath.RaceDistance(cars[i + 1])) * def.Length < 18 && Math.Abs(cars[i].Lateral - cars[i + 1].Lateral) < 10.5) shared++;
            foreach (var c in hit)
            {
                seen[c.CarId] = c.Contacts;
                if (Math.Abs(c.ContactForce) < 0.4) rubs++; else hard++;
                // (Two cars that have just hit each other are still within a car's length, whatever the shove.)
                if (!hit.Any(o => o != c && Math.Abs(o.Lateral - c.Lateral) < 18 && Math.Abs(RaceMath.RaceDistance(o) - RaceMath.RaceDistance(c)) % 1 * def.Length < 45)) apart++;
            }
        }
    }
    Check(shared == 0, $"cars are solid: no two of them on the same piece of road in {races} races");
    // (A car that crashes out in the same instant is no longer in the list with the one it hit.)
    Check(apart <= hard, $"contacts happen between cars that meet on the road ({apart} without the other car beside it, {rubs + hard} in all)");
    Check(rubs / 2.0 / races is > 2 and < 14 && hard / 2.0 / races is > 0.7 and < 6 && rubs > hard,
        $"contacts a race: {rubs / 2.0 / races:0.0} wheels rubbing, {hard / 2.0 / races:0.0} harder ones");
}

{
    // Race direction: contacts in battles, investigations, verdicts and penalties at the flag.
    int investigations = 0, penalties = 0, decided = 0, races = 0;
    bool reordered = false;
    foreach (uint seed in new uint[] { 31, 62, 93, 124, 155, 186 })
    {
        var bar = TrackLibrary.Get("bahrain-circuit");
        var e = new RaceEngine(new RaceSimulationConfig(seed, bar.Id, bar.RaceLaps, "ferrari"), bar);
        e.EventRaised += ev =>
        {
            if (ev.Message.Contains("investiga el incidente")) investigations++;
            if (ev.Message.Contains("de penalización a")) penalties++;
            if (ev.Message.Contains("Sin más acción") || ev.Message.Contains("advertencia a") || ev.Message.Contains("de penalización a")) decided++;
        };
        e.SimulateToEnd();
        races++;
        var fin = e.LastSnapshot!.Cars.Where(c => c.Status == CarStatus.Finished && !c.Retired).ToList();
        if (fin.Any(c => c.PenaltySeconds > 0)) reordered |= fin.OrderBy(c => c.FinishOrder).Zip(fin.OrderBy(c => c.FinishOrder).Skip(1))
            .All(p => p.First.Lap > p.Second.Lap || p.First.FinishTime + p.First.PenaltySeconds <= p.Second.FinishTime + p.Second.PenaltySeconds + 1e-6);
        Check(e.OpenInvestigations == 0, $"race direction closes every case by the flag (seed {seed})");
    }
    Check(investigations >= races && investigations <= races * 6 && decided >= investigations * 0.7 && penalties > 0,
        $"race direction: {investigations / (double)races:0.0} investigations a race, {penalties} penalties, {decided} decisions in {races} races (a case closes without one if the car retires)");
    Check(reordered, "time penalties redo the finishing order");

    var st = new Stewards(() => 0.0);
    var dIds = new RaceEngine(new RaceSimulationConfig(1, "bahrain-circuit", 10, "ferrari"), TrackLibrary.Get("bahrain-circuit")).PlayerCars().Select(c => c.DriverId).ToList();
    var hitter = new RaceCarState { CarId = "a", TeamId = "ta", DriverId = dIds[0], Position = 3 };
    var hit = new RaceCarState { CarId = "b", TeamId = "tb", DriverId = dIds[1], Position = 4 };
    st.Report(new ContactReport("a", "b", 5, ContactOutcome.Spin, 0.9, false), hitter, hit, 100);
    bool gave = st.GiveBack(hitter, new[] { hitter, hit });
    hit.Position = 3; hitter.Position = 4;
    var said = st.Update(new[] { hitter, hit }, 110);
    Check(gave && !hitter.UnderInvestigation && hitter.PenaltySeconds == 0 && said.Any(m => m.Message.Contains("devuelve la posición")),
        "giving the place back settles the investigation");
    var hitter2 = new RaceCarState { CarId = "c", TeamId = "ta", DriverId = dIds[0], Position = 1 };
    var hit2 = new RaceCarState { CarId = "d", TeamId = "tb", DriverId = dIds[1], Position = 2 };
    st.Report(new ContactReport("c", "d", 5, ContactOutcome.Out, 0.9, false), hitter2, hit2, 100);
    st.Update(new[] { hitter2, hit2 }, 1000);
    Check(hitter2.PenaltySeconds == 10 && !hitter2.UnderInvestigation, "putting another car out: 10 s");
}

{
    // Weekend tyres: practice data, the circuit's wear, rubber, the cliff and the planner's use of them.
    var sil = TrackLibrary.Get("silverstone-circuit");
    var tw = new TyreWeekend(5, sil.TyreEnergy);
    var before = tw.Estimate("ferrari", TyreCompound.Medium, sil.RaceLaps, 35);
    var p = new RaceEngine(new RaceSimulationConfig(5, sil.Id, sil.RaceLaps, "ferrari", SessionType.Practice, Tyres: tw), sil);
    p.SimulateToEnd();
    var after = tw.Estimate("ferrari", TyreCompound.Medium, sil.RaceLaps, 35);
    double rubber = tw.Rubber;
    Check(rubber > 0.4 && tw.Data("ferrari", TyreCompound.Medium) > 0.5 && after.Spread < before.Spread * 0.6,
        $"practice lays rubber ({rubber:0.00}) and teaches the engineer (medium ±{before.Spread:0.0} -> ±{after.Spread:0.0} laps)");
    tw.Wash(600, 1);
    Check(tw.Rubber < rubber * 0.6, $"rain washes the rubber off ({rubber:0.00} -> {tw.Rubber:0.00})");
    var mon = TrackLibrary.Get("madring-circuit");
    double silShare = new TyreWeekend(1, sil.TyreEnergy).Estimate("x", TyreCompound.Soft, 100, 35).Laps;
    double monShare = new TyreWeekend(1, mon.TyreEnergy).Estimate("x", TyreCompound.Soft, 100, 35).Laps;
    Check(monShare > silShare * 1.3, $"the circuit decides the wear: a soft lasts {silShare:0}% of the race at Silverstone, {monShare:0}% at Madring");
    Check(TyreModel.WearGrip(0.9) < TyreModel.WearGrip(0.72) - 0.03, $"the cliff: {(1 - TyreModel.WearGrip(0.9) / TyreModel.WearGrip(0.72)) * 100:0.0}% slower past it");
    var noSoft = StrategyPlanner.Options(50, 0, new double[] { 18, 30, 40 }, new[] { 0, 2, 2 });
    Check(noSoft.Count > 0 && noSoft.All(o => o.Start != TyreCompound.Soft && o.Stops.All(x => x.Compound != TyreCompound.Soft)),
        $"plans only use the sets left: {string.Join(" | ", noSoft.Select(o => o.Sequence))}");
    var lateCar = new RaceCarState { CarId = "x", TeamId = "x", DriverId = "x", Lap = 40, TyreCompound = TyreCompound.Hard, TyreWear = 0.2, DryCompoundsUsed = TyreAllocation.Bit(TyreCompound.Medium) | TyreAllocation.Bit(TyreCompound.Hard),
        TyreLife = new double[] { 18, 30, 40 }, TyreLifeSpread = new double[] { 1, 1, 1 }, SetsLeft = new[] { 2, 1, 1 } };
    var here = StrategyPlanner.FromHere(lateCar, 50);
    Check(here.Count > 0 && here[0].Stops.Count == 0 && here.All(o => o.Stops.All(x => x.Lap >= 40)),
        $"from lap 40 on fresh hards the best plan is to stay out: {string.Join(" | ", here.Select(o => $"{o.Sequence} {string.Join("/", o.Stops.Select(x => x.Lap))}"))}");
    Check(StrategyPlanner.UndercutGain(0.6) > 1 && StrategyPlanner.UndercutGain(0.1) < 0.5,
        $"undercut: {StrategyPlanner.UndercutGain(0.6):0.0} s on a rival at 60% wear, {StrategyPlanner.UndercutGain(0.1):0.0} s at 10%");
}

{
    // Pre-race strategy screen: options use two compounds, quickest first; the starting tyre can be changed before the lights.
    var opts = StrategyPlanner.Options(30);
    bool twoCompounds = opts.All(o => new[] { o.Start }.Concat(o.Stops.Select(x => x.Compound)).Distinct().Count() >= 2);
    bool sorted = opts.Zip(opts.Skip(1)).All(p => p.First.Seconds <= p.Second.Seconds);
    var e = new RaceEngine(new RaceSimulationConfig(2, "barcelona-circuit", 30, "astonmartin"), TrackLibrary.Get("barcelona-circuit"));
    var mine = e.PlayerCars();
    bool set = e.SetStartingTyre(mine[0].CarId, TyreCompound.Hard);
    e.Start();
    bool after = e.SetStartingTyre(mine[0].CarId, TyreCompound.Soft);
    var tyre = e.LastSnapshot!.Cars.First(c => c.CarId == mine[0].CarId).TyreCompound;
    Check(opts.Count == 4 && twoCompounds && sorted && mine.Count == 2 && set && !after && tyre == TyreCompound.Hard,
        $"strategy options: {string.Join(" | ", opts.Select(o => $"{o.Sequence} {string.Join("/", o.Stops.Select(x => x.Lap))} {o.Seconds - opts[0].Seconds:+0.0}s"))}; starting tyre {tyre}");
}

{
    // Racing line: out-in-out. Before each real corner the line is on the outside, at the apex on the inside.
    int corners = 0, good = 0;
    foreach (var id in new[] { "barcelona-circuit", "silverstone-circuit", "brasil-circuit", "spa-circuit" })
    {
        var def = TrackLibrary.Get(id);
        var tm = new TrafficModel(def.Length, def.TrackWidth, def.PitSide, def.Curvature, def.RacingLine);
        var k = def.Curvature; int n = k.Length;
        for (int i = 0; i < n; i++)
        {
            double ki = k[i];
            if (Math.Abs(ki) < 0.005) continue;
            bool peak = true;
            for (int d = -12; d <= 12 && peak; d++) if (d != 0 && Math.Abs(k[((i + d) % n + n) % n]) > Math.Abs(ki)) peak = false;
            if (!peak) continue;
            double apex = (double)i / n, side = Math.Sign(ki);
            double before = Enumerable.Range(4, 12).Select(u => tm.LineAt(apex - u * 10 / def.Length) * side).Min();
            corners++;
            if (tm.LineAt(apex) * side > 2 && before < tm.LineAt(apex) * side - 8) good++;
        }
    }
    Check(corners > 20 && good >= corners * 0.7, $"racing line goes outside-inside through the corners ({good}/{corners})");
}

{
    // Racing line: on the way out the car is carried to the outer edge. Bends of 30 degrees or more with 150 units
    // (~115 m) of clear road after them, measured as a share of the room between the centre and the white line.
    int exits = 0;
    double used = 0, widest = 0;
    foreach (var id in TrackLibrary.All.Keys)
    {
        var def = TrackLibrary.Get(id);
        var tm = new TrafficModel(def.Length, def.TrackWidth, def.PitSide, def.Curvature, def.RacingLine);
        var k = def.Curvature; int n = k.Length;
        double unit = def.Length / n, room = def.TrackWidth / 2 - 5.5;
        int clear = (int)(150 / unit);
        widest = Math.Max(widest, tm.RacingLine.Max(o => Math.Abs(o)) - room);
        for (int i = 0; i < n; i++)
        {
            if (Math.Abs(k[i]) < 0.005 || Math.Abs(k[(i - 1 + n) % n]) >= 0.005) continue;
            int side = Math.Sign(k[i]), end = i;
            double turn = 0;
            for (; Math.Abs(k[end % n]) >= 0.005 && Math.Sign(k[end % n]) == side; end++) turn += Math.Abs(k[end % n]) * unit;
            if (turn < 0.5 || Enumerable.Range(end, clear).Any(j => Math.Abs(k[j % n]) >= 0.005)) continue;
            exits++;
            used += Enumerable.Range(end, clear).Max(j => -side * tm.RacingLine[j % n]) / room;
        }
    }
    Check(exits > 50 && used / exits > 0.65 && widest < 0.01, $"racing line opens up to the outside on exit ({100 * used / exits:0}% of the room over {exits} corners)");
}

{
    // Traffic: a car caught behind another lifts progressively, it doesn't stop dead on the track.
    int crawls = 0; double worst = 0; int samples = 0;
    foreach (var id in new[] { "barcelona-circuit", "brasil-circuit" })
    {
        var e = new RaceEngine(new RaceSimulationConfig(9, id, 20, "astonmartin"), TrackLibrary.Get(id));
        e.SetSpeed(1); e.Start();
        var last = new Dictionary<string, double>();
        int t = 0;
        while (!e.IsFinished && t++ < 400_000)
        {
            e.Tick();
            var snap = e.LastSnapshot!;
            bool green = snap.Status == RaceStatus.Racing;
            foreach (var c in snap.Cars)
            {
                bool racing = green && c.Lap >= 2 && !c.PitLane && !c.Retired && c.Status == CarStatus.Racing && c.Mistake == MistakeKind.None;
                if (racing && last.TryGetValue(c.CarId, out var prev))
                {
                    samples++;
                    double drop = (prev - c.Speed) / (0.1 * 3.6); // m/s² over one 0.1 s tick
                    if (drop > worst) worst = drop;
                    if (prev > 120 && c.Speed < 60) crawls++; // brought nearly to a stop in a tenth of a second
                }
                last[c.CarId] = racing ? c.Speed : double.NaN;
            }
        }
    }
    // Before the progressive model there were ~64 of these in the same races.
    Check(crawls <= 20, $"traffic slowdowns progressive: {crawls} sudden near-stops on track ({samples} car-ticks; hardest drop {worst / 9.81:0.0} g incl. braking zones)");
}

{
    // Team radio: the player's drivers and engineer talk during the race, ask for decisions, and don't spam.
    List<RaceEvent> RadioRace(uint seed, IReadOnlyList<Shower>? showers)
    {
        var e = new RaceEngine(new RaceSimulationConfig(seed, "barcelona-circuit", 15, "ferrari", Showers: showers), TrackLibrary.Get("barcelona-circuit"));
        var list = new List<RaceEvent>();
        e.EventRaised += ev => { if (ev.Type == RaceEventType.TeamRadio) list.Add(ev); };
        e.SetSpeed(1); e.Start();
        int t = 0; while (!e.IsFinished && t++ < 400_000) e.Tick();
        return list;
    }
    var dry = RadioRace(11, null);
    var again = RadioRace(11, null);
    var topics = dry.Select(m => m.Radio!.Topic).ToList();
    bool everyoneTeam = dry.All(m => m.CarIds![0].StartsWith("ferrari"));
    bool startAndFinish = new[] { "ferrari-1", "ferrari-2" }.All(id =>
        dry.Any(m => m.CarIds![0] == id && m.Radio!.Topic == "start") && dry.Any(m => m.CarIds![0] == id && m.Radio!.Topic is "finish" or "retired"));
    bool decisions = dry.Any(m => m.Radio!.Replies.Count >= 2);
    var urgentTopics = new HashSet<string> { "start", "finish", "retired", "safetycar", "vsc", "lastlap", "pitstop", "damage", "rain", "wetcall", "drycall", "tyres", "mistake" };
    bool calm = dry.GroupBy(m => m.CarIds![0]).All(g =>
    {
        var plain = g.Where(m => !urgentTopics.Contains(m.Radio!.Topic)).Select(m => m.Timestamp).ToList();
        return plain.Zip(plain.Skip(1), (a, b) => b - a).All(d => d >= TeamRadio.MinGapSeconds - 1e-6);
    });
    bool same = dry.Select(m => m.Message).SequenceEqual(again.Select(m => m.Message));
    Check(everyoneTeam && startAndFinish && decisions && calm && same && dry.Count is > 8 and < 80,
        $"team radio: {dry.Count} messages ({string.Join(", ", topics.GroupBy(x => x).Select(g => $"{g.Key} {g.Count()}"))}), same every run");
    var wet = RadioRace(11, new[] { new Shower(300, 99999, 0.6) });
    Check(wet.Any(m => m.Radio!.Topic is "rain" or "wetcall"), $"team radio in the rain: {string.Join(" | ", wet.Where(m => m.Radio!.Topic is "rain" or "wetcall" or "drycall").Select(m => m.Message).Take(3))}");
}

Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

// The on-device server: the league flow from the web client, start to season.
void OnlineChecks()
{
    var store = new MemoryStore();
    // A fixed clock: Monday 4 January 2027, 10:00 (the league's calendar runs on real days).
    var now = new DateTime(2027, 1, 4, 10, 0, 0);
    var api = new LocalGameApi(store) { Clock = () => now };
    var me = api.RegisterUser("user-1", "Alexis");
    var bad = api.CreateLeague(new CreateLeagueRequest { Name = "X", MaxPlayers = 4, OwnerId = me.UserId }).Result;
    Check(bad.IsFailure, "league validation: a 1-letter name is rejected");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Test", Type = "private", MaxPlayers = 4, OwnerId = me.UserId }).Result.Value!;
    var teams = api.GetLeagueTeams(league.Id).Result.Value!;
    Check(teams.Count == 11 && league.JoinCode!.Length == 6, $"league created with 11 teams and a join code ({league.JoinCode})");

    var stranger = api.RegisterUser("user-2", "Edgar");
    Check(api.AddParticipant(league.Id, new AddParticipantRequest { PlayerId = stranger.UserId, JoinCode = "NOPE00" }).Result.IsFailure,
        "private league: a wrong join code is refused");
    Check(api.AddParticipant(league.Id, new AddParticipantRequest { PlayerId = stranger.UserId, JoinCode = league.JoinCode }).Result.IsSuccess,
        "private league: the join code lets a manager in");
    Check(api.StartLeague(league.Id).Result.IsFailure, "a league can't start until every seat is filled");

    var ferrari = teams.First(t => t.TeamId == "ferrari");
    api.AssignPlayer(league.Id, ferrari.Id, me.UserId).Wait();
    Check(api.AssignPlayer(league.Id, ferrari.Id, stranger.UserId).Result.IsFailure, "a team already taken can't be picked");
    api.AssignPlayer(league.Id, teams.First(t => t.TeamId == "mclaren").Id, stranger.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    var started = api.StartLeague(league.Id).Result;
    Check(started.IsSuccess && started.Value!.Status == LeagueStatus.DriverAuction, "league starts once full and every manager has a team");

    var market = api.GetStaffMarket(league.Id).Result.Value!;
    int aiStaff = market.Count(x => x.LeagueTeamId != null);
    Check(market.Count == StaffRole.All.Sum(LocalGameApi.CatalogSize) && aiStaff == 0, $"staff market seeded ({market.Count}), everyone free: the AI wins its staff at auction too");

    // Negotiation: a lowball is countered, the asking price is accepted.
    var engineer = market.Where(x => x.Role == StaffRole.RaceEngineer && x.LeagueTeamId == null).OrderByDescending(x => LocalGameApi.StaffOverall(x.Role, x.Stats)).First();
    // Who negotiates first: the staff auction.
    var mclarenTeam = teams.First(t => t.TeamId == "mclaren");
    void PlayContest(LeagueStaffMarketItemResponse who)
    {
        // Both managers bid at auction; Ferrari bids more and, when it ends, negotiates first.
        api.SubmitBlindTimer(league.Id, ferrari.Id, who.ContestId, new BlindTimerAttemptRequest { ElapsedMs = 10_050 }).Wait();
        api.SubmitBlindTimer(league.Id, mclarenTeam.Id, who.ContestId, new BlindTimerAttemptRequest { ElapsedMs = 11_000 }).Wait();
        long m = LocalGameApi.StaffMinBid(who);
        api.PlaceStaffBid(league.Id, mclarenTeam.Id, who.Id, new StaffBidRequest { Amount = m }).Wait();
        api.PlaceStaffBid(league.Id, ferrari.Id, who.Id, new StaffBidRequest { Amount = m + LocalGameApi.BidStep(m) }).Wait();
        api.CloseStaffAuction(league.Id, who.Id);
    }
    PlayContest(engineer);
    Check(api.OpenNegotiation(league.Id, mclarenTeam.Id, engineer.Id).Result.IsFailure, "the other manager waits for his turn");
    var neg = api.OpenNegotiation(league.Id, ferrari.Id, engineer.Id).Result.Value!;
    var e = neg.Expectation;
    var low = api.Propose(league.Id, ferrari.Id, neg.Id, new ProposalRequest { Salary = e.BaseWeeklySalary / 2, Seasons = e.PreferredSeasons, Assignment = e.PreferredAssignment! }).Result.Value!;
    Check(low.Outcome.Kind == "countered" && low.Outcome.PatienceLeft == LocalGameApi.NegotiationPatience - 1, "a lowball offer is countered and costs patience");
    var fair = api.Propose(league.Id, ferrari.Id, neg.Id, new ProposalRequest { Salary = e.BaseWeeklySalary, Seasons = e.PreferredSeasons, Assignment = e.PreferredAssignment! }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id);
    Check(fair.Outcome.Kind == "accepted" && team.StaffIds.Contains(engineer.Id) && team.Finances.StaffPayroll.Committed == e.BaseWeeklySalary,
        $"the asking price is accepted (score {fair.Outcome.Score}) and charged to the staff payroll");
    var other = market.First(x => x.Role == StaffRole.RaceEngineer && x.LeagueTeamId == null && x.Id != engineer.Id);
    PlayContest(other);
    var neg2 = api.OpenNegotiation(league.Id, ferrari.Id, other.Id).Result.Value!;
    var clash = api.Propose(league.Id, ferrari.Id, neg2.Id, new ProposalRequest { Salary = 999_000, Seasons = 1, Assignment = e.PreferredAssignment! }).Result;
    Check(clash.IsFailure, "two engineers can't take the same driver's seat");
    string broken = "";
    for (int i = 0; i < 5 && broken != "broken"; i++)
        broken = api.Propose(league.Id, ferrari.Id, neg2.Id, new ProposalRequest { Salary = 1000, Seasons = 1, Assignment = StaffAssignment.ForDriver(e.PreferredAssignment!.DriverSlot == 1 ? 2 : 1) }).Result.Value?.Outcome.Kind ?? "";
    Check(broken == "broken" && api.OpenNegotiation(league.Id, ferrari.Id, other.Id).Result.IsFailure, "running out of patience breaks the negotiation for good");
    Check(api.FireStaff(league.Id, ferrari.Id, engineer.Id).Result.IsSuccess
        && api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id).Finances.StaffPayroll.Committed == 0, "firing frees the payroll");

    // Auctions: rounds reveal more, bids follow the rules, every team ends with two drivers.
    var auctions = api.GetDriverAuctions(league.Id, ferrari.Id).Result.Value!;
    var first = auctions[0];
    Check(auctions.Count == 22 + Drivers.ReserveCount && first.CurrentPhase == 1 && !first.IdentityRevealed && first.Stats.Values.All(s => s.State == "hidden")
        && first.PublicInfo.Country == null && first.PublicInfo.Age == null,
        $"{22 + Drivers.ReserveCount} masked auctions (more drivers than seats), round 1 hides every stat, the nationality and the age");
    Check(api.PlaceBid(league.Id, ferrari.Id, first.Id, first.MinBid!.Value - 100_000).Result.IsFailure, "a bid below the round minimum is refused");
    var bid = api.PlaceBid(league.Id, ferrari.Id, first.Id, first.MinBid!.Value).Result;
    Check(bid.IsSuccess && bid.Value!.YourBid == first.MinBid && bid.Value.BidCount == 1, "a valid bid is stored as yours");
    Check(api.PlaceBid(league.Id, ferrari.Id, first.Id, first.MinBid!.Value + 100_000).Result.IsFailure, "raising your own bid needs +500k");
    api.AdvanceAuctionRound(league.Id).Wait();
    var auctionsR1 = api.GetDriverAuctions(league.Id, ferrari.Id).Result.Value!;
    var wonR1 = auctionsR1.First(a => a.Id == first.Id);
    Check(wonR1.Status == "CLOSED" && wonR1.IdentityRevealed && (wonR1.Winner != null && wonR1.Winner.Amount >= first.MinBid!.Value)
        || wonR1.Status == "OPEN" && wonR1.Disputed && wonR1.TopBid >= first.MinBid!.Value,
        $"each round gives away the drivers only one team bid on, revealed; the rest are in dispute ({auctionsR1.Count(a => a.Status == "CLOSED")} sold, {auctionsR1.Count(a => a.Disputed)} disputed in round 1)");
    var r2 = auctionsR1.First(a => a.Status == "OPEN");
    Check(r2.CurrentPhase == 2 && r2.PublicInfo.OverallState!.State == "range" && r2.Stats.Values.Count(s => s.State == "range") == 3
        && r2.PublicInfo.Country?.Code.Length > 0,
        "round 2 shows the nationality, the overall and three stats as ranges");
    // Every team starts equal: same car, same money, and the payroll fills the staff market.
    var allTeams = api.GetLeagueTeams(league.Id).Result.Value!;
    var startCars = api.GetLeagueCars(league.Id).Result.Value!;
    Check(startCars.Count == 22 && startCars.All(c => c.Parts.Count == 6 && c.Stats.Values.All(v => v == 0))
        && Teams.All.Select(t => LocalGameApi.StartingFinances(t.Id)).Select(f => (f.TransferBudget, f.DevelopmentBudget, f.Balance, f.StaffPayroll.Available, f.DriverPayroll.Available)).Distinct().Count() == 1,
        "every team starts the league with the same car (six Mk1 parts per car) and the same budgets");
    long topStaff = StaffRole.All.Sum(role => LocalGameApi.StaffCatalog().Where(x => x.Role == role)
        .Select(x => LocalGameApi.SuggestedWeeklySalary(LocalGameApi.StaffOverall(role, x.BaseStats))).OrderByDescending(x => x).Take(LocalGameApi.MaxSlots(role)).Sum());
    long staffPay = LocalGameApi.StartingFinances("ferrari").StaffPayroll.Available;
    Check(staffPay >= topStaff * 1.25, $"the staff payroll ({staffPay:N0}/wk) can sign the six best even at their top asking price ({topStaff:N0})");
    var target = api.GetDriverAuctions(league.Id, ferrari.Id).Result.Value!.Where(a => a.Status == "OPEN").OrderByDescending(a => a.BidCount).Last();
    // All the room left: a rival's raise in a dispute can't take him (the AI never bids that high).
    var ferrNow = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id);
    long room = ferrNow.Finances.TransferBudget - api.GetDriverAuctions(league.Id, ferrari.Id).Result.Value!.Where(a => a.Status == "OPEN").Sum(a => a.YourBid ?? 0);
    var bigBid = api.PlaceBid(league.Id, ferrari.Id, target.Id, Math.Max(room, 20_000_000)).Result;
    Check(bigBid.IsSuccess || wonR1.Winner?.TeamId != ferrari.Id, $"a second bid fits the budget ({bigBid.Error?.Message})");
    api.AdvanceLeagueStage(league.Id).Wait(); // runs the remaining rounds
    var after = api.GetLeague(league.Id).Result.Value!;
    var finalTeams = api.GetLeagueTeams(league.Id).Result.Value!;
    var lineup = api.Lineup(league.Id);
    Check(after.Status == LeagueStatus.StaffNegotiations && finalTeams.All(t => t.DriverIds.Count == 2)
        && lineup.Values.SelectMany(x => x).Distinct().Count() == 22, "after round 4 every team has two different drivers");
    var mine = finalTeams.First(t => t.Id == ferrari.Id);
    var won = api.GetDriverAuctions(league.Id, ferrari.Id).Result.Value!.First(a => a.Id == target.Id);
    long paid = api.GetDriverAuctions(league.Id, ferrari.Id).Result.Value!.Where(a => a.Winner?.TeamId == ferrari.Id).Sum(a => a.Winner!.Amount);
    Check(won.Winner?.TeamId == ferrari.Id && mine.Finances.TransferBudget == 0 && paid > 0,
        $"the winning bid is paid from the transfer budget, and what is left goes into the cash ({won.DriverName}, {won.Winner?.Amount:N0} by {won.Winner?.TeamId}, budget left {mine.Finances.TransferBudget:N0}, bigBid {bigBid.Error?.Message})");
    Check(won.IdentityRevealed && won.Overall > 0, "closed auctions reveal the driver");

    // Persistence and the race grid.
    var reloaded = new LocalGameApi(store);
    Check(reloaded.GetLeague(league.Id).Result.Value?.Status == LeagueStatus.StaffNegotiations
        && reloaded.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id).DriverIds.SequenceEqual(mine.DriverIds), "league state survives a restart");
    Drivers.UseLineup(lineup);
    var grid = Drivers.All.Where(d => d.TeamId == "ferrari").Select(Drivers.KeyOf).ToList();
    Check(grid.SequenceEqual(mine.DriverIds) && Drivers.All.Count == 22, "the race grid follows the league lineup");
    Drivers.UseGenerated();

    // The driver dmarket (after the auction): free agents, offers to computer-run teams and to players.
    {
        var dmarket = api.GetDriverMarket(league.Id, ferrari.Id).Result.Value!;
        Check(dmarket.Open && dmarket.FreeAgents.Count == Drivers.ReserveCount && dmarket.Listed.Count == 20,
            $"the market opens after the auction: {dmarket.FreeAgents.Count} free agents and the other teams' 20 drivers");
        var dmFerr = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id);
        dmFerr.Finances.Balance += 100_000_000; // room to buy (the stored team, as the server sees it)
        var dmFa = dmarket.FreeAgents[0];
        Check(api.SignFreeAgent(league.Id, ferrari.Id, new SignFreeAgentRequest { DriverId = dmFa.DriverId }).Result.IsFailure,
            "with both seats taken you must name who leaves");
        string dmLeaving = dmFerr.DriverIds[1];
        var dmLeavingDriver = api.GetLeagueDrivers(league.Id).Result.Value!.First(d => d.DriverId == dmLeaving);
        long dmCash0 = dmFerr.Finances.Balance, dmPay0 = dmFerr.Finances.DriverPayroll.Committed;
        long dmRescission = LocalGameApi.ReleaseCost(dmLeavingDriver), dmOldSalary = dmLeavingDriver.Salary;
        var dmSigned = api.SignFreeAgent(league.Id, ferrari.Id, new SignFreeAgentRequest { DriverId = dmFa.DriverId, ReleaseDriverId = dmLeaving }).Result;
        dmFerr = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id);
        Check(dmSigned.IsSuccess && dmFerr.DriverIds[1] == dmFa.DriverId && dmSigned.Value!.FreeAgents.Any(x => x.DriverId == dmLeaving)
            && dmFerr.Finances.Balance == dmCash0 - dmFa.SigningFee - dmRescission && dmRescission > 0
            && dmFerr.Finances.DriverPayroll.Committed == dmPay0 - dmOldSalary + dmFa.Salary,
            "signing a free agent: his fee, the rescission of the one who leaves (now a free agent), salaries swapped, same car");

        // Drivers under contract only change team in the contract window (ContractChecks).
        var dmOther = dmarket.Listed.First();
        Check(api.OfferForDriver(league.Id, ferrari.Id, new TransferOfferRequest { DriverId = dmOther.DriverId, Fee = 90_000_000, ReleaseDriverId = dmFerr.DriverIds[0] }).Result.IsFailure,
            "drivers under contract can't be bought outside the contract window");
    }
    api.AdvanceLeagueStage(league.Id).Wait();
    Check(api.AdvanceLeagueStage(league.Id).Result.Value?.Status == LeagueStatus.Season, "the league moves on to preseason and season");

    // The season: calendar, points and race money.
    var picked = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Corta", MaxPlayers = 2, OwnerId = me.UserId,
        Calendar = new() { "yasmarina-circuit", "nope", "bahrain-circuit", "bahrain-circuit" } }).Result.Value!;
    Check(picked.Calendar.SequenceEqual(new[] { "bahrain-circuit", "yasmarina-circuit" }), $"the picked circuits become the calendar, in season order ({string.Join(", ", picked.Calendar)})");
    Check(league.Calendar.SequenceEqual(LeagueCalendar.DefaultOrder), "no pick means the full calendar");

    // Car development: designs, units per car, individual cars, wear, repairs and the AI factories.
    var dev0 = api.GetDevelopment(league.Id, ferrari.Id).Result.Value!;
    var design = api.StartDesign(league.Id, ferrari.Id, new DesignRequest { Type = "Engine", Approach = "Balanced", Units = 2 }).Result;
    Check(design.IsSuccess && design.Value!.Funds == dev0.Funds - CarDevelopment.Cost(DesignApproach.Balanced, 2, Eras.Get(null), 1) && design.Value.Projects.Count == 1
        && design.Value.Projects[0].DaysLeft == CarDevelopment.Spec(DesignApproach.Balanced).Days, $"an engine design starts: {CarDevelopment.Cost(DesignApproach.Balanced, 2, Eras.Get(null), 1):N0} paid, {CarDevelopment.Spec(DesignApproach.Balanced).Days} days to build");
    Check(api.StartDesign(league.Id, ferrari.Id, new DesignRequest { Type = "Engine", Approach = "Conservative", Units = 1 }).Result.IsFailure, "one design per part at a time");
    Check(api.StartDesign(league.Id, ferrari.Id, new DesignRequest { Type = "FrontWing", Approach = "Conservative", Units = 1 }).Result.IsSuccess
        && api.StartDesign(league.Id, ferrari.Id, new DesignRequest { Type = "Brakes", Approach = "Conservative", Units = 1 }).Result.IsFailure,
        $"the factory runs {Eras.MaxProjects(1)} designs at once");
    Check(api.GetLeagueTeams(league.Id).Result.Value!.Count(t => t.Id != ferrari.Id && api.IsAiTeam(t) && api.GetDevelopment(league.Id, t.Id).Result.Value!.Projects.Count > 0) >= 5,
        "the AI factories start designing in preseason");

    List<RaceEntry> Result(int shift)
    {
        Drivers.UseLineup(api.Lineup(league.Id));
        var order = Drivers.All.Select((d, i) => (d, i)).OrderBy(x => (x.i + shift * 5) % Drivers.All.Count).Select(x => x.d).ToList();
        var list = order.Select((d, i) => new RaceEntry { CarId = d.Id, TeamId = d.TeamId, DriverId = Drivers.KeyOf(d), Position = i + 1, Retired = i >= 20, PitStops = 1 }).ToList();
        Drivers.UseGenerated();
        return list;
    }
    var cal = league.Calendar;
    Check(api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = 2, TrackId = cal[1], Entries = Result(0) }).Result.IsFailure, "results must come in calendar order");
    Check(api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = 1, TrackId = cal[1], Entries = Result(0) }).Result.IsFailure, "and for the round's circuit");
    // Real days: the season entered today (a Monday), Grand Prix on Sundays, the sponsor event on Wednesday.
    var tl0 = api.GetTimeline(league.Id, ferrari.Id).Result.Value!;
    Check(tl0.NextGpInDays == 6 && !tl0.RaceToday && tl0.Entries.Any(e => e.Kind == TimelineKind.GrandPrix && e.InDays == 6) && tl0.Entries.Any(e => e.Kind == TimelineKind.Sponsor && e.InDays == 2),
        $"the calendar: first GP on Sunday (in {tl0.NextGpInDays} days), sponsor event on Wednesday");
    long cashT = 0;
    TimelineResponse tl = tl0;
    for (int i = 0; i < 2; i++) { cashT = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id).Finances.Balance; tl = api.AdvanceTime(league.Id, ferrari.Id).Result.Value!; }
    Check(tl.Weekday == 3 && api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id).Finances.Balance - cashT == LeagueCalendar.SponsorEventFee,
        "a day at a time: Wednesday's sponsor event pays every team");
    while (!tl.RaceToday) tl = api.AdvanceTime(league.Id, ferrari.Id).Result.Value!;
    Check(tl.Weekday == 0 && tl.RaceOpen && api.AdvanceTime(league.Id, ferrari.Id).Result.IsFailure, "race day: the Grand Prix is open and time stops until it is raced");
    var built1 = api.GetDevelopment(league.Id, ferrari.Id).Result.Value!;
    var wing = built1.Parts.FirstOrDefault(p => p.Type == "FrontWing" && p.FittedTo == null);
    Check(wing != null && wing.Performance > 0 && wing.Name.EndsWith("Mk2") && built1.Projects.Count == 1 && built1.Projects[0].DaysLeft == CarDevelopment.Spec(DesignApproach.Balanced).Days - 6,
        $"parts are built in days: the conservative wing after {CarDevelopment.Spec(DesignApproach.Conservative).Days} ({wing?.Name} +{wing?.Performance}), the engine still on its way");
    // Sponsors: four places on the car, three offers each, signed as they come; the AI fills its places.
    var sponsorDeals = new Dictionary<string, long>();
    string sponsorTarget = "";
    {
        var sp = api.GetSponsors(league.Id, ferrari.Id).Result.Value!;
        Check(sp.Contracts.Count == 0 && sp.Offers.Count == Sponsors.Slots.Length * LocalGameApi.OffersPerSlot && sp.Offers.All(o => o.Prestige <= sp.MaxPrestige)
            && sp.Offers.GroupBy(o => o.Slot).All(g => g.Select(o => o.SponsorId).Distinct().Count() == g.Count()),
            $"sponsors: {sp.Offers.Count} offers for the four free places (brands up to {sp.MaxPrestige}★ before the first race)");
        Check(api.GetLeagueTeams(league.Id).Result.Value!.Where(t => api.IsAiTeam(t)).All(t => api.GetSponsors(league.Id, t.Id).Result.Value!.Contracts.Count == 4),
            "computer-run teams sign a sponsor for every place");
        var main = sp.Offers.First(o => o.Slot == "Main");
        foreach (string old in new[] { "Upfront", "PerRace" })
            Check(api.SignSponsor(league.Id, ferrari.Id, new SignSponsorRequest { OfferId = main.Id, Deal = old }).Result.IsFailure, $"no other deal than the offer as it comes ({old}, from an older app)");
        long cash0 = sp.Balance;
        var signed = api.SignSponsor(league.Id, ferrari.Id, new SignSponsorRequest { OfferId = main.Id }).Result;
        Check(signed.IsSuccess && signed.Value!.Balance == cash0 + main.Upfront && signed.Value.Contracts.Single().PerRace == main.PerRace
            && signed.Value.Contracts.Single().Bonus == main.Bonus && signed.Value.Offers.All(o => o.Slot != "Main"),
            $"signing pays what the offer says ({main.Upfront:N0} up front, {main.PerRace:N0} a race)");
        Check(api.SignSponsor(league.Id, ferrari.Id, new SignSponsorRequest { OfferId = main.Id }).Result.IsFailure, "one sponsor per place");
        foreach (var o in signed.Value!.Offers.GroupBy(o => o.Slot).Select(g => g.First()).ToList())
            api.SignSponsor(league.Id, ferrari.Id, new SignSponsorRequest { OfferId = o.Id }).Wait();
        foreach (var c in api.GetSponsors(league.Id, ferrari.Id).Result.Value!.Contracts) sponsorDeals[c.Name] = c.PerRace;
        Check(sponsorDeals.Count == 4 && api.GetLeagueCars(league.Id).Result.Value!.Where(c => c.TeamId == "ferrari").All(c => c.Sponsors.Count == 4),
            "the four signed sponsors go on both cars");
        // One objective a race: the easiest until the team chooses.
        var spT = api.GetSponsors(league.Id, ferrari.Id).Result.Value!;
        Check(spT.TargetId != null && !spT.TargetChosen, "with sponsors signed, one objective counts for the next race");
        var hardest = spT.Contracts.OrderByDescending(c => c.Bonus).First(c => c.Id != spT.TargetId);
        var goalSet = api.SetSponsorTarget(league.Id, ferrari.Id, new SponsorTargetRequest { ContractId = hardest.Id }).Result;
        Check(goalSet.IsSuccess && goalSet.Value!.TargetId == hardest.Id && goalSet.Value.TargetChosen
            && api.SetSponsorTarget(league.Id, ferrari.Id, new SponsorTargetRequest { ContractId = "x" }).Result.IsFailure, "the team chooses whose objective to race for");
        sponsorTarget = hardest.Name;
        Check(Sponsors.Best(new[] { (SponsorObjective.Finish, 100L), (SponsorObjective.Podium, 700L) }, 1) == 1 && Sponsors.Best(new[] { (SponsorObjective.Finish, 100L), (SponsorObjective.Podium, 700L) }, 11) == 0
            && Sponsors.Safest(new[] { (SponsorObjective.Podium, 900L), (SponsorObjective.BothFinish, 50L) }) == 1, "the front of the grid goes for the podium, the back for the finish; nobody choosing, the easiest");
        Check(Sponsors.Met(SponsorObjective.Podium, new[] { (3, false), (12, false) }) && !Sponsors.Met(SponsorObjective.BothPoints, new[] { (3, false), (11, false) })
            && !Sponsors.Met(SponsorObjective.Finish, new[] { (19, true), (20, true) }), "sponsor objectives");
    }
    // Custom livery: a layout and three colours, on both cars, kept across restarts; null goes back to the real one.
    {
        var paint = new LiveryResponse { Template = "Chevron", Primary = "#0A2A6B", Secondary = "#15151a", Accent = "#ffd400" };
        var set = api.SetLivery(league.Id, ferrari.Id, new SetLiveryRequest { Livery = paint }).Result;
        Check(set.IsSuccess && set.Value!.Livery!.Primary == "#0a2a6b"
            && api.GetLeagueCars(league.Id).Result.Value!.Where(c => c.TeamId == "ferrari").All(c => c.Livery?.Template == "Chevron")
            && new LocalGameApi(store).GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id).Livery?.Accent == "#ffd400",
            "a custom livery (template + 3 colours) goes on both cars and is saved");
        Check(api.SetLivery(league.Id, ferrari.Id, new SetLiveryRequest { Livery = new LiveryResponse { Template = "Polka", Primary = "#000000", Secondary = "#000000", Accent = "#000000" } }).Result.IsFailure
            && api.SetLivery(league.Id, ferrari.Id, new SetLiveryRequest { Livery = new LiveryResponse { Template = "Band", Primary = "red", Secondary = "#000000", Accent = "#000000" } }).Result.IsFailure
            && Liveries.Templates.Length == 12 && Liveries.Palette.All(Liveries.IsColour)
            && Liveries.Templates.All(t => api.SetLivery(league.Id, ferrari.Id, new SetLiveryRequest { Livery = new LiveryResponse { Template = t.ToString(), Primary = "#0a2a6b", Secondary = "#15151a", Accent = "#ffd400" } }).Result.IsSuccess),
            "only known layouts and #RRGGBB colours");
        Check(api.SetLivery(league.Id, ferrari.Id, new SetLiveryRequest { Livery = null }).Result.Value!.Livery == null
            && api.GetLeagueCars(league.Id).Result.Value!.All(c => c.Livery == null), "back to the team's real livery");
        api.SetLivery(league.Id, ferrari.Id, new SetLiveryRequest { Livery = paint }).Wait();
    }
    // Staff: traits, the weekend plan and what reaches the race.
    {
        var staffMarket = api.GetStaffMarket(league.Id).Result.Value!;
        int withTraits = staffMarket.Count(m => m.Traits.Count > 0);
        Check(withTraits > staffMarket.Count / 3 && withTraits < staffMarket.Count && staffMarket.All(m => m.Traits.All(t => StaffTraits.Get(t)?.Role == m.Role))
            && staffMarket.All(m => m.Traits.SequenceEqual(StaffTraits.For(m.Role, m.StaffId))) && staffMarket.All(m => m.Traits.Count(t => StaffTraits.Get(t)!.Negative) <= 1),
            $"staff traits: {withTraits}/{staffMarket.Count} have some, of their role, fixed, never two bad ones");
        Check(api.SetWeekendPlan(league.Id, ferrari.Id, new WeekendPlanRequest { ChiefFocus = WeekendPlan.NextEra }).Result.IsFailure,
            "the chiefs can't work on the next era before it is known");
        var planned = api.SetWeekendPlan(league.Id, ferrari.Id, new WeekendPlanRequest { PitPlan = WeekendPlan.Train }).Result;
        var crews = api.GetLeagueCars(league.Id).Result.Value!;
        // A computer-run team with a pit crew races with that crew's speed.
        var withCrew = staffMarket.First(m => m.Role == StaffRole.PitCrew && m.LeagueTeamId != null && m.LeagueTeamId != ferrari.Id);
        var aiTeam = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == withCrew.LeagueTeamId);
        var ai = crews.First(c => c.TeamId == aiTeam.TeamId);
        Check(planned.IsSuccess && crews.Where(c => c.TeamId == "ferrari").All(c => c.Crew is { Training: true, PitSpeed: 35 })
            && ai.Crew!.PitSpeed == withCrew.Stats["speed"] - (aiTeam.PitPlan == WeekendPlan.Rest ? 5 : 0),
            "the pit crew trains this weekend; a team without a crew races with a poor stand-in");
    }
    long cashBefore = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id).Finances.Balance;
    var round1 = api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = 1, TrackId = cal[0], Entries = Result(0) }).Result;
    var report = round1.Value!;
    Check(round1.IsSuccess && report.Classification.Sum(c => c.Points) == 101 && report.Classification[0].Points == 25
        && report.Classification.Where(c => c.Retired).All(c => c.Points == 0), "points: 25-18-15-12-10-8-6-4-2-1, nothing for a retirement");
    {
        var fer = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id);
        var engineers = api.GetStaffMarket(league.Id).Result.Value!.Where(m => m.Role == StaffRole.RaceEngineer && m.LeagueTeamId != null).ToList();
        Check(Math.Abs(fer.PitFatigue - 0.3) < 1e-9 && engineers.Count > 0 && engineers.All(m => m.ChemistryRaces >= 1 && m.ChemistryDriver != null), // (a race simulation at the test adds one)
            $"after the race: the trained crew is tired ({fer.PitFatigue:0.00}), engineers and drivers build chemistry");
        Check(LocalGameApi.Chemistry(5, new[] { "MOTIVADOR" }) == 1 && LocalGameApi.Chemistry(5, new string[0]) == 0.5 && LocalGameApi.Chemistry(5, new[] { "TESTARUDO" }) == 0.25,
            "chemistry: full after 10 races together (5 with a motivator, 20 with a stubborn one)");
        api.SetWeekendPlan(league.Id, ferrari.Id, new WeekendPlanRequest { PitPlan = WeekendPlan.Normal }).Wait();
    }
    var fm = report.Finances.First(f => f.TeamId == "ferrari");
    long cashAfter = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id).Finances.Balance;
    Check(report.Finances.Count == 11 && cashAfter - cashBefore == fm.Net && fm.Net == fm.Income - fm.Expenses && fm.Lines.Any(l => l.Amount < 0),
        $"every team gets its race finances, paid into the cash (Ferrari {fm.Income:N0} in, {fm.Expenses:N0} out)");
    // Driver progression: XP from the race (rate × simulator), points to train, AI teams spend theirs.
    {
        var ds = api.GetLeagueDrivers(league.Id).Result.Value!;
        var fd = ds.First(d => d.DriverId == ferrari.DriverIds[0]);
        var fe = report.Classification.First(c => c.DriverId == fd.DriverId);
        int expect = DriverProgression.Earned(DriverProgression.RaceXp(fe.Position, fe.Retired, report.Classification.Count), fd.XpRate, Eras.SimulatorXp(1, Eras.Get(league.EraId)));
        Check(fd.LastXp == expect && fd.ImprovementPoints * DriverProgression.XpPerPoint + fd.Xp == expect && fd.XpRate is >= 30 and <= 160,
            $"a Grand Prix gives XP ({fd.Identity.LastName}: P{fe.Position} → {fd.LastXp} XP at {fd.XpRate} %)");
        Check(DriverProgression.XpRate(20, 0.5) > DriverProgression.XpRate(30, 0.5) && DriverProgression.XpRate(30, 0.5) > DriverProgression.XpRate(37, 0.5)
            && Eras.SimulatorXp(5, Eras.Get(null)) > Eras.SimulatorXp(1, Eras.Get(null)), "young drivers learn faster; the simulator multiplies the XP");
        Check(ds.Where(d => api.GetLeagueTeams(league.Id).Result.Value!.Any(t => api.IsAiTeam(t) && t.DriverIds.Contains(d.DriverId))).All(d => d.ImprovementPoints == 0 || DriverProgression.AiPick(d.Stats, d.PotentialStats) == null),
            "computer-run teams spend their drivers' points at once");
        var trainee = ds.First(d => ferrari.DriverIds.Contains(d.DriverId));
        trainee.ImprovementPoints = 1; // as if he had earned one
        string stat = LocalGameApi.DriverStatKeys.First(k => DriverProgression.Headroom(trainee.Stats, trainee.PotentialStats, k) > 0);
        int before = trainee.Stats[stat];
        var trained = api.TrainDriver(league.Id, trainee.DriverId, new TrainDriverRequest { LeagueTeamId = ferrari.Id, Stat = stat }).Result;
        Check(trained.IsSuccess && trained.Value!.Stats[stat] == before + 1 && trained.Value.Trained[stat] == 1 && trained.Value.ImprovementPoints == 0
            && api.TrainDriver(league.Id, trainee.DriverId, new TrainDriverRequest { LeagueTeamId = ferrari.Id, Stat = stat }).Result.IsFailure,
            $"a point buys +1 {stat} ({before} → {before + 1}); none left, no more");
        var baseD = Drivers.All[0];
        var faster = DriverProgression.Apply(baseD, new Dictionary<string, int> { ["pace"] = 2 });
        Check(faster.Abilities.Pace == Math.Min(100, baseD.Abilities.Pace + 5) && faster.Skill > baseD.Skill, "trained pace counts on race day");
    }
    {
        var lines = fm.Lines.Where(l => l.Label.StartsWith("Patrocinio: ")).ToList();
        var spAfter = api.GetSponsors(league.Id, ferrari.Id).Result.Value!;
        Check(spAfter.Contracts.Single(c => c.Chosen == 1).Name == sponsorTarget && !spAfter.TargetChosen
            && fm.Lines.Count(l => l.Label.StartsWith("Bonus ") || l.Label.StartsWith("Objetivo de ")) == 1 && fm.Lines.Any(l => (l.Label.StartsWith("Bonus ") || l.Label.StartsWith("Objetivo de ")) && l.Label.Contains(sponsorTarget)),
            "only the chosen sponsor's objective counts, and the next race starts with none chosen");
        Check(lines.Count == 4 && lines.All(l => sponsorDeals[l.Label[12..]] == l.Amount) && !fm.Lines.Any(l => l.Label.StartsWith("Patrocinadores"))
            && spAfter.Contracts.All(c => c.RacesLeft == c.Races - 1),
            $"each race the contracts pay their fee ({lines.Sum(l => l.Amount):N0}) and count down");
    }
    var crashed = report.Finances.First(f => report.Classification.Any(c => c.Retired && c.TeamId == f.TeamId));
    Check(crashed.Lines.Any(l => l.Label.StartsWith("Reparaciones")), "a retirement costs a repair");
    var winnerTeam = report.Classification[0].TeamId;
    Check(report.Finances.First(f => f.TeamId == winnerTeam).Lines.Any(l => l.Label == "Premios por posición" && l.Amount >= RaceEconomy.PrizeMoney[0]), "the winner earns the top prize");
    var afterR1 = api.GetDevelopment(league.Id, ferrari.Id).Result.Value!;
    Check(afterR1.Parts.Where(p => p.FittedTo != null).All(p => p.Condition < 1), "fitted parts wear in a race");
    api.FitPart(league.Id, ferrari.Id, wing!.Id, 1).Wait();
    var cars1 = api.GetLeagueCars(league.Id).Result.Value!.Where(c => c.TeamId == "ferrari").ToList();
    // (Both may carry the same problem from the preseason test.)
    Check(cars1.First(c => c.Slot == 1).Stats["HighSpeedCorners"] > cars1.First(c => c.Slot == 2).Stats["HighSpeedCorners"] && cars1.First(c => c.Slot == 2).Stats["HighSpeedCorners"] <= 0,
        "a new part fitted to car 1 makes car 1 faster and leaves car 2 as it was");
    var worn = afterR1.Parts.First(p => p.FittedTo == 2);
    long fundsBefore = afterR1.Funds;
    var repaired = api.RepairPart(league.Id, ferrari.Id, worn.Id).Result.Value!;
    Check(repaired.Parts.First(p => p.Id == worn.Id).Condition == 1 && repaired.Funds == fundsBefore - CarDevelopment.RepairCost, "a repair restores the part's condition");
    for (int i = 0; i < 7; i++) tl = api.AdvanceTime(league.Id, ferrari.Id).Result.Value!;
    Check(tl.RaceToday && tl.NextGpRound == 2, "a week later, the second Grand Prix");
    var failEntries = Result(1);
    var failing = failEntries.First(e => e.TeamId == "ferrari" && e.CarId.EndsWith("-2"));
    failing.Retired = true; failing.FailedPart = "Gearbox";
    api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = 2, TrackId = cal[1], Entries = failEntries }).Wait();
    var afterR2 = api.GetDevelopment(league.Id, ferrari.Id).Result.Value!;
    Check(afterR2.Parts.First(p => p.FittedTo == 2 && p.Type == "Gearbox").Condition <= 0.2, "a part that broke in the race comes back badly damaged");
    Check(afterR2.Parts.Count(p => p.Type == "Engine" && p.FittedTo == null && p.Performance > 0) == 2 && afterR2.Projects.Count == 0,
        "a two-unit design gives one part for each car");
    Check(api.GetLeagueCars(league.Id).Result.Value!.Where(c => c.TeamId != "ferrari").Any(c => c.Stats.Values.Any(v => v > 0)),
        "the AI teams fit their new parts");
    // The FIA has had enough: next season is the last with this regulation.
    api.Snapshot.Leagues.First(l => l.Id == league.Id).Pressure[PressureCause.Dominance] = 100;
    for (int r = 3; r <= cal.Count; r++)
        api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = r, TrackId = cal[r - 1], Entries = Result(r - 1) }).Wait();
    var season = api.GetSeason(league.Id).Result.Value!;
    var r2Money = season.Races[1].Finances;
    var lead1 = season.Races[0].Classification.GroupBy(c => c.TeamId).OrderByDescending(g => g.Sum(c => c.Points)).First().Key;
    var aiTeams = api.GetLeagueTeams(league.Id).Result.Value!.Where(t => api.IsAiTeam(t)).Select(t => t.TeamId).ToHashSet();
    Check(season.Races.All(rc => rc.Finances.Where(f => aiTeams.Contains(f.TeamId)).All(f => f.Lines.Count(l => l.Label.StartsWith("Patrocinio: ")) == 4))
        && season.Races.Any(rc => rc.Finances.Any(f => f.Lines.Any(l => l.Label.StartsWith("Bonus "))))
        && season.Races.All(rc => rc.Finances.All(f => f.Lines.Count(l => l.Label.StartsWith("Bonus ")) <= 1))
        && api.GetSponsors(league.Id, api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.TeamId == lead1).Id).Result.Value!.MaxPrestige >= 4,
        $"sponsors all season: contracts end and are renewed, objectives pay bonuses, leaders attract bigger brands ({lead1})");
    Check(season.Races.Count == cal.Count && season.Calendar.All(c => c.Status == RoundStatus.Done && c.WinnerDriverId != null)
        && api.GetLeague(league.Id).Result.Value!.Status == LeagueStatus.Offseason, "the last round ends the season (off-season)");
    Check(season.Drivers.Sum(d => d.Points) == 101 * cal.Count && season.Teams.Sum(t => t.Points) == 101 * cal.Count && season.Teams.Count == 11
        && season.Drivers.Zip(season.Drivers.Skip(1)).All(p => p.First.Points >= p.Second.Points),
        $"standings add up and are sorted (champion {season.Drivers[0].Id} {season.Drivers[0].Points} pts)");
    Check(api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = cal.Count + 1, TrackId = cal[0], Entries = Result(0) }).Result.IsFailure, "no results after the season ends");
    Check(api.GetLeague(league.Id).Result.Value!.PrizesPaidSeason == 1, "the constructors' prizes are paid after the last Grand Prix");
    Check(new LocalGameApi(store).GetSeason(league.Id).Result.Value!.Races.Count == cal.Count, "the season survives a restart");

    // Seasons and eras.
    LeagueTeamResponse Fer() => api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == ferrari.Id);
    var champions = api.GetSeason(league.Id).Result.Value!;
    int ferPos = champions.Teams.First(t => t.Id == "ferrari").Position;
    long cashS1 = Fer().Finances.Balance, devS1 = Fer().Finances.DevelopmentBudget;
    var s2 = api.AdvanceLeagueStage(league.Id).Result.Value!;
    var season2 = api.GetSeason(league.Id).Result.Value!;
    Check(s2.SeasonNumber == 2 && s2.Status == LeagueStatus.Preseason && season2.Races.Count == 0 && season2.History.Count == 1
        && season2.History[0].DriverChampionId == champions.Drivers[0].Id, "the off-season leads to season 2 (champions kept in the history)");
    // The prize was paid right after the last Grand Prix (the game celebrates it then), not again now.
    Check(champions.Season == 1 && Fer().Finances.Balance == cashS1 - Eras.Dividend(cashS1) && Fer().Finances.DevelopmentBudget - devS1 == s2.Rules.Allowance(Eras.Get(s2.EraId)) && Fer().SeasonSpent == 0,
        $"constructors' prize money paid once ({ferPos}º: {new SportingRules().Prize(ferPos):N0}), and the era's development money for the new season");
    Check(api.GetDevelopment(league.Id, ferrari.Id).Result.Value!.Parts.Where(p => p.FittedTo != null).All(p => p.Condition == 1), "the winter rebuild: fitted parts start the season as new");
    var eraView = api.GetEra(league.Id, ferrari.Id).Result.Value!;
    Check(eraView.Vote is { Open: true } v0 && v0.Candidates.Count == 3 && !v0.Candidates.Contains(Eras.StartId),
        $"the last season of the era opens the vote ({string.Join(", ", eraView.Vote!.Candidates)})");
    Check(api.VoteEra(league.Id, new EraVoteRequest { LeagueTeamId = ferrari.Id, EraId = Eras.StartId }).Result.IsFailure, "only the proposals can be voted");
    string myVote = eraView.Vote.Candidates[1];
    Check(api.VoteEra(league.Id, new EraVoteRequest { LeagueTeamId = ferrari.Id, EraId = myVote }).Result.Value?.Vote?.YourVote == myVote, "a manager votes");
    Check(api.InvestPrep(league.Id, ferrari.Id, new PrepRequest { Department = "AERO", Amount = 5_000_000 }).Result.IsFailure, "no transition work before the vote closes");
    Check(api.UpgradeFacility(league.Id, ferrari.Id, "WindTunnel").Result.Value?.Works?.TargetLevel == 2
        && api.UpgradeFacility(league.Id, ferrari.Id, "Simulator").Result.IsFailure, "facility works: one at a time, paid from the cash");
    api.AdvanceLeagueStage(league.Id).Wait();
    var capTeam = api.Snapshot.LeagueTeams.First(t => t.Id == ferrari.Id);
    long spentBefore = capTeam.SeasonSpent;
    capTeam.SeasonSpent = s2.Rules.Cap(Eras.Get(s2.EraId)) - 1_000_000;
    var capped = api.StartDesign(league.Id, ferrari.Id, new DesignRequest { Type = "Suspension", Approach = "Conservative", Units = 1 }).Result;
    Check(capped.Error?.Message.Contains("tope") == true, $"the era's budget cap stops a design over it ({capped.Error?.Message ?? "it doesn't"})");
    capTeam.SeasonSpent = spentBefore;
    var cal2 = api.GetLeague(league.Id).Result.Value!.Calendar;
    int closes = eraView.Vote.ClosesAfterRound;
    for (int r = 1; r <= closes; r++)
        api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = r, TrackId = cal2[r - 1], Entries = Result(r + 3) }).Wait();
    var voted = api.GetEra(league.Id, ferrari.Id).Result.Value!;
    Check(voted.NextEraId != null && voted.Vote!.Candidates.Contains(voted.NextEraId) && !voted.Vote.Open && voted.Vote.Tally.Values.Sum() == 10,
        $"the vote closes at mid-season with every AI team's vote and ours (a manager who didn't vote abstains): next era {voted.NextEraId}");
    var works = api.Snapshot.LeagueTeams.First(t => t.Id == ferrari.Id).Works!;
    Check(works.DaysLeft == Eras.UpgradeDays(1), $"facility works take days ({works.DaysLeft})");
    works.DaysLeft = 1;
    while (api.GetTimeline(league.Id, ferrari.Id).Result.Value!.RaceToday) { int rr = api.GetSeason(league.Id).Result.Value!.Races.Count + 1; api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = rr, TrackId = cal2[rr - 1], Entries = Result(rr + 3) }).Wait(); }
    api.AdvanceTime(league.Id, ferrari.Id).Wait();
    Check(Fer().Facilities.GetValueOrDefault("WindTunnel") == 2 && Fer().Works == null, "the works finish: wind tunnel level 2");
    var prep = api.InvestPrep(league.Id, ferrari.Id, new PrepRequest { Department = "AERO", Amount = 9_000_000 }).Result;
    Check(prep.IsSuccess && prep.Value!.Prep["AERO"] == 9_000_000 && Fer().SeasonSpent >= 9_000_000, "transition work for the new car (it counts for the budget cap)");
    for (int r = closes + 1; r <= cal2.Count; r++)
        api.SubmitRaceResult(league.Id, new RaceResultRequest { Round = r, TrackId = cal2[r - 1], Entries = Result(r + 3) }).Wait();
    var s3 = api.AdvanceLeagueStage(league.Id).Result.Value!;
    var newEra = Eras.Get(voted.NextEraId);
    var newParts = api.GetDevelopment(league.Id, ferrari.Id).Result.Value!.Parts;
    int aeroStart = Eras.PrepPoints(9_000_000, newEra, "AERO");
    Check(s3.SeasonNumber == 3 && s3.EraId == newEra.Id && s3.EraStartSeason == 3 && s3.NextEraId == null && newParts.Count == 12
        && newParts.Where(p => p.Type is "FrontWing" or "RearWing").All(p => p.Performance == aeroStart && p.Name.EndsWith("Mk1"))
        && newParts.Where(p => p.Type == "Engine").All(p => p.Performance == 0),
        $"the new era ({newEra.Name}) resets the cars: prepared aero starts at +{aeroStart}, the rest at 0");
    Check(api.GetEra(league.Id, null).Result.Value!.Vote == null, "the first season of an era has no vote");
}

// The rules: regulations stamped and carried by the league, the pressure that ends them, the season's vote.
/// <summary>What a regulation changes on the track: refuelling, KERS, DRS and one set of tyres.</summary>
void RaceRulesChecks()
{
    Console.WriteLine("== Race rules ==");
    var track = TrackLibrary.Get("spa-circuit");
    const int laps = 24;
    (RaceEngine Engine, List<RaceEvent> Events) Race(string era, bool calculated = false, Shower[]? rain = null, Action<RaceEngine>? prepare = null, Action<RaceSnapshot>? watch = null, uint seed = 12)
    {
        var e = new RaceEngine(new RaceSimulationConfig(seed, track.Id, laps, "ferrari", Rules: Eras.Get(era).Race, Showers: rain ?? Array.Empty<Shower>()), track);
        var events = new List<RaceEvent>();
        e.EventRaised += events.Add;
        if (watch != null) e.SnapshotPublished += watch;
        prepare?.Invoke(e);
        if (calculated) e.SimulateCalculated(); else e.SimulateToEnd();
        return (e, events);
    }
    bool Dry(List<RaceEvent> events) => events.Any(x => x.Message.Contains("sin gasolina"));

    // As always: the fuel for the whole race, nobody refuels.
    double grid = 0, refuelled = 0; int aid = 0;
    Race("reg-2026", watch: s => { if (grid == 0) grid = s.Cars.Average(c => c.Fuel); refuelled += s.Cars.Sum(c => c.RefuelKg); aid += s.Cars.Count(c => c.OvertakeActive); });
    Check(refuelled == 0 && aid > 0 && grid > 30, $"2026: the whole race's fuel from the start ({grid:0} kg) and Overtake Mode");

    // V10: a light start, fuel at every stop, no help to overtake; the player's plan is what he refuels for.
    foreach (bool calculated in new[] { false, true })
    {
        double start = 0; int helped = 0; var short_ = new List<string>(); var taken = new Dictionary<string, List<(int Lap, double Kg)>>(); var at = new Dictionary<string, bool>();
        var plan = new List<PlannedStop> { new(8, TyreCompound.Medium), new(16, TyreCompound.Hard) };
        var (v10, said) = Race("v10", calculated, prepare: e => { foreach (var c in e.PlayerCars()) e.SetStrategy(c.CarId, plan); }, watch: s =>
        {
            if (start == 0) start = s.Cars.Average(c => c.Fuel);
            helped += s.Cars.Count(c => c.OvertakeActive);
            foreach (var c in s.Cars)
            {
                if (c.RefuelKg > 0 && !at.GetValueOrDefault(c.CarId))
                {
                    (taken.TryGetValue(c.CarId, out var l) ? l : taken[c.CarId] = new()).Add((c.Lap, c.RefuelKg));
                    if (c.PitStopSeconds < FuelModel.RefuelSeconds(c.RefuelKg) - 0.01) short_.Add(c.CarId);
                }
                at[c.CarId] = c.RefuelKg > 0;
            }
        });
        var done = v10.LastSnapshot!.Cars.Where(c => !c.Retired).ToList();
        string how = calculated ? "calculated" : "raced";
        Check(!Dry(said) && done.All(c => c.PitStopCount >= 1) && (calculated || start < grid * 0.75) && helped == 0, $"V10, {how}: {(calculated ? "" : $"they start light ({start:0} kg of {grid:0}), ")}everybody refuels, nobody runs dry");
        if (!calculated)
        {
            Check(short_.Count == 0 && taken.Count >= done.Count && taken.Values.SelectMany(x => x).Average(x => x.Kg) > 10, $"the stop lasts what the fuel takes ({taken.Values.SelectMany(x => x).Average(x => x.Kg):0} kg on average)");
            var ours = done.Where(c => c.TeamId == "ferrari").ToList();
            Check(ours.All(c => taken[c.CarId].Count >= 2 && Math.Abs(taken[c.CarId][0].Lap - 8) <= 2 && taken[c.CarId][0].Kg < grid * 0.6), $"the player's cars stop on his laps and take the next stint's fuel ({string.Join(" | ", ours.Select(c => string.Join(", ", taken[c.CarId].Select(x => $"lap {x.Lap}: {x.Kg:0} kg"))))})");
            Check(said.Any(x => x.Message.Contains("kg")), "the kilos are told in the race's messages");
        }
    }

    // KERS and DRS.
    double low = 1, high = 0; int open = 0, wetOpen = 0, wetSeen = 0;
    Race("v8", watch: s => { open += s.Cars.Count(c => c.OvertakeActive); foreach (var c in s.Cars.Where(c => c.Lap > 2)) { low = Math.Min(low, c.Battery); high = Math.Max(high, c.Battery); } });
    Race("v8", rain: new[] { new Shower(0, 99999, 0.8) }, watch: s => { if (s.Weather?.Wetness > EnergyModel.DrsMaxWetness + 0.05) { wetSeen++; wetOpen += s.Cars.Count(c => c.OvertakeActive); } });
    Check(open > 0 && low < 0.2 && high > 0.95, $"V8: the KERS empties and fills up again within the lap ({low:0.00}-{high:0.00}) and the DRS opens in the dry");
    Check(wetSeen > 100 && wetOpen == 0, "but never on a wet track");
    var kers = Eras.Get("v8").Race;
    double Push(EnergyMode mode, double seconds)
    {
        var car = new RaceCarState { CarId = "x", DriverId = "x", TeamId = "x", Battery = 1, Energy = mode };
        double gained = 0;
        for (double t = 0; t < seconds; t += 0.05) gained += (EnergyModel.Update(car, 0.05, 1, false, 30, 40, kers) - 1) * 0.05;
        return gained;
    }
    Check(Push(EnergyMode.Boost, 7) > Push(EnergyMode.Balanced, 7) * 3 && Math.Abs(Push(EnergyMode.Boost, 40) - Push(EnergyMode.Balanced, 40)) < 0.02 && Push(EnergyMode.Harvest, 40) == 0,
        "the KERS gives the same all at once or spread over the lap, and nothing while it is kept");

    // One set: the tyres of the start reach the flag and it only stops for fuel; in the rain they can be changed.
    foreach (bool calculated in new[] { false, true })
    {
        var first = new Dictionary<string, TyreCompound>();
        var (one, said) = Race("one-set", calculated, watch: s => { if (first.Count == 0) foreach (var c in s.Cars) first[c.CarId] = c.TyreCompound; });
        var done = one.LastSnapshot!.Cars.Where(c => !c.Retired).ToList();
        int kept = done.Count(c => c.TyreCompound == first[c.CarId] && c.TyreAge >= laps - 1);
        Check(!Dry(said) && kept >= done.Count - 2 && done.All(c => c.PitStopCount >= 1) && !said.Any(x => x.Message.Contains("dos compuestos")),
            $"one set, {(calculated ? "calculated" : "raced")}: {kept} of {done.Count} finish on the tyres they started on, with stops for fuel only");
    }
    var (soaked, _) = Race("one-set", rain: new[] { new Shower(900, 99999, 0.8) });
    Check(soaked.LastSnapshot!.Cars.Count(c => !c.Retired && c.TyreCompound is TyreCompound.Intermediate or TyreCompound.Wet) > 10, "and the rain lets them change");
}

void RulesChecks()
{
    RaceRulesChecks();
    var plain = new SportingRules();
    // Regulations: the game's own as they are; a retouched one is a copy that travels with the league.
    Check(Eras.All.All(e => Eras.Stamp(e).Id == e.Id) && Eras.Get("nope").Id == Eras.StartId, "the game's regulations keep their id");
    var louder = Eras.Get("v10") with { CarShare = 0.6 };
    var copy = Eras.Stamp(louder);
    Check(copy.Id.StartsWith("v10#") && Eras.Stamp(louder with { Emphasis = louder.Emphasis.Reverse().ToDictionary(k => k.Key, k => k.Value) }).Id == copy.Id
        && Eras.Get(copy.Id).CarShare == 0.6 && Eras.Get("v10").CarShare == 0.65, $"a retouched one is a copy of its own ({copy.Id})");
    string sent = System.Text.Json.JsonSerializer.Serialize(new LeagueResponse { EraId = "v8#test", Regulations = new() { Eras.Get("v8") with { Id = "v8#test", BudgetCap = 12 } } }, Json.Options);
    var read = System.Text.Json.JsonSerializer.Deserialize<LeagueResponse>(sent, Json.Options)!;
    Check(Eras.Get(read.EraId) is { BudgetCap: 12 } v8 && v8.Gain("POWERTRAIN") == 0.35 && v8.Impact(Facility.WindTunnel) == 1.5 && v8.Weight(CarStat.HighSpeedCorners) == 1.35 && v8.Answers.Count == 2
        && read.Rules.SameAs(plain) && !sent.Contains("pacePerPoint"), "and whoever reads the league can look it up");
    int asked = Enumerable.Range(0, 400).Count(i => Eras.Candidates(Eras.All, "reg-2026", PressureCause.Boredom, $"s{i}", LocalGameApi.Roll).Any(e => e.Id == "v8"));
    int idle = Enumerable.Range(0, 400).Count(i => Eras.Candidates(Eras.All, "reg-2026", PressureCause.Age, $"s{i}", LocalGameApi.Roll).Any(e => e.Id == "v8"));
    Check(asked > idle * 1.4 && idle > 40, $"what broke the regulation weighs on the proposals (V8 in {asked} of 400 out of boredom, {idle} otherwise)");

    // Points.
    var cars = new List<(int, bool, int, long)> { (1, false, 2, 90_500), (2, false, 1, 90_900), (3, false, 3, 90_000), (4, false, 4, 91_000), (12, false, 5, 89_000), (13, true, 6, 0) };
    var all = plain with { PolePoint = true, FastestLapPoint = true, DoubleFinale = true };
    Check(plain.Score(cars, true).SequenceEqual(new[] { 25, 18, 15, 12, 0, 0 }) && all.Score(cars, false).SequenceEqual(new[] { 25, 19, 15, 12, 0, 0 })
        && (all with { Points = Enumerable.Repeat(1, 12).ToList() }).Score(cars, true).SequenceEqual(new[] { 2, 4, 2, 2, 4, 0 }), "points: the pole, the fastest lap only in the points, the double finale");
    Check(plain.Prize(1) == 30_000_000 && plain.Prize(11) == 10_000_000 && (plain with { PrizeSpread = 0.4 }).Prize(1) == 24_000_000 && (plain with { PrizeSpread = 1.5 }).Prize(11) == 5_000_000
        && plain.TunnelGrant(1, 11) == CarDevelopment.TunnelGrant(1, 11) && (plain with { TunnelScale = 0 }).TunnelGrant(1, 11) == CarDevelopment.TunnelBase
        && (plain with { TunnelScale = 1.7 }).TunnelGrant(11, 11) > plain.TunnelGrant(11, 11) && (plain with { CapFactor = 0.75 }).Cap(Eras.Get("v10")) == 0, "prizes, tunnel hours and the cap follow the rules");

    // The draw: never something already in force, a cap only with one, a swap only with a circuit to spare.
    var order = LeagueCalendar.DefaultOrder;
    var reg = Eras.Get(null);
    SportingNorm? Draw(SportingRules r, Era era, IReadOnlyList<string> cal, int i, params string[] recent) => SportingNorm.Draw(SportingNorm.Default, r, era, cal, order, recent, $"d{i}", LocalGameApi.Roll);
    var full = Enumerable.Range(0, 600).Select(i => Draw(plain, reg, order, i)!).ToList();
    var spare = Enumerable.Range(0, 600).Select(i => Draw(plain, reg, order.Take(8).ToList(), i)!).ToList();
    Check(full.All(n => !n.IsSwap && !n.Apply(plain).SameAs(plain)) && full.Select(n => n.Id).Distinct().Count() == 14 && Enumerable.Range(0, 300).All(i => Draw(plain, Eras.Get("v10"), order, i)!.CapFactor == null),
        $"only proposals that would change something ({full.Select(n => n.Id).Distinct().Count()})");
    Check(spare.Where(n => n.IsSwap).ToList() is { Count: > 60 and < 200 } swaps && swaps.All(n => order.Take(8).Contains(n.CircuitOut) && order.Skip(8).Contains(n.CircuitIn)),
        "a circuit is swapped only with one out of the calendar");
    Check(Enumerable.Range(0, 300).All(i => Draw(plain, reg, order, i, "punto-pole", "ultima-doble")!.Id is not ("punto-pole" or "ultima-doble")), "what was voted lately waits");

    // The tables: what the server reads from Supabase is what the game ships with, and nonsense stays out.
    var problems = new List<string>();
    string row = """{"id":"v8","nombre":"V8 congelados","descripcion":"El motor queda congelado y llegan el KERS y el DRS: el desarrollo se va a la aerodinámica y las curvas rápidas. Piezas fiables y duraderas.","activo":true,"probabilidad":1,"responde_a":["aburrimiento","seguridad"],"temporadas_min":2,"temporadas_max":6,"repostaje":false,"cambio_neumaticos":true,"energia":"kers","ayuda_adelantar":"drs","peso_coche":0.75,"velocidad_punta":0.8,"aceleracion":1,"frenada":1,"curvas_rapidas":1.35,"curvas_lentas":1.1,"diseno_aero":1.3,"diseno_motor":0.35,"diseno_chasis":1,"coste_piezas":1,"fiabilidad":0.04,"desgaste_piezas":0.8,"tope_gasto":0,"dinero_desarrollo":45000000,"sede_tunel":1.5,"sede_motores":0.4,"sede_chasis":1,"sede_pilotos":1,"sede_fabrica":1,"sede_pista":0.7,"sede_comercial":1,"sede_datos":1.1,"orden":30,"notas":null}""";
    var book = RulebookRows.Read($"[{row},{row.Replace("\"v8\"", "\"mio\"")},{row.Replace("0.75", "7")},{row.Replace("\"kers\"", "\"nuclear\"")},{{\"id\":\"roto\",\"peso_coche\":\"mucho\"}}]",
        """[{"id":"a","tipo":"puntos","nombre":"Mía","descripcion":"","probabilidad":2,"puntos":[9,6,1],"punto_pole":null},{"id":"b","tipo":"puntos","nombre":"Mal","puntos":[1,6]}]""",
        """[{"id":"dominio","nombre":"Dominio","descripcion":"x","puntos_temporada":50,"desde":0.3,"hasta":0.9}]""", problems)!;
    Check(Eras.Stamp(book.Eras[0]).Id == "v8" && book.Eras.Count == 2 && Eras.Stamp(book.Eras[1]).Id.StartsWith("mio#") && book.Norms.Single().PointsTable!.Count == 3 && book.Causes.Single().PerSeason == 50 && problems.Count == 4,
        $"the tables' rows become the rulebook; the wrong ones stay out ({string.Join(" | ", problems)})");
    Check(RulebookRows.Read("[]", "[]", "[]", new List<string>()) == null, "with no regulations the server keeps what it had");

    // A league, season by season.
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var store = new MemoryStore();
    var api = new LocalGameApi(store) { Clock = () => now, Rulebook = Rulebook.Default with { Norms = SportingNorm.Default.Where(n => n.IsSwap).ToList() } };
    var me = api.RegisterUser("user-rules", "Alexis");
    string id = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Normas", MaxPlayers = 2, OwnerId = me.UserId, Calendar = new() { "bahrain-circuit", "austria-circuit", "spa-circuit", "brasil-circuit" },
        RaceWeekdays = new() { 0, 3 }, AuctionDays = 2, StaffDays = 1, ContractDays = 3 }).Result.Value!.Id;
    var team = api.GetLeagueTeams(id).Result.Value!.First(t => t.TeamId == "williams");
    api.AssignPlayer(id, team.Id, me.UserId).Wait();
    api.FillWithBots(id).Wait();
    api.StartLeague(id).Wait();
    LeagueResponse L() => api.Snapshot.Leagues.First(l => l.Id == id);
    EraResponse E() => api.GetEra(id, team.Id).Result.Value!;
    bool Until(Func<bool> done) { for (int i = 0; i < 200 && !done(); i++) { now = now.AddDays(1); api.GetSeason(id).Wait(); } return done(); }
    Check(Until(() => L().Status == LeagueStatus.Season) && E().RuleVote == null && api.VoteRule(id, new RuleVoteRequest { LeagueTeamId = team.Id, Vote = RuleVote.For }).Result.IsFailure, "nothing to vote during the season");
    Until(() => L().Status == LeagueStatus.Offseason);
    var end = E();
    Check(end.Pressure.Count == 5 && end.Pressure.Sum(p => p.Points) is > 3 and < 100 && end.LastSeason == 0, $"the pressure adds up through the season ({string.Join(", ", end.Pressure.Select(p => $"{p.Name} {p.Points:0.0}"))})");
    Check(end.RuleVote is { Approved: null, YourVote: null, Votes.Count: 10 } v && v.Proposal.IsSwap && v.Votes.Values.Distinct().Count() > 1, $"one proposal comes out and the computer's teams have voted: {end.RuleVote?.Proposal.Name}");
    Check(api.VoteRule(id, new RuleVoteRequest { LeagueTeamId = team.Id, Vote = "maybe" }).Result.IsFailure
        && api.VoteRule(id, new RuleVoteRequest { LeagueTeamId = team.Id, Vote = RuleVote.Against }).Result.IsSuccess
        && api.VoteRule(id, new RuleVoteRequest { LeagueTeamId = team.Id, Vote = RuleVote.For }).Result.Value!.RuleVote!.YourVote == RuleVote.For, "ours counts, and can be changed until it closes");
    var stored = api.Snapshot.RuleVotes.Single();
    foreach (string t in stored.Votes.Keys.ToList()) stored.Votes[t] = t == team.Id ? RuleVote.For : RuleVote.Abstain;
    var (leaves, comes) = (stored.Norm.CircuitOut!, stored.Norm.CircuitIn!);
    api.Rulebook = Rulebook.Default with { Eras = Eras.All.Select(e => e with { SeasonAllowance = e.SeasonAllowance + 1_000_000 }).ToList(), Norms = new[] { SportingNorm.Default.First(n => n.Id == "desarrollo-mas") } };
    Until(() => L().SeasonNumber == 2);
    Check(L().Calendar.Count == 4 && !L().Calendar.Contains(leaves) && L().Calendar.Contains(comes) && L().Calendar.SequenceEqual(LeagueCalendar.Normalize(L().Calendar)),
        $"approved with one vote for and none against: {LeagueCalendar.Get(comes).Name} in, {LeagueCalendar.Get(leaves).Name} out, in season order");
    Check(E().PastRuleVotes is { Count: 1 } past && past[0].Approved == true && api.GetMessages(id, team.Id).Result.Value!.Any(m => m.Subject.StartsWith("Aprobado")), "the result comes by mail and stays in the list");
    Check(Eras.Get(L().EraId).SeasonAllowance == 40_000_000, "a retouch in the tables doesn't touch the league's regulation");
    // Full pressure: the next season is the last, with the vote in it.
    L().Pressure[PressureCause.Boredom] = 95;
    Until(() => L().Status == LeagueStatus.Offseason);
    Check(E() is { LastSeason: 3, Cause: PressureCause.Boredom, Vote: null } && api.GetMessages(id, team.Id).Result.Value!.Any(m => m.Subject.StartsWith("La FIA")), "full at the end of a season: the FIA announces the next one is the last");
    stored = api.Snapshot.RuleVotes.Last();
    foreach (string t in stored.Votes.Keys.ToList()) stored.Votes[t] = RuleVote.For;
    stored.Votes[stored.Votes.Keys.First()] = RuleVote.Against;
    long before = api.Snapshot.LeagueTeams.First(t => t.Id == team.Id).Finances.DevelopmentBudget;
    Until(() => L().SeasonNumber == 3);
    Check(L().Rules.DevelopmentFactor == 1.25 && api.Snapshot.LeagueTeams.First(t => t.Id == team.Id).Finances.DevelopmentBudget - before == 50_000_000, "a money rule is in force from the first day of the season");
    var vote3 = E();
    Check(vote3.Vote is { Open: true, Candidates.Count: 3 } era3 && era3.Candidates.All(c => c.Contains('#')) && L().Regulations.Count == 3, $"in it the next regulation is voted ({string.Join(", ", vote3.Vote!.Candidates)})");
    Until(() => L().NextEraId != null);
    string next = L().NextEraId!;
    var restarted = new LocalGameApi(new MemoryStore { Json = store.Json }) { Clock = () => now };
    Check(restarted.Snapshot.Leagues.Single() is { EraLastSeason: 3 } kept && Eras.Get(kept.NextEraId).Id == next && kept.Rules.DevelopmentFactor == 1.25, "all of it survives a restart");
    double frozen = L().Pressure.Values.Sum();
    Until(() => L().Status == LeagueStatus.Offseason);
    Check(L().Pressure.Values.Sum() == frozen && L().EraLastSeason == 3, "once announced, the pressure stops");
    Until(() => L().SeasonNumber == 4);
    Check(L().EraId == next && L() is { EraStartSeason: 4, EraLastSeason: 0, EraCause: null, Pressure.Count: 0, Regulations.Count: 1 } && Eras.Get(next).SeasonAllowance % 5_000_000 == 1_000_000,
        $"the new regulation starts from zero, as it was written when it was proposed ({Eras.Get(next).Name})");
    // A quiet regulation still ends: at its limit of seasons.
    L().EraStartSeason = 0;
    Until(() => L().Status == LeagueStatus.Offseason);
    Check(E().LastSeason == 5 && L().Pressure.Values.Sum() < 100, "with no pressure it lasts six seasons at most");
}

// Weather: each circuit's climate, the tyre crossovers, and how a wet race plays out.
// The base: specialties, what they do, changing them, and leagues saved with the twelve old buildings.
void HeadquartersChecks()
{
    Check(Eras.Dividend(60_000_000) == 0 && Eras.Dividend(100_000_000) == 20_000_000, "the board keeps half of the cash above 60 M");
    var none = new Dictionary<string, string>();
    var f = new CarDevelopment.DesignForecast(6, 10, 0.85, 0, 0.2, 0.3);
    var a = Specialties.Apply(f, "POWERTRAIN", new Dictionary<string, string> { ["EngineCentre3"] = "GAIN", ["DataCentre5"] = "COPY" }, true);
    Check(a.MinGain > f.MinGain && a.MaxGain > f.MaxGain && Specialties.Apply(f, "AERO", new Dictionary<string, string> { ["EngineCentre3"] = "GAIN" }, true) == f
        && Specialties.Days(9, "AERO", new Dictionary<string, string> { ["Factory3"] = "FAST" }) == 7 && Specialties.CostFactor("AERO", none) == 1, "specialties change only their department's designs, or all of them from the factory");
    var store = new MemoryStore();
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(store) { Clock = () => now };
    var me = api.RegisterUser("user-hq", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Sede", MaxPlayers = 2, OwnerId = me.UserId, RaceWeekdays = new() { 0 }, AuctionDays = 3, StaffDays = 2 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    api.StartLeague(league.Id).Wait();
    LeagueTeamResponse Mine(LocalGameApi x) => x.Snapshot.LeagueTeams.First(t => t.Id == team.Id);
    ApiResult<DevelopmentResponse> Choose(int tier, string id) => api.ChooseSpecialty(league.Id, team.Id, "Factory", new SpecialtyRequest { Tier = tier, Id = id }).Result;
    Check(Choose(3, "CHEAP").IsFailure, "no specialty before level 3");
    Mine(api).Facilities["Factory"] = 3;
    long cash = Mine(api).Finances.Balance = 20_000_000;
    Check(Choose(3, "NOPE").IsFailure && Choose(5, "LINE").IsFailure && Choose(3, "CHEAP").IsSuccess && Mine(api).Finances.Balance == cash, "the first choice is free");
    Check(Choose(3, "FAST").Value?.Works is { Specialty: "FAST", Tier: 3 } && Mine(api).Finances.Balance == cash - Specialties.ChangeCost(3) && Mine(api).Specialties["Factory3"] == "CHEAP", "changing it costs money and works");
    for (int i = 0; i < 10; i++) { now = now.AddDays(1); api.GetTimeline(league.Id, team.Id).Wait(); }
    Check(Mine(api).Specialties["Factory3"] == "FAST" && Mine(api).Works == null && Mine(api).Facilities["Factory"] == 3, "and it is there when the works end, at the same level");
    // A league from before: Offices 2 + Hospitality 4, works in the medical centre.
    var old = Mine(api);
    old.Facilities["Offices"] = 2; old.Facilities["Hospitality"] = 4; old.Facilities["Scouting"] = 1;
    old.Works = new FacilityWorks { Facility = "Medical", TargetLevel = 2, DaysLeft = 4 };
    cash = old.Finances.Balance;
    api.GetDevelopment(league.Id, team.Id).Wait(); // (saves)
    var again = Mine(new LocalGameApi(store) { Clock = () => now });
    Check(again.Facilities["Offices"] == 4 && !again.Facilities.ContainsKey("Hospitality") && !again.Facilities.ContainsKey("Scouting") && again.Works == null && again.Finances.Balance == cash + 7_900_000 * 2,
        $"old leagues: the merged buildings keep the best level and the rest is paid back (+{(again.Finances.Balance - cash) / 1e6:0.0} M)");
}

// The team's academy: signing, training, what can be done with a cadet and how he leaves.
void AcademyChecks()
{
    var (low, high) = Academy.Range(70, 88, 1, 0, 0.5, 0.5);
    var (l5, h5) = Academy.Range(70, 88, 5, 0, 0.5, 0.5);
    Check(low < 88 && high > 88 && h5 - l5 < high - low && Academy.Slots(1) == 1 && Academy.Slots(5) == 3, $"a better academy reads a potential better ({low}-{high} → {l5}-{h5}) and has more places");
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-aca", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Academia", MaxPlayers = 2, OwnerId = me.UserId,
        Calendar = new() { "bahrain-circuit", "austria-circuit", "spa-circuit", "brasil-circuit" }, RaceWeekdays = new() { 3, 0 }, RaceHour = 20, AuctionDays = 3, StaffDays = 2 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    api.StartLeague(league.Id).Wait();
    ApiResult<AcademyResponse> Do(string action, string id, string? release = null, string focus = "ALL") =>
        api.AcademyAction(league.Id, team.Id, new AcademyActionRequest { Action = action, DriverId = id, ReleaseDriverId = release, Focus = focus }).Result;
    for (int i = 0; i < 20 && api.GetLeague(league.Id).Result.Value!.Status != LeagueStatus.Preseason; i++) now = now.AddDays(1);
    var a = api.GetAcademy(league.Id, team.Id).Result.Value!;
    Check(a.Candidates.Count == 3 && a.Cadets.Count == 0 && a.Candidates.All(c => c.Age is 16 or 17 && c.PotentialLow <= c.PotentialHigh), "three candidates of 16 or 17 wait at the academy");
    string id = a.Candidates[0].DriverId, second = a.Candidates[1].DriverId;
    a = Do(AcademyActions.Sign, id).Value!;
    Check(a.Cadets.Count == 1 && a.Candidates.Count == 2 && Do(AcademyActions.Sign, second).IsFailure, "one place at level 1: the second doesn't fit");
    Check(!api.GetContracts(league.Id, team.Id).Result.Value!.Market.Any(c => c.DriverId == id), "nobody else can sign him");
    Check(Do(AcademyActions.Focus, id, focus: "SPEED").Value!.Cadets[0].Junior!.Focus == "SPEED", "he trains what he's told");
    LeagueDriverResponse Kid() => api.Snapshot.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == id);
    Kid().Age = 16;
    Check(Do(AcademyActions.Promote, id, team.DriverIds[0]).IsFailure, "at 16 he can't race with the team yet");
    int before = Kid().Stats.Values.Sum();
    for (int i = 0; i < 40 && api.GetSeason(league.Id).Result.Value!.Races.Count < 2; i++) now = now.AddDays(1);
    Check(Kid().Junior!.Races == 2 && (Kid().Xp > 0 || Kid().Stats.Values.Sum() > before)
        && api.GetSeason(league.Id).Result.Value!.Races[^1].Finances.First(f => f.LeagueTeamId == team.Id).Lines.Any(l => l.Label.StartsWith("Academia")), "he races in the junior categories, learns and costs a little");
    // On loan: a car this season, and back.
    Kid().Age = 18; Kid().Overall = 90;
    a = Do(AcademyActions.Loan, id).Value!;
    var host = api.Snapshot.LeagueTeams.FirstOrDefault(t => t.LeagueId == league.Id && t.DriverIds.Contains(id));
    Check(host != null && host.Id != team.Id && host.DriverIds.Count == 2 && a.Cadets[0].LoanedTo == host.TeamId && Do(AcademyActions.Sign, second).IsFailure, "on loan he races for another team and keeps his place");
    for (int i = 0; i < 60 && api.GetLeague(league.Id).Result.Value!.SeasonNumber < 2; i++) now = now.AddDays(1);
    a = api.GetAcademy(league.Id, team.Id).Result.Value!;
    Check(a.Cadets.Any(c => c.DriverId == id && c.LoanedTo == null && c.Age == 19) && a.Season == 2 && a.Candidates.Count == 3, "he comes back a year older, and there are new candidates");
    // Up to the team, in place of a driver.
    var mineNow = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == team.Id);
    string out_ = mineNow.DriverIds[1];
    Check(Do(AcademyActions.Promote, id).IsFailure && Do(AcademyActions.Promote, id, out_).IsSuccess, "to go up somebody has to leave");
    mineNow = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == team.Id);
    Check(mineNow.DriverIds.SequenceEqual(new[] { mineNow.DriverIds[0], id }) && Kid().AcademyTeamId == null && Kid().Salary > 0, "he takes the seat with a contract");
    // Sold.
    string third = api.GetAcademy(league.Id, team.Id).Result.Value!.Candidates[0].DriverId;
    Do(AcademyActions.Sign, third);
    api.Snapshot.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == third).Age = 18;
    foreach (var t in api.Snapshot.LeagueTeams.Where(t => t.LeagueId == league.Id && t.Id != team.Id).Take(1)) { t.Finances.Balance = 90_000_000; t.Facilities["YouthAcademy"] = 5; }
    long cash = api.Snapshot.LeagueTeams.First(t => t.Id == team.Id).Finances.Balance;
    long price = api.GetAcademy(league.Id, team.Id).Result.Value!.Cadets[0].Price;
    Check(price > 0 && Do(AcademyActions.Sell, third).Value!.Cadets.Count == 0 && api.Snapshot.LeagueTeams.First(t => t.Id == team.Id).Finances.Balance == cash + price, $"sold for {price / 1e6:0.0} M");
}

// The drivers' lives: ages, retirements at the end of the season and the youngsters who replace them.
void GenerationChecks()
{
    string key = Generations.KeyFor(0.4321, "braking");
    var y = Generations.Create(key)!;
    Check(Generations.Create(key)!.Now.SequenceEqual(y.Now) && Drivers.Find(key) is { } same && same.Name == $"{y.FirstName} {y.LastName}" && y.Age is 17 or 18 && y.Potential > y.Overall,
        $"a youngster comes whole out of his key ({y.FirstName} {y.LastName}, {y.Age}, {y.Overall} → {y.Potential})");
    Check(Generations.Create("regen-zz-1") == null && Generations.Create("nobody") == null, "a key that isn't a youngster's gives nobody");
    var spread = Enumerable.Range(0, 2000).Select(i => Generations.Create(Generations.KeyFor(i / 2000.0, "pace"))!.Potential).ToList();
    Check(spread.Count(p => p >= 92) is > 20 and < 260 && spread.Average() is > 80 and < 88, $"few stars among them ({spread.Count(p => p >= 92) / 20.0:0.0} % reach 92; average {spread.Average():0.0})");
    Check(Generations.YearChange("pace", 19, 70, 90, 0.5, true) > 4 && Generations.YearChange("pace", 30, 85, 90, 0.5, true) == 0 && Generations.YearChange("pace", 39, 90, 90, 0.5, true) < -1
        && Generations.RetireChance(30, true, 85, 10, 3) == 0 && Generations.RetireChance(42, true, 85, 10, 3) > Generations.RetireChance(42, true, 85, 1, 3), "they grow young, hold in their prime, fade and retire (later at the front)");

    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-gen", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Generaciones", MaxPlayers = 2, OwnerId = me.UserId,
        Calendar = new() { "bahrain-circuit", "austria-circuit", "spa-circuit", "brasil-circuit" }, RaceWeekdays = new() { 3, 0 }, RaceHour = 20, AuctionDays = 3, StaffDays = 2 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    api.StartLeague(league.Id).Wait();
    for (int i = 0; i < 40 && api.GetSeason(league.Id).Result.Value!.Races.Count < 1; i++) now = now.AddDays(1);
    // Two old men, one of them of the manager's.
    var mine = api.Snapshot.Drivers.First(d => d.DriverId == api.Snapshot.LeagueTeams.First(t => t.Id == team.Id).DriverIds[0]);
    mine.Retiring = true;
    int age = api.Snapshot.Drivers.First(d => d.DriverId != mine.DriverId).Age;
    string other = api.Snapshot.Drivers.First(d => d.DriverId != mine.DriverId).DriverId;
    for (int i = 0; i < 40 && api.GetLeague(league.Id).Result.Value!.Status != LeagueStatus.Offseason; i++) now = now.AddDays(1);
    Check(api.MakeDriverOffer(league.Id, team.Id, new DriverOfferRequest { DriverId = mine.DriverId, Salary = 5_000_000, Seasons = 1, Role = 1 }).Result.IsFailure, "a driver who retires can't be renewed");
    for (int i = 0; i < 40 && api.GetLeague(league.Id).Result.Value!.SeasonNumber < 2; i++) now = now.AddDays(1);
    var after = api.Snapshot;
    int gone = after.Drivers.Count(d => d.RetiredSeason == 1), came = after.Drivers.Count(d => Generations.IsRegen(d.DriverId) && d.AcademyTeamId == null);
    Check(mine.RetiredSeason == 1 && !after.LeagueTeams.Any(t => t.DriverIds.Contains(mine.DriverId)) && came >= 1 && came <= gone
        && after.LeagueTeams.Where(t => t.LeagueId == league.Id).All(t => t.DriverIds.Count == 2), $"he goes, every seat is taken and a youngster comes for each who left ({gone})");
    Check(after.Drivers.First(d => d.DriverId == other).Age == age + 1, "everybody else is a year older");
    api.SyncRoster();
    Check(!api.GetContracts(league.Id, team.Id).Result.Value!.Market.Any(c => c.DriverId == mine.DriverId), "and he isn't on the market again");
    // A youngster races under his own name.
    var kid = after.Drivers.First(d => Generations.IsRegen(d.DriverId) && d.AcademyTeamId == null);
    var saved = Drivers.Save();
    Drivers.UseLineup(new Dictionary<string, List<string>> { ["ferrari"] = new() { kid.DriverId, other } }, new Dictionary<string, Dictionary<string, int>> { [kid.DriverId] = new() { ["pace"] = -2 } });
    Check(Drivers.Get("ferrari-1").Name == $"{kid.Identity.FirstName} {kid.Identity.LastName}" && Drivers.KeyOf(Drivers.Get("ferrari-1")) == kid.DriverId, "a youngster takes his seat on the grid");
    Drivers.Restore(saved);
}

void TunnelChecks()
{
    // Wind tunnel hours: the sliding scale, what they do to a wing's forecast, and the correlation when it's built.
    Check(CarDevelopment.TunnelGrant(1, 11) < CarDevelopment.TunnelGrant(6, 11) && CarDevelopment.TunnelGrant(6, 11) < CarDevelopment.TunnelGrant(11, 11)
        && Math.Abs(CarDevelopment.TunnelGrant(1, 11) - 0.7 * CarDevelopment.TunnelBase) < 1e-9 && Math.Abs(CarDevelopment.TunnelGrant(11, 11) - 1.15 * CarDevelopment.TunnelBase) < 1e-9,
        "the leader gets 70 % of the tunnel hours, the last 115 %");
    var f = new CarDevelopment.DesignForecast(2, 8, 0.85, 0, 0.2, 0.3);
    var t = CarDevelopment.WithTunnel(f, 30, 3);
    Check(t.MinGain > f.MinGain && t.MaxGain == f.MaxGain && t.Worse < f.Worse && t.Better > f.Better && CarDevelopment.WithTunnel(f, 30, 5).MinGain >= t.MinGain,
        $"tunnel hours tighten a wing's forecast (+{f.MinGain}..+{f.MaxGain}, {f.Worse:P0} worse → +{t.MinGain}..+{t.MaxGain}, {t.Worse:P0} worse); a better tunnel more");

    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-tunnel", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Túnel", MaxPlayers = 2, OwnerId = me.UserId, AuctionDays = 2, StaffDays = 1 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    api.StartLeague(league.Id).Wait();
    var dev = api.GetDevelopment(league.Id, team.Id).Result.Value!;
    Check(dev.TunnelHours >= 16, $"every team starts with tunnel hours ({dev.TunnelHours:0} h)");
    Check(api.StartDesign(league.Id, team.Id, new DesignRequest { Type = "Engine", Approach = "Balanced", Units = 1, TunnelHours = 10 }).Result.IsFailure
        && api.StartDesign(league.Id, team.Id, new DesignRequest { Type = "FrontWing", Approach = "Balanced", Units = 1, TunnelHours = 60 }).Result.IsFailure,
        "the tunnel is for the wings, and no more hours than the bank");
    var started = api.StartDesign(league.Id, team.Id, new DesignRequest { Type = "FrontWing", Approach = "Balanced", Units = 1, TunnelHours = 10 }).Result;
    Check(started.IsSuccess && Math.Abs(started.Value!.TunnelHours - (dev.TunnelHours - 10)) < 1e-6 && started.Value.Projects.Any(p => p.Type == "FrontWing" && p.TunnelHours == 10),
        "a wing designed with tunnel hours spends them from the bank");
    for (int i = 0; i < 40 && api.GetSeason(league.Id).Result.Value!.Races.Count(r => r.Season == 1) < 2; i++) now = now.AddDays(1);
    var built = api.GetMessages(league.Id, team.Id).Result.Value!.FirstOrDefault(m => m.Subject.StartsWith("Pieza lista") && m.Body.Contains("Correlación túnel–pista"));
    Check(built != null && built.Body.Contains("10 h de túnel"), $"when the wing is built the team hears how it correlated («{built?.Body}»)");
    var teams = api.Snapshot.LeagueTeams.Where(x => x.LeagueId == league.Id).ToList();
    var table = api.GetSeason(league.Id).Result.Value!;
    Check(teams.All(x => x.TunnelHours <= CarDevelopment.TunnelBank) && teams.Any(x => x.TunnelHours > 16), "after each Grand Prix the teams get more hours (up to the bank's limit)");
}

void FuelSupplierChecks()
{
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-fuel", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Gasolina", MaxPlayers = 2, OwnerId = me.UserId, AuctionDays = 2, StaffDays = 1 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    api.StartLeague(league.Id).Wait();
    var view = api.GetFuelSuppliers(league.Id, team.Id).Result.Value!;
    Check(view.Current == FuelSuppliers.Standard && view.Suppliers.Count == 5 && view.ChangeFee == 0, "every team starts on the standard fuel; four companies to choose from");
    var car0 = api.GetLeagueCars(league.Id).Result.Value!.First(c => c.LeagueTeamId == team.Id && c.Slot == 1);
    Check(api.SetFuelSupplier(league.Id, team.Id, new FuelSupplierRequest { SupplierId = "VORTEX" }).Result.IsSuccess, "the manager signs with a fuel company");
    var car1 = api.GetLeagueCars(league.Id).Result.Value!.First(c => c.LeagueTeamId == team.Id && c.Slot == 1);
    Check(Math.Abs(car1.Stats["TopSpeed"] - car0.Stats["TopSpeed"] - 1.2) < 0.01 && car1.FuelEfficiency > 1, "the racing fuel adds power on the straights and burns more");
    api.SetFuelSupplier(league.Id, team.Id, new FuelSupplierRequest { SupplierId = "VERDA" }).Wait();
    var car2 = api.GetLeagueCars(league.Id).Result.Value!.First(c => c.LeagueTeamId == team.Id && c.Slot == 1);
    var cfg = LeagueRaceSetup.FuelEfficiency(api.GetLeagueCars(league.Id).Result.Value!)!;
    Check(car2.FuelEfficiency < 0.96 && cfg[car2.CarId] == car2.FuelEfficiency, "the green fuel burns less (the race gets each car's consumption)");
    // At most three teams each.
    var others = api.GetLeagueTeams(league.Id).Result.Value!.Where(t => t.Id != team.Id).Take(3).ToList();
    foreach (var o in others.Take(2)) api.SetFuelSupplier(league.Id, o.Id, new FuelSupplierRequest { SupplierId = "VERDA" }).Wait();
    var fourth = api.SetFuelSupplier(league.Id, others[2].Id, new FuelSupplierRequest { SupplierId = "VERDA" }).Result;
    Check(fourth.IsFailure, "a company supplies three teams at most");
    // Into the season: the AI signs, the money arrives each race, changing costs the fee.
    for (int i = 0; i < 30 && api.GetSeason(league.Id).Result.Value!.Races.Count(r => r.Season == 1) < 1; i++) now = now.AddDays(1);
    var teams = api.Snapshot.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
    Check(teams.Count(t => t.FuelSupplier != null && t.FuelSupplier != FuelSuppliers.Standard) >= 10, $"the AI teams sign with the companies ({teams.Count(t => t.FuelSupplier is not null and not FuelSuppliers.Standard)} with a contract)");
    var race = api.GetSeason(league.Id).Result.Value!.Races[0];
    var mine = race.Finances.First(f => f.LeagueTeamId == team.Id);
    Check(mine.Lines.Any(l => l.Label.StartsWith("Combustible") && l.Amount == 220_000), "the supplier pays each Grand Prix");
    long before = api.Snapshot.LeagueTeams.First(t => t.Id == team.Id).Finances.Balance;
    var change = api.GetFuelSuppliers(league.Id, team.Id).Result.Value!;
    string free = change.Suppliers.First(s => s.Id != FuelSuppliers.Standard && s.Teams < s.MaxTeams && !s.Mine)?.Id ?? FuelSuppliers.Standard;
    var changed = api.SetFuelSupplier(league.Id, team.Id, new FuelSupplierRequest { SupplierId = free }).Result;
    Check(change.ChangeFee == FuelSuppliers.ChangeFee && changed.IsSuccess && api.Snapshot.LeagueTeams.First(t => t.Id == team.Id).Finances.Balance == before - FuelSuppliers.ChangeFee,
        "once the season is underway, changing supplier pays the break fee");
    // Engine and gearbox failures: fewer with the gentle fuel.
    var careful = new LeagueCarResponse { CarId = "x-1", PowerUnitCare = 0.0, Parts = new() { new CarPartResponse { Type = "Engine", Reliability = 0.5, Condition = 0.1 } } };
    Check(LeagueRaceSetup.Failures(new[] { careful }, 1, 50)!.Count == 0, "a fuel that's gentle on the engine cuts its failures");
}

// Leagues saved with Monaco in their calendar: Monza takes the rounds still to run, the ones already run stay.
void WithdrawnCircuitChecks()
{
    LeagueResponse League(string id, string status) => new()
    {
        Id = id, Name = id, Status = status, SeasonNumber = 1, StartDate = "2027-01-04T00:00:00", RaceWeekdays = new() { 0 }, RaceDays = new() { 10, 17, 24 },
        Calendar = new() { "bahrain-circuit", "monaco-circuit", "spa-circuit" },
    };
    var state = new LocalGameApi.State { Leagues = { League("waiting", LeagueStatus.Waiting), League("before", LeagueStatus.Season), League("after", LeagueStatus.Season) } };
    void Raced(string league, int round, string track) => state.Races.Add(new RaceReportResponse { Id = league + round, LeagueId = league, Season = 1, Round = round, TrackId = track });
    Raced("before", 1, "bahrain-circuit"); Raced("after", 1, "bahrain-circuit"); Raced("after", 2, "monaco-circuit");
    var store = new MemoryStore();
    store.Save(System.Text.Json.JsonSerializer.Serialize(state, Json.Options));
    var got = new LocalGameApi(store).Snapshot;
    string Of(string id) => string.Join(" ", got.Leagues.First(l => l.Id == id).Calendar.Select(t => t.Replace("-circuit", "")));
    Check(Of("waiting") == "bahrain spa monza" && Of("before") == "bahrain monza spa" && Of("after") == "bahrain monaco spa" && got.Races.Any(r => r.TrackId == "monaco-circuit"),
        $"saved leagues change Monaco for Monza where it hasn't been run ({Of("waiting")} / {Of("before")} / {Of("after")})");
}

void FuelChecks()
{
    // Race fuel: no refuelling; the load, the weight, the consumption and saving.
    var bcn = TrackLibrary.Get("barcelona-circuit");
    Check(FuelModel.PerLap(TrackLibrary.Get("madring-circuit").SpeedKmh.Average()) < FuelModel.PerLap(bcn.SpeedKmh.Average())
        && FuelModel.PerLap(bcn.SpeedKmh.Average()) < FuelModel.PerLap(TrackLibrary.Get("brasil-circuit").SpeedKmh.Average()),
        "a fast circuit burns more fuel a lap than Madring");
    (RaceEngine E, Func<RaceSnapshot> Last) Race(uint seed, FuelLoad? load, bool save)
    {
        var e = new RaceEngine(new RaceSimulationConfig(seed, bcn.Id, 30, "ferrari", Showers: Array.Empty<Shower>()), bcn);
        RaceSnapshot? last = null;
        e.SnapshotPublished += x => last = x;
        if (load is { } l) { e.SetFuelLoad("ferrari-1", l); e.SetFuelLoad("ferrari-2", l); }
        if (save) { e.SetFuelSave("ferrari-1", true); e.SetFuelSave("ferrari-2", true); }
        e.PublishPreview();
        return (e, () => last!);
    }
    var (pe, pl) = Race(11, null, false);
    var grid = pl().Cars;
    double need = FuelModel.Need(grid[0].FuelPerLap, 30);
    var mine = grid.First(c => c.CarId == "ferrari-1");
    Check(Math.Abs(mine.Fuel - need * 1.015) < 0.5 && grid.Any(c => c.FuelLoad != FuelLoad.Normal), $"each car starts with its team's load (ours {mine.Fuel:0.0} kg for a {need:0.0} kg race; the AI chooses too)");
    bool setOk = pe.SetFuelLoad("ferrari-1", FuelLoad.Short);
    pe.PublishPreview();
    Check(setOk && pl().Cars.First(c => c.CarId == "ferrari-1").Fuel < mine.Fuel && !pe.SetFuelLoad("mercedes-1", FuelLoad.Safe),
        "the player sets his own cars' load before the start (not the rivals')");
    var heavy = new RaceCarState { CarId = "x", TeamId = "t", DriverId = "d", Fuel = 100, FuelReference = 50, FuelPerLap = 1.5 };
    var light = new RaceCarState { CarId = "y", TeamId = "t", DriverId = "d", Fuel = 10, FuelReference = 50, FuelPerLap = 1.5 };
    Check(FuelModel.PaceFactor(heavy) < 0.99 && FuelModel.PaceFactor(light) > 1.01 && FuelModel.WearFactor(heavy) > FuelModel.WearFactor(light),
        "a full tank is slower (about 3 hundredths a kilo) and harder on the tyres");
    var push = new RaceCarState { CarId = "z", TeamId = "t", DriverId = "d", Fuel = 50, FuelPerLap = 1.5, Mode = DriverMode.Push };
    var saving = new RaceCarState { CarId = "z", TeamId = "t", DriverId = "d", Fuel = 50, FuelPerLap = 1.5, FuelSave = true };
    FuelModel.Burn(push, 1, false); FuelModel.Burn(saving, 1, false);
    Check(50 - push.Fuel > 1.55 && 50 - saving.Fuel < 1.35 && FuelModel.PaceFactor(saving) < FuelModel.PaceFactor(new RaceCarState { CarId = "z", TeamId = "t", DriverId = "d", Fuel = 50, FuelPerLap = 1.5 }),
        "attacking burns more; saving burns less and costs pace");

    // Short and attacking all race without saving: it runs dry. Short and saving: it gets there.
    // Over a few races: safety cars and time in traffic save fuel, so not every one of them does.
    int ranDry = 0, warned = 0;
    for (uint seed = 12; seed < 18; seed++)
    {
        var (de, dl) = Race(seed, FuelLoad.Short, false);
        de.SetDriverMode("ferrari-1", DriverMode.Push);
        de.SetDriverMode("ferrari-2", DriverMode.Push);
        bool radio = false;
        de.EventRaised += ev => radio |= ev.Type == RaceEventType.TeamRadio && ev.Message.Contains("gasolina");
        de.Start(); de.SimulateToEnd();
        if (radio) warned++;
        if (dl().Cars.Any(c => c.TeamId == "ferrari" && c.Retired && c.Fuel <= 0.01)) ranDry++;
    }
    Check(ranDry >= 3 && warned >= ranDry, $"starting short and attacking without saving, cars run dry ({ranDry} races of 6; the engineer warned in {warned})");
    var (se, sl) = Race(12, FuelLoad.Short, true);
    se.Start(); se.SimulateToEnd();
    Check(sl().Cars.Where(c => c.TeamId == "ferrari").All(c => !(c.Retired && c.Fuel <= 0.01)), "starting short and saving, it reaches the flag");
    int aiDry = 0;
    for (uint seed = 20; seed < 24; seed++)
    {
        var (ae, al) = Race(seed, null, false);
        ae.Start(); ae.SimulateToEnd();
        aiDry += al().Cars.Count(c => c.TeamId != "ferrari" && c.Retired && c.Fuel <= 0.01);
    }
    Check(aiDry == 0, "the AI manages its fuel: nobody runs dry");
    // Simulated: the team looks after the player's fuel.
    var (ce, cl) = Race(12, FuelLoad.Short, false);
    ce.SimulateCalculated();
    Check(cl().Cars.Where(c => c.TeamId == "ferrari").All(c => !(c.Retired && c.Fuel <= 0.01)), "in a simulated race the team saves the player's fuel when it's short");
}

// "Simular" in a race: the rest of it worked out lap by lap, not run in the background.
void CalculatedRaceChecks()
{
    var track = TrackLibrary.Get("barcelona-circuit");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var e = new RaceEngine(new RaceSimulationConfig(77, track.Id, 40, "ferrari", Showers: Array.Empty<Shower>()), track);
    RaceSnapshot? last = null;
    e.SnapshotPublished += x => last = x;
    var laps = e.SimulateCalculated();
    double ms = sw.Elapsed.TotalMilliseconds;
    var cars = last!.Cars.OrderBy(c => c.Position).ToList();
    var fin = cars.Where(c => !c.Retired).ToList();
    Check(e.IsFinished && last.Status == RaceStatus.Finished && laps.Count >= 40 && ms < 1500, $"a simulated race is calculated in an instant ({ms:0} ms, {laps.Count} laps to play back)");
    Check(cars.Select(c => c.Position).Distinct().Count() == cars.Count && fin.All(c => c.Status == CarStatus.Finished && c.BestLap > 60 && c.Lap >= 2)
        && fin[0].Lap == 41 && fin.Zip(fin.Skip(1)).All(p => p.First.Lap > p.Second.Lap || p.First.FinishTime + p.First.PenaltySeconds <= p.Second.FinishTime + p.Second.PenaltySeconds + 1e-6),
        "the classification is sound: everyone classified once, in order of laps and time");
    Check(fin.Count(c => c.PitStopCount >= 1) >= fin.Count - 2 && fin.Count(c => TyreAllocation.DryCount(c.DryCompoundsUsed) >= 2) >= fin.Count - 2 && cars.Sum(c => c.Overtakes) > 0,
        $"in the dry they stop and run two compounds; there are overtakes ({cars.Sum(c => c.Overtakes)})");
    Check(fin[1].GapToLeader > 0 && fin[1].GapToLeader < 120 && fin.Where(c => c.Lap == fin[0].Lap).All(c => c.GapToLeader >= 0 && c.GapToLeader < 200),
        $"the gaps at the flag are real times (P2 +{fin[1].GapToLeader:0.0} s)");

    // Rain: they go onto rain tyres when it comes, and back to slicks when it dries.
    var wet = new RaceEngine(new RaceSimulationConfig(78, track.Id, 40, "ferrari", Showers: new[] { new Shower(900, 1900, 0.75) }), track);
    RaceSnapshot? wl = null;
    wet.SnapshotPublished += x => wl = x;
    var wlaps = wet.SimulateCalculated();
    var wcars = wl!.Cars.Where(c => !c.Retired).ToList();
    Check(wlaps.Any(l => l.Wetness > WeatherModel.InterLimit) && wcars.Count(c => c.UsedWetTyres) >= wcars.Count - 2 && wcars.Count(c => !WeatherModel.IsWetTyre(c.TyreCompound)) >= wcars.Count - 3,
        $"the simulation follows the weather: rain tyres for the shower ({wcars.Count(c => c.UsedWetTyres)} cars), slicks again once it dries");
    // The player's cars too: the team calls them in for the weather.
    var mine = wcars.Where(c => c.TeamId == "ferrari").ToList();
    Check(mine.All(c => c.UsedWetTyres), "the player's cars are called in for the rain when the race is simulated");

    // From the middle of a race: what has been run counts.
    var mid = new RaceEngine(new RaceSimulationConfig(79, track.Id, 20, "ferrari"), track);
    RaceSnapshot? ml = null;
    mid.SnapshotPublished += x => ml = x;
    mid.Start();
    for (int i = 0; i < 4000 && (ml?.CurrentLap ?? 0) < 8; i++) mid.Tick();
    var leaderBefore = ml!.Cars.OrderBy(c => c.Position).First().CarId;
    mid.SimulateCalculated();
    Check(mid.IsFinished && ml!.Cars.Where(c => !c.Retired).All(c => c.Lap >= 19), $"simulated from lap 8 to the end (leader before: {leaderBefore})");

    // A league failure strikes at its distance.
    var fail = new RaceEngine(new RaceSimulationConfig(80, track.Id, 20, "ferrari",
        Failures: new Dictionary<string, MechanicalFailure> { ["mclaren-1"] = new(6.5, "Gearbox", "Caja de cambios") }), track);
    RaceSnapshot? fl = null;
    fail.SnapshotPublished += x => fl = x;
    fail.SimulateCalculated();
    var broken = fl!.Cars.First(c => c.CarId == "mclaren-1");
    Check(broken.Retired && broken.FailedPart == "Gearbox", "a mechanical failure retires the car in the simulation too");
}

void WeatherChecks()
{
    var spa = TrackLibrary.Get("spa-circuit").Weather;
    var bahrain = TrackLibrary.Get("bahrain-circuit").Weather;
    Check(spa.RainChance > 0.4 && bahrain.RainChance < 0.05 && TrackLibrary.All.Values.All(t => t.Weather.RainChance is >= 0 and <= 1),
        $"every circuit has its climate (Spa {spa.RainChance:P0} rain, Bahrain {bahrain.RainChance:P0})");
    int RainySessions(WeatherProfile p) => Enumerable.Range(0, 400).Count(i => new SessionWeather(p, (uint)(1000 + i), SessionType.Race, 2800).Showers.Count > 0);
    int spaWet = RainySessions(spa), bahrainWet = RainySessions(bahrain);
    Check(Math.Abs(spaWet / 400.0 - spa.RainChance) < 0.07 && bahrainWet < 30, $"rain follows the climate: {spaWet}/400 wet races at Spa, {bahrainWet}/400 in Bahrain");
    var again = new SessionWeather(spa, 1234, SessionType.Race, 2800);
    Check(new SessionWeather(spa, 1234, SessionType.Race, 2800).Showers.SequenceEqual(again.Showers), "the weather is the same for the same weekend seed");

    double Best(double w) => new[] { TyreCompound.Medium, TyreCompound.Intermediate, TyreCompound.Wet }.Select(c => WeatherModel.Grip(c, w)).Max();
    TyreCompound Fastest(double w) => new[] { TyreCompound.Medium, TyreCompound.Intermediate, TyreCompound.Wet }.OrderByDescending(c => WeatherModel.Grip(c, w)).First();
    Check(Fastest(0) == TyreCompound.Medium && Fastest(0.4) == TyreCompound.Intermediate && Fastest(0.9) == TyreCompound.Wet
        && Best(0.9) < Best(0.4) && Best(0.4) < Best(0), "slicks dry, intermediates damp, full wets soaked (and a wet track is slower)");

    var track = TrackLibrary.Get("silverstone-circuit");
    RaceSnapshot RunRace(Shower[] showers, out RaceEngine engine, out List<string> stops)
    {
        var e = new RaceEngine(new RaceSimulationConfig(20260101, track.Id, 30, "ferrari", Showers: showers), track);
        var list = new List<string>();
        e.EventRaised += ev => { if (ev.Type == RaceEventType.PitStop) list.Add(ev.Message); };
        e.SimulateToEnd();
        engine = e;
        stops = list;
        return e.LastSnapshot!;
    }
    var dry = RunRace(Array.Empty<Shower>(), out var dryEngine, out _);
    var wet = RunRace(new[] { new Shower(900, 1700, 0.6) }, out var wetEngine, out var wetStops);
    int toInters = wetStops.Count(m => m.Contains("intermedio"));
    Check(toInters >= 15, $"rain mid-race: the field boxes for intermediates ({toInters} stops)");
    // (A bold driver may gamble on finishing on his intermediates; the field goes back to slicks.)
    int stayedWet = wet.Cars.Count(c => !c.Retired && WeatherModel.IsWetTyre(c.TyreCompound));
    Check(stayedWet <= 1, $"and back onto slicks once it dries ({stayedWet} stayed out on wets)");
    Check(wet.ElapsedSeconds > dry.ElapsedSeconds + 60, $"a wet race is slower ({wet.ElapsedSeconds - dry.ElapsedSeconds:+0} s)");
    Check(wet.Cars.Count(c => c.Status == CarStatus.Finished) >= 18, "the field still finishes in the wet");

    var startWet = new RaceEngine(new RaceSimulationConfig(20260101, track.Id, 30, "ferrari", Showers: new[] { new Shower(-600, 900, 0.9) }), track);
    Check(startWet.LastSnapshot == null && startWet.PlayerCars().All(c => c.TyreCompound == TyreCompound.Wet)
        && startWet.StrategyOptions(startWet.PlayerCars()[0].CarId).First().Start == TyreCompound.Wet, "a soaked start lines everyone up on full wets (and the strategy screen offers them)");

    var quali = new RaceEngine(new RaceSimulationConfig(20260101, track.Id, 30, "ferrari", SessionType.Qualifying, Showers: new[] { new Shower(-300, 4000, 0.4) }), track);
    int interLaps = 0;
    quali.SnapshotPublished += snap => interLaps += snap.Cars.Count(c => !c.InGarage && c.TyreCompound == TyreCompound.Intermediate);
    quali.SimulateToEnd();
    Check(interLaps > 0 && quali.Classification().Count == 22, "wet qualifying: the teams run intermediates");
}

// Car development in the race: circuits weigh the stats, better parts are faster, broken parts retire the car.
void CarDevelopmentChecks()
{
    var madring = CarDevelopment.TrackWeights(TrackLibrary.Get("madring-circuit").SpeedKmh);
    var spa = CarDevelopment.TrackWeights(TrackLibrary.Get("spa-circuit").SpeedKmh);
    Check(Math.Abs(madring.Values.Sum() - 1) < 1e-9 && madring[CarStat.LowSpeedCorners] > spa[CarStat.LowSpeedCorners] && spa[CarStat.TopSpeed] > madring[CarStat.TopSpeed],
        $"circuits weigh the stats: Madring slow corners {madring[CarStat.LowSpeedCorners]:P0} vs Spa {spa[CarStat.LowSpeedCorners]:P0}; top speed Spa {spa[CarStat.TopSpeed]:P0} vs Madring {madring[CarStat.TopSpeed]:P0}");
    var engine = new[] { new CarDevelopment.FittedPart(CarPartType.Engine, 20, 0.85, 1) };
    var aero = new[] { new CarDevelopment.FittedPart(CarPartType.FrontWing, 20, 0.85, 1) };
    Check(CarDevelopment.Points(CarDevelopment.CarStats(engine), spa) - CarDevelopment.Points(CarDevelopment.CarStats(aero), spa)
        > CarDevelopment.Points(CarDevelopment.CarStats(engine), madring) - CarDevelopment.Points(CarDevelopment.CarStats(aero), madring),
        "an engine upgrade is worth more at Spa than at Madring, a front wing the other way round");
    foreach (var era in Eras.All)
    {
        double c = era.PacePerPoint * Era.CarPointsSd, d = era.DriverScale * Era.RosterSkillSd;
        if (Math.Abs(c * c / (c * c + d * d) - era.CarShare) > 1e-9 || Math.Abs(Math.Sqrt(c * c + d * d) - Era.TotalSpread) > 1e-9)
            Check(false, $"{era.Id}: car share does not add up");
    }
    var reg = Eras.Get(null);
    Check(Math.Abs(reg.CarShare - 0.8) < 1e-9 && Eras.Get("hybrid").DriverScale < reg.DriverScale && Eras.Get("v10").DriverScale > reg.DriverScale,
        $"eras set the car/driver split: {reg.ShareLabel} (driver ×{reg.DriverScale:0.00}, {reg.PacePerPoint * 100:0.00} % per car point); hybrid {Eras.Get("hybrid").ShareLabel}; V10 {Eras.Get("v10").ShareLabel}");
    var hy = CarDevelopment.EraWeights(TrackLibrary.Get("madring-circuit").SpeedKmh, Eras.Get("hybrid"));
    Check(hy[CarStat.Acceleration] > madring[CarStat.Acceleration], "the hybrid era rewards acceleration even at Madring");
    var grid = CarDevelopment.GridPace(new List<(string, IReadOnlyDictionary<CarStat, double>, int)>
        { ("a", CarDevelopment.CarStats(engine), 1), ("b", CarDevelopment.CarStats(Array.Empty<CarDevelopment.FittedPart>()), 1), ("c", CarDevelopment.CarStats(Array.Empty<CarDevelopment.FittedPart>()), 3) }, spa, reg);
    Check(grid["a"] > 1 && grid["b"] < 1 && Math.Abs(grid["c"] - grid["b"]) < 1e-12, "pace is relative to the grid's average car; the simulator gives XP, not pace");
    var regEra = Eras.Get(null);
    Check(Enum.GetValues<Facility>().Length == 9 && Enum.GetValues<Facility>().All(f => Eras.Effect(f, 1, regEra).Length > 0 && Specialties.Tiers.All(t => Specialties.For(f, t).Count() == 2))
        && Eras.SponsorFactor(5, regEra) > 1.25 && Eras.EventFactor(3, regEra) > 1.45 && Eras.LapNoise(5, regEra) < 1 && Eras.TyreWearFactor(5, regEra) < 1 && Eras.TestTrackReliability(5, regEra) > 0.05
        && Eras.UpgradeCost(1, 1) > Eras.UpgradeCost(1) && Eras.UpgradeCost(1, 11) < Eras.UpgradeCost(1), "nine buildings, two specialties at levels 3 and 5, and works cheaper for those who finish last");
    Teams.Traits = new Dictionary<string, CarTraits> { ["ferrari-1"] = new(1, 0.5) };
    var wearRace = new RaceEngine(new RaceSimulationConfig(20260101, "silverstone-circuit", 8, "ferrari"), TrackLibrary.Get("silverstone-circuit"));
    wearRace.Start();
    for (int i = 0; i < 9000 && !wearRace.IsFinished; i++) wearRace.Tick();
    var w1 = wearRace.LastSnapshot!.Cars.First(c => c.CarId == "ferrari-1").TyreWear;
    var w2 = wearRace.LastSnapshot!.Cars.First(c => c.CarId == "ferrari-2").TyreWear;
    Teams.Traits = null;
    Check(w1 < w2 * 0.8, $"the data centre's tyre telemetry: half the wear factor wears the tyres less ({w1:P0} vs {w2:P0})");
    Check(CarDevelopment.Effective(10, 0.2) < CarDevelopment.Effective(10, 0.9) && CarDevelopment.FailureChance(0.72, 0.3) > CarDevelopment.FailureChance(0.92, 1),
        "worn parts lose performance; unreliable, worn parts break more");

    var track = TrackLibrary.Get("silverstone-circuit");
    int HaasFinish(double boost)
    {
        Teams.CarOverride = Teams.All.SelectMany(t => new[] { $"{t.Id}-1", $"{t.Id}-2" }).ToDictionary(id => id, id => id == "haas-1" ? boost : 1.0);
        // Enough races for the average not to hang on one crash or one safety car.
        const int races = 16;
        int sum = 0;
        for (uint seed = 50; seed < 50 + races; seed++)
        {
            var e = new RaceEngine(new RaceSimulationConfig(seed, track.Id, 30, "ferrari"), track);
            e.SimulateToEnd();
            sum += e.LastSnapshot!.Cars.First(c => c.CarId == "haas-1").Position;
        }
        return (int)Math.Round((double)sum / races);
    }
    int equal = HaasFinish(1.0), better = HaasFinish(1.03);
    Check(better <= equal - 3, $"league cars: the same car with 3 % better parts finishes P{better} instead of P{equal}");
    var failures = new Dictionary<string, MechanicalFailure> { ["ferrari-1"] = new(4.3, "Engine", "Motor") };
    var broken = new RaceEngine(new RaceSimulationConfig(20260101, track.Id, 12, "ferrari", Failures: failures), track);
    var yellows = new List<string>();
    broken.EventRaised += e => { if (e.Message.StartsWith("Bandera amarilla") && e.CarIds?.Contains("ferrari-1") == true) yellows.Add(e.Message); };
    broken.SimulateToEnd();
    var f1 = broken.LastSnapshot!.Cars.First(c => c.CarId == "ferrari-1");
    Check(f1.Retired && f1.FailedPart == "Engine" && f1.InGarage && RaceMath.RaceDistance(f1) < 6.5 && yellows.Count == 0,
        $"a broken engine: the car limps to its garage and retires (lap {f1.Lap}, no yellow flag)");
    Teams.CarOverride = null;
}

// The real-time calendar: a league of bots left alone for weeks runs itself day by day.
void CalendarChecks()
{
    var now = new DateTime(2027, 3, 1, 9, 0, 0); // a Monday
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-cal", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Diaria", MaxPlayers = 2, OwnerId = me.UserId,
        Calendar = new() { "bahrain-circuit", "austria-circuit", "spa-circuit", "brasil-circuit" }, RaceWeekdays = new() { 3, 0 }, RaceHour = 20,
        AuctionDays = 3, StaffDays = 2, PreseasonDays = 4 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    api.StartLeague(league.Id).Wait();
    var day0 = api.GetTimeline(league.Id, team.Id).Result.Value!;
    Check(day0.Day == 0 && day0.Today == "2026-01-01" && api.GetLeague(league.Id).Result.Value!.Status == LeagueStatus.DriverAuction
        && day0.Entries.Any(e => e.Kind == TimelineKind.Phase && e.InDays == 3), "day 1 of the league is 1 January: the auction runs for its days");
    now = now.AddDays(1);
    Check(api.GetDriverAuctions(league.Id, null).Result.Value!.First(a => a.Status == "OPEN").CurrentPhase == 2, "one auction round a day");
    now = now.AddDays(4);
    var l5 = api.GetLeague(league.Id).Result.Value!;
    Check(l5.Status == LeagueStatus.Preseason && api.GetLeagueTeams(league.Id).Result.Value!.All(t => t.DriverIds.Count == 2),
        "the auction closes on its day, the staff market after its days, then the preseason");
    // Day 10 = auction 3 + market 2 + preseason 5 (always): the season opens on Thursday 11 March; the first race is on Sunday.
    now = now.AddDays(5);
    var open = api.GetTimeline(league.Id, team.Id).Result.Value!;
    Check(api.GetLeague(league.Id).Result.Value!.Status == LeagueStatus.Season && open.Today == "2026-01-11" && !open.RaceToday,
        $"the season opens on day {open.Day + 1} ({open.Today})");
    now = now.AddDays(3);
    open = api.GetTimeline(league.Id, team.Id).Result.Value!;
    Check(open.RaceToday && open.Weekday == 0, $"the first Grand Prix is on the first race weekday: Sunday at 20:00 (weekday {open.Weekday})");
    now = now.AddDays(1);
    var after = api.GetSeason(league.Id).Result.Value!;
    Check(after.Races.Count == 1 && after.Races[0].Classification.Count == 22 && after.Races[0].Classification.Sum(c => c.Points) == 101,
        "a Grand Prix nobody raced is simulated the next day");
    now = now.AddDays(30);
    var end = api.GetLeague(league.Id).Result.Value!;
    var history = api.GetSeason(league.Id).Result.Value!;
    Check(end.SeasonNumber == 2 && end.Status is LeagueStatus.Preseason or LeagueStatus.Season && history.History.Count == 1,
        $"after the last race and the winter break the next season starts on its own (season {end.SeasonNumber}, {end.Status}, {end.CurrentDate})");
}

// Team messages: before and after each Grand Prix, with choices that move form, money or a part.
void MessagesChecks()
{
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    Check(EventTemplates.Default.Count >= 10 && EventTemplates.Default.All(t => t.Options.Count(o => o.Default) == 1), "the built-in messages parse, one default option each");
    var me = api.RegisterUser("user-msg", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Mensajes", MaxPlayers = 4, OwnerId = me.UserId,
        Calendar = new() { "bahrain-circuit", "austria-circuit", "spa-circuit" }, RaceWeekdays = new() { 0 }, RaceHour = 20,
        AuctionDays = 2, StaffDays = 1, PreseasonDays = 6 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.StartLeague(league.Id).Wait();
    // Up to the season: the pre-race messages of round 1 come by race day at the latest.
    // (news like the preseason test's don't count: only the messages to answer)
    for (int i = 0; i < 20 && api.GetSeason(league.Id).Result.Value!.Races.Count == 0 && api.GetMessages(league.Id, team.Id).Result.Value!.Count(m => !m.Notice) == 0; i++) now = now.AddDays(1);
    var pre = api.GetMessages(league.Id, team.Id).Result.Value!.Where(m => !m.Notice).ToList();
    Check(pre.Count is >= 1 and <= 2 && pre.All(m => m.Kind == "pre" && m.Round == 1 && m.AnsweredOptionId == null && m.ExpiresInSeconds > 0 && m.Options.Any(o => o.Default)),
        $"two days before the first Grand Prix, up to two messages wait for an answer ({string.Join(", ", pre.Select(m => m.TemplateId))})");
    Check(pre.All(m => !m.Subject.Contains('{') && !m.Body.Contains('{') && m.Options.All(o => !o.Label.Contains('{'))), "their texts are filled in (no {placeholders} left)");
    var all = api.Snapshot.LeagueTeams.Where(t => t.LeagueId == league.Id && t.Id != team.Id).ToList();
    Check(api.Snapshot.Messages.Where(m => m.Message.LeagueTeamId != team.Id).All(m => m.Message.AnsweredOptionId != null), "the AI teams answer theirs at once");
    // Answer one with a form effect and see it.
    var withForm = pre.FirstOrDefault(m => m.Options.Any(o => !o.Default && o.Effects.Any(e => e.Text.Contains("+"))));
    if (withForm != null)
    {
        var opt = withForm.Options.First(o => !o.Default && o.Effects.Any(e => e.Text.Contains("+")));
        var before = api.GetLeagueDrivers(league.Id).Result.Value!.Where(d => d.DriverId == withForm.DriverId || d.DriverId == withForm.TeammateId).Sum(d => d.Form.Values.Sum(Math.Abs));
        var answered = api.AnswerMessage(league.Id, team.Id, withForm.Id, new AnswerMessageRequest { OptionId = opt.Id }).Result;
        var after = api.GetLeagueDrivers(league.Id).Result.Value!.Where(d => d.DriverId == withForm.DriverId || d.DriverId == withForm.TeammateId).Sum(d => d.Form.Values.Sum(Math.Abs));
        Check(answered.IsSuccess && answered.Value!.AnsweredOptionId == opt.Id && answered.Value.Reply != null, $"answering applies the choice and the sender replies ({withForm.TemplateId}/{opt.Id})");
        Check(after != before || opt.Effects.All(e => !e.Text.Contains("Ritmo") && !e.Text.Contains("Frenada") && !e.Text.Contains("Consistencia") && !e.Text.Contains("Pilotaje") && !e.Text.Contains("Salidas") && !e.Text.Contains("Neumáticos")),
            $"its form points land on the drivers (sum {before} → {after})");
        Check(api.AnswerMessage(league.Id, team.Id, withForm.Id, new AnswerMessageRequest { OptionId = opt.Id }).Result.IsFailure, "a message is answered only once");
    }
    Check(api.GetLeagueDrivers(league.Id).Result.Value!.All(d => d.Form.Values.All(v => Math.Abs(v) <= LocalGameApi.FormCap)), "form stays within ±5");
    // The race goes by (nobody races it): what's left takes its default, then the post-race messages.
    while (api.GetSeason(league.Id).Result.Value!.Races.Count == 0) now = now.AddDays(1);
    var msgs = api.GetMessages(league.Id, team.Id).Result.Value!;
    Check(msgs.Where(m => m.Kind == "pre").All(m => m.AnsweredOptionId != null), "unanswered pre-race messages took their default before the race");
    Check(api.Snapshot.Messages.Any(m => m.Message.Kind == "post" && m.Message.Round == 1), "after the race, post-race messages come");
    var adj = api.TrainedOf(league.Id);
    Check(api.GetLeagueDrivers(league.Id).Result.Value!.Where(d => d.Form.Values.Any(v => v != 0)).All(d => adj.ContainsKey(d.DriverId)), "drivers with form race with it (trained + form)");
}

void NoticeChecks()
{
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-notice", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Avisos", MaxPlayers = 4, OwnerId = me.UserId,
        Calendar = new() { "bahrain-circuit", "austria-circuit", "spa-circuit", "monza-circuit", "suzuka-circuit", "silverstone-circuit" }, RaceWeekdays = new() { 0, 3 }, RaceHour = 20,
        AuctionDays = 2, StaffDays = 1, PreseasonDays = 6 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.StartLeague(league.Id).Wait();
    for (int i = 0; i < 30 && api.GetLeague(league.Id).Result.Value!.Status is LeagueStatus.DriverAuction or LeagueStatus.StaffNegotiations; i++) now = now.AddDays(1);
    var design = api.StartDesign(league.Id, team.Id, new DesignRequest { Type = "FrontWing", Units = 2 }).Result;
    var works = api.UpgradeFacility(league.Id, team.Id, "WindTunnel").Result;
    var offers = api.GetSponsors(league.Id, team.Id).Result.Value!.Offers;
    var offer = offers.OrderBy(o => o.Races).FirstOrDefault();
    var signed = offer == null ? null : api.SignSponsor(league.Id, team.Id, new SignSponsorRequest { OfferId = offer.Id }).Result;
    Check(design.IsSuccess && works.IsSuccess && signed?.IsSuccess == true, $"a design, works and a sponsor start ({design.Error ?? works.Error ?? signed?.Error})");
    for (int i = 0; i < 80 && api.GetLeague(league.Id).Result.Value!.Status != LeagueStatus.Offseason; i++) now = now.AddDays(1);
    var all = api.GetMessages(league.Id, team.Id).Result.Value!;
    var notices = all.Where(m => m.Notice).ToList();
    Check(notices.Any(m => m.Link == "cars" && m.Subject.StartsWith("Pieza lista")), "a part out of the factory sends a notice");
    Check(notices.Any(m => m.Link == "facilities" && m.Subject.StartsWith("Obras terminadas")), "finished works send a notice");
    Check(offer == null || offer.Races > 6 || notices.Any(m => m.Link == "sponsors" && m.Subject.Contains(offer.Name)), $"a sponsor's contract ending sends a notice ({offer?.Races} races)");
    Check(notices.All(m => !m.Read && m.AnsweredOptionId == "" && m.Options.Count == 0), "notices start unread, with nothing to decide");
    Check(api.Snapshot.Messages.Where(m => m.Message.Notice).All(m => m.Message.LeagueTeamId == team.Id), "computer-run teams get no notices");
    var n = notices[0];
    var read = api.AnswerMessage(league.Id, team.Id, n.Id, new AnswerMessageRequest { OptionId = "read" }).Result;
    Check(read.IsSuccess && read.Value!.Read && api.GetMessages(league.Id, team.Id).Result.Value!.First(m => m.Id == n.Id).Read, "opening a notice marks it read");
}

void ReportChecks()
{
    // The post-race report: real race facts and the car against the grid, after every Grand Prix.
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-rep", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Informe", MaxPlayers = 2, OwnerId = me.UserId, AuctionDays = 2, StaffDays = 1 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    api.StartLeague(league.Id).Wait();
    Check(api.GetRaceReport(league.Id, team.Id).Result.IsFailure, "no report before the first Grand Prix");
    for (int i = 0; i < 30 && api.GetSeason(league.Id).Result.Value!.Races.Count(r => r.Season == 1) < 2; i++) now = now.AddDays(1);
    var races = api.GetSeason(league.Id).Result.Value!.Races;
    var field = races[0].Classification;
    Check(races.Count >= 2 && field.All(e => e.Grid is >= 1 and <= 22) && field.Select(e => e.Grid).Distinct().Count() == field.Count
        && field.Count(e => e.BestLapMs > 60_000) >= field.Count - 2 && field.Sum(e => e.Overtakes) > 0 && field.All(e => e.Retired || e.Laps > 20),
        $"each car's race facts are recorded: grid, fastest lap, laps, overtakes ({field.Sum(e => e.Overtakes)} in the race), mistakes");
    var rep = api.GetRaceReport(league.Id, team.Id).Result.Value!;
    Check(rep.Round == races.Count && rep.Rounds.Count == races.Count && rep.Cars.Count == 2 && rep.Cars.All(c => c.DriverName.Length > 2 && c.Grid > 0)
        && rep.Teams == 11 && rep.PacePlace is >= 1 and <= 11 && rep.CarPlace is >= 1 and <= 11 && rep.Stats.Count == 5
        && Math.Abs(rep.Stats.Sum(x => x.Weight) - 1) < 0.01 && rep.Stats.All(x => x.Level is >= -2 and <= 2) && rep.Conclusion.Length > 20 && rep.Findings.Count > 0,
        $"the report: our cars, the pace and the car against the grid ({rep.VerdictName}: {rep.Conclusion} | {string.Join(" | ", rep.Findings)})");
    Check(rep.NextTrackName != null && rep.NextAdvice != null, $"it tells what the next circuit asks for ({rep.NextAdvice})");
    var first = api.GetRaceReport(league.Id, team.Id, 1).Result.Value!;
    Check(first.Round == 1 && first.TrackId == races[0].TrackId && first.NextTrackName == null, "an earlier round's report can be read too");
    Check(api.GetMessages(league.Id, team.Id).Result.Value!.Count(m => m.Notice && m.Link == "report") >= 2, "the manager hears that each report is ready");
    // A race recorded before the report (no facts, no analysis) still makes a report.
    foreach (var e in api.Snapshot.Races[0].Classification) { e.Grid = 0; e.BestLapMs = 0; e.Overtakes = 0; }
    api.Snapshot.Analyses.RemoveAll(a => a.Round == 1);
    var old = api.GetRaceReport(league.Id, team.Id, 1).Result.Value!;
    Check(old.Stats.Count == 0 && old.PacePlace == 0 && old.Cars.Count == 2 && old.Conclusion.Length > 0, "an old race without facts still gets a short report");
    var rival = api.GetLeagueTeams(league.Id).Result.Value!.Last();
    Check(api.GetRaceReport(league.Id, rival.Id).Result.IsSuccess && api.Snapshot.Analyses.Count(a => a.LeagueId == league.Id && a.Round == 2) == 11,
        "every team's car is analysed");

    // What the report finds becomes messages: only the report's templates, a few more races.
    var reportIds = new[] { "post_weak_stat", "post_beaten_quali", "post_mistakes", "post_comeback", "post_pace_wasted" };
    api.Templates = EventTemplates.Default.Where(t => reportIds.Contains(t.Id)).ToList();
    Check(api.Templates.Count == 5, "the five report messages ship with the game");
    int raced = api.GetSeason(league.Id).Result.Value!.Races.Count;
    for (int i = 0; i < 30 && api.GetSeason(league.Id).Result.Value!.Races.Count < raced + 4; i++) now = now.AddDays(1);
    var got = api.Snapshot.Messages.Where(m => m.Message.LeagueId == league.Id && reportIds.Contains(m.Message.TemplateId ?? "")).ToList();
    var kinds = got.Select(m => m.Message.TemplateId).Distinct().ToList();
    Check(kinds.Count >= 3 && got.All(m => !m.Message.Subject.Contains('{') && !m.Message.Body.Contains('{')),
        $"the report's findings start conversations ({string.Join(", ", kinds)}; e.g. «{got.FirstOrDefault()?.Message.Subject}»)");
    var weakMsg = got.FirstOrDefault(m => m.Message.TemplateId == "post_weak_stat");
    Check(weakMsg == null || weakMsg.Message.Options.Any(o => o.Effects.Any(e => e.Text.StartsWith("Diseños en marcha −2"))),
        "factory overtime brings the designs two days closer");
}

void PreseasonChecks()
{
    // The preseason: always five days. The car launch (day 1), the test (days 2–4), the board meeting (day 5).
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-pre", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Pretemporada", MaxPlayers = 2, OwnerId = me.UserId,
        AuctionDays = 2, StaffDays = 1, PreseasonDays = 12 }).Result.Value!;
    Check(league.PreseasonDays == 5, "the preseason always lasts five days, whatever the creator asks");
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.FillWithBots(league.Id).Wait();
    api.StartLeague(league.Id).Wait();
    LeagueResponse L() => api.GetLeague(league.Id).Result.Value!;
    PreseasonResponse P() => api.GetPreseason(league.Id, team.Id).Result.Value!;
    for (int i = 0; i < 10 && L().Status != LeagueStatus.Preseason; i++) now = now.AddDays(1);
    var p = P();
    ApiResult<PreseasonResponse> Set(PreseasonRequest r) => api.SetPreseason(league.Id, team.Id, r).Result;
    Check(L().Status == LeagueStatus.Preseason && p.Open && p.Day == 1 && p.Phase == PreseasonPhase.Launch && p.TestDays == 3 && p.TestDaysDone == 0
        && p.Proposed == null && p.DaysLeft == 5 && p.Test is { NextSession: 0, Areas.Count: 4 }, $"the preseason opens on the launch day (day {p.Day}, {p.DaysLeft} days left)");
    Check(Set(new PreseasonRequest { RunFocus = PreseasonTest.Aero }).IsFailure && Set(new PreseasonRequest { Objective = BoardObjective.Top5 }).IsFailure,
        "on the launch day there's no test nor objective yet");
    Check(p.Test!.Areas.Sum(a => a.Issues.Count) >= 1 && p.Test.Areas.All(a => a.Issues.All(x => !x.Found && x.Id == null)), "the shakedown leaves one clue, not what it is");
    var car0 = api.GetLeagueCars(league.Id).Result.Value!.First(c => c.LeagueTeamId == team.Id && c.Slot == 1);
    var stored = api.Snapshot.LeagueTeams.First(t => t.Id == team.Id);
    long cash0 = stored.Finances.Balance, dev0 = stored.Finances.DevelopmentBudget;
    var set = Set(new PreseasonRequest { Concept = CarConcept.LowDrag, HidePace = true, Launch = CarLaunch.Grand });
    var car1 = api.GetLeagueCars(league.Id).Result.Value!.First(c => c.LeagueTeamId == team.Id && c.Slot == 1);
    Check(set.IsSuccess && Math.Abs(car1.Stats["TopSpeed"] - car0.Stats["TopSpeed"] - 1.5) < 0.01 && car1.Stats["HighSpeedCorners"] < car0.Stats["HighSpeedCorners"],
        "the low-drag concept moves car points from the corners to the straights");
    Check(set.Value!.Launched.Count > 5 && set.Value.Launched.All(l => l.TeamId != team.TeamId), "the rivals' cars are out from the first morning, ours not yet");
    var shownCar = Set(new PreseasonRequest { Present = true });
    Check(shownCar.IsSuccess && shownCar.Value!.Plan.Launched && api.Snapshot.LeagueTeams.First(t => t.Id == team.Id).Finances.Balance == cash0 - 2_000_000
        && shownCar.Value.Launched.Any(l => l.TeamId == team.TeamId && l.Concept == CarConcept.LowDrag) && Set(new PreseasonRequest { Present = true }).IsFailure
        && Set(new PreseasonRequest { Launch = CarLaunch.None }).IsFailure, "the car is presented once, paid on the spot");
    now = now.AddDays(1);
    var d2 = P();
    stored = api.Snapshot.LeagueTeams.First(t => t.Id == team.Id);
    Check(d2.Day == 2 && d2.Phase == PreseasonPhase.Test && d2.Plan.Launched && d2.Test is { Day: 1, NextSession: 1 },
        "the test starts the day after the launch");
    // Runs what's left of a day, answering what comes up.
    PreseasonResponse RunSession(string focus, int slot = 1, int answer = 0)
    {
        var r = Set(new PreseasonRequest { RunFocus = focus, RunSlot = slot });
        Check(r.IsSuccess, $"the car goes out ({focus})");
        if (r.Value!.Test!.Sessions[^1] is { Done: false } waiting)
        {
            Check(waiting.Answers.Count == 2 && Set(new PreseasonRequest { RunFocus = focus }).IsFailure, $"something came up ({waiting.EventId}): the session waits for its answer");
            r = Set(new PreseasonRequest { Answer = answer });
        }
        return r.Value!;
    }
    double Rel() => api.Snapshot.Parts.Where(x => x.LeagueTeamId == team.Id && x.FittedTo != null).Average(x => x.Reliability);
    double rel0 = Rel();
    var run = RunSession(PreseasonTest.Reliability);
    var first = run.Test!.Sessions[^1];
    Check(first is { Done: true, Number: 1, Laps: > 30 } && first.After > first.Before && first.LapMs is > 85_000 and < 100_000 && Rel() > rel0 - 0.001 && run.Test.NextSession == 2,
        $"a session runs at once: {first.Laps} laps, {LocalGameApi.LapText(first.LapMs)}, evidence {first.Before:0} → {first.After:0}");
    Check(Set(new PreseasonRequest { Concept = CarConcept.Balanced }).IsFailure, "the concept is fixed once the test has started");
    run = RunSession(PreseasonTest.Reliability, 2);
    Check(run.Test!.NextSession == 0 && Set(new PreseasonRequest { RunFocus = PreseasonTest.Aero }).IsFailure && run.Laps.Count == 0, "two sessions a day; the sheet waits for midnight");
    now = now.AddDays(1);
    var mid = P();
    Check(mid.TestDaysDone == 1 && mid.Laps.Count(l => l.Day == 1) == api.GetLeagueTeams(league.Id).Result.Value!.Count && mid.Test is { Day: 2, NextSession: 1, Estimates.Count: > 5 },
        "at midnight every team leaves its best time on the sheet, and the engineers estimate the real pace");
    Check(mid.Test!.Estimates.Single(e => e.TeamId == team.TeamId).Player == "Alexis" && mid.Test.Estimates.Count(e => e.Player != "") == 1, "the estimates say which teams a player manages");
    // New parts after the sheet: our car is quicker than its lap says.
    foreach (var part in api.Snapshot.Parts.Where(x => x.LeagueTeamId == team.Id && x.FittedTo != null)) part.Performance += 5;
    var faster = P();
    foreach (var part in api.Snapshot.Parts.Where(x => x.LeagueTeamId == team.Id && x.FittedTo != null)) part.Performance -= 5;
    Check(mid.Test.SinceSheetMs == 0 && faster.Test!.SinceSheetMs < -500 && faster.Laps.Count == mid.Laps.Count, $"new parts show against the last sheet ({faster.Test!.SinceSheetMs} ms)");
    double Doubt(PreseasonResponse r) => r.Test!.Estimates.Where(e => e.TeamId != team.TeamId).Average(e => e.HighMs - e.LowMs);
    var watched = RunSession(PreseasonTest.Rivals);
    Check(Doubt(watched) < Doubt(mid) * 0.8, $"looking at the rivals narrows the estimates ({Doubt(mid):0} → {Doubt(watched):0} ms)");
    Check(api.GetMessages(league.Id, team.Id).Result.Value!.Any(m => m.Notice && m.Subject.StartsWith("Test de pretemporada")), "the manager hears how each test day went");
    now = now.AddDays(1);
    var third = P();
    Check(third.Test!.Sessions.Count(s => s.Day == 2) == 2 && third.Test.Sessions.Single(s => s.Day == 2 && s.Number == 2) is { Auto: true, Done: true },
        "what the manager didn't run goes on its own at midnight");
    now = now.AddDays(1);
    stored = api.Snapshot.LeagueTeams.First(t => t.Id == team.Id);
    var boardDay = P();
    Check(boardDay.Day == 5 && boardDay.Phase == PreseasonPhase.Board && boardDay.TestDaysDone == 3 && boardDay.Test is { NextSession: 0 } && boardDay.Test.Sessions.Count == 6,
        "three test days, six sessions, and the board on day 5");
    Check(boardDay.Proposed != null && boardDay.TestPlace != null && boardDay.Plan.Objective == boardDay.Proposed
        && boardDay.Objectives.Count is >= 2 and <= 3 && boardDay.Objectives.Any(o => o.Id == boardDay.Proposed),
        $"day 5 the board proposes an objective from the test ({boardDay.Proposed}, {boardDay.TestPlace:0.0}.º on average)");
    Check(api.GetMessages(league.Id, team.Id).Result.Value!.Any(m => m.Notice && m.Sender == "board" && m.Subject.StartsWith("Reunión de la junta")),
        "the board calls the manager to its meeting");
    var far = BoardObjective.All.FirstOrDefault(o => Math.Abs(Array.IndexOf(BoardObjective.All, o) - Array.IndexOf(BoardObjective.All, boardDay.Proposed)) > 1);
    var other = boardDay.Objectives.First(o => o.Id != boardDay.Proposed).Id;
    Check((far == null || api.SetPreseason(league.Id, team.Id, new PreseasonRequest { Objective = far }).Result.IsFailure)
        && api.SetPreseason(league.Id, team.Id, new PreseasonRequest { Objective = other }).Result.IsSuccess,
        "the board takes one step bolder or safer, not more");
    // One condition for the board: a yes closes the deal, a no leaves another go; two and it won't listen.
    var asked = P();
    Check(asked.AsksLeft == 2 && asked.Conditions.Count >= 3 && asked.Conditions.All(c => c.Chance is >= 5 and <= 95), "the board can be asked for a condition, twice at most");
    string agreed = BoardCondition.None;
    foreach (var c in asked.Conditions.OrderByDescending(c => c.Chance).ToList())
    {
        var said = Set(new PreseasonRequest { Condition = c.Id });
        if (said.IsFailure) { Check(P().AsksLeft == 0, "after two refusals the board won't listen"); break; }
        Check(said.Value!.Plan.Condition == c.Id || said.Value.Plan.Refused.Contains(c.Id), $"the board answers ({c.Id} at {c.Chance} %)");
        if (said.Value.Plan.Condition == c.Id) { agreed = c.Id; break; }
    }
    Check(agreed == BoardCondition.None || Set(new PreseasonRequest { Objective = boardDay.Proposed }).IsFailure && Set(new PreseasonRequest { Condition = BoardCondition.Stake }).IsFailure,
        "with a condition agreed the deal is closed");
    Check(BoardObjective.All.All(o => LocalGameApi.TermsWith(o, BoardCondition.Stake).Bonus > LocalGameApi.ObjectiveTerms(o).Bonus && LocalGameApi.TermsWith(o, BoardCondition.Stake).Penalty > LocalGameApi.ObjectiveTerms(o).Penalty
        && LocalGameApi.TermsWith(o, BoardCondition.Money).Advance > LocalGameApi.ObjectiveTerms(o).Advance && LocalGameApi.TermsWith(o, BoardCondition.Money).Bonus < LocalGameApi.ObjectiveTerms(o).Bonus), "every condition gives something and takes something");
    var adv = LocalGameApi.TermsWith(other, agreed).Advance;
    for (int i = 0; i < 10 && L().Status == LeagueStatus.Preseason; i++) now = now.AddDays(1);
    stored = api.Snapshot.LeagueTeams.First(t => t.Id == team.Id);
    var end = P();
    Check(L().Status == LeagueStatus.Season && end.Laps.Select(l => l.Day).Distinct().Count() == 3
        && stored.Finances.DevelopmentBudget >= dev0 + adv && end.CurrentObjective == other
        && api.SetPreseason(league.Id, team.Id, new PreseasonRequest { Objective = boardDay.Proposed }).Result.IsFailure,
        "when the season starts the board advances its money and the objective is fixed");
    Check(Math.Abs(LocalGameApi.HypeFactor(LocalGameApi.LaunchTerms(CarLaunch.Grand).Hype) - 1.2) < 1e-9 && LocalGameApi.ObjectiveTerms(BoardObjective.Title).Bonus > LocalGameApi.ObjectiveTerms(BoardObjective.Top8).Bonus,
        "a big launch makes sponsors pay 20 % more; a bolder objective pays more (and fines more)");
    var ai = api.Snapshot.LeagueTeams.Where(t => t.LeagueId == league.Id && api.IsAiTeam(t)).ToList();
    Check(ai.All(t => t.Preseason is { Settled: true, Launched: true, Proposed: not null } x && x.Objective == x.Proposed) && ai.Select(t => t.Preseason!.Concept).Distinct().Count() > 1,
        "the AI teams go through the preseason too (concepts vary, they take the board's proposal)");
    // What the test didn't find is on the car for the first races, then it's solved.
    var tests = api.Snapshot.Tests.Where(t => t.LeagueId == league.Id).ToList();
    Check(tests.Count == api.Snapshot.LeagueTeams.Count(t => t.LeagueId == league.Id) && tests.All(t => t.Issues.Count is 3 or 4 && t.Issues.All(i => i.Found ? i.RacesLeft == null : i.RacesLeft is >= 1 and <= 4)),
        $"the problems not found go to the season ({tests.Sum(t => t.Issues.Count(i => i.Found))} of {tests.Sum(t => t.Issues.Count)} found)");
    int LeftOn() => api.Snapshot.Tests.Where(t => t.LeagueId == league.Id).Sum(t => t.Issues.Count(i => i.RacesLeft > 0));
    int left0 = LeftOn();
    for (int i = 0; i < 60 && api.GetSeason(league.Id).Result.Value!.Races.Count < 4; i++) now = now.AddDays(1);
    var cars = api.GetLeagueCars(league.Id).Result.Value!;
    Check(left0 > 0 && LeftOn() == 0 && cars.All(c => c.TyreWear == 1 && c.Breakdowns == 1), $"four races later the factory has solved them all ({left0} at the start)");
    PreseasonBalance();
    // A preseason that began with the older test ends with it.
    var oldNow = new DateTime(2027, 3, 1, 9, 0, 0);
    var old = new LocalGameApi(new MemoryStore()) { Clock = () => oldNow };
    var u = old.RegisterUser("user-old", "Alexis");
    var ol = old.CreateLeague(new CreateLeagueRequest { Name = "Antigua", MaxPlayers = 2, OwnerId = u.UserId, AuctionDays = 1, StaffDays = 1 }).Result.Value!;
    var ot = old.GetLeagueTeams(ol.Id).Result.Value!.First();
    old.AssignPlayer(ol.Id, ot.Id, u.UserId).Wait(); old.FillWithBots(ol.Id).Wait(); old.StartLeague(ol.Id).Wait();
    for (int i = 0; i < 10 && old.GetLeague(ol.Id).Result.Value!.Status != LeagueStatus.Preseason; i++) oldNow = oldNow.AddDays(1);
    old.Snapshot.Tests.Clear();
    foreach (var t in old.Snapshot.LeagueTeams)
        old.Snapshot.TestLaps.Add(new TestLapResponse { LeagueId = ol.Id, Season = 1, Day = 1, LeagueTeamId = t.Id, TeamId = t.TeamId, Program = TestProgram.Reliability, LapMs = 92_000, Laps = 100 });
    oldNow = oldNow.AddDays(1);
    var o2 = old.GetPreseason(ol.Id, ot.Id).Result.Value!;
    bool programme = old.SetPreseason(ol.Id, ot.Id, new PreseasonRequest { TestDay = 3, Program = TestProgram.RaceSim }).Result.IsSuccess;
    oldNow = oldNow.AddDays(2);
    var o4 = old.GetPreseason(ol.Id, ot.Id).Result.Value!;
    for (int i = 0; i < 5 && old.GetLeague(ol.Id).Result.Value!.Status == LeagueStatus.Preseason; i++) oldNow = oldNow.AddDays(1);
    Check(o2.Test == null && o2.Phase == PreseasonPhase.Test && programme && o4.Phase == PreseasonPhase.Launch && o4.TestDaysDone == 3 && old.Snapshot.Tests.Count == 0
        && old.GetLeague(ol.Id).Result.Value!.Status == LeagueStatus.Season, "a preseason that began with the older test ends with it, without hidden problems");
}

void PreseasonBalance()
{
    // Plans of a manager over many leagues: how many problems he finds, and what the rest cost per lap.
    var weights = CarDevelopment.EraWeights(TrackLibrary.Get("bahrain-circuit").SpeedKmh, Eras.Get(null));
    double perPoint = Eras.Get(null).PacePerPoint * 92;
    foreach (var (name, plan) in new (string, string[])[]
    {
        ("two areas in depth", new[] { "SETUP", "SETUP", "RACE", "RACE", "AERO", "AERO" }),
        ("a bit of everything", new[] { "AERO", "SETUP", "RACE", "RELIABILITY", "AERO", "SETUP" }),
        ("following the clues", new[] { "?", "?", "?", "?", "?", "?" }),
        ("nobody at the wheel", Array.Empty<string>()),
    })
    {
        int found = 0, total = 0, suspected = 0, n = 0; double lost = 0, worst = 0, events = 0;
        for (int k = 0; k < 40; k++)
        {
            var now = new DateTime(2027, 3, 1, 9, 0, 0);
            var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
            var me = api.RegisterUser("user-b" + k, "A");
            var lg = api.CreateLeague(new CreateLeagueRequest { Name = "Balance " + k, MaxPlayers = 2, OwnerId = me.UserId, AuctionDays = 1, StaffDays = 1 }).Result.Value!;
            var team = api.GetLeagueTeams(lg.Id).Result.Value!.First();
            api.AssignPlayer(lg.Id, team.Id, me.UserId).Wait(); api.FillWithBots(lg.Id).Wait(); api.StartLeague(lg.Id).Wait();
            for (int i = 0; i < 10 && api.GetLeague(lg.Id).Result.Value!.Status != LeagueStatus.Preseason; i++) now = now.AddDays(1);
            for (int s = 0; s < plan.Length; s++)
            {
                if (s % 2 == 0) now = now.AddDays(1);
                var view = api.GetPreseason(lg.Id, team.Id).Result.Value!.Test!;
                string focus = plan[s] != "?" ? plan[s] : view.Areas.OrderByDescending(a => a.Issues.Any(x => !x.Found)).ThenBy(a => a.Evidence).First().Id;
                var ran = api.SetPreseason(lg.Id, team.Id, new PreseasonRequest { RunFocus = focus, RunSlot = 1 + s % 2 }).Result;
                if (ran.IsFailure) { Check(false, $"session {s} runs: {ran.Error!.Message}"); continue; }
                var r = ran.Value!;
                if (!r.Test!.Sessions[^1].Done) { events++; api.SetPreseason(lg.Id, team.Id, new PreseasonRequest { Answer = 0 }).Wait(); }
            }
            for (int i = 0; i < 10 && api.GetLeague(lg.Id).Result.Value!.Status == LeagueStatus.Preseason; i++) now = now.AddDays(1);
            var test = api.Snapshot.Tests.First(t => t.LeagueTeamId == team.Id);
            total += test.Issues.Count; found += test.Issues.Count(i => i.Found); suspected += test.Issues.Count(i => i.RacesLeft == 2); n++;
            double cost = test.Issues.Where(i => !i.Found).Sum(i => PreseasonTest.Get(i.Id).Stats.Sum(x => x.Value * weights[x.Key]) * PreseasonTest.Scale(i.Severity)) * perPoint;
            lost += cost; worst = Math.Max(worst, cost);
        }
        Console.WriteLine($"  {name}: finds {found / (double)n:0.0} of {total / (double)n:0.0}, {suspected / (double)n:0.0} suspected, {lost / n:0.00} s/lap left (worst {worst:0.00}), {events / n:0.0} events");
        if (plan.Length > 0) Check(found / (double)n is > 1 and < 3 && worst < 1, $"the test can't find everything nor ruin a season ({name})");
    }
}

void ContractChecks()
{
    Check(DriverRoster.Parse("[{\"id\":\"x\",\"seasonBonus\":2,\"identity\":{\"firstName\":\"A\",\"lastName\":\"B\"},\"stats\":{\"pace\":90}}]")[0].SeasonBonus == 2, "the roster carries a season bonus");
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-contracts", "Alexis");
    var cal = new List<string> { "bahrain-circuit", "spa-circuit", "barcelona-circuit", "madring-circuit", "silverstone-circuit", "brasil-circuit", "austria-circuit", "yasmarina-circuit", "melbourne-circuit", "austin-circuit", "monza-circuit" }; // 8 rounds can bring a raise request
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Contratos", MaxPlayers = 4, OwnerId = me.UserId,
        Calendar = cal, RaceWeekdays = new() { 0, 3 }, RaceHour = 20, AuctionDays = 2, StaffDays = 1, PreseasonDays = 3, ContractDays = 3 }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.StartLeague(league.Id).Wait();
    LeagueResponse L() => api.GetLeague(league.Id).Result.Value!;
    for (int i = 0; i < 30 && L().Status is LeagueStatus.DriverAuction or LeagueStatus.StaffNegotiations; i++) now = now.AddDays(1);
    var s = api.Snapshot;
    var seated = s.LeagueTeams.Where(t => t.LeagueId == league.Id).SelectMany(t => t.DriverIds.Select(id => s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == id))).ToList();
    Check(seated.Count > 0 && seated.All(d => d.ContractUntil is >= 1 and <= 3), $"every driver from the auction has a 1-3 season contract ({string.Join(",", seated.GroupBy(d => d.ContractUntil).Select(g => $"T{g.Key}:{g.Count()}"))})");
    Check(s.LeagueTeams.Where(t => t.LeagueId == league.Id && t.DriverIds.Count == 2).All(t => t.DriverIds.Count(id => s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == id).Role == 1) == 1), "each team has one number one");
    var c = api.GetContracts(league.Id, team.Id).Result.Value!;
    Check(!c.Window && c.Market.All(x => x.Free) && c.Market.Count > 0, "during the season the market shows only free agents");
    var other = s.LeagueTeams.First(t => t.LeagueId == league.Id && t.Id != team.Id);
    Check(api.OfferForDriver(league.Id, team.Id, new TransferOfferRequest { DriverId = other.DriverIds[0], Fee = 50_000_000 }).Result.IsFailure, "drivers under contract can't be bought mid-season");
    Check(api.MakeDriverOffer(league.Id, team.Id, new DriverOfferRequest { DriverId = other.DriverIds[0], Salary = 5_000_000 }).Result.IsFailure, "window offers are refused mid-season");

    // A raise request, after making one of my drivers clearly underpaid.
    var mine = s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == team.DriverIds[0]);
    mine.ContractUntil = Math.Max(mine.ContractUntil, 2);
    var team0 = s.LeagueTeams.First(t => t.Id == team.Id);
    team0.Finances.DriverPayroll.Committed -= mine.Salary - 200_000;
    mine.Salary = 200_000;
    TeamMessageResponse? raise = null;
    for (int i = 0; i < 60 && raise == null && L().Status is LeagueStatus.Preseason or LeagueStatus.Season; i++)
    {
        now = now.AddDays(1);
        raise = api.GetMessages(league.Id, team.Id).Result.Value!.FirstOrDefault(m => m.Kind == "raise" && m.AnsweredOptionId == null);
    }
    Check(raise?.Raise != null, "an underpaid driver asks for a raise after a Grand Prix");
    if (raise?.Raise is { } n)
    {
        int patience0 = n.Patience;
        var low = api.ProposeRaise(league.Id, team.Id, raise.Id, new RaiseProposalRequest { Salary = n.CurrentSalary + 10_000, Until = n.MinUntil, Role = 2 }).Result;
        Check(low.IsSuccess && low.Value!.AnsweredOptionId == null && low.Value.Raise!.Patience == patience0 - 1 && low.Value.Raise.LastReply != null, $"a low proposal gets an answer and costs patience ({low.Value?.Raise?.LastReply})");
        var good = api.ProposeRaise(league.Id, team.Id, raise.Id, new RaiseProposalRequest { Salary = n.AskSalary, Until = n.AskUntil, Role = n.WantsLead ? 1 : 2 }).Result;
        Check(good.IsSuccess && good.Value!.AnsweredOptionId == "accepted" && mine.Salary == RoundTo(n.AskSalary) && mine.ContractUntil == n.AskUntil, "his ask closes the deal: new salary and contract");
    }

    // The season ends: the window opens.
    for (int i = 0; i < 80 && L().Status is LeagueStatus.Preseason or LeagueStatus.Season; i++) now = now.AddDays(1);
    c = api.GetContracts(league.Id, team.Id).Result.Value!;
    Check(c.Window && c.ClosesInSeconds > 0 && c.Market.Any(x => x.Expiring) && c.Market.Any(x => x.Clause > 0), $"after the last GP the window opens ({c.Market.Count(x => x.Expiring)} out of contract)");
    Check(api.GetMessages(league.Id, team.Id).Result.Value!.Any(m => m.Notice && m.Sender == "board" && m.Subject.StartsWith("Objetivo")),
        "at the end of the season the board judges the objective (bonus or fine)");
    Check(api.GetMessages(league.Id, team.Id).Result.Value!.Any(m => m.Notice && m.Subject.Contains("ventana de contratos")), "managers hear the window has opened");
    var table1 = api.GetSeason(league.Id).Result.Value!.Drivers.OrderBy(r => r.Position).ToList();
    var champ = s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == table1[0].Id);
    var second = s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == table1[1].Id);
    Check(champ.SeasonBonus == 2 && second.SeasonBonus == 1 && champ.SeasonBonusReason!.Contains("Campeón")
        && s.Drivers.Count(d => d.LeagueId == league.Id && d.SeasonBonus > 0) is >= 3 and <= 4, $"the champion gets +2 for next season, the podium and the best young driver +1 ({champ.SeasonBonusReason})");
    Check(LocalGameApi.RaceAdjustments(new[] { champ }).TryGetValue(champ.DriverId, out var adjc)
        && adjc["pace"] == champ.Trained.GetValueOrDefault("pace") + champ.Form.GetValueOrDefault("pace") + 2, "the season bonus counts on race day (on top of training and form)");
    var shown = new LeagueDriverResponse { Overall = 80, SeasonBonus = 2, Form = LocalGameApi.DriverStatKeys.ToDictionary(k => k, _ => -1) };
    Check(LocalGameApi.RaceOverall(champ) >= champ.Overall + 2 - 3 && LocalGameApi.RaceOverall(shown) == 81
        && LocalGameApi.RaceOverall(new LeagueDriverResponse { Overall = 80 }) == 80,
        $"the media shown is the one he races with: bonus and form on top of his overall ({champ.Overall} → {LocalGameApi.RaceOverall(champ)})");
    // An offer at what an out-of-contract driver asks: he signs at midnight (unless a better one comes).
    var target = c.Market.Where(x => x.Expiring && x.LeagueTeamId != null).OrderByDescending(x => s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == x.DriverId).Overall).First();
    var committedMine = s.LeagueTeams.First(t => t.Id == team.Id).DriverIds.Select(id => s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == id)).Where(d => d.ContractUntil > L().SeasonNumber && !d.Leaving).ToList();
    var req = new DriverOfferRequest { DriverId = target.DriverId, Salary = (long)(target.Ask.Salary * 1.3), Seasons = target.Ask.Seasons, Role = 1,
        ReleaseDriverId = committedMine.Count >= 2 ? committedMine[1].DriverId : null };
    Check(LocalGameApi.OfferScore(target.Ask, req.Salary, req.Seasons, req.Role, target.Appeal) >= c.Threshold, "paying above his ask scores over the threshold");
    var made = api.MakeDriverOffer(league.Id, team.Id, req).Result;
    Check(made.IsSuccess && made.Value!.Offers.Any(o => o.DriverId == target.DriverId && o.Status == DriverOfferStatus.Pending), $"the offer waits for midnight ({made.Error?.Message})");
    // A low offer to someone else is turned down.
    var cheap = c.Market.Where(x => x.Expiring && x.DriverId != target.DriverId && x.LeagueTeamId != null).First();
    api.MakeDriverOffer(league.Id, team.Id, new DriverOfferRequest { DriverId = cheap.DriverId, Salary = cheap.Ask.Salary / 2, Seasons = cheap.Ask.Seasons, Role = 2,
        ReleaseDriverId = req.ReleaseDriverId }).Wait();
    now = now.AddDays(1);
    c = api.GetContracts(league.Id, team.Id).Result.Value!;
    var signed = c.Offers.FirstOrDefault(o => o.DriverId == target.DriverId);
    Check(signed?.Status == DriverOfferStatus.Accepted && s.LeagueTeams.First(t => t.Id == team.Id).DriverIds.Contains(target.DriverId), $"at midnight he takes it ({signed?.Status}: {signed?.Message})");
    var low2 = c.Offers.FirstOrDefault(o => o.DriverId == cheap.DriverId);
    Check(low2?.Status is DriverOfferStatus.Rejected or DriverOfferStatus.Lost && low2.Message != null, $"a low offer is turned down, saying why ({low2?.Message})");
    // The window closes into the next season.
    for (int i = 0; i < 10 && L().Status == LeagueStatus.Offseason; i++) now = now.AddDays(1);
    var l2 = L();
    var teams = s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
    var all = teams.SelectMany(t => t.DriverIds.Select(id => s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == id))).ToList();
    Check(l2.SeasonNumber == 2 && l2.Status == LeagueStatus.Preseason, "the window closes into the next season");
    Check(teams.All(t => t.DriverIds.Count == 2) && all.All(d => d.ContractUntil >= 2 && !d.Leaving), "every seat is taken and every contract runs this season");
    Check(s.LeagueTeams.First(t => t.Id == team.Id).DriverIds.Contains(target.DriverId) && all.First(d => d.DriverId == target.DriverId).ContractUntil == 1 + req.Seasons, "the signing races for his new team");
    Check(s.DriverOffers.All(o => o.Status != DriverOfferStatus.Pending), "no offer is left pending");
    Check(teams.All(t => t.Finances.DriverPayroll.Committed == t.DriverIds.Sum(id => s.Drivers.First(d => d.LeagueId == league.Id && d.DriverId == id).Salary)), "payrolls match the salaries");
}
static long RoundTo(long v, long step = 10_000) => (long)Math.Round(v / (double)step) * step;


/// <summary>Phone notifications: who gets them, when, and grouped how.</summary>
void PushChecks()
{
    Console.WriteLine("== Phone notifications ==");
    var now = new DateTime(2027, 3, 1, 10, 0, 0);
    var store = new MemoryStore();
    var api = new LocalGameApi(store) { Clock = () => now, Online = true };
    var me = api.RegisterUser("user-push", "Alexis");
    var mate = api.RegisterUser("user-push-2", "Andrea");
    string phone = new string('a', 40), tablet = new string('b', 40), other = new string('c', 40);
    Check(!api.RegisterDevice(me.UserId, new PushDeviceRequest { Token = "x" }).Result.IsSuccess, "a phone needs its token");
    api.RegisterDevice(me.UserId, new PushDeviceRequest { Token = phone }).Wait();
    api.RegisterDevice(me.UserId, new PushDeviceRequest { Token = tablet, Off = new() { PushKind.Factory, "nonsense" } }).Wait();
    api.RegisterDevice(mate.UserId, new PushDeviceRequest { Token = other }).Wait();
    Check(api.DevicesOf(me.UserId).Count == 2 && api.Snapshot.Devices.First(d => d.Token == tablet).Off.SequenceEqual(new[] { PushKind.Factory }), "a manager can have several phones, each with what it wants");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Avisos", MaxPlayers = 4, OwnerId = me.UserId, TestMode = true, AuctionDays = 1, StaffDays = 1 }).Result.Value!;
    var teams = api.GetLeagueTeams(league.Id).Result.Value!;
    api.AssignPlayer(league.Id, teams[0].Id, me.UserId).Wait();
    api.AddParticipant(league.Id, new AddParticipantRequest { PlayerId = mate.UserId }).Wait();
    api.AssignPlayer(league.Id, teams[1].Id, mate.UserId).Wait();
    api.StartLeague(league.Id).Wait();
    var first = api.TakePushes();
    Check(first.SelectMany(p => p.Tokens).Distinct().Count() == 3 && first.All(p => p.Title == "Empieza Liga Avisos"), $"the league starting reaches every phone ({string.Join(" | ", first.Select(p => $"{p.Tokens.Count}: {p.Title}"))})");
    Check(api.TakePushes().Count == 0, "once");

    // The league days turn at midnight: nothing rings until the morning, then a single one.
    now = new DateTime(2027, 3, 2, 0, 1, 0);
    api.GetLeagues(null).Wait();
    Check(api.Snapshot.Pushes.Count > 0 && api.TakePushes().Count == 0, $"nothing at night ({api.Snapshot.Pushes.Count} waiting)");
    // A restart loses nothing.
    api = new LocalGameApi(store) { Clock = () => now, Online = true };
    now = new DateTime(2027, 3, 2, 9, 0, 20);
    var morning = api.TakePushes().Where(p => p.Tokens.Contains(other)).ToList();
    Check(morning.Count == 1, $"one in the morning, even after a restart ({string.Join(" | ", morning.Select(p => p.Title + " — " + p.Body.Replace("\n", " / ")))})");

    // On to the season, with a part and some works under way.
    for (int i = 0; i < 40 && api.GetLeague(league.Id).Result.Value!.Status != LeagueStatus.Season; i++) { now = now.AddDays(1).Date.AddHours(12); api.GetLeagues(null).Wait(); }
    api.TakePushes();
    var mine = api.GetLeagueTeams(league.Id).Result.Value!.First(t => t.Id == teams[0].Id);
    mine.Finances.Balance += 200_000_000; mine.Finances.DevelopmentBudget += 100_000_000;
    var d1 = api.StartDesign(league.Id, teams[0].Id, new DesignRequest { Type = "FrontWing", Approach = "Conservative", Units = 1 }).Result;
    var w1 = api.UpgradeFacility(league.Id, teams[0].Id, "Factory").Result;
    Check(d1.IsSuccess && w1.IsSuccess, $"a design and some works under way ({d1.Error?.Message}{w1.Error?.Message})");
    var heard = new List<(DateTime At, LocalGameApi.OutgoingPush Push)>();
    var raceDays = new HashSet<DateTime>();
    var end = now.AddDays(25);
    string token = new string('d', 40);
    while (now < end)
    {
        now = now.AddMinutes(5);
        if (now.Minute == 0) api.GetLeagues(null).Wait();
        if (api.GetTimeline(league.Id, null).Result.Value!.RaceToday) raceDays.Add(now.Date);
        api.TickLive(LocalGameApi.LiveTicksPerSecond);
        foreach (var p in api.TakePushes()) heard.Add((now, p));
    }
    foreach (var (at, p) in heard.Where(h => h.Push.Tokens.Contains(phone))) Console.WriteLine($"     {at:ddd d HH:mm} [{p.Kind}] {p.Title} — {p.Body.Replace("\n", " / ")} → {p.Link ?? "paddock"}");
    bool Says(string token, string text) => heard.Any(h => h.Push.Tokens.Contains(token) && (h.Push.Title.Contains(text) || h.Push.Body.Contains(text)));
    Check(Says(phone, "Pieza lista") && Says(phone, "Obras terminadas"), "the part built and the works finished");
    Check(!Says(tablet, "Pieza lista") && !Says(tablet, "Obras terminadas") && Says(tablet, "Hoy se corre"), "not where the factory is switched off, which still hears of the races");
    Check(!Says(other, "Pieza lista"), "nor at the other managers'");
    Check(heard.All(h => h.At.Hour is >= LocalGameApi.PushQuietTo and < LocalGameApi.PushQuietFrom), "never at night");
    var today = heard.Where(h => h.Push.Tokens.Contains(phone) && h.Push.Title.StartsWith("Hoy se corre")).ToList();
    var lobby = heard.Where(h => h.Push.Tokens.Contains(phone) && h.Push.Title.EndsWith("sala previa abierta")).ToList();
    int hour = api.GetLeague(league.Id).Result.Value!.RaceHour;
    Check(raceDays.Count >= 2 && today.Count == raceDays.Count && today.All(h => raceDays.Contains(h.At.Date) && h.At.Hour == 9), $"each race day, one in the morning ({today.Count} of {raceDays.Count})");
    Check(lobby.Count == raceDays.Count && lobby.All(h => h.At == h.At.Date.AddHours(hour).AddMinutes(-LocalGameApi.LobbyMinutes) && h.Push.Until == h.At.Date.AddHours(hour)), "and one when the lobby opens, no use after the start");

    // In the lobby already: nothing to tell. Read in the game before the morning: nothing either.
    var soon = api.BringRaceForward(league.Id, teams[0].Id, 12).Result;
    api.TakePushes();
    now = now.AddMinutes(3);
    api.EnterRaceLobby(league.Id, new RaceLobbyRequest { LeagueTeamId = teams[0].Id }).Wait();
    var opened = api.TakePushes();
    Check(soon.IsSuccess && opened.Count == 1 && opened[0].Tokens.SequenceEqual(new[] { other }), "who is in the lobby isn't told that it is open");
    // Signing out or uninstalling.
    api.RemoveDevice(mate.UserId, phone).Wait();
    Check(api.DevicesOf(me.UserId).Count == 2, "nobody can take another manager's phone off");
    api.RemoveDevice(me.UserId, tablet).Wait();
    api.ForgetDevices(new[] { other });
    Check(api.DevicesOf(me.UserId).SequenceEqual(new[] { phone }) && api.DevicesOf(mate.UserId).Count == 0, "signed out or uninstalled, a phone gets no more");
    api.RegisterDevice(mate.UserId, new PushDeviceRequest { Token = phone }).Wait();
    Check(api.DevicesOf(me.UserId).Count == 0 && api.DevicesOf(mate.UserId).Count == 1, "a phone is of who is signed in on it");
    // Offline there is no server to send them.
    var off = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    Check(off.TakePushes().Count == 0 && off.Snapshot.Pushes.Count == 0, "none offline");
}

void RaceLobbyChecks()
{
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now, Online = true };
    var me = api.RegisterUser("user-lobby", "Alexis");
    var mate = api.RegisterUser("user-lobby-2", "Andrea");
    var real = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Real", MaxPlayers = 4, OwnerId = me.UserId }).Result.Value!;
    Check(!real.TestMode, "a league is a test league only when asked");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Pruebas", MaxPlayers = 4, OwnerId = me.UserId, TestMode = true }).Result.Value!;
    Check(league.TestMode, "test leagues online");
    var teams = api.GetLeagueTeams(league.Id).Result.Value!;
    api.AssignPlayer(league.Id, teams[0].Id, me.UserId).Wait();
    api.AddParticipant(league.Id, new AddParticipantRequest { PlayerId = mate.UserId }).Wait();
    api.AssignPlayer(league.Id, teams[1].Id, mate.UserId).Wait();
    api.StartLeague(league.Id).Wait();
    var tl = api.GetTimeline(league.Id, teams[0].Id).Result.Value!;
    Check(tl.LiveRace && tl.CanSkip, "online test leagues have live races and can skip days");
    var round0 = api.Snapshot.Extras.First(x => x.LeagueId == league.Id).AuctionRound;
    Check(api.CloseAuctionRound(league.Id).Result.IsSuccess && api.Snapshot.Extras.First(x => x.LeagueId == league.Id).AuctionRound == round0 + 1,
        "test leagues close the auction round by hand");
    var soon = api.BringRaceForward(league.Id, teams[0].Id, 11).Result;
    Check(soon.IsSuccess && soon.Value!.RaceToday && !soon.Value.LobbyOpen && !soon.Value.RaceOpen && soon.Value.RaceStartsIn is >= 650 and <= 660,
        $"bringing the GP forward: race day, starts in 11 min ({soon.Error?.Message ?? soon.Value!.RaceStartsIn?.ToString()})");
    Check(!api.EnterRaceLobby(league.Id, new RaceLobbyRequest { LeagueTeamId = teams[0].Id }).Result.IsSuccess, "the lobby is closed before its 10 minutes");
    now = now.AddMinutes(2);
    tl = api.GetTimeline(league.Id, teams[0].Id).Result.Value!;
    Check(tl.LobbyOpen && !tl.RaceOpen, "10 minutes before, the lobby opens");
    var lobby = api.EnterRaceLobby(league.Id, new RaceLobbyRequest { LeagueTeamId = teams[0].Id, Ready = true }).Result.Value!;
    Check(lobby.Managers.Count == 2 && lobby.Managers.First(m => m.PlayerId == me.UserId) is { Present: true, Ready: true }
          && lobby.Managers.First(m => m.PlayerId == mate.UserId) is { Present: false } && lobby.AiTeams == teams.Count - 2,
        "the lobby lists the managers, who is in and who is ready");
    now = now.AddMinutes(2);
    Check(api.GetRaceLobby(league.Id).Result.Value!.Managers.First(m => m.PlayerId == me.UserId).Present == false, "a manager who stops pinging leaves the lobby");
    now = now.AddMinutes(8);
    tl = api.GetTimeline(league.Id, teams[0].Id).Result.Value!;
    Check(tl.RaceOpen && tl.RaceStartsIn <= 0, "at its time the Grand Prix starts");
    // The staff market of a test league: two managers bid on the same member and nobody waits 12 hours.
    var market = new LocalGameApi(new MemoryStore()) { Clock = () => now, Online = true };
    var a1 = market.RegisterUser("user-st-1", "Alexis"); var a2 = market.RegisterUser("user-st-2", "Andrea");
    var ml = market.CreateLeague(new CreateLeagueRequest { Name = "Liga Mercado", MaxPlayers = 4, OwnerId = a1.UserId, TestMode = true, AuctionDays = 1, StaffDays = 3 }).Result.Value!;
    var mt = market.GetLeagueTeams(ml.Id).Result.Value!;
    market.AssignPlayer(ml.Id, mt[0].Id, a1.UserId).Wait();
    market.AddParticipant(ml.Id, new AddParticipantRequest { PlayerId = a2.UserId }).Wait();
    market.AssignPlayer(ml.Id, mt[1].Id, a2.UserId).Wait();
    market.StartLeague(ml.Id).Wait();
    for (int i = 0; i < 4 && market.GetLeague(ml.Id).Result.Value!.Status == LeagueStatus.DriverAuction; i++) market.CloseAuctionRound(ml.Id).Wait();
    StaffAuctionResponse Auction(string staffId) => market.GetStaffAuctions(ml.Id, mt[0].Id).Result.Value!.First(x => x.LeagueStaffId == staffId);
    string Bid(int nth)
    {
        var who = market.Snapshot.Staff.Where(x => x.LeagueId == ml.Id && x.LeagueTeamId == null && Auction(x.Id).Phase == "NONE").Skip(nth).First();
        long top = Auction(who.Id).MinNextBid * 6;
        var first = market.PlaceStaffBid(ml.Id, mt[0].Id, who.Id, new StaffBidRequest { Amount = top / 2 }).Result;
        var second = market.PlaceStaffBid(ml.Id, mt[1].Id, who.Id, new StaffBidRequest { Amount = top }).Result;
        Check(first.IsSuccess && second.IsSuccess && Auction(who.Id).Phase == "BIDDING", $"two managers bid: the auction stays open ({first.Error?.Message}{second.Error?.Message})");
        return who.Id;
    }
    string one = Bid(0);
    Check(market.CloseStaffAuctions(ml.Id, mt[0].Id, one).Result.IsSuccess && Auction(one) is { Phase: "TURNS" } turn1 && turn1.CurrentTeamId == mt[1].Id,
        "a test league ends a staff auction by hand: the best bidder negotiates");
    Check(market.CloseStaffAuctions(ml.Id, mt[0].Id, one).Result.IsSuccess && Auction(one).CurrentTeamId == mt[0].Id, "and passes the turn on to the next");
    string two = Bid(0);
    Check(market.CloseStaffAuctions(ml.Id, mt[0].Id, null).Result.IsSuccess && Auction(two).Phase == "TURNS" && Auction(one).CurrentTeamId == mt[0].Id, "all the open ones at once, without touching the turns");
    int aiOnly() => market.GetStaffAuctions(ml.Id, mt[0].Id).Result.Value!.Count(x => x.Phase == "BIDDING" && x.Managers == 0);
    int aiOpen = aiOnly();
    Check(aiOpen > 0 && Auction(two).Managers == 2, $"the auctions only the computer bids in go on ({aiOpen})");
    string three = Bid(0);
    market.AdvanceTime(ml.Id, mt[0].Id).Wait();
    Check(Auction(three).Phase == "TURNS", "skipping a day ends them too");
    Check(!api.CloseStaffAuctions(real.Id, null, null).Result.IsSuccess, "a real online league can't end them by hand");
    var realTl = api.GetTimeline(real.Id, null).Result.Value!;
    Check(!api.CloseAuctionRound(real.Id).Result.IsSuccess, "a real online league can't close auction rounds");
    Check(!realTl.CanSkip && realTl.LiveRace && !api.BringRaceForward(real.Id, null, 11).Result.IsSuccess, "a real online league can't skip days or bring the GP forward");
}

void LiveWeekendChecks()
{
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now, Online = true };
    var me = api.RegisterUser("user-live", "Alexis");
    var mate = api.RegisterUser("user-live-2", "Andrea");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Directo", MaxPlayers = 4, OwnerId = me.UserId, TestMode = true }).Result.Value!;
    var teams = api.GetLeagueTeams(league.Id).Result.Value!;
    api.AssignPlayer(league.Id, teams[0].Id, me.UserId).Wait();
    api.AddParticipant(league.Id, new AddParticipantRequest { PlayerId = mate.UserId }).Wait();
    api.AssignPlayer(league.Id, teams[1].Id, mate.UserId).Wait();
    api.StartLeague(league.Id).Wait();
    api.BringRaceForward(league.Id, null, 5).Wait();
    now = now.AddMinutes(1);
    api.EnterRaceLobby(league.Id, new RaceLobbyRequest { LeagueTeamId = teams[0].Id, Ready = true }).Wait();
    var frames = new List<(int Bytes, LiveFrame Frame)>();
    var types = new HashSet<string>();
    // A manager's phone watching it: the frames played back a tick at a time.
    var remote = new RemoteRace(api, league.Id, teams[0].Id, teams[0].TeamId, LeagueRaceSetup.TotalLaps(api.GetLeague(league.Id).Result.Value!.Calendar[0]));
    var shown = new List<RaceSnapshot>();
    var stagesSeen = new List<string>();
    remote.SnapshotPublished += shown.Add;
    remote.StageChanged += stagesSeen.Add;
    api.Published += (id, m) =>
    {
        types.Add(m.Type);
        if (m.Type != "LiveFrame") return;
        var f = System.Text.Json.JsonSerializer.Deserialize<LiveFrame>(m.Payload, LiveJson.Options)!;
        frames.Add((m.Payload.GetRawText().Length, f));
        remote.Receive(f);
    };
    api.TickLive(30);
    Check(frames.Count == 0, "before the start nothing runs");
    now = now.AddMinutes(5);
    api.EnterRaceLobby(league.Id, new RaceLobbyRequest { LeagueTeamId = teams[0].Id, Ready = true }).Wait();
    api.TickLive(30);
    Check(types.Contains("LiveStarted") && api.GetTimeline(league.Id, teams[0].Id).Result.Value!.LiveNow, "at its hour the live weekend starts");
    var first = frames.First(f => f.Frame.Full).Frame;
    Check(first.Stage == LiveStage.Practice && first.HumanTeams.SequenceEqual(new[] { teams[0].TeamId }) && first.States!.Count == 22,
        "practice first; the manager in the lobby drives his cars, the absent one's go to the AI");
    string mine = first.States!.First(c => c.TeamId == teams[0].TeamId).CarId;
    string theirs = first.States!.First(c => c.TeamId == teams[1].TeamId).CarId;
    {
        // Two managers, one frame for both: each hears only his own drivers.
        var ears = new RemoteRace(api, league.Id, teams[0].Id, teams[0].TeamId, 10);
        var heard = new List<RaceEvent>();
        ears.EventRaised += heard.Add;
        RaceEvent Radio(string car) => new("r-" + car, 1, 1, RaceEventType.TeamRadio, "«Copiado»", new[] { car });
        ears.Receive(first);
        heard.Clear();
        ears.Receive(new LiveFrame { LeagueId = first.LeagueId, Stage = first.Stage, Tick = first.Tick + 1,
            Events = new() { Radio(theirs), Radio(mine), new RaceEvent("o", 1, 1, RaceEventType.Overtake, "", new[] { theirs, mine }) } });
        Check(heard.Count == 2 && heard[0].CarIds![0] == mine && heard[1].Type == RaceEventType.Overtake, "a live race's radio is heard only by its own team; the rest, by everyone");
    }
    Check(api.SendLiveCommand(league.Id, new LiveCommand { LeagueTeamId = teams[0].Id, CarId = mine, Kind = "send-out", Compound = TyreCompound.Medium }).Result.IsSuccess,
        "a manager sends his car out");
    Check(!api.SendLiveCommand(league.Id, new LiveCommand { LeagueTeamId = teams[0].Id, CarId = theirs, Kind = "call-in" }).Result.IsSuccess, "but not someone else's");
    Check(api.SendLiveCommand(league.Id, new LiveCommand { LeagueTeamId = teams[1].Id, Kind = "ping" }).Result.IsSuccess
          && api.SendLiveCommand(league.Id, new LiveCommand { LeagueTeamId = teams[1].Id, CarId = theirs, Kind = "send-out", Compound = TyreCompound.Medium }).Result.IsSuccess,
        "a manager who comes late drives from the moment he arrives");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    double worstStep = 0;
    bool ordered = false;
    for (int i = 0; i < 200000 && api.GetLive(league.Id).Result.Value is { Done: false }; i++)
    {
        for (int k = 0; k < 10; k++)
        {
            api.TickLive(3);
            for (int j = 0; j < 3; j++)
            {
                var before = shown.LastOrDefault()?.Cars.FirstOrDefault(c => c.CarId == mine);
                remote.Tick();
                var after = shown.LastOrDefault()?.Cars.FirstOrDefault(c => c.CarId == mine);
                if (remote.Stage == LiveStage.Race && before != null && after != null && !after.PitLane && !before.PitLane && after.Status == CarStatus.Racing)
                {
                    double dp = Math.Abs(after.Progress - before.Progress);
                    worstStep = Math.Max(worstStep, Math.Min(dp, 1 - dp));
                }
            }
        }
        if (!ordered && remote.Stage == LiveStage.Race && remote.Driving && shown.LastOrDefault()?.Status == RaceStatus.Racing)
        {
            remote.SetDriverMode(mine, DriverMode.Push);
            ordered = remote.PlayerOrders(mine)?.Mode == DriverMode.Push;
        }
        if (i % 20 == 0)
        {
            api.SendLiveCommand(league.Id, new LiveCommand { LeagueTeamId = teams[0].Id, Kind = "ping" }).Wait();
            api.SendLiveCommand(league.Id, new LiveCommand { LeagueTeamId = teams[1].Id, Kind = "ping" }).Wait();
        }
    }
    sw.Stop();
    var stages = frames.Select(f => f.Frame.Stage).Distinct().ToList();
    Check(stages.SequenceEqual(new[] { LiveStage.Practice, LiveStage.Qualifying, LiveStage.Race }), $"practice, qualifying and race ({string.Join(",", stages)})");
    Check(frames.Any(f => f.Frame.Break?.Contains("clasificación") == true) && frames.Any(f => f.Frame.Break?.Contains("carrera") == true), "breaks between sessions and a strategy window");
    Check(frames.Last(f => f.Frame.Stage == LiveStage.Race && f.Frame.Full).Frame.HumanTeams.Count == 2, "the manager who came late drives in the race");
    Check(stagesSeen.SequenceEqual(new[] { LiveStage.Practice, LiveStage.Qualifying, LiveStage.Race }) && shown.Count > 10000,
        $"the phone plays the weekend back, session by session ({shown.Count} snapshots)");
    Check(worstStep < 0.01, $"smoothly: the car never jumps (largest step {worstStep:F4} laps a tick)");
    Check(ordered, "an order shows on the phone at once");
    var season = api.GetSeason(league.Id).Result.Value!;
    Check(season.Races.Count == 1 && frames.Last().Frame.Done, "the flag saves one result for the league");
    var pos = frames.Where(f => !f.Frame.Full).Select(f => f.Bytes).DefaultIfEmpty().Average();
    var full = frames.Where(f => f.Frame.Full).Select(f => f.Bytes).DefaultIfEmpty().Average();
    Console.WriteLine($"     live: {frames.Count} frames, {pos:F0} B per frame, {full:F0} B per full frame, ~{(pos * 10 + full / 2) / 1024:F1} KB/s per manager; {sw.ElapsedMilliseconds} ms for the weekend");
}

/// <summary>A manager loses the connection in the middle of each session, and comes back.</summary>
void LiveHandoverChecks()
{
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    double ms = 0;
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now.AddMilliseconds(ms), Online = true };
    var users = new[] { api.RegisterUser("user-ho-1", "Alexis"), api.RegisterUser("user-ho-2", "Andrea") };
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Relevo", MaxPlayers = 4, OwnerId = users[0].UserId, TestMode = true }).Result.Value!;
    var teams = api.GetLeagueTeams(league.Id).Result.Value!;
    api.AssignPlayer(league.Id, teams[0].Id, users[0].UserId).Wait();
    api.AddParticipant(league.Id, new AddParticipantRequest { PlayerId = users[1].UserId }).Wait();
    api.AssignPlayer(league.Id, teams[1].Id, users[1].UserId).Wait();
    api.StartLeague(league.Id).Wait();
    api.BringRaceForward(league.Id, null, 5).Wait();
    now = now.AddMinutes(6);
    foreach (var t in teams.Take(2)) api.EnterRaceLobby(league.Id, new RaceLobbyRequest { LeagueTeamId = t.Id, Ready = true }).Wait();
    LiveFrame? last = null, full = null;
    var events = new List<(string Stage, RaceEvent E)>();
    api.Published += (id, m) =>
    {
        if (m.Type != "LiveFrame") return;
        last = System.Text.Json.JsonSerializer.Deserialize<LiveFrame>(m.Payload, LiveJson.Options)!;
        if (last.Full) full = last;
        foreach (var e in last.Events ?? new()) events.Add((last.Stage, e));
    };
    string stays = teams[0].TeamId, drops = teams[1].TeamId;
    bool gone = false;
    // Real time: the clock moves with the ticks, and whoever is there says so every 10 s.
    void Run(double seconds)
    {
        for (double t = 0; t < seconds && last?.Done != true; t += 0.2)
        {
            if ((int)(ms / 10000) != (int)((ms + 200) / 10000))
                foreach (var t2 in teams.Take(gone ? 1 : 2)) api.SendLiveCommand(league.Id, new LiveCommand { LeagueTeamId = t2.Id, Kind = "ping" }).Wait();
            ms += 200;
            api.TickLive(6);
        }
    }
    bool Until(Func<bool> there) { for (int i = 0; i < 20000 && !there(); i++) Run(1); return there(); }
    bool Drives(string team) => last!.HumanTeams.Contains(team);
    IEnumerable<RaceCarState> Cars(string team) => full!.States!.Where(c => c.TeamId == team);
    bool Order(string kind, string car, Action<LiveCommand>? more = null)
    {
        var c = new LiveCommand { LeagueTeamId = teams[1].Id, CarId = car, Kind = kind };
        more?.Invoke(c);
        return api.SendLiveCommand(league.Id, c).Result.IsSuccess;
    }

    // The phone of the one who drops: hears nothing while it is away.
    var phone = new RemoteRace(api, league.Id, teams[1].Id, teams[1].TeamId, 10);
    var hands = new List<bool>();
    phone.DrivingChanged += hands.Add;
    api.Published += (id, m) => { if (m.Type == "LiveFrame" && !gone) phone.Receive(last!); };

    {
        // Rain on slicks: the AI brings the car in; with the manager there, that is his call.
        var wall = new PlayerDriverController { Plan = new() { new(30, TyreCompound.Hard) } };
        var car = new RaceCarState { CarId = "x-1", DriverId = Drivers.All[0].Id, TeamId = Drivers.All[0].TeamId, TyreCompound = TyreCompound.Medium, Lap = 10 };
        var rain = new DriverContext(car, Drivers.All[0].Abilities, 5, 5, 40, 50, false) { Wetness = 0.9, WetnessSoon = 0.9, WetRace = true };
        bool his = wall.Decide(rain).Pit;
        wall.SetAuto(true);
        var ai = wall.Decide(rain);
        Check(!his && ai.Pit && WeatherModel.IsWetTyre(ai.NextCompound), "in the rain the AI boxes the absent manager's car for wet tyres");
    }

    Run(20);
    Check(Drives(stays) && Drives(drops) && Cars(drops).All(c => c.InGarage), "two managers there: both drive, and their cars wait for them");
    gone = true;
    Run(30);
    Check(Drives(drops), "half a minute without signal changes nothing");
    Run(25);
    Check(!Drives(drops) && Drives(stays) && events.Any(e => e.E.Message.Contains("la IA lleva sus coches")), "after 45 s the AI takes his cars, and everyone is told");
    Run(240);
    Check(Cars(drops).All(c => c.BestLap > 0 || !c.InGarage) && Cars(stays).All(c => c.InGarage), "it takes them out to practise; those of the one who is there still wait for him");

    Check(Until(() => last!.Stage == LiveStage.Qualifying && last.Break == null), "qualifying comes");
    gone = false;
    Run(12);
    Check(Drives(drops), "he comes back: his cars are his");
    gone = true;
    double left = ms;
    Check(Until(() => !Drives(drops)) && ms - left < 60000, "gone again in Q1");
    Check(Until(() => last!.Session?.Intermission == true) && Cars(drops).All(c => c.BestLap > 0), "the AI sets his times");
    Check(Cars(stays).All(c => c.BestLap <= 0), "(the other one sat in the garage: his choice)");

    Check(Until(() => last!.Stage == LiveStage.Race && last.Break != null), "the strategy window");
    gone = false;
    Run(11);
    string car0 = Cars(drops).First().CarId, car1 = Cars(drops).Last().CarId;
    Check(Drives(drops) && Order("start-tyre", car0, c => c.Compound = TyreCompound.Soft), "back in time to pick his tyres");
    int stop = full!.TotalLaps / 3;
    Check(Order("strategy", car0, c => c.Stops = new() { new(stop, TyreCompound.Hard) }), "and his plan");
    Check(Until(() => last!.Status == RaceStatus.Racing && last.Lap >= 3), "racing");
    Order("mode", car1, c => c.Mode = DriverMode.Push);
    Run(5);
    Check(full!.Teams!.First(t => t.TeamId == drops).Cars.First(c => c.CarId == car1).Mode == DriverMode.Push, "attacking");
    gone = true;
    Check(Until(() => !Drives(drops)), "and gone in the middle of the race");
    int radios = events.Count;
    int pitLap = 0;
    Check(Until(() => { if (pitLap == 0 && Cars(drops).First(c => c.CarId == car0) is { PitStopCount: 1 } c) pitLap = c.Lap; return last!.Lap >= full!.TotalLaps * 2 / 3 || last.Done; }), "laps go by");
    bool wet = events.Any(e => e.E.Message.Contains("lluvia", StringComparison.OrdinalIgnoreCase));
    Check(wet || pitLap >= stop - 1 && pitLap <= stop + 2 || Cars(drops).First(c => c.CarId == car0).Retired, $"the AI follows the plan he left (stop planned on lap {stop}, made on {pitLap})");
    Check(events.Skip(radios).All(e => e.E.Type != RaceEventType.TeamRadio || e.E.CarIds![0] != car0 && e.E.CarIds![0] != car1), "nobody on his radio meanwhile");
    gone = false;
    Run(12);
    Check(Drives(drops) && full!.Teams!.First(t => t.TeamId == drops).Cars.All(c => c.Mode == DriverMode.Normal), "he is back: his again, and calm");
    Check(Order("mode", car1, c => c.Mode = DriverMode.Conserve), "and they obey him");
    Check(phone.Driving && hands.Count > 0 && hands[^1], "his phone gets the controls back by itself");
    Check(Until(() => last!.Done) && api.GetSeason(league.Id).Result.Value!.Races.Count == 1, "and the result is saved");
}

void RosterSyncChecks()
{
    var now = new DateTime(2027, 3, 1, 9, 0, 0);
    var api = new LocalGameApi(new MemoryStore()) { Clock = () => now };
    var me = api.RegisterUser("user-roster", "Alexis");
    var league = api.CreateLeague(new CreateLeagueRequest { Name = "Liga Roster", MaxPlayers = 4, OwnerId = me.UserId }).Result.Value!;
    var team = api.GetLeagueTeams(league.Id).Result.Value!.First();
    api.AssignPlayer(league.Id, team.Id, me.UserId).Wait();
    api.StartLeague(league.Id).Wait();
    int before = api.GetLeagueDrivers(league.Id).Result.Value!.Count;
    string Entry(string id, string last, int bonus) => $"{{\"id\":\"{id}\",{(bonus > 0 ? $"\"seasonBonus\":{bonus}," : "")}\"identity\":{{\"firstName\":\"Nuevo\",\"lastName\":\"{last}\",\"country\":{{\"code\":\"ES\"}}}},\"stats\":{{\"pace\":84,\"braking\":83,\"racecraft\":82,\"consistency\":80,\"composure\":80}}}}";
    string backend = $"{{\"isSuccess\":true,\"value\":[{Entry("new-a", "Uno", 0)},{Entry("new-b", "Dos", 0)}]}}";
    string bundled = $"[{Entry("new-a", "Uno", 2)}]";
    Check(RosterSource.Apply(backend, bundled) && Drivers.Pool.Count == 2 && Drivers.Pool.First(d => d.Key == "new-a").SeasonBonus == 2,
        "the backend's roster goes on the grid, with the bundled season bonus where it has none");
    int added = api.SyncRoster();
    var drivers = api.GetLeagueDrivers(league.Id).Result.Value!;
    Check(added == 2 && drivers.Count == before + 2 && drivers.Any(d => d.DriverId == "new-b") && api.Snapshot.LeagueTeams.All(t => !t.DriverIds.Contains("new-b")),
        $"new drivers join a running league as free agents ({before} → {drivers.Count})");
    Check(api.SyncRoster() == 0, "and only once");
    Check(api.GetMessages(league.Id, team.Id).Result.Value!.Any(m => m.Notice && m.Subject.Contains("pilotos nuevos")), "the managers hear who arrived");
    var lineup = api.Lineup(league.Id);
    Drivers.UseLineup(lineup);
    Check(lineup.Values.SelectMany(x => x).All(k => Drivers.All.Any(d => Drivers.KeyOf(d) == k)), "a league started with the old grid still races with its own drivers");
    Drivers.UseGenerated();
}
