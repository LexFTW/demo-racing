using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

public partial class LeagueScreen
{
    private PreseasonResponse? _preseason;

    /// <summary>
    /// Paddock › Pretemporada: the four decisions before the first Grand Prix (launch, board objective, car
    /// concept, the test programme of each day) as four cards, and the test's timesheet. Once the season is on,
    /// what was decided and how the objective is going.
    /// </summary>
    private void BuildPreseason()
    {
        var mine = MyTeam;
        var p = _preseason;
        if (mine == null || p == null)
        {
            // Before the preseason (auction, staff market) or once the season is over: nothing to decide yet.
            _body.AddChild(Ui.Title("Pretemporada", 30));
            _body.AddChild(Ui.Paragraph(_league?.Status is LeagueStatus.DriverAuction or LeagueStatus.StaffNegotiations or LeagueStatus.Waiting
                ? "Empieza cuando se cierre el mercado de personal: entonces decidirás la presentación del coche, el objetivo de la junta, el concepto del coche y el programa de cada día del test."
                : "La próxima pretemporada empieza con la nueva temporada.", 19, Ui.TextSecondary));
            return;
        }
        bool open = p.Open;

        // Head: what's left and when the test is.
        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Expand(Ui.Title(open ? $"Pretemporada · {(p.DaysLeft == 1 ? "último día" : $"faltan {p.DaysLeft} días")}" : $"Temporada {p.Season} · lo que decidiste", 30)));
        string test = !open ? $"Test en Baréin: {p.TestDaysDone} día{(p.TestDaysDone == 1 ? "" : "s")}"
            : p.TestDaysDone >= p.TestDays ? "Test terminado"
            : p.DaysToTest > 0 ? $"Test en Baréin en {p.DaysToTest} día{(p.DaysToTest == 1 ? "" : "s")} ({p.TestDays} días)"
            : $"Test en Baréin: día {p.TestDaysDone + 1} de {p.TestDays}";
        head.AddChild(Ui.Label(test, 19, Ui.Warning, Ui.Bold));
        if (open) _body.AddChild(Ui.Paragraph("Puedes cambiar de idea hasta que empiece la temporada: entonces se paga la presentación, la junta adelanta su dinero y el concepto queda fijo para todo el año.", 16, Ui.TextMuted));

        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        _body.AddChild(grid);
        grid.Resized += () => { int cols = grid.Size.X >= 1300 ? 2 : 1; if (grid.Columns != cols) grid.Columns = cols; };

        VBoxContainer Card(string title, string? subtitle)
        {
            var card = Ui.Card(Ui.Panel, Ui.Border, 20, 14);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            card.SizeFlagsVertical = SizeFlags.Fill;
            grid.AddChild(card);
            var v = Ui.VBox(10, card);
            var h = Ui.HBox(10, v);
            h.AddChild(Ui.Expand(Ui.Label(title.ToUpperInvariant(), 20, Ui.Text, Ui.Black)));
            if (subtitle != null) h.AddChild(Ui.Label(subtitle, 15, Ui.TextMuted, Ui.Bold));
            return v;
        }

        // Options as chips; the chosen one's description below.
        void Choice(VBoxContainer v, List<PreseasonOptionResponse> options, string current, Func<PreseasonOptionResponse, string> extra, Action<string> pick)
        {
            var row = Ui.HBox(8, v);
            foreach (var o in options)
            {
                var id = o.Id;
                var chip = Ui.Chip(o.Name, o.Id == current, () => pick(id));
                chip.Disabled = !open;
                row.AddChild(Ui.Expand(chip));
            }
            var chosen = options.FirstOrDefault(o => o.Id == current) ?? options[0];
            v.AddChild(Ui.Paragraph(chosen.Description, 16, Ui.TextSecondary));
            if (extra(chosen) is { Length: > 0 } x) v.AddChild(Ui.Label(x, 17, Ui.Warning, Ui.Bold));
        }

        // 1. The launch.
        var launch = Card("Presentación del coche", null);
        Choice(launch, p.Launches, p.Plan.Launch, o => o.Cost > 0 ? $"Cuesta {Ui.Money(o.Cost)}" : "", id => SavePreseason(new PreseasonRequest { Launch = id }));
        launch.AddChild(Ui.Button("DECORACIÓN  ›", () => Go(Page.Livery), Ui.Variant.Ghost, 0, 52));

        // 2. The board's objective.
        var board = Card("Objetivo de la junta", p.CurrentPlace is { } place ? $"vais {place}.º" : null);
        Choice(board, p.Objectives, p.Plan.Objective,
            o => (o.Advance > 0 ? $"Adelanta {Ui.Money(o.Advance)} · " : "") + $"premio {Ui.Money(o.Bonus)}" + (o.Penalty > 0 ? $" · multa {Ui.Money(o.Penalty)}" : ""),
            id => SavePreseason(new PreseasonRequest { Objective = id }));

