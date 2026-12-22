using System;
using System.Linq;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

public partial class LeagueScreen
{
    private RaceReportViewResponse? _report;
    /// <summary>The round on screen (null = the last one).</summary>
    private int? _reportRound;
    private bool _reportMissing;

    private async System.Threading.Tasks.Task LoadReport()
    {
        if (MyTeam is not { } mine) return;
        var r = await Menu.Api.GetRaceReport(_leagueId, mine.Id, _reportRound);
        _report = r.IsSuccess ? r.Value : null;
        _reportMissing = r.IsFailure;
    }

    /// <summary>
    /// Paddock › Informe: the engineers' report on a Grand Prix. On the left our two cars (start, finish,
    /// fastest lap against the field, overtakes, mistakes, stops); on the right the car against the grid on that
    /// circuit (each characteristic's level and how much it counted), what the engineers found, their
    /// conclusion and what the next circuit asks for. Rounds of the season can be browsed.
    /// </summary>
    private void BuildReport()
    {
        var r = _report;
        if (r == null)
        {
            _body.AddChild(Ui.Title("Informe de carrera", 30));
            _body.AddChild(Ui.Paragraph(_reportMissing ? "Aún no se ha corrido ningún Gran Premio: después de cada carrera los ingenieros dejan aquí su análisis." : "Cargando…", 19, Ui.TextSecondary));
            return;
        }

        var head = Ui.HBox(12, _body);
        head.AddChild(Ui.Expand(Ui.Title($"Informe · {r.TrackName}", 30)));
        int at = r.Rounds.IndexOf(r.Round);
        void GoRound(int round) { _reportRound = round; _report = null; _ = ReloadReport(); }
        var prev = Ui.Button("‹", () => GoRound(r.Rounds[at - 1]), Ui.Variant.Ghost, 60, 52);
        prev.Disabled = at <= 0;
        head.AddChild(prev);
        head.AddChild(Ui.Label($"Ronda {r.Round} · T{r.Season}", 18, Ui.TextSecondary, Ui.Bold));
        var next = Ui.Button("›", () => GoRound(r.Rounds[at + 1]), Ui.Variant.Ghost, 60, 52);
        next.Disabled = at < 0 || at >= r.Rounds.Count - 1;
        head.AddChild(next);

        // Verdict and the headline numbers.
        var tone = r.Verdict switch { "GOOD" => Ui.Success, "BAD" => Ui.Danger, _ => Ui.Warning };
        var top = Ui.Card(Ui.Panel, tone, 20, 14);
        _body.AddChild(top);
        var tv = Ui.VBox(8, top);
        var th = Ui.HBox(24, tv);
        th.AddChild(Ui.Label(r.VerdictName.ToUpperInvariant(), 24, tone, Ui.Black));
        th.AddChild(Ui.Expand(Ui.Label($"{r.Points} punto{(r.Points == 1 ? "" : "s")}", 20, Ui.Text, Ui.Bold)));
        if (r.PacePlace > 0) th.AddChild(Ui.Label($"Ritmo {r.PacePlace}.º/{r.Teams}", 19, Ui.TextSecondary, Ui.Bold));
        if (r.CarPlace > 0) th.AddChild(Ui.Label($"Coche aquí {r.CarPlace}.º/{r.Teams}", 19, Ui.TextSecondary, Ui.Bold));
        tv.AddChild(Ui.Paragraph(r.Conclusion, 17, Ui.TextSecondary));

        var cols = Ui.HBox(16, _body);
        var left = Ui.VBox(12, cols);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.SizeFlagsStretchRatio = 1;
        var right = Ui.VBox(12, cols);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        right.SizeFlagsStretchRatio = 1.15f;

        // Our cars.
        foreach (var c in r.Cars)
        {
            var card = Ui.Card(Ui.Panel, Ui.Border, 18, 12);
            left.AddChild(card);
            var v = Ui.VBox(8, card);
            var h = Ui.HBox(10, v);
            h.AddChild(Ui.Expand(Ui.Label(c.DriverName, 21, Ui.Text, Ui.Black)));
            string res = c.Retired ? "ABANDONO" : $"P{c.Position}";
            h.AddChild(Ui.Label(res, 26, c.Retired ? Ui.Danger : c.Points > 0 ? Ui.Success : Ui.Text, Ui.Black));
            var facts = Ui.HBox(18, v);
            void Fact(string label, string value, Color? color = null)
            {
                var f = Ui.VBox(0, facts);
                f.AddChild(Ui.Caption(label, 12));
                f.AddChild(Ui.Label(value, 18, color ?? Ui.Text, Ui.Bold));
            }
            if (c.Grid > 0)
            {
                int gained = c.Retired ? 0 : c.Grid - c.Position;
                Fact("Salida", $"{c.Grid}.º" + (c.Retired || gained == 0 ? "" : gained > 0 ? $"  ▲{gained}" : $"  ▼{-gained}"), gained > 0 ? Ui.Success : gained < 0 ? Ui.Danger : null);
            }
            if (c.BestLapMs > 0) Fact("Vuelta rápida", $"{LocalGameApi.LapText(c.BestLapMs)} · {c.BestLapPlace}.º", c.BestLapPlace == 1 ? new Color("#B36BFF") : null);
            if (c.BestLapMs > 0 && c.GapToFastestPct > 0) Fact("A la mejor", $"+{c.GapToFastestPct:0.00} %".Replace(',', '.'));
            Fact("Adelant.", c.Overtakes.ToString());
            Fact("Errores", c.Mistakes.ToString(), c.Mistakes >= 3 ? Ui.Warning : null);
            Fact("Paradas", c.PitStops.ToString());
            if (c.Points > 0) Fact("Puntos", $"+{c.Points}", Ui.Success);
            if (c.Retired && c.FailedPart != null)
                v.AddChild(Ui.Label("Avería: " + (Enum.TryParse<DemoRacing.Domain.CarPartType>(c.FailedPart, out var p) ? DemoRacing.Domain.CarDevelopment.Name(p) : c.FailedPart), 16, Ui.Danger, Ui.Bold));
        }

        // What the engineers found.
        if (r.Findings.Count > 0)
        {
            var fc = Ui.Card(Ui.Panel, Ui.Border, 18, 12);
            left.AddChild(fc);
            var fv = Ui.VBox(8, fc);
            fv.AddChild(Ui.Caption("Lo que han visto los ingenieros", 14));
            foreach (var f in r.Findings) fv.AddChild(Ui.Paragraph("• " + f, 16, Ui.Text));
        }

        // The car against the grid on this circuit.
        var sc = Ui.Card(Ui.Panel, Ui.Border, 18, 12);
        right.AddChild(sc);
        var sv = Ui.VBox(10, sc);
        sv.AddChild(Ui.Caption($"El coche frente a la parrilla · {r.TrackName}", 14));
        if (r.Stats.Count == 0) sv.AddChild(Ui.Paragraph("Esta carrera no tiene análisis del coche.", 16, Ui.TextMuted));
        foreach (var s in r.Stats)
        {
            var row = Ui.HBox(10, sv);
            var n = Ui.VBox(0, row);
            n.CustomMinimumSize = new Vector2(200, 0);
            n.AddChild(Ui.Label(s.Name, 17, Ui.Text, Ui.Bold));
            n.AddChild(Ui.Label($"Pesa {s.Weight:P0} aquí", 13, Ui.TextMuted));
            // Five boxes, −2 .. +2, the middle one is the grid's average.
            var scale = Ui.HBox(4, row);
            scale.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            for (int k = -2; k <= 2; k++)
            {
                bool on = k == s.Level;
                var col = k < 0 ? Ui.Danger : k > 0 ? Ui.Success : Ui.Warning;
                var box = Ui.Card(on ? col : new Color(col, 0.12f), null, 0, 0);
                box.CustomMinimumSize = new Vector2(0, 18);
                box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                box.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                scale.AddChild(box);
            }
            var lv = Ui.Label(s.LevelName, 15, s.Level < 0 ? Ui.Danger : s.Level > 0 ? Ui.Success : Ui.TextSecondary, Ui.Bold);
            lv.CustomMinimumSize = new Vector2(150, 0);
            lv.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(lv);
        }
        if (r.Stats.Count > 0) sv.AddChild(Ui.Paragraph("Comparado con la media de la parrilla en esta carrera. Los números de los rivales no se ven: es lo que deducen tus ingenieros.", 13, Ui.TextMuted));

        if (r.NextAdvice != null || r.NextTrackName != null)
        {
            var nc = Ui.Card(Ui.Panel, Ui.Secondary, 18, 12);
            right.AddChild(nc);
            var nv = Ui.VBox(8, nc);
            nv.AddChild(Ui.Caption($"Próximo GP · {r.NextTrackName}", 14));
            nv.AddChild(Ui.Paragraph(r.NextAdvice ?? "Sin datos del coche para el próximo circuito.", 16, Ui.Text));
            nv.AddChild(Ui.Button("IR A LA FÁBRICA  ›", () => Go(Page.Factory), Ui.Variant.Ghost, 0, 52));
        }
    }

    private async System.Threading.Tasks.Task ReloadReport()
    {
        await LoadReport();
        if (_page == Page.Report) Build();
    }
}
