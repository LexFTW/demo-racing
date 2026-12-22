using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;

namespace DemoRacing.Online;

/// <summary>
/// The post-race report: what the engineers make of a Grand Prix, from the real facts of the race (grid,
/// result, fastest laps, overtakes, mistakes, failures) and from how our car stood against the grid's on that
/// circuit. It's the only place where the rivals' level shows, so the analysis speaks in levels ("below the
/// grid"), never in their numbers. The texts come from rules on those facts, not at random.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>When a result comes in: each team's car against the grid on that circuit, as it stands now.</summary>
    private void AnalyseRace(LeagueResponse league, int round, string trackId, IReadOnlyList<RaceEntry> classification)
    {
        var era = Eras.Get(league.EraId);
        var weights = CarDevelopment.EraWeights(TrackLibrary.Get(trackId).SpeedKmh, era);
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        var stats = new Dictionary<string, Dictionary<CarStat, double>>();
        foreach (var team in teams)
        {
            EnsureParts(team);
            var cars = new[] { 1, 2 }.Select(slot => WithConcept(team, CarDevelopment.CarStats(PartsOf(team.Id).Where(p => p.FittedTo == slot).Select(Fitted)))).ToList();
            stats[team.Id] = CarDevelopment.Stats.ToDictionary(s => s, s => cars.Average(c => c.GetValueOrDefault(s)));
        }
        var avg = CarDevelopment.Stats.ToDictionary(s => s, s => stats.Values.Average(x => x[s]));
        var spread = CarDevelopment.Stats.ToDictionary(s => s, s =>
        {
            double m = avg[s];
            return Math.Sqrt(stats.Values.Average(x => (x[s] - m) * (x[s] - m)));
        });
        var points = stats.ToDictionary(kv => kv.Key, kv => CarDevelopment.Points(kv.Value, weights));
        _s.Analyses.RemoveAll(a => a.LeagueId == league.Id && a.Season == league.SeasonNumber && a.Round == round);
        foreach (var team in teams)
            _s.Analyses.Add(new RaceAnalysis
            {
                LeagueId = league.Id, Season = league.SeasonNumber, Round = round, TrackId = trackId, LeagueTeamId = team.Id,
                Stats = stats[team.Id].ToDictionary(kv => kv.Key.ToString(), kv => Math.Round(kv.Value, 3)),
                GridAverage = avg.ToDictionary(kv => kv.Key.ToString(), kv => Math.Round(kv.Value, 3)),
                GridSpread = spread.ToDictionary(kv => kv.Key.ToString(), kv => Math.Round(kv.Value, 3)),
                Weights = weights.ToDictionary(kv => kv.Key.ToString(), kv => Math.Round(kv.Value, 4)),
                CarPlace = points.Count(p => p.Value > points[team.Id] + 1e-9) + 1,
            });

        // Every manager hears that the report is ready.
        string track = LeagueCalendar.Get(trackId).Name;
        foreach (var team in teams)
        {
            var mine = classification.Where(e => e.TeamId == team.TeamId).OrderBy(e => e.Position).ToList();
            string result = mine.Count == 0 ? "" : string.Join(" y ", mine.Select(e => e.Retired ? "abandono" : $"P{e.Position}"));
            Notify(team, "engineer", "Ingeniería", $"Informe del {track}", (result.Length > 0 ? $"Resultado: {result}. " : "") +
                "Los ingenieros han analizado la carrera: ritmo, pilotos y dónde está el coche frente a la parrilla.", "report");
        }
    }

    /// <summary>A stat's level against the grid: −2 .. +2 (in spreads of the grid; level when the cars are alike).</summary>
    private static int LevelOf(double ours, double average, double spread)
    {
        double z = (ours - average) / Math.Max(spread, 0.6);
        return z >= 1.1 ? 2 : z >= 0.35 ? 1 : z <= -1.1 ? -2 : z <= -0.35 ? -1 : 0;
    }

    public static string LevelName(int level) => level switch
    {
        2 => "Muy por encima",
        1 => "Por encima",
        -1 => "Por debajo",
        -2 => "Muy por debajo",
        _ => "En la media",
    };

    private static string Weighs(double w) => w >= 0.28 ? "aquí pesaba mucho" : w >= 0.2 ? "aquí contaba bastante" : "aquí pesaba poco";

    public Task<ApiResult<RaceReportViewResponse>> GetRaceReport(string leagueId, string leagueTeamId, int? round = null)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<RaceReportViewResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var (league, team) = t.Value;
        Sync(leagueId);
        var races = RacesOf(leagueId).Where(r => r.Season == league.SeasonNumber).OrderBy(r => r.Round).ToList();
        if (races.Count == 0)
        {
            // Between seasons: last season's last report.
            races = RacesOf(leagueId).Where(r => r.Season == league.SeasonNumber - 1).OrderBy(r => r.Round).ToList();
            if (races.Count == 0) return Done(NotFound<RaceReportViewResponse>("Informe (aún no se ha corrido ningún GP)"));
        }
        var race = round is { } n ? races.FirstOrDefault(r => r.Round == n) : races[^1];
        if (race == null) return Done(NotFound<RaceReportViewResponse>("Informe de esa carrera"));
        return Done(ApiResult<RaceReportViewResponse>.Ok(ReportView(league, team, race, races.Select(r => r.Round).ToList())));
    }

    private RaceReportViewResponse ReportView(LeagueResponse league, LeagueTeamResponse team, RaceReportResponse race, List<int> rounds)
    {
        var field = race.Classification;
        var bestLaps = field.Where(e => e.BestLapMs > 0).OrderBy(e => e.BestLapMs).ToList();
        long fastest = bestLaps.Count > 0 ? bestLaps[0].BestLapMs : 0;
        var mine = field.Where(e => e.TeamId == team.TeamId).OrderBy(e => e.CarId, StringComparer.Ordinal).ToList();
        var view = new RaceReportViewResponse
        {
            Season = race.Season, Round = race.Round, TrackId = race.TrackId, TrackName = LeagueCalendar.Get(race.TrackId).Name, Rounds = rounds,
            Points = mine.Sum(e => e.Points),
            Teams = field.Select(e => e.TeamId).Distinct().Count(),
        };
        foreach (var e in mine)
        {
            int slot = int.TryParse(e.CarId.Split('-')[^1], out var s) ? s : 1;
            view.Cars.Add(new ReportCarResponse
            {
                Slot = slot, DriverId = e.DriverId, DriverName = FullName(league.Id, e.DriverId), Grid = e.Grid, Position = e.Position,
                Retired = e.Retired, FailedPart = e.FailedPart, Points = e.Points, BestLapMs = e.BestLapMs,
                BestLapPlace = e.BestLapMs > 0 ? bestLaps.FindIndex(x => x.CarId == e.CarId) + 1 : 0,
                GapToFastestPct = e.BestLapMs > 0 && fastest > 0 ? Math.Round((e.BestLapMs - fastest) * 100.0 / fastest, 2) : 0,
                Overtakes = e.Overtakes, Mistakes = e.Mistakes, Penalties = e.Penalties, PitStops = e.PitStops,
            });
        }
        view.Cars = view.Cars.OrderBy(c => c.Slot).ToList();

        // Our pace: the team's quickest race lap among the teams'.
        var teamBest = bestLaps.GroupBy(e => e.TeamId).Select(g => (Team: g.Key, Ms: g.Min(x => x.BestLapMs))).OrderBy(x => x.Ms).ToList();
        view.PacePlace = teamBest.FindIndex(x => x.Team == team.TeamId) + 1;

        // The car against the grid on that circuit.
        var analysis = _s.Analyses.FirstOrDefault(a => a.LeagueId == league.Id && a.Season == race.Season && a.Round == race.Round && a.LeagueTeamId == team.Id);
        if (analysis != null)
        {
            view.CarPlace = analysis.CarPlace;
            foreach (var stat in CarDevelopment.Stats.OrderByDescending(s => analysis.Weights.GetValueOrDefault(s.ToString())))
            {
                string k = stat.ToString();
                int level = LevelOf(analysis.Stats.GetValueOrDefault(k), analysis.GridAverage.GetValueOrDefault(k), analysis.GridSpread.GetValueOrDefault(k));
                view.Stats.Add(new ReportStatResponse { Stat = k, Name = CarDevelopment.Name(stat), Weight = analysis.Weights.GetValueOrDefault(k), Level = level, LevelName = LevelName(level) });
            }
        }

        Findings(view);
        Verdict(view);

        // The next Grand Prix: what it asks for most, against our car as it stood here.
        int idx = league.Calendar.Count > 0 && race.Season == league.SeasonNumber ? race.Round : -1;
        if (idx >= 0 && idx < league.Calendar.Count && race.Round == rounds[^1])
        {
            string next = league.Calendar[idx];
            view.NextTrackName = LeagueCalendar.Get(next).Name;
            if (analysis != null)
            {
                var w = CarDevelopment.EraWeights(TrackLibrary.Get(next).SpeedKmh, Eras.Get(league.EraId));
                var top = w.OrderByDescending(kv => kv.Value).First().Key;
                var st = view.Stats.First(x => x.Stat == top.ToString());
                view.NextAdvice = $"{view.NextTrackName} pide sobre todo {CarDevelopment.Name(top).ToLowerInvariant()} ({w[top]:P0} del tiempo por vuelta). " + st.Level switch
                {
                    >= 1 => "Ahí vamos bien: es una oportunidad.",
                    0 => "Ahí estamos en la media.",
                    _ => "Ahí vamos por detrás: si hay una pieza que la mejore, es el momento.",
                };
            }
        }
        return view;
    }

    /// <summary>What the engineers point out, most important first (rules on the race facts).</summary>
    private void Findings(RaceReportViewResponse v)
    {
        var f = v.Findings;
        // The car: the worst gap where it mattered most, and the best strength.
        var weak = v.Stats.Where(s => s.Level < 0).OrderBy(s => s.Level * s.Weight).FirstOrDefault();
        if (weak != null) f.Add(weak.Weight >= 0.2
            ? $"Perdemos en {weak.Name.ToLowerInvariant()} ({weak.LevelName.ToLowerInvariant()} de la parrilla), y {Weighs(weak.Weight)}."
            : $"Vamos {weak.LevelName.ToLowerInvariant()} de la parrilla en {weak.Name.ToLowerInvariant()}, aunque aquí pesaba poco.");
        var strong = v.Stats.Where(s => s.Level > 0).OrderByDescending(s => s.Level * s.Weight).FirstOrDefault();
        if (strong != null) f.Add($"Nuestro punto fuerte: {strong.Name.ToLowerInvariant()} ({strong.LevelName.ToLowerInvariant()} de la parrilla).");
        if (v.Stats.Count > 0 && weak == null && strong == null) f.Add("El coche está en la media de la parrilla en todo: la diferencia la marcan los pilotos y la estrategia.");

        // Failures first among the cars: they cost the most.
        foreach (var c in v.Cars.Where(c => c.Retired && c.FailedPart != null))
            f.Insert(0, $"Avería de {c.DriverName}: {(Enum.TryParse<CarPartType>(c.FailedPart, out var p) ? CarDevelopment.Name(p).ToLowerInvariant() : c.FailedPart)}. Conviene revisar la fiabilidad y el estado de las piezas.");

        // The pace against the result.
        var finished = v.Cars.Where(c => !c.Retired).ToList();
        if (v.PacePlace > 0 && finished.Count > 0)
        {
            int best = finished.Min(c => c.Position);
            int expected = 2 * v.PacePlace - 1;
            if (best >= expected + 3) f.Add($"El ritmo daba para más: fuimos {v.PacePlace}.º en vuelta rápida entre los equipos y acabamos {best}.º.");
            else if (best <= expected - 3) f.Add($"Sacamos más de lo que daba el ritmo ({v.PacePlace}.º en vuelta rápida entre los equipos): buena carrera.");
        }

        // The drivers.
        foreach (var c in v.Cars)
        {
            if (c.Grid > 0 && !c.Retired)
            {
                int gained = c.Grid - c.Position;
                if (gained >= 4) f.Add($"{c.DriverName} remontó {gained} puestos (salió {c.Grid}.º){(c.Overtakes > 0 ? $", con {c.Overtakes} adelantamientos" : "")}.");
                else if (gained <= -4) f.Add($"{c.DriverName} perdió {-gained} puestos desde la salida ({c.Grid}.º → {c.Position}.º).");
            }
            if (c.Mistakes >= 3) f.Add($"{c.DriverName} cometió {c.Mistakes} errores: le costaron tiempo.");
            if (c.Penalties > 0) f.Add($"{c.DriverName} recibió {c.Penalties} sanción{(c.Penalties == 1 ? "" : "es")}.");
        }
        if (v.Cars.Count == 2 && v.Cars.All(c => c.BestLapMs > 0))
        {
            var (a, b) = v.Cars[0].BestLapMs <= v.Cars[1].BestLapMs ? (v.Cars[0], v.Cars[1]) : (v.Cars[1], v.Cars[0]);
            double gap = (b.BestLapMs - a.BestLapMs) / 1000.0;
            if (gap >= 0.3) f.Add($"{a.DriverName} fue {gap:0.000} s más rápido que {b.DriverName} en su mejor vuelta.".Replace(',', '.'));
        }
        if (v.Cars.Count == 2 && v.Cars.All(c => c.Grid > 0))
        {
            var q = v.Cars.OrderBy(c => c.Grid).ToList();
            if (q[1].Grid - q[0].Grid >= 5) f.Add($"En clasificación, {q[0].DriverName} ({q[0].Grid}.º) le sacó mucho a {q[1].DriverName} ({q[1].Grid}.º).");
        }
    }

    private static void Verdict(RaceReportViewResponse v)
    {
        var finished = v.Cars.Where(c => !c.Retired).ToList();
        int expected = v.PacePlace > 0 ? 2 * v.PacePlace - 1 : 11;
        int best = finished.Count > 0 ? finished.Min(c => c.Position) : 99;
        v.Verdict = finished.Count == 0 ? "BAD"
            : best <= expected - 2 || (v.Points > 0 && finished.Count == 2 && finished.All(c => c.Points > 0) && best <= expected) ? "GOOD"
            : best >= expected + 3 || (v.Cars.Count == 2 && finished.Count < 2) ? "BAD"
            : "NORMAL";
        v.VerdictName = v.Verdict switch { "GOOD" => "Buen resultado", "BAD" => "Resultado flojo", _ => "Resultado acorde" };
        string pace = v.PacePlace > 0 ? $"El ritmo de carrera nos situó {v.PacePlace}.º de {v.Teams} equipos" : "No tenemos tiempos de esta carrera";
        string car = v.CarPlace > 0 ? $" y el coche, en este circuito, es el {v.CarPlace}.º de la parrilla" : "";
        string tail = v.Verdict switch
        {
            "GOOD" => ". Hemos sacado el máximo.",
            "BAD" => finished.Count == 0 ? ". Sin coches en meta no hay nada que rascar: toca entender qué ha fallado." : ". Nos dejamos puntos por el camino.",
            _ => ". El resultado va con lo que tenemos.",
        };
        v.Conclusion = pace + car + tail;
    }
}
