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
    /// A preseason that began with the older test (see LocalGameApi.OldTest), or none at all: five days in a row. Days 1–3 the test in Bahrain (the car concept before it starts,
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
                ? "Empieza cuando se cierre el mercado de personal y dura cinco días: la presentación del coche, tres de test en Baréin y la reunión con la junta."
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
            fuelRow.AddChild(Ui.Button("COMBUSTIBLE  ›", () => { _sponsorSel = FuelSheet; Go(Page.Sponsors); }, Ui.Variant.Ghost, 0, 48));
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
        int target = LocalGameApi.ObjectiveTerms(objective).Place;
        var terms = p.Objectives.FirstOrDefault(o => o.Id == objective);
        int? place = p.Open ? null : p.CurrentPlace;
        bool ok = place <= target;
        var rows = _season?.Teams ?? new List<StandingRow>();

        var columns = Ui.HBox(16, _body);
        var left = Ui.Expand(Ui.VBox(14, columns));

        var card = Ui.Card(Ui.Panel, Ui.Border, 26, 18);
        left.AddChild(card);
        var v = Ui.VBox(12, card);
        v.AddChild(Ui.Caption(p.Open ? "Objetivo para la temporada" : $"Objetivo · temporada {p.Season}", 17));
        v.AddChild(Ui.Title(LocalGameApi.ObjectiveName(objective), 46));
        if (p.Proposed != null && p.Proposed != objective)
            v.AddChild(Ui.Label($"La junta proponía {LocalGameApi.ObjectiveName(p.Proposed).ToLowerInvariant()}.", 17, Ui.TextMuted));
        if (terms != null)
        {
            var tiles = Ui.HBox(12, v);
            tiles.AddChild(RuleTile("Si se cumple", "+" + Ui.Money(terms.Bonus), Ui.Success));
            tiles.AddChild(RuleTile("Si no se cumple", terms.Penalty > 0 ? "−" + Ui.Money(terms.Penalty) : "Sin multa", terms.Penalty > 0 ? Ui.Danger : Ui.TextSecondary));
            if (terms.Advance > 0) tiles.AddChild(RuleTile("Adelanto para desarrollo", Ui.Money(terms.Advance), Ui.Secondary));
        }

        var prog = Ui.Card(place == null ? Ui.Panel : Ui.Panel.Blend(new Color(ok ? Ui.Success : Ui.Danger, 0.1f)), place == null ? Ui.Border : new Color(ok ? Ui.Success : Ui.Danger, 0.6f), 26, 18);
        left.AddChild(prog);
        var pv = Ui.VBox(12, prog);
        pv.AddChild(Ui.Caption("Cómo vamos", 17));
        if (place is { } at)
        {
            var ph = Ui.HBox(20, pv);
            ph.AddChild(Ui.Label($"{at}.º", 60, ok ? Ui.Success : Ui.Danger, Ui.Black));
            var pt = Ui.Expand(Ui.VBox(4, ph));
            pt.Alignment = BoxContainer.AlignmentMode.Center;
            int left_ = (_season?.Calendar.Count ?? 0) - (_season?.Races.Count ?? 0);
            string togo = left_ > 0 ? $"Quedan {left_} carrera{(left_ == 1 ? "" : "s")}." : "La temporada ha terminado.";
            int ours = rows.FirstOrDefault(r => r.TeamId == MyTeam.TeamId)?.Points ?? 0;
            var edge = rows.FirstOrDefault(r => r.Position == (ok ? target + 1 : target));
            pt.AddChild(Ui.Label(left_ <= 0 ? (ok ? "Objetivo cumplido" : "Objetivo no cumplido") : ok ? "Cumplimos el objetivo" : $"{at - target} puesto{(at - target == 1 ? "" : "s")} por subir", 24, Ui.Text, Ui.Black));
            pt.AddChild(Ui.Paragraph(edge == null ? togo
                : ok ? $"{ours - edge.Points} puntos de margen sobre {Team(edge.TeamId)?.Name}, que está fuera. {togo}"
                : $"{Team(edge.TeamId)?.Name}, en el {target}.º puesto, tiene {edge.Points - ours} puntos más. {togo}", 18, Ui.TextSecondary));
            // The table as a ladder: the places that meet the objective in green, ours lit.
            var ladder = Ui.HBox(6, pv);
            for (int i = 1; i <= Math.Max(11, rows.Count); i++)
            {
                bool here = i == at;
                var step = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 44) };
                var tone = i <= target ? Ui.Success : Ui.TextMuted;
                step.AddThemeStyleboxOverride("panel", Ui.Box(here ? (ok ? Ui.Success.Darkened(0.25f) : Ui.Danger.Darkened(0.2f)) : new Color(tone, 0.16f), 6, 2, 2, here ? Colors.White : null));
                step.AddChild(Ui.Label(i.ToString(), 18, here ? Colors.White : tone, Ui.Black, HorizontalAlignment.Center));
                ladder.AddChild(step);
            }
        }
        else pv.AddChild(Ui.Paragraph(p.TestPlace is { } tp ? $"Aún no ha empezado la temporada. En el test fuimos {tp:0.#}.º de media." : "Aún no ha empezado la temporada.", 18, Ui.TextSecondary));
        left.AddChild(Ui.Paragraph("Al final de la temporada la junta paga el premio si se cumple el objetivo, o multa al equipo si no.", 17, Ui.TextMuted));

        // The constructors, with the line the board looks at.
        if (rows.Count == 0) return;
        var table = Ui.Card(Ui.Panel, Ui.Border, 22, 14);
        table.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        table.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        columns.AddChild(table);
        var tv = Ui.VBox(4, table);
        tv.AddChild(Ui.Caption("Constructores", 17));
        foreach (var r in rows)
        {
            bool ours = r.TeamId == MyTeam.TeamId;
            var team = Team(r.TeamId);
            var color = new Color(team?.Branding.PrimaryColor ?? "#888888");
            var line = Ui.Card(ours ? new Color(color, 0.2f) : new Color(0, 0, 0, 0), ours ? color : new Color(0, 0, 0, 0), 12, 8);
            tv.AddChild(line);
            var h = Ui.HBox(14, line);
            h.AddChild(Cell(r.Position.ToString(), 40, 20, r.Position <= target ? Ui.Success : Ui.TextSecondary, Ui.Black, HorizontalAlignment.Center));
            h.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(6, 28), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            h.AddChild(Ui.Expand(Ui.Label(team?.Name ?? r.Id, 20, Ui.Text, ours ? Ui.Black : Ui.Semi)));
            h.AddChild(Ui.Label(r.Points.ToString(), 20, Ui.Text, Ui.Bold, HorizontalAlignment.Right));
            if (r.Position != target) continue;
            var mark = Ui.HBox(10, tv);
            mark.AddChild(Ui.Expand(new ColorRect { Color = Ui.Success, CustomMinimumSize = new Vector2(0, 3), SizeFlagsVertical = SizeFlags.ShrinkCenter }));
            mark.AddChild(Ui.Label("OBJETIVO", 16, Ui.Success, Ui.Bold));
            mark.AddChild(Ui.Expand(new ColorRect { Color = Ui.Success, CustomMinimumSize = new Vector2(0, 3), SizeFlagsVertical = SizeFlags.ShrinkCenter }));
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
