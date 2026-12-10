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
    private Dictionary<string, double> Cars() => _leagueTeams.ToDictionary(t => t.TeamId, t => t.CarPerformance);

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

    // ---------- Calendario ----------

    private void BuildCalendar()
    {
        if (_season == null) { _body.AddChild(Ui.Paragraph("No se ha podido cargar el calendario.")); return; }
        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Expand(Ui.Title($"Calendario — {_season.Calendar.Count} Grandes Premios", 32)));
        head.AddChild(Ui.Label($"{_season.Races.Count} disputados", 20, Ui.TextSecondary));
        if (_league!.Status is not (LeagueStatus.Season or LeagueStatus.Closed))
            _body.AddChild(Ui.Paragraph("Las carreras puntúan cuando la liga entra en temporada.", 18, Ui.TextMuted));
        var mine = MyTeam;
        foreach (var round in _season.Calendar)
        {
            bool next = round.Status == RoundStatus.Next && _league.Status == LeagueStatus.Season;
            var card = Ui.Card(next ? new Color(Ui.Primary, 0.12f) : Ui.Panel, next ? Ui.Primary : Ui.Border, 22, 14);
            _body.AddChild(card);
            var h = Ui.HBox(18, card);
            var n = Ui.Label(round.Round.ToString(), 34, round.Status == RoundStatus.Done ? Ui.TextMuted : Ui.Text, Ui.Black, HorizontalAlignment.Center);
            n.CustomMinimumSize = new Vector2(60, 0);
            h.AddChild(n);
            var info = Ui.VBox(2);
            info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            h.AddChild(info);
            info.AddChild(Ui.Label(round.Name, 23, Ui.Text, Ui.Bold));
            info.AddChild(Ui.Label(round.Country, 17, Ui.TextSecondary));
            if (round.Status == RoundStatus.Done)
            {
                var race = _season.Races.FirstOrDefault(r => r.Round == round.Round);
                var col = Ui.VBox(2);
                h.AddChild(col);
                if (round.WinnerDriverId != null)
                    col.AddChild(Ui.Label($"🏆 {FullDriverName(round.WinnerDriverId)} · {Team(round.WinnerTeamId)?.Branding.Abbreviation}", 19, Ui.Warning, Ui.Bold, HorizontalAlignment.Right));
                if (race?.Finances.FirstOrDefault(f => f.TeamId == mine?.TeamId) is { } money)
                    col.AddChild(Ui.Label($"Tu equipo: +{money.Points} pts · {Signed(money.Net)}", 17, money.Net >= 0 ? Ui.Success : Ui.Danger, null, HorizontalAlignment.Right));
            }
            else if (next && mine != null)
                h.AddChild(Ui.Button("CORRER  ›", () => Menu.LaunchRace(_leagueId, mine.TeamId, Lineup(), round.TrackId, round.Round, Cars()), Ui.Variant.Primary, 200, 62));
            else
                h.AddChild(Ui.Label(round.Status == RoundStatus.Next ? "SIGUIENTE" : "PRÓXIMAMENTE", 16, Ui.TextMuted, Ui.Bold));
        }
    }

    // ---------- Clasificación ----------

    private void BuildStandings()
    {
        if (_season == null) { _body.AddChild(Ui.Paragraph("No se ha podido cargar la clasificación.")); return; }
        var head = Ui.HBox(12, _body);
        head.AddChild(Ui.Expand(Ui.Title("Clasificación", 32)));
        head.AddChild(Ui.Chip("PILOTOS", !_constructors, () => { _constructors = false; Build(); }, 180));
        head.AddChild(Ui.Chip("CONSTRUCTORES", _constructors, () => { _constructors = true; Build(); }, 240));
        _body.AddChild(Ui.Paragraph($"Puntos: {string.Join("-", ChampionshipPoints.Table)} del 1º al 10º. Empates: victorias, podios y mejor resultado.", 17, Ui.TextMuted));
        var rows = _constructors ? _season.Teams : _season.Drivers;
        if (rows.Count == 0) { _body.AddChild(Ui.Paragraph("Todavía no se ha disputado ninguna carrera.")); return; }

        var header = Ui.HBox(14, _body);
        void Col(string text, float width, HorizontalAlignment align = HorizontalAlignment.Center)
        {
            var l = Ui.Label(text, 15, Ui.TextMuted, Ui.Bold, align);
            l.CustomMinimumSize = new Vector2(width, 0);
            if (width == 0) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            header.AddChild(l);
        }
        Col("POS", 60); Col(_constructors ? "EQUIPO" : "PILOTO", 0, HorizontalAlignment.Left); Col("VICT.", 80); Col("PODIOS", 90); Col("PTS", 90);

        string? mineTeam = MyTeam?.TeamId;
        foreach (var r in rows)
        {
            var team = Team(r.TeamId);
            bool ours = r.TeamId == mineTeam;
            var card = Ui.Card(ours ? new Color(team?.Branding.PrimaryColor ?? "#333333").Darkened(0.6f) : Ui.Panel, ours ? new Color(team?.Branding.PrimaryColor ?? "#ffffff") : Ui.Border, 16, 8);
            _body.AddChild(card);
            var h = Ui.HBox(14, card);
            var pos = Ui.Label(r.Position.ToString(), 24, r.Position <= 3 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Center);
            pos.CustomMinimumSize = new Vector2(60, 0);
            h.AddChild(pos);
            h.AddChild(new ColorRect { Color = new Color(team?.Branding.PrimaryColor ?? "#888888"), CustomMinimumSize = new Vector2(6, 40) });
            var name = Ui.VBox(0);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            h.AddChild(name);
            name.AddChild(Ui.Label(_constructors ? team?.Name ?? r.Id : FullDriverName(r.Id), 21, Ui.Text, Ui.Bold));
            if (!_constructors) name.AddChild(Ui.Label(team?.Name ?? "", 16, Ui.TextSecondary));
            void Cell(string text, float width, Color? color = null)
            {
                var l = Ui.Label(text, 21, color ?? Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Center);
                l.CustomMinimumSize = new Vector2(width, 0);
                h.AddChild(l);
            }
            Cell(r.Wins.ToString(), 80);
            Cell(r.Podiums.ToString(), 90);
            Cell(r.Points.ToString(), 90, Ui.Text);
        }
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
}
