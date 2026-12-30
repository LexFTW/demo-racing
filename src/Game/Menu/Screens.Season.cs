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
        LocalGameApi.RaceAdjustments(_drivers);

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
            if (money.Lines.FirstOrDefault(l => l.Label.StartsWith("Bonus ") || l.Label.StartsWith("Objetivo de ")) is { } goal)
                v.AddChild(Fitted(Ui.Label(goal.Amount > 0 ? $"{goal.Label} +{Ui.Money(goal.Amount)}" : goal.Label, 17, goal.Amount > 0 ? Ui.Success : Ui.TextMuted)));
            var h = Ui.HBox(10, v);
            h.AddChild(Ui.Expand(Ui.Label($"Ingresos {Ui.Money(money.Income)}  ·  Gastos {Ui.Money(money.Expenses)}", 18, Ui.TextSecondary)));
            h.AddChild(Ui.Label(Signed(money.Net), 22, money.Net >= 0 ? Ui.Success : Ui.Danger, Ui.Bold));
        }
        return card;
    }

    // ---------- Finanzas ----------

    /// <summary>The race whose income and expenses are open in the list (0: the last one).</summary>
    private int _moneyRound;

    /// <summary>
    /// The cash and how it has moved race by race, what is committed in payrolls, where the season's money comes from
    /// and goes to, and each race's account (tap one to open it).
    /// </summary>
    private void BuildFinances()
    {
        var mine = MyTeam;
        if (mine == null) { _body.AddChild(Ui.Paragraph("No hay datos financieros disponibles todavía.")); return; }
        var f = mine.Finances;
        var races = (_season?.Races ?? new List<RaceReportResponse>())
            .Select(r => (Race: r, Money: r.Finances.FirstOrDefault(x => x.TeamId == mine.TeamId))).Where(x => x.Money != null).Select(x => (x.Race, Money: x.Money!)).ToList();
        long income = races.Sum(x => x.Money.Income), expenses = races.Sum(x => x.Money.Expenses);

        var top = Ui.HBox(16, _body);
        var cash = Ui.Card(Ui.Panel, Ui.Border, 24, 16);
        cash.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        cash.SizeFlagsStretchRatio = 1.5f;
        top.AddChild(cash);
        var cv = Ui.VBox(6, cash);
        var ch = Ui.HBox(16, cv);
        var amount = Ui.Expand(Ui.VBox(2, ch));
        amount.AddChild(Ui.Caption("Caja", 17));
        amount.AddChild(Ui.Label(Ui.Money(f.Balance), 46, f.Balance >= 0 ? Ui.Text : Ui.Danger, Ui.Black));
        if (races.Count > 0)
        {
            var net = Ui.VBox(2, ch);
            net.AddChild(Ui.Label("ESTA TEMPORADA", 17, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
            net.AddChild(Ui.Label(Signed(income - expenses), 30, income >= expenses ? Ui.Success : Ui.Danger, Ui.Black, HorizontalAlignment.Right));
            var first = races[0].Money;
            cv.AddChild(new BalanceChart
            {
                Start = first.BalanceAfter - first.Net,
                Races = races.Select(x => (LeagueCalendar.Get(x.Race.TrackId).CountryCode, x.Money.BalanceAfter, x.Money.Net)).ToList(),
                CustomMinimumSize = new Vector2(0, 270), SizeFlagsVertical = SizeFlags.ExpandFill,
            });
        }
        else
        {
            cv.AddChild(Ui.Paragraph("Cada Gran Premio suma patrocinadores, derechos de TV y premios por posición, y resta logística, operativa, neumáticos, reparaciones y las nóminas. "
                + "Aquí verás cómo evoluciona la caja carrera a carrera.", 18, Ui.TextSecondary));
        }

        var side = Ui.Expand(Ui.VBox(12, top));
        side.AddChild(MoneyCard("Presupuesto de desarrollo", f.DevelopmentBudget, "Para desarrollar las piezas del coche."));
        if (f.TransferBudget > 0) side.AddChild(MoneyCard("Presupuesto de fichajes", f.TransferBudget, "Para la subasta inicial; lo que sobre pasa a la caja."));
        side.AddChild(PayrollCard("Nómina de pilotos", f.DriverPayroll, "temporada"));
        side.AddChild(PayrollCard("Nómina de personal", f.StaffPayroll, "semana"));
        if (races.Count == 0) return;

        var row = Ui.HBox(16, _body);
        // Where it all comes from and goes to, biggest first.
        var sums = races.SelectMany(x => x.Money.Lines).Where(l => l.Amount != 0)
            // Every sponsor on one line, and every bonus on another.
            .GroupBy(l => l.Label.StartsWith("Patrocinio: ") ? "Patrocinadores" : l.Label.StartsWith("Bonus ") ? "Bonus de patrocinador" : l.Label.Split(" (")[0]).Select(g => (Label: g.Key, Amount: g.Sum(l => l.Amount))).ToList();
        var flow = Ui.Card(Ui.Panel, Ui.Border, 24, 16);
        flow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        flow.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        row.AddChild(flow);
        var fv = Ui.VBox(10, flow);
        double most = sums.Max(x => Math.Abs((double)x.Amount));
        foreach (var (title, total, color, lines) in new[]
        {
            ("Ingresos", income, Ui.Success, sums.Where(x => x.Amount > 0).OrderByDescending(x => x.Amount)),
            ("Gastos", expenses, Ui.Danger, sums.Where(x => x.Amount < 0).OrderBy(x => x.Amount)),
        })
        {
            var th = Ui.HBox(10, fv);
            th.AddChild(Ui.Expand(Ui.Label(title, 22, Ui.Text, Ui.Black)));
            th.AddChild(Ui.Label(Ui.Money(total), 22, color, Ui.Black));
            foreach (var line in lines)
            {
                var lh = Ui.HBox(12, fv);
                var label = Cell(line.Label, 330, 18, Ui.TextSecondary);
                lh.AddChild(label);
                var bar = Ui.Expand(Ui.Meter(Math.Abs(line.Amount) / most, new Color(color, 0.75f), 0, 12));
                bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                lh.AddChild(bar);
                lh.AddChild(Cell(Ui.Money(Math.Abs(line.Amount)), 130, 18, Ui.Text, Ui.Bold, HorizontalAlignment.Right));
            }
        }

        // Race by race, newest first; one of them open.
        var list = Ui.Expand(Ui.VBox(8, row));
        int open = races.Any(x => x.Race.Round == _moneyRound) ? _moneyRound : races[^1].Race.Round;
        foreach (var (race, money) in races.AsEnumerable().Reverse())
        {
            bool isOpen = race.Round == open;
            var head = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 58) };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
                head.AddThemeStyleboxOverride(st, Ui.Box(st == "hover" ? Ui.SurfaceHover : isOpen ? Ui.Surface : Ui.Panel, 10, 0, 0, Ui.Border));
            var h = Ui.HBox(12);
            h.SetAnchorsPreset(LayoutPreset.FullRect);
            h.OffsetLeft = 20; h.OffsetRight = -20;
            h.AddChild(Ui.Expand(Ui.Label($"R{race.Round} · {LeagueCalendar.Get(race.TrackId).Name}", 20, Ui.Text, Ui.Bold)));
            h.AddChild(Ui.Label($"+{money.Points} pts", 18, Ui.TextSecondary, Ui.Bold));
            h.AddChild(Cell(Signed(money.Net), 150, 20, money.Net >= 0 ? Ui.Success : Ui.Danger, Ui.Bold, HorizontalAlignment.Right));
            IgnoreMouse(h);
            head.AddChild(h);
            int round = race.Round;
            head.Pressed += () => { _moneyRound = round; Build(); };
            list.AddChild(head);
            if (!isOpen) continue;
            var detail = Ui.Card(new Color(0, 0, 0, 0.25f), Ui.Border, 20, 10);
            list.AddChild(detail);
            var v = Ui.VBox(5, detail);
            foreach (var line in money.Lines)
            {
                var lh = Ui.HBox(10, v);
                lh.AddChild(Ui.Expand(Ui.Label(line.Label, 18, Ui.TextSecondary)));
                lh.AddChild(Ui.Label(line.Amount == 0 ? "—" : Signed(line.Amount), 18, line.Amount == 0 ? Ui.TextMuted : line.Amount > 0 ? Ui.Success : Ui.Danger));
            }
        }
    }

    private static Control MoneyCard(string title, long amount, string note)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 22, 12);
        card.TooltipText = note;
        var h = Ui.HBox(12, card);
        h.AddChild(Ui.Expand(Ui.Caption(title, 17)));
        h.AddChild(Ui.Label(Ui.Money(amount), 28, Ui.Secondary, Ui.Black));
        return card;
    }

    private static Control PayrollCard(string title, Payroll p, string period)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 22, 12);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        var v = Ui.VBox(8, card);
        v.Alignment = BoxContainer.AlignmentMode.Center;
        var h = Ui.HBox(10, v);
        h.AddChild(Ui.Expand(Ui.Caption(title, 17)));
        h.AddChild(Ui.Label($"{Ui.Money(p.Committed)} de {Ui.Money(p.Available)} / {period}", 18, Ui.TextSecondary, Ui.Bold));
        double used = p.Available > 0 ? (double)p.Committed / p.Available : 0;
        v.AddChild(Ui.Meter(used, used > 0.9 ? Ui.Danger : used > 0.7 ? Ui.Warning : Ui.Success, 0, 14));
        v.AddChild(Ui.Label($"Quedan {Ui.Money(p.Remaining)}", 20, Ui.Text, Ui.Bold));
        return card;
    }

    /// <summary>Champions of the past seasons, with their era.</summary>
    private void BuildHistory(VBoxContainer into)
    {
        if (_season is not { History.Count: > 0 } season) return;
        var card = Ui.Card(Ui.Background2, Ui.Border, 18, 10);
        into.AddChild(card);
        var v = Ui.VBox(4, card);
        v.AddChild(Ui.Caption("Campeones", 16));
        foreach (var h in season.History.AsEnumerable().Reverse())
            v.AddChild(Ui.Label($"T{h.Season} · {Eras.Get(h.EraId).Name}: {FullDriverName(h.DriverChampionId)} ({h.DriverPoints} pts) · {Team(h.TeamChampionId)?.Name} ({h.TeamPoints} pts)", 18, Ui.TextSecondary));
    }

    private static string EraRules(Era e, SportingRules rules)
    {
        var parts = new List<string>();
        var strong = CarDevelopment.Stats.Where(s => e.Weight(s) > 1.05).Select(CarDevelopment.Name).ToList();
        if (strong.Count > 0) parts.Add("premia " + string.Join(", ", strong).ToLowerInvariant());
        foreach (var (d, n) in new[] { ("AERO", "aerodinámica"), ("POWERTRAIN", "motor"), ("CHASSIS", "chasis") })
            if (Math.Abs(e.Gain(d) - 1) > 0.04) parts.Add($"{n} {(e.Gain(d) - 1) * 100:+0;-0} %");
        if (Math.Abs(e.CostFactor - 1) > 0.01) parts.Add($"piezas {(e.CostFactor - 1) * 100:+0;-0} % de coste");
        if (Math.Abs(e.ReliabilityShift) > 0.001) parts.Add($"fiabilidad {e.ReliabilityShift * 100:+0;-0} pts");
        parts.Add(rules.Cap(e) > 0 ? $"tope {Ui.Money(rules.Cap(e))}" : "sin tope");
        parts.Add($"{Ui.Money(rules.Allowance(e))} de desarrollo por temporada");
        return char.ToUpper(parts[0][0]) + string.Join(" · ", parts)[1..] + ".";
    }
}

