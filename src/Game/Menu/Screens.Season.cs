using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>The league's season pages: calendar, championship tables, and the race finances.</summary>
public partial class LeagueScreen
{
    private bool _constructors;

    private CalendarRound? NextRound => _season?.Calendar.FirstOrDefault(r => r.Status == RoundStatus.Next);
    private RaceReportResponse? LastRace => _season?.Races.LastOrDefault();

    private Dictionary<string, List<string>> Lineup() => _leagueTeams.ToDictionary(t => t.TeamId, t => t.DriverIds.ToList());

    /// <summary>What each driver has trained, for the race (DriverProgression.Apply).</summary>
    private Dictionary<string, Dictionary<string, int>> Trained() =>
        _drivers.Where(d => d.Trained.Count > 0).ToDictionary(d => d.DriverId, d => d.Trained);

    private static string Signed(long amount) => (amount >= 0 ? "+" : "−") + Ui.Money(System.Math.Abs(amount));

    private string FullDriverName(string key) =>
        _drivers.FirstOrDefault(d => d.DriverId == key) is { } d ? $"{d.Identity.FirstName} {d.Identity.LastName}"
        : key.StartsWith("gen-") ? "Piloto reserva" : key;

    private string NextRoundText()
    {
        if (NextRound is not { } next) return "La temporada está en marcha.";
        return $"Ronda {next.Round} de {_season!.Calendar.Count}: {next.Name} ({next.Country}). Libres, clasificación y carrera: "
            + "los puntos y el dinero cuentan para el campeonato.";
    }

    private string ChampionText()
    {
        if (_season is not { Races.Count: > 0 } season) return "Esta liga ha finalizado.";
        var driver = season.Drivers.FirstOrDefault();
        var team = season.Teams.FirstOrDefault();
        return $"Temporada terminada. Campeón: {(driver != null ? FullDriverName(driver.Id) : "—")} ({driver?.Points} pts). "
            + $"Constructores: {Team(team?.Id)?.Name ?? "—"} ({team?.Points} pts).";
    }

    /// <summary>The last Grand Prix: podium, your cars and what the weekend earned and cost.</summary>
    private Control LastRaceCard(RaceReportResponse race, LeagueTeamResponse mine)
    {
        var card = Ui.Card(Ui.Background2, Ui.Border, 20, 16);
        var v = Ui.VBox(8, card);
        v.AddChild(Ui.Caption($"Última carrera · Ronda {race.Round} · {LeagueCalendar.Get(race.TrackId).Name}", 16));
        foreach (var e in race.Classification.Where(c => !c.Retired).Take(3))
            v.AddChild(Ui.Label($"{e.Position}º  {FullDriverName(e.DriverId)}  ·  {Team(e.TeamId)?.Branding.Abbreviation}", 19, e.Position == 1 ? Ui.Warning : Ui.Text, Ui.Bold));
        var ours = race.Classification.Where(c => c.TeamId == mine.TeamId).ToList();
        if (ours.Count > 0)
            v.AddChild(Ui.Label("Tus pilotos: " + string.Join("  ·  ", ours.Select(c => $"{DriverName(c.DriverId)} {(c.Retired ? "abandono" : c.Position + "º")}{(c.Points > 0 ? $" (+{c.Points})" : "")}")), 18, Ui.TextSecondary));
        if (race.Finances.FirstOrDefault(f => f.TeamId == mine.TeamId) is { } money)
        {
            var h = Ui.HBox(10, v);
            h.AddChild(Ui.Expand(Ui.Label($"Ingresos {Ui.Money(money.Income)}  ·  Gastos {Ui.Money(money.Expenses)}", 18, Ui.TextSecondary)));
            h.AddChild(Ui.Label(Signed(money.Net), 22, money.Net >= 0 ? Ui.Success : Ui.Danger, Ui.Bold));
        }
        return card;
    }

    // ---------- Finanzas: race by race ----------