        // 3. The car concept.
        var concept = Card("Concepto del coche", "toda la temporada");
        Choice(concept, p.Concepts, p.Plan.Concept, _ => "", id => SavePreseason(new PreseasonRequest { Concept = id }));
        var shift = LocalGameApi.ConceptShift(p.Plan.Concept);
        if (shift.Count > 0)
        {
            var sh = Ui.HBox(14, concept);
            foreach (var (stat, d) in shift.OrderByDescending(kv => kv.Value))
                sh.AddChild(Ui.Label($"{DemoRacing.Domain.CarDevelopment.Name(stat)} {(d > 0 ? "+" : "−")}{Math.Abs(d):0.##}", 15, d > 0 ? Ui.Success : Ui.Danger, Ui.Bold));
        }

        // 4. The test: a programme per day, the pace hidden or not, and the timesheet.
        var tv = Card("Test de pretemporada", "Baréin");
        for (int day = 1; day <= p.TestDays; day++)
        {
            int d = day;
            bool done = day <= p.TestDaysDone;
            string program = p.Plan.Programs.GetValueOrDefault(day) ?? TestProgram.Reliability;
            var row = Ui.HBox(8, tv);
            var lbl = Ui.Label($"Día {day}", 17, done ? Ui.TextMuted : Ui.Text, Ui.Bold);
            lbl.CustomMinimumSize = new Vector2(80, 0);
            lbl.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(lbl);
            if (done)
            {
                // A day already run: what we did, our time and where it put us.
                var dayLaps = p.Laps.Where(l => l.Day == day).OrderBy(l => l.LapMs).ToList();
                int at = dayLaps.FindIndex(l => l.LeagueTeamId == mine.Id);
                var ours = at >= 0 ? dayLaps[at] : null;
                row.AddChild(Ui.Expand(Ui.Label(LocalGameApi.ProgramName(program), 17, Ui.TextSecondary, Ui.Bold)));
                if (ours != null) row.AddChild(Ui.Label($"{LocalGameApi.LapText(ours.LapMs)} · {at + 1}.º · {ours.Laps} vueltas", 17, Ui.Secondary, Ui.Bold));
                continue;
            }
            foreach (var o in p.Programs)
            {
                var id = o.Id;
                var chip = Ui.Chip(o.Name, o.Id == program, () => SavePreseason(new PreseasonRequest { TestDay = d, Program = id }));
                chip.Disabled = !open;
                row.AddChild(Ui.Expand(chip));
            }
        }
        var next = p.Programs.FirstOrDefault(o => o.Id == (p.Plan.Programs.GetValueOrDefault(Math.Min(p.TestDays, p.TestDaysDone + 1)) ?? TestProgram.Reliability));
        if (next != null && open && p.TestDaysDone < p.TestDays) tv.AddChild(Ui.Paragraph(next.Description, 15, Ui.TextSecondary));
        var hide = Ui.Chip(p.Plan.HidePace ? "RITMO ESCONDIDO (más gasolina)" : "ENSEÑAR EL RITMO REAL", p.Plan.HidePace, () => SavePreseason(new PreseasonRequest { HidePace = !p.Plan.HidePace }));
        hide.Disabled = !open;
        tv.AddChild(hide);
        if (p.Laps.Count > 0)
        {
            int last = p.Laps.Max(l => l.Day);
            var day = p.Laps.Where(l => l.Day == last).OrderBy(l => l.LapMs).ToList();
            tv.AddChild(Ui.Caption($"Tiempos del día {last}", 14));
            long best = day[0].LapMs;
            for (int i = 0; i < day.Count; i++)
            {
                var l = day[i];
                bool me = l.LeagueTeamId == mine.Id;
                var team = TeamOfLeagueTeam(l.LeagueTeamId);
                var h = Ui.HBox(10, tv);
                var pos = Ui.Label($"{i + 1}.", 16, Ui.TextMuted, Ui.Bold);
                pos.CustomMinimumSize = new Vector2(34, 0);
                h.AddChild(pos);
                if (team != null) h.AddChild(Ui.TeamTag(team.Branding.Abbreviation, team.Branding.PrimaryColor, null, 15));
                h.AddChild(Ui.Expand(Ui.Label(me ? $"{LocalGameApi.ProgramName(l.Program)} · {l.Laps} vueltas" : $"{l.Laps} vueltas", 14, Ui.TextMuted)));
                h.AddChild(Ui.Label(i == 0 ? LocalGameApi.LapText(l.LapMs) : $"+{(l.LapMs - best) / 1000.0:0.000}".Replace(',', '.'), 17, me ? Ui.Secondary : Ui.Text, Ui.Bold));
            }
            tv.AddChild(Ui.Paragraph("Ojo: los equipos ruedan con programas y gasolina distintos, y algunos esconden su ritmo.", 14, Ui.TextMuted));
        }
    }

    private async void SavePreseason(PreseasonRequest request)
    {
        if (MyTeam is not { } mine) return;
        var r = await Menu.Call(Menu.Api.SetPreseason(_leagueId, mine.Id, request));
        if (r == null || !IsInsideTree()) return;
        _preseason = r;
        Build();
    }
}