/// <summary>The cash after each race as a line, over a bar with what each race left (green) or cost (red).</summary>
public partial class BalanceChart : Control
{
    public long Start;
    public List<(string Code, long Balance, long Net)> Races = new();

    public override void _Draw()
    {
        if (Races.Count == 0) return;
        const float left = 96, bottom = 34, topPad = 16;
        var area = new Rect2(left, topPad, Size.X - left - 24, Size.Y - topPad - bottom);
        var values = new List<double> { Start };
        values.AddRange(Races.Select(r => (double)r.Balance));
        double lo = values.Min(), hi = values.Max();
        // Room around the line, and never so tight that a small change looks like a fall off a cliff.
        double span = Math.Max(hi - lo, Math.Max(Math.Abs(hi) * 0.15, 2_000_000));
        double mid = (hi + lo) / 2;
        lo = mid - span * 0.75; hi = mid + span * 0.65;
        float Y(double v) => area.End.Y - (float)((v - lo) / (hi - lo)) * area.Size.Y;
        float X(int i) => area.Position.X + area.Size.X * i / Races.Count;

        // Three levels of money behind.
        for (int k = 0; k <= 2; k++)
        {
            double v = lo + (hi - lo) * (0.12 + 0.38 * k);
            DrawLine(new Vector2(area.Position.X, Y(v)), new Vector2(area.End.X, Y(v)), new Color(1, 1, 1, 0.07f), 2);
            DrawString(Ui.Regular, new Vector2(0, Y(v) + 6), $"{v / 1e6:0} M $", HorizontalAlignment.Right, left - 14, 16, Ui.TextMuted);
        }
        // What each race left.
        double biggest = Math.Max(1, Races.Max(r => Math.Abs((double)r.Net)));
        float half = area.Size.Y * 0.17f, zero = area.End.Y - half, width = Mathf.Min(46, area.Size.X / Races.Count * 0.42f);
        DrawLine(new Vector2(area.Position.X, zero), new Vector2(area.End.X, zero), new Color(1, 1, 1, 0.12f), 2);
        for (int i = 0; i < Races.Count; i++)
        {
            float h = (float)(Math.Abs((double)Races[i].Net) / biggest) * half;
            var color = new Color(Races[i].Net >= 0 ? Ui.Success : Ui.Danger, 0.5f);
            DrawRect(new Rect2(X(i + 1) - width / 2, Races[i].Net >= 0 ? zero - h : zero, width, h), color);
            DrawString(Ui.Bold, new Vector2(X(i + 1) - 40, Size.Y - 8), Races[i].Code, HorizontalAlignment.Center, 80, 16, Ui.TextSecondary);
        }
        var pts = values.Select((v, i) => new Vector2(X(i), Y(v))).ToArray();
        DrawPolyline(pts, Ui.Secondary, 5, true);
        foreach (var p in pts) DrawCircle(p, 7, Ui.Secondary);
        DrawCircle(pts[^1], 4, Colors.White);
    }
}