    private void BuildRaceFinances(LeagueTeamResponse mine)
    {
        var races = _season?.Races ?? new List<RaceReportResponse>();
        var mineByRace = races.Select(r => (Race: r, Money: r.Finances.FirstOrDefault(f => f.TeamId == mine.TeamId))).Where(x => x.Money != null).ToList();
        _body.AddChild(Ui.Title("Ingresos y gastos por carrera", 28));
        if (mineByRace.Count == 0)
        {
            _body.AddChild(Ui.Paragraph("Cada Gran Premio de la temporada suma a la caja: patrocinadores, derechos de TV, premios por posición y "
                + "bonus por batir el objetivo de los patrocinadores; y resta logística, operativa, neumáticos, reparaciones y las nóminas.", 18, Ui.TextMuted));
            _body.AddChild(Ui.Paragraph($"Todos los equipos empiezan con el mismo coche y el mismo dinero. Los patrocinadores pagan {Ui.Money(RaceEconomy.SponsorBase)} "
                + $"por carrera, más cuanto más arriba estés en constructores, y {Ui.Money(RaceEconomy.PointsBonus)} extra por cada coche en los puntos.", 18, Ui.TextSecondary));
            return;
        }
        long income = mineByRace.Sum(x => x.Money!.Income), expenses = mineByRace.Sum(x => x.Money!.Expenses);
        var totals = Ui.HBox(18, _body);
        totals.AddChild(Ui.Expand(Ui.Label($"Temporada: ingresos {Ui.Money(income)} · gastos {Ui.Money(expenses)}", 20, Ui.TextSecondary)));
        totals.AddChild(Ui.Label(Signed(income - expenses), 26, income >= expenses ? Ui.Success : Ui.Danger, Ui.Bold));

        // Newest first: the full breakdown of the last race, one line for the others.
        bool first = true;
        foreach (var (race, money) in mineByRace.AsEnumerable().Reverse())
        {
            var card = Ui.Card(Ui.Panel, first ? new Color(Ui.Primary, 0.4f) : Ui.Border, 22, 14);
            _body.AddChild(card);
            var v = Ui.VBox(6, card);
            var h = Ui.HBox(12, v);
            h.AddChild(Ui.Expand(Ui.Label($"Ronda {race.Round} · {LeagueCalendar.Get(race.TrackId).Name}", 22, Ui.Text, Ui.Bold)));
            h.AddChild(Ui.Label($"+{money!.Points} pts", 19, Ui.TextSecondary, Ui.Bold));
            h.AddChild(Ui.Label(Signed(money.Net), 22, money.Net >= 0 ? Ui.Success : Ui.Danger, Ui.Bold));
            if (first)
            {
                foreach (var line in money.Lines)
                {
                    var row = Ui.HBox(10, v);
                    row.AddChild(Ui.Expand(Ui.Label(line.Label, 18, Ui.TextSecondary)));
                    row.AddChild(Ui.Label(Signed(line.Amount), 18, line.Amount >= 0 ? Ui.Success : Ui.Danger));
                }
                v.AddChild(Ui.Label($"Caja después de la carrera: {Ui.Money(money.BalanceAfter)}", 17, Ui.TextMuted));
            }
            first = false;
        }
    }

    /// <summary>Champions of the past seasons, with their era.</summary>
    private void BuildHistory()
    {
        if (_season is not { History.Count: > 0 } season) return;
        var card = Ui.Card(Ui.Background2, Ui.Border, 18, 10);
        _body.AddChild(card);
        var v = Ui.VBox(4, card);
        v.AddChild(Ui.Caption("Campeones", 16));
        foreach (var h in season.History.AsEnumerable().Reverse())
            v.AddChild(Ui.Label($"T{h.Season} · {Eras.Get(h.EraId).Name}: {FullDriverName(h.DriverChampionId)} ({h.DriverPoints} pts) · {Team(h.TeamChampionId)?.Name} ({h.TeamPoints} pts)", 18, Ui.TextSecondary));
    }

    private static string EraRules(Era e)
    {
        var parts = new List<string>();
        var strong = CarDevelopment.Stats.Where(s => e.Weight(s) > 1.05).Select(CarDevelopment.Name).ToList();
        if (strong.Count > 0) parts.Add("premia " + string.Join(", ", strong).ToLowerInvariant());
        foreach (var (d, n) in new[] { ("AERO", "aerodinámica"), ("POWERTRAIN", "motor"), ("CHASSIS", "chasis") })
            if (Math.Abs(e.Gain(d) - 1) > 0.04) parts.Add($"{n} {(e.Gain(d) - 1) * 100:+0;-0} %");
        if (Math.Abs(e.CostFactor - 1) > 0.01) parts.Add($"piezas {(e.CostFactor - 1) * 100:+0;-0} % de coste");
        if (Math.Abs(e.ReliabilityShift) > 0.001) parts.Add($"fiabilidad {e.ReliabilityShift * 100:+0;-0} pts");
        parts.Add(e.BudgetCap > 0 ? $"tope {Ui.Money(e.BudgetCap)}" : "sin tope");
        parts.Add($"{Ui.Money(e.SeasonAllowance)} de desarrollo por temporada");
        return char.ToUpper(parts[0][0]) + string.Join(" · ", parts)[1..] + ".";
    }
}
