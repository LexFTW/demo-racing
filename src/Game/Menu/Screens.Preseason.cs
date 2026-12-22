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
    /// Paddock › Pretemporada: five days in a row. Days 1–3 the test in Bahrain (the car concept before it starts,
    /// a programme each day, the pace shown or hidden, the timesheet); day 4 the car launch; day 5 the board
    /// meeting, which proposes the season's objective from the test. A strip on top says where we are.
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
                ? "Empieza cuando se cierre el mercado de personal y dura cinco días: tres de test en Baréin, la presentación del coche y la reunión con la junta."
                : "La próxima pretemporada empieza con la nueva temporada.", 19, Ui.TextSecondary));
            return;
        }
        bool open = p.Open;
        int today = open ? p.Day : 6;

        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Expand(Ui.Title(open ? $"Pretemporada · día {p.Day} de 5" : $"Temporada {p.Season} · la pretemporada", 30)));
        if (open) head.AddChild(Ui.Label(p.DaysLeft <= 1 ? "Mañana empieza la temporada" : $"Primer GP en {p.DaysLeft} días", 19, Ui.Warning, Ui.Bold));

        // The five steps.
        var steps = Ui.HBox(8, _body);
        string[] names = { "Test · día 1", "Test · día 2", "Test · día 3", "Presentación", "Junta" };
        for (int k = 1; k <= 5; k++)
        {
            bool now = k == today, past = k < today;
            var st = Ui.Card(now ? Ui.Secondary : Ui.Panel, now ? Ui.Secondary : Ui.Border, 12, 10);
            st.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            steps.AddChild(st);
            var sv = Ui.VBox(2, st);
            sv.AddChild(Ui.Label($"DÍA {k}", 13, now ? Ui.Text : Ui.TextMuted, Ui.Bold));
            sv.AddChild(Ui.Label((past ? "✓ " : "") + names[k - 1], 17, now ? Ui.Text : past ? Ui.TextSecondary : Ui.TextMuted, Ui.Black));
        }

        // The fuel company is signed before the season (after the first race, changing it costs).
        if (open)
        {
            var fuelRow = Ui.HBox(12, _body);
            fuelRow.AddChild(Ui.Expand(Ui.Label(mine.FuelSupplier is { } fs && fs != FuelSuppliers.Standard
                ? $"Combustible: {FuelSuppliers.Get(fs).Name}" : "Aún no tienes proveedor de combustible: elige antes del primer GP (luego cambiar cuesta).", 17,
                mine.FuelSupplier is null or FuelSuppliers.Standard ? Ui.Warning : Ui.TextSecondary, Ui.Bold)));
            fuelRow.AddChild(Ui.Button("COMBUSTIBLE  ›", () => Go(Page.Sponsors), Ui.Variant.Ghost, 0, 48));
        }

        VBoxContainer Card(string title, string? subtitle, bool active)
        {
            var card = Ui.Card(Ui.Panel, active ? Ui.Secondary : Ui.Border, 20, 14);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _body.AddChild(card);
            var v = Ui.VBox(10, card);
            var h = Ui.HBox(10, v);
            h.AddChild(Ui.Expand(Ui.Label(title.ToUpperInvariant(), 20, Ui.Text, Ui.Black)));
            if (subtitle != null) h.AddChild(Ui.Label(subtitle, 15, active ? Ui.Secondary : Ui.TextMuted, Ui.Bold));
            return v;
        }

        // Options as chips; the chosen one's description below.
        void Choice(VBoxContainer v, List<PreseasonOptionResponse> options, string current, Func<PreseasonOptionResponse, string> extra, Action<string> pick, bool enabled)
        {
            var row = Ui.HBox(8, v);
            foreach (var o in options)
            {
                var id = o.Id;
                var chip = Ui.Chip(o.Name, o.Id == current, () => pick(id));
                chip.Disabled = !enabled;
                row.AddChild(Ui.Expand(chip));
            }
            var chosen = options.FirstOrDefault(o => o.Id == current) ?? options[0];
            v.AddChild(Ui.Paragraph(chosen.Description, 16, Ui.TextSecondary));
            if (extra(chosen) is { Length: > 0 } x) v.AddChild(Ui.Label(x, 17, Ui.Warning, Ui.Bold));
        }

        // ---- Days 1–3: the test.
        bool testing = open && today <= p.TestDays;
        var tv = Card("Test de pretemporada · Baréin", testing ? $"hoy: día {today}" : p.TestDaysDone >= p.TestDays ? "terminado" : null, testing);
        // The concept: before the first day runs.
        bool conceptOpen = open && p.TestDaysDone == 0;
        tv.AddChild(Ui.Caption(conceptOpen ? "Concepto del coche · se fija al acabar el primer día" : "Concepto del coche · toda la temporada", 14));
        Choice(tv, p.Concepts, p.Plan.Concept, _ => "", id => SavePreseason(new PreseasonRequest { Concept = id }), conceptOpen);
        var shift = LocalGameApi.ConceptShift(p.Plan.Concept);
        if (shift.Count > 0)
        {
            var sh = Ui.HBox(14, tv);
            foreach (var (stat, d) in shift.OrderByDescending(kv => kv.Value))
                sh.AddChild(Ui.Label($"{DemoRacing.Domain.CarDevelopment.Name(stat)} {(d > 0 ? "+" : "−")}{Math.Abs(d):0.##}", 15, d > 0 ? Ui.Success : Ui.Danger, Ui.Bold));
        }
        tv.AddChild(Ui.Caption("Programa de cada día", 14));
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
        if (testing)
        {
            var next = p.Programs.FirstOrDefault(o => o.Id == (p.Plan.Programs.GetValueOrDefault(Math.Min(p.TestDays, p.TestDaysDone + 1)) ?? TestProgram.Reliability));
            if (next != null) tv.AddChild(Ui.Paragraph(next.Description + " El día se rueda a medianoche.", 15, Ui.TextSecondary));
            var hide = Ui.Chip(p.Plan.HidePace ? "RITMO ESCONDIDO (más gasolina)" : "ENSEÑAR EL RITMO REAL", p.Plan.HidePace, () => SavePreseason(new PreseasonRequest { HidePace = !p.Plan.HidePace }));
            tv.AddChild(hide);
        }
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

        // ---- Day 4: the launch.
        bool launching = open && today == 4 && !p.Plan.Launched;
        var launch = Card("Presentación del coche", today < 4 ? "día 4" : p.Plan.Launched ? "hecha" : "hoy", launching);
        if (today < 4) launch.AddChild(Ui.Paragraph("Tras el test, el día 4. Mientras, puedes ir preparando la decoración.", 16, Ui.TextMuted));
        else Choice(launch, p.Launches, p.Plan.Launch, o => o.Cost > 0 ? $"Cuesta {Ui.Money(o.Cost)}" : "", id => SavePreseason(new PreseasonRequest { Launch = id }), launching);
        launch.AddChild(Ui.Button("DECORACIÓN  ›", () => Go(Page.Livery), Ui.Variant.Ghost, 0, 52));

        // ---- Day 5: the board.
        var board = Card("Reunión con la junta", p.Proposed == null ? "día 5" : open ? "hoy" : "hecha", open && p.Proposed != null);
        if (p.Proposed == null)
            board.AddChild(Ui.Paragraph("El día 5 la junta mira cómo fue el test y propone el objetivo de la temporada en el mundial de constructores.", 16, Ui.TextMuted));
        else
        {
            board.AddChild(Ui.Paragraph((p.TestPlace is { } tp ? $"En el test fuimos {tp:0.#}.º de media. " : "") +
                $"La junta propone: {LocalGameApi.ObjectiveName(p.Proposed).ToLowerInvariant()}. Acepta una más ambiciosa o una más prudente.", 17, Ui.Text));
            Choice(board, p.Objectives, p.Plan.Objective,
                o => (o.Advance > 0 ? $"Adelanta {Ui.Money(o.Advance)} · " : "") + $"premio {Ui.Money(o.Bonus)}" + (o.Penalty > 0 ? $" · multa {Ui.Money(o.Penalty)}" : ""),
                id => SavePreseason(new PreseasonRequest { Objective = id }), open);
        }
        board.AddChild(Ui.Button("VER LA JUNTA  ›", () => Go(Page.Board), Ui.Variant.Ghost, 0, 52));
    }

    /// <summary>
    /// Sede › Junta: the season's objective, what's at stake and how it's going (the constructors' place,
    /// the gap to the objective). Before the meeting, when it will be.
    /// </summary>
    private void BuildBoard()
    {
        _body.AddChild(Ui.Title("Junta directiva", 30));
        var p = _preseason;
        if (MyTeam == null || p == null || (p.Open && p.Proposed == null))
        {
            _body.AddChild(Ui.Paragraph("La junta se reúne el día 5 de la pretemporada, después del test: propondrá el objetivo de la temporada según lo visto en Baréin.", 19, Ui.TextSecondary));
            return;
        }
        string objective = p.CurrentObjective ?? p.Plan.Objective;
        var terms = p.Objectives.FirstOrDefault(o => o.Id == objective);
        int target = objective switch { BoardObjective.Title => 1, BoardObjective.Podium => 3, BoardObjective.Top5 => 5, _ => 8 };

        var card = Ui.Card(Ui.Panel, Ui.Border, 24, 18);
        _body.AddChild(card);
        var v = Ui.VBox(12, card);
        v.AddChild(Ui.Caption(p.Open ? "Objetivo para la temporada" : $"Objetivo · temporada {p.Season}", 14));
        v.AddChild(Ui.Label(LocalGameApi.ObjectiveName(objective).ToUpperInvariant(), 34, Ui.Text, Ui.Black));
        if (terms != null)
        {
            var row = Ui.HBox(24, v);
            if (terms.Advance > 0) row.AddChild(Ui.Label($"Adelanto {Ui.Money(terms.Advance)}", 18, Ui.TextSecondary, Ui.Bold));
            row.AddChild(Ui.Label($"Premio {Ui.Money(terms.Bonus)}", 18, Ui.Success, Ui.Bold));
            if (terms.Penalty > 0) row.AddChild(Ui.Label($"Multa {Ui.Money(terms.Penalty)}", 18, Ui.Danger, Ui.Bold));
        }
        if (p.Proposed != null && p.Proposed != objective)
            v.AddChild(Ui.Paragraph($"La junta proponía {LocalGameApi.ObjectiveName(p.Proposed).ToLowerInvariant()}.", 15, Ui.TextMuted));

        var prog = Ui.Card(Ui.Panel, Ui.Border, 24, 18);
        _body.AddChild(prog);
        var pv = Ui.VBox(10, prog);
        pv.AddChild(Ui.Caption("Cómo vamos", 14));
        if (p.CurrentPlace is { } place && !p.Open)
        {
            bool ok = place <= target;
            pv.AddChild(Ui.Label($"{place}.º en constructores", 28, ok ? Ui.Success : Ui.Danger, Ui.Black));
            pv.AddChild(Ui.Paragraph(ok ? "Ahora mismo cumplimos el objetivo." : $"Hace falta acabar {target}.º o mejor: {place - target} puesto{(place - target == 1 ? "" : "s")} por subir.", 17, Ui.TextSecondary));
            var bar = new ProgressBar { MinValue = 0, MaxValue = 11, Value = 11 - place, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 14) };
            pv.AddChild(bar);
        }
        else pv.AddChild(Ui.Paragraph(p.TestPlace is { } tp ? $"Aún no ha empezado la temporada. En el test fuimos {tp:0.#}.º de media." : "Aún no ha empezado la temporada.", 17, Ui.TextSecondary));
        pv.AddChild(Ui.Paragraph("Al final de la temporada la junta paga el premio si se cumple el objetivo, o multa al equipo si no.", 15, Ui.TextMuted));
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
