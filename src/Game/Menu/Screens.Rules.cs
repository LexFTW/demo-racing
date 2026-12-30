using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Campeonato › Reglamento, laid out like Clasificación beside it: on the left the title, what to look at and its card;
/// on the right a table that scrolls on its own. Three things to look at: the vote under way (the season's proposal or the
/// next regulation), the regulation in force with what is wearing it out, and the sporting rules with what was voted before.
/// </summary>
public partial class LeagueScreen
{
    private enum RulesTab { Vote, Regulation, Norms }
    /// <summary>What was picked (null: the vote while there is one, else the regulation).</summary>
    private RulesTab? _rulesTab;
    /// <summary>The proposal open in the vote for the next regulation.</summary>
    private string? _eraSel;

    private bool VotingRule => _era?.RuleVote is { Approved: null };
    private bool VotingEra => _era is { Vote.Open: true, NextEraId: null };

    private Control BuildRules()
    {
        var page = Ui.HBox(18);
        page.SizeFlagsVertical = SizeFlags.ExpandFill;
        var side = Ui.VBox(12, page);
        side.CustomMinimumSize = new Vector2(690, 0);
        if (_era is not { } info || _league == null) { side.AddChild(Ui.Paragraph("No se ha podido cargar el reglamento.")); return page; }
        bool voting = VotingRule || VotingEra;
        var tab = _rulesTab is { } picked && (picked != RulesTab.Vote || voting) ? picked : voting ? RulesTab.Vote : RulesTab.Regulation;
        side.AddChild(Ui.Title(tab switch { RulesTab.Vote => VotingRule ? "Votación" : "Próximo reglamento", RulesTab.Norms => "Normas deportivas", _ => "Reglamento" }, 32));
        var tabs = Ui.HBox(8, side);
        void Tab(string name, RulesTab t) => tabs.AddChild(Ui.Expand(Ui.Chip(name, t == tab, () => { _rulesTab = t; Build(); })));
        if (voting) Tab("VOTACIÓN", RulesTab.Vote);
        Tab("REGLAMENTO", RulesTab.Regulation);
        Tab("NORMAS", RulesTab.Norms);
        var right = Ui.Expand(Ui.VBox(6, page));
        if (tab == RulesTab.Vote && VotingRule) SeasonVoteOn(side, right, info.RuleVote!);
        else if (tab == RulesTab.Vote) EraVote(side, right, info.Vote!);
        else if (tab == RulesTab.Norms) Norms(side, right, info);
        else Regulation(side, right, info);
        return page;
    }

    // ---------- Pieces ----------

    /// <summary>A card of the left column, with its small heading.</summary>
    private static VBoxContainer SideCard(VBoxContainer side, string caption, bool fill = false)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 24, 16);
        if (fill) card.SizeFlagsVertical = SizeFlags.ExpandFill;
        side.AddChild(card);
        var v = Ui.VBox(10, card);
        v.AddChild(Ui.Caption(caption, 17));
        return v;
    }

    /// <summary>The heading of a table on the right, over its columns.</summary>
    private static void TableHead(VBoxContainer into, params (string Text, float Width, HorizontalAlignment Align)[] columns)
    {
        var margin = new MarginContainer();
        foreach (var edge in new[] { "left", "right" }) margin.AddThemeConstantOverride("margin_" + edge, 16);
        into.AddChild(margin);
        var h = Ui.HBox(14, margin);
        foreach (var (text, width, align) in columns)
        {
            var l = Ui.Label(text, 16, Ui.TextMuted, Ui.Bold, align);
            l.CustomMinimumSize = new Vector2(width, 0);
            if (width == 0) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            h.AddChild(l);
        }
    }

    private static HBoxContainer TableRow(VBoxContainer table, Color? color = null, int pad = 9)
    {
        var line = Ui.Card(color is { } c ? new Color(c, 0.22f) : Ui.Panel, color ?? Ui.Border, 14, pad);
        table.AddChild(line);
        return Ui.HBox(14, line);
    }

    // ---------- The regulation ----------

    private void Regulation(VBoxContainer side, VBoxContainer right, EraResponse info)
    {
        var era = Eras.Get(info.EraId);
        var v = SideCard(side, $"En vigor desde la T{info.EraStartSeason}", true);
        EraSheet(v, era);
        int ran = info.Season - info.EraStartSeason + 1;
        v.AddChild(Ui.Label(info.LastSeason == info.Season ? "Última temporada con este reglamento" : info.LastSeason > 0 ? $"La T{info.LastSeason} será la última"
            : ran == 1 ? "Primera temporada con este reglamento" : $"{ran} temporadas con este reglamento", 18, info.LastSeason > 0 ? Ui.Warning : Ui.TextMuted, Ui.Bold));
        if (info.NextEraId is { } next)
        {
            var n = SideCard(side, $"Desde la T{info.Season + 1}");
            n.AddChild(Ui.Label(Eras.Get(next).Name, 26, Ui.Text, Ui.Black));
            n.AddChild(Ui.Button("PREPARAR EL COCHE NUEVO  ›", () => Go(Page.Factory), Ui.Variant.Primary, 0, 60));
        }
        PressureCard(right, info);
        var asks = Ui.Card(Ui.Panel, Ui.Border, 24, 16);
        asks.SizeFlagsVertical = SizeFlags.ExpandFill;
        right.AddThemeConstantOverride("separation", 12);
        right.AddChild(asks);
        EraFactors(asks, era);
    }

    /// <summary>A regulation in short: its name, what it is like, how one races with it and its four figures.</summary>
    private void EraSheet(VBoxContainer v, Era era)
    {
        v.AddChild(Ui.Label(era.Name, 36, Ui.Text, Ui.Black));
        v.AddChild(Ui.Paragraph(era.Description, 19, Ui.TextSecondary));
        // What the race is like with it, thing by thing.
        foreach (var (name, text) in era.Race.Explained())
        {
            var h = Ui.HBox(16, v);
            h.SizeFlagsVertical = SizeFlags.ExpandFill;
            h.AddChild(Cell(name, 240, 18, Ui.Text, Ui.Bold));
            var t = Ui.Expand(Ui.Paragraph(text, 17, Ui.TextSecondary));
            t.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(t);
        }
        EraFigures(v, era);
    }

    /// <summary>What decides (car or driver) and the money, in a row of tiles.</summary>
    private void EraFigures(VBoxContainer v, Era era, int size = 28)
    {
        var rules = _league!.Rules;
        Tiles(v, size, ("Coche", $"{era.CarShare * 100:0} %", Ui.Text), ("Piloto", $"{(1 - era.CarShare) * 100:0} %", Ui.Text),
            ("Tope de gasto", rules.Cap(era) is > 0 and var cap ? Ui.Money(cap) : "Sin tope", Ui.Warning), ("Desarrollo", Ui.Money(rules.Allowance(era)), Ui.Success));
    }

    /// <summary>What the circuits reward and what the designs give, two short lists of bars.</summary>
    private static void EraFactors(Control into, Era era)
    {
        var h = Ui.HBox(40, into);
        h.SizeFlagsVertical = SizeFlags.ExpandFill;
        VBoxContainer Column(string caption)
        {
            var v = Ui.Expand(Ui.VBox(12, h));
            v.AddChild(Ui.Caption(caption, 17));
            return v;
        }
        var stats = Column("Lo que premian los circuitos");
        foreach (var s in CarDevelopment.Stats.OrderByDescending(era.Weight)) FactorRow(stats, CarDevelopment.Name(s), era.Weight(s));
        var parts = Column("Diseños y piezas");
        foreach (var (d, n) in new[] { ("AERO", "Aerodinámica"), ("POWERTRAIN", "Motor"), ("CHASSIS", "Chasis") }) FactorRow(parts, n, era.Gain(d));
        FactorRow(parts, "Coste de las piezas", era.CostFactor, false);
        FactorRow(parts, "Desgaste", era.WearFactor, false);
    }

    /// <summary>A factor (1 = as always) as a bar and a signed percentage; <paramref name="good"/>: more is better.</summary>
    private static void FactorRow(VBoxContainer v, string label, double factor, bool good = true)
    {
        var h = Ui.HBox(12, v);
        h.SizeFlagsVertical = SizeFlags.ExpandFill;
        h.AddChild(Cell(label, 210, 19, Ui.TextSecondary));
        bool more = factor > 1.005, less = factor < 0.995;
        var tone = !more && !less ? Ui.TextSecondary : more == good ? Ui.Success : Ui.Danger;
        var bar = Ui.Expand(Ui.Meter(factor / 2, new Color(tone, 0.75f), 0, 12));
        bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(bar);
        h.AddChild(Cell(more || less ? $"{(factor - 1) * 100:+0;−0} %" : "Normal", 84, 19, tone, Ui.Bold, HorizontalAlignment.Right));
    }

    /// <summary>What is wearing the regulation out, as the board shows how we are doing: the figure, what it means, and each cause.</summary>
    private void PressureCard(VBoxContainer into, EraResponse info)
    {
        double total = info.Pressure.Sum(p => p.Points);
        bool announced = info.LastSeason > 0;
        var tone = announced ? Ui.Danger : total >= 70 ? Ui.Warning : Ui.Text;
        var card = Ui.Card(announced ? Ui.Panel.Blend(new Color(tone, 0.1f)) : Ui.Panel, announced ? new Color(tone, 0.6f) : Ui.Border, 24, 16);
        into.AddChild(card);
        var v = Ui.VBox(12, card);
        v.AddChild(Ui.Caption("Presión sobre la FIA", 17));
        var head = Ui.HBox(20, v);
        head.AddChild(Ui.Label($"{(announced ? 100 : Math.Min(100, Math.Floor(total))):0} %", 60, tone, Ui.Black));
        var said = Ui.Expand(Ui.VBox(4, head));
        said.Alignment = BoxContainer.AlignmentMode.Center;
        string cause = (info.Pressure.FirstOrDefault(p => p.Id == info.Cause)?.Name ?? "Desgaste").ToLowerInvariant();
        said.AddChild(Ui.Label(announced ? info.LastSeason == info.Season ? "La próxima temporada, reglamento nuevo" : $"La T{info.LastSeason} será la última con este reglamento"
            : total >= PressureCause.Full ? "La FIA lo cambiará al acabar la temporada" : total >= 70 ? "La FIA empieza a hablar de cambios" : "El reglamento aguanta", 24, Ui.Text, Ui.Black));
        said.AddChild(Ui.Paragraph(announced ? $"Lo que más ha pesado: {cause}." + (info.LastSeason > info.Season ? " En ella votaréis el siguiente." : "")
            : "Sube con lo que va mal en cada carrera. Llena al acabar una temporada, la siguiente es la última.", 18, Ui.TextSecondary));
        double most = Math.Max(30, info.Pressure.Select(p => p.Points).DefaultIfEmpty(0).Max());
        foreach (var p in info.Pressure.OrderByDescending(p => p.Points))
        {
            var h = Ui.HBox(12, v);
            h.AddChild(Cell(p.Name, 150, 18, Ui.Text, Ui.Bold));
            h.AddChild(Cell(p.Description, 400, 18, Ui.TextSecondary));
            var bar = Ui.Expand(Ui.Meter(p.Points / most, new Color(announced ? Ui.Danger : Ui.Warning, 0.75f), 0, 12));
            bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(bar);
            h.AddChild(Cell($"{p.Points:0}", 50, 18, p.Points >= 0.5 ? Ui.Text : Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        }
    }

    // ---------- The vote for the next regulation ----------

    /// <summary>The three proposals on the left; the open one in full on the right, with its button.</summary>
    private void EraVote(VBoxContainer side, VBoxContainer right, EraVoteResponse vote)
    {
        string open = vote.Candidates.Contains(_eraSel ?? "") ? _eraSel! : vote.YourVote ?? vote.Candidates[0];
        foreach (string id in vote.Candidates)
        {
            var e = Eras.Get(id);
            bool on = id == open;
            var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 130), SizeFlagsVertical = SizeFlags.ExpandFill };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
                b.AddThemeStyleboxOverride(st, Ui.Box(on ? Ui.Panel.Blend(new Color(Ui.Primary, 0.18f)) : st == "hover" ? Ui.Surface : Ui.Panel, 10, 0, 0, on ? Ui.Primary : Ui.Border));
            b.Pressed += () => { _eraSel = id; Build(); };
            var h = Ui.HBox(14);
            h.SetAnchorsPreset(LayoutPreset.FullRect);
            h.OffsetLeft = 24; h.OffsetRight = -24;
            b.AddChild(h);
            var t = Ui.Expand(Ui.VBox(6, h));
            t.Alignment = BoxContainer.AlignmentMode.Center;
            t.AddChild(Fitted(Ui.Label(e.Name, 26, Ui.Text, Ui.Black)));
            t.AddChild(Fitted(Ui.Label(e.ShareLabel, 18, Ui.TextSecondary)));
            if (vote.YourVote == id) t.AddChild(Ui.Label("TU VOTO", 17, Ui.Success, Ui.Black));
            var n = Ui.VBox(0, h);
            n.Alignment = BoxContainer.AlignmentMode.Center;
            int votes = vote.Tally.GetValueOrDefault(id);
            n.AddChild(Ui.Label(votes.ToString(), 40, Ui.Text, Ui.Black, HorizontalAlignment.Right));
            n.AddChild(Ui.Label(votes == 1 ? "VOTO" : "VOTOS", 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
            IgnoreMouse(h);
            side.AddChild(b);
        }
        side.AddChild(Ui.Paragraph($"Se cierra tras la ronda {vote.ClosesAfterRound}. Los equipos de la IA votan al cerrar. El reglamento nuevo reinicia todos los coches.", 17, Ui.TextMuted));

        var era = Eras.Get(open);
        right.AddThemeConstantOverride("separation", 12);
        var card = Ui.Card(Ui.Panel, Ui.Border, 24, 18);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        right.AddChild(card);
        var v = Ui.VBox(16, card);
        v.AddChild(Ui.Caption("Propuesta", 17));
        v.AddChild(Ui.Label(era.Name, 40, Ui.Text, Ui.Black));
        v.AddChild(Ui.Paragraph(era.Description, 20, Ui.TextSecondary));
        EraFigures(v, era, 36);
        // The race with it: what would change stands out from what stays as it is.
        var now = Eras.Get(_league!.EraId).Race.Named;
        Tiles(v, 26, era.Race.Named.Zip(now, (x, y) => (x.What, x.Value, x.Value == y.Value ? Ui.TextSecondary : Ui.Success)).ToArray());
        EraFactors(v, era);
        if (MyTeam is not { } mine) return;
        bool voted = vote.YourVote == open;
        var go = Ui.Button(voted ? "ES TU VOTO" : $"VOTAR {era.Name.ToUpperInvariant()}", async () =>
        {
            var r = await Menu.Call(Menu.Api.VoteEra(_leagueId, new EraVoteRequest { LeagueTeamId = mine.Id, EraId = open }));
            if (r != null) { Menu.Toast($"Has votado: {era.Name}", MainMenu.ToastKind.Success); await Refresh(); }
        }, voted ? Ui.Variant.Secondary : Ui.Variant.Primary, 0, 68);
        go.Disabled = voted;
        v.AddChild(go);
    }

    // ---------- The season's vote ----------

    /// <summary>What a proposal changes besides the points: what, how it is now, how it would be.</summary>
    private List<(string What, string Now, string Then)> Changes(SportingNorm norm)
    {
        var era = Eras.Get(_league!.NextEraId ?? _league.EraId);
        var (a, b) = (_league.Rules, norm.Apply(_league.Rules));
        var list = new List<(string, string, string)>();
        string Yes(bool x) => x ? "Sí" : "No";
        if (a.PolePoint != b.PolePoint) list.Add(("Punto por la pole", Yes(a.PolePoint), Yes(b.PolePoint)));
        if (a.FastestLapPoint != b.FastestLapPoint) list.Add(("Punto por la vuelta rápida", Yes(a.FastestLapPoint), Yes(b.FastestLapPoint)));
        if (a.DoubleFinale != b.DoubleFinale) list.Add(("Última carrera", a.DoubleFinale ? "Puntos dobles" : "Normal", b.DoubleFinale ? "Puntos dobles" : "Normal"));
        if (a.CapFactor != b.CapFactor && era.BudgetCap > 0) list.Add(("Tope de gasto", Ui.Money(a.Cap(era)), Ui.Money(b.Cap(era))));
        if (a.PrizeSpread != b.PrizeSpread) list.Add(("Premio del 1.º y del último", $"{Ui.Money(a.Prize(1))} · {Ui.Money(a.Prize(11))}", $"{Ui.Money(b.Prize(1))} · {Ui.Money(b.Prize(11))}"));
        if (a.TunnelScale != b.TunnelScale) list.Add(("Túnel por GP, 1.º y último", $"{Hours(a.TunnelGrant(1, 11))} · {Hours(a.TunnelGrant(11, 11))}", $"{Hours(b.TunnelGrant(1, 11))} · {Hours(b.TunnelGrant(11, 11))}"));
        if (a.DevelopmentFactor != b.DevelopmentFactor) list.Add(("Desarrollo por temporada", Ui.Money(a.Allowance(era)), Ui.Money(b.Allowance(era))));
        return list;
    }

    private static string Hours(double h) => $"{h:0.#} h".Replace('.', ',');

    private static string NormKind(string kind) => kind switch
    {
        SportingNorm.Money => "dinero", SportingNorm.Development => "desarrollo", SportingNorm.Calendar => "calendario", _ => "puntos",
    };

    /// <summary>The proposal and our three buttons on the left; how every team votes on the right.</summary>
    private void SeasonVoteOn(VBoxContainer side, VBoxContainer right, RuleVoteResponse vote)
    {
        var norm = vote.Proposal;
        var v = SideCard(side, $"Propuesta · {NormKind(norm.Kind)}", true);
        v.AddChild(Wrapped(norm.IsSwap ? "Cambiar un circuito" : norm.Name, 34));
        if (norm.IsSwap)
        {
            foreach (var (what, id, tone) in new[] { ("Sale", norm.CircuitOut, Ui.Danger), ("Entra", norm.CircuitIn, Ui.Success) })
            {
                var c = Ui.Card(Ui.Panel, Ui.Border, 20, 10);
                c.SizeFlagsVertical = SizeFlags.ExpandFill;
                v.AddChild(c);
                var h = Ui.HBox(20, c);
                h.AddChild(id != null && TrackLibrary.All.TryGetValue(id, out var track)
                    ? new TrackOutline(track) { Thickness = 4, CustomMinimumSize = new Vector2(270, 130) } : new Control { CustomMinimumSize = new Vector2(270, 130) });
                var t = Ui.Expand(Ui.VBox(4, h));
                t.Alignment = BoxContainer.AlignmentMode.Center;
                t.AddChild(Ui.Label(what.ToUpperInvariant(), 17, tone, Ui.Black));
                t.AddChild(Wrapped(LeagueCalendar.Get(id ?? "").Name, 24));
            }
        }
        else
        {
            v.AddChild(Ui.Paragraph(norm.Description, 19, Ui.TextSecondary));
            // The points, place by place; anything else, as it is over as it would be.
            if (norm.PointsTable is { } points && !points.SequenceEqual(_league!.Rules.Points)) PointsChange(v, _league.Rules.Points, points);
            foreach (var (what, now, then) in Changes(norm))
                foreach (var (when, text, tone) in new[] { ("Ahora", now, Ui.TextSecondary), ("Sería", then, Ui.Success) })
                {
                    var c = Ui.Card(Ui.Panel, Ui.Border, 24, 10);
                    c.SizeFlagsVertical = SizeFlags.ExpandFill;
                    v.AddChild(c);
                    var cv = Ui.VBox(4, c);
                    cv.Alignment = BoxContainer.AlignmentMode.Center;
                    cv.AddChild(Ui.Label(when.ToUpperInvariant(), 17, tone, Ui.Black));
                    cv.AddChild(Fitted(Ui.Label(text, 32, Ui.Text, Ui.Black)));
                    cv.AddChild(Ui.Label(what, 17, Ui.TextMuted, Ui.Bold));
                }
        }
        v.AddChild(Ui.Label($"Se aplicaría desde la T{vote.Season + 1}", 18, Ui.TextMuted, Ui.Bold));

        var mine = MyTeam;
        if (mine != null)
        {
            var buttons = Ui.HBox(8, side);
            foreach (var (id, text, said) in new[] { (RuleVote.For, "A FAVOR", "a favor"), (RuleVote.Abstain, "ABSTENERSE", "abstención"), (RuleVote.Against, "EN CONTRA", "en contra") })
                buttons.AddChild(Ui.Expand(Ui.Button(text, async () =>
                {
                    var r = await Menu.Call(Menu.Api.VoteRule(_leagueId, new RuleVoteRequest { LeagueTeamId = mine.Id, Vote = id }));
                    if (r != null) { Menu.Toast($"Tu voto: {said}", MainMenu.ToastKind.Success); await Refresh(); }
                }, vote.YourVote == id ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 68)));
        }

        int Of(string x) => vote.Votes.Values.Count(o => o == x);
        Tiles(right, ("A favor", Of(RuleVote.For).ToString(), Ui.Success), ("Abstenciones", Of(RuleVote.Abstain).ToString(), Ui.TextSecondary), ("En contra", Of(RuleVote.Against).ToString(), Ui.Danger));
        TableHead(right, ("EQUIPO", 0, HorizontalAlignment.Left), ("VOTO", 200, HorizontalAlignment.Right));
        var table = Ui.VBox(6);
        right.AddChild(Ui.Scroll(table));
        int Side(string? x) => x switch { RuleVote.For => 0, RuleVote.Abstain => 1, RuleVote.Against => 2, _ => 3 };
        foreach (var team in _leagueTeams.OrderBy(t => Side(vote.Votes.GetValueOrDefault(t.Id))).ThenBy(t => Team(t.TeamId)?.Name))
        {
            bool ours = team.Id == mine?.Id;
            var color = TeamColor(team.TeamId);
            var h = TableRow(table, ours ? color : null, 7);
            h.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(6, 30), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            h.AddChild(Ui.Expand(Ui.Label(Team(team.TeamId)?.Name ?? team.TeamId, 20, Ui.Text, Ui.Bold)));
            var (text, tone) = vote.Votes.GetValueOrDefault(team.Id) switch
            {
                RuleVote.For => ("A favor", Ui.Success), RuleVote.Against => ("En contra", Ui.Danger), RuleVote.Abstain => ("Se abstiene", Ui.TextSecondary), _ => ("Sin votar", Ui.Warning),
            };
            h.AddChild(Cell(text, 200, 20, tone, Ui.Black, HorizontalAlignment.Right));
        }
        table.AddChild(Ui.Paragraph("Sale adelante con más votos a favor que en contra. Se cierra con la ventana de contratos: hasta entonces puedes cambiar tu voto, y quien no vota se abstiene.", 17, Ui.TextMuted));
    }

    /// <summary>The points of each place, now and with the proposal, in two columns.</summary>
    private static void PointsChange(VBoxContainer v, IReadOnlyList<int> now, IReadOnlyList<int> then)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        v.AddChild(card);
        var h = Ui.HBox(36, card);
        int places = Math.Max(now.Count, then.Count), half = (places + 1) / 2;
        for (int side = 0; side < 2; side++)
        {
            var column = Ui.Expand(Ui.VBox(4, h));
            TableLine(column, "", "AHORA", "SERÍA", Ui.TextMuted, 15);
            for (int i = side * half; i < (side + 1) * half; i++)
            {
                if (i >= places) { column.AddChild(Ui.Spacer(false)); continue; }
                int a = i < now.Count ? now[i] : 0, b = i < then.Count ? then[i] : 0;
                TableLine(column, $"{i + 1}.º", a.ToString(), b.ToString(), b > a ? Ui.Success : b < a ? Ui.Danger : Ui.Text, 20);
            }
        }
    }

    private static void TableLine(VBoxContainer into, string what, string now, string then, Color tone, int size)
    {
        var h = Ui.HBox(8, into);
        h.SizeFlagsVertical = SizeFlags.ExpandFill;
        h.AddChild(Ui.Expand(Ui.Label(what, size, Ui.TextSecondary, Ui.Bold)));
        h.AddChild(Cell(now, 72, size, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        h.AddChild(Cell(then, 72, size, tone, Ui.Black, HorizontalAlignment.Right));
    }

    private static Label Wrapped(string text, int size)
    {
        var l = Ui.Label(text, size, Ui.Text, Ui.Black);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(200, 0);
        return l;
    }

    /// <summary>Whether the season's end has a last page: a proposal to vote.</summary>
    private bool HasEndVote => VotingRule;

    /// <summary>The last page of the season's end: the vote, as in Reglamento, and the FIA's announcement if there is one.</summary>
    private Control SeasonVote()
    {
        var page = Ui.HBox(18);
        page.SizeFlagsVertical = SizeFlags.ExpandFill;
        var side = Ui.VBox(12, page);
        side.CustomMinimumSize = new Vector2(690, 0);
        side.AddChild(Ui.Title("Votación", 32));
        SeasonVoteOn(side, Ui.Expand(Ui.VBox(6, page)), _era!.RuleVote!);
        if (_era.LastSeason == _league!.SeasonNumber + 1)
        {
            var card = Ui.Card(Ui.Panel.Blend(new Color(Ui.Warning, 0.1f)), new Color(Ui.Warning, 0.6f), 22, 12);
            side.AddChild(card);
            card.AddChild(Ui.Label($"La FIA cambiará el reglamento: la T{_era.LastSeason} será la última con este", 18, Ui.Text, Ui.Bold));
        }
        return page;
    }

    // ---------- The sporting rules ----------

    /// <summary>The points on the left; the rest of the rules and the votes before on the right.</summary>
    private void Norms(VBoxContainer side, VBoxContainer right, EraResponse info)
    {
        var league = _league!;
        var rules = league.Rules;
        var plain = new SportingRules();
        var v = SideCard(side, "Puntos por carrera", true);
        int most = Math.Max(1, rules.Points[0]);
        for (int i = 0; i < rules.Points.Count; i++)
        {
            var h = Ui.HBox(12, v);
            h.SizeFlagsVertical = SizeFlags.ExpandFill;
            h.AddChild(Cell($"{i + 1}.º", 56, 18, i < 3 ? Ui.Warning : Ui.TextSecondary, Ui.Black, HorizontalAlignment.Center));
            var bar = Ui.Expand(Ui.Meter(rules.Points[i] / (double)most, i < 3 ? new Color(Ui.Warning, 0.85f) : new Color(Ui.Secondary, 0.7f), 0, 12));
            bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(bar);
            h.AddChild(Cell(rules.Points[i].ToString(), 50, 21, Ui.Text, Ui.Black, HorizontalAlignment.Right));
        }

        TableHead(right, ("NORMA", 0, HorizontalAlignment.Left), ("EN VIGOR", 700, HorizontalAlignment.Right));
        var table = Ui.VBox(6);
        right.AddChild(Ui.Scroll(table));
        // What a vote changed stands out from what has always been so.
        void Row(string what, string value, bool changed = false)
        {
            var h = TableRow(table, null, 11);
            h.AddChild(Ui.Expand(Ui.Label(what, 20, Ui.Text, Ui.Bold)));
            if (changed) h.AddChild(Pill("VOTADA", Ui.Success));
            h.AddChild(Ui.Label(value, 20, changed ? Ui.Success : Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Right));
        }
        var era = Eras.Get(info.EraId);
        string days = string.Join(" y ", league.RaceWeekdays.OrderBy(d => (d + 6) % 7).Select(d => LeagueSchedule.WeekdayNames[d]));
        Row("Punto por la pole", rules.PolePoint ? "+1" : "No", rules.PolePoint);
        Row("Punto por la vuelta rápida", rules.FastestLapPoint ? "+1, si acaba en los puntos" : "No", rules.FastestLapPoint);
        Row("Última carrera", rules.DoubleFinale ? "Puntos dobles" : "Puntos normales", rules.DoubleFinale);
        Row("Tope de gasto", rules.Cap(era) is > 0 and var cap ? Ui.Money(cap) : "Sin tope", rules.CapFactor != 1 && era.BudgetCap > 0);
        Row("Dinero de desarrollo", $"{Ui.Money(rules.Allowance(era))} por temporada", rules.DevelopmentFactor != 1);
        Row("Premios de constructores", $"{Ui.Money(rules.Prize(1))} al 1.º · {Ui.Money(rules.Prize(11))} al último", rules.PrizeSpread != plain.PrizeSpread);
        Row("Túnel de viento por GP", rules.TunnelScale == 0 ? $"{Hours(rules.TunnelGrant(1, 11))} para todos" : $"{Hours(rules.TunnelGrant(1, 11))} el 1.º · {Hours(rules.TunnelGrant(11, 11))} el último", rules.TunnelScale != 1);
        Row("Neumáticos de seco", $"{Simulation.TyreAllocation.DrySets} juegos por GP");
        Row("Neumáticos de lluvia", $"{Simulation.TyreAllocation.Intermediates} intermedios · {Simulation.TyreAllocation.FullWets} de lluvia extrema");
        Row("Neumáticos en carrera", era.Race.TyreChanges ? $"2 compuestos distintos, o +{Simulation.TyreAllocation.TwoCompoundPenalty:0} s" : "Un juego, sin cambios salvo lluvia o daños");
        Row("Repostaje", era.Race.Refuelling ? "Permitido en cada parada" : "Prohibido");
        Row("Energía", era.Race.HybridName);
        Row("Para adelantar", era.Race.OvertakeName);
        Row("Calendario", $"{league.Calendar.Count} GP{(days.Length > 0 ? $" · {days}" : "")} a las {league.RaceHour:00}:00");
        Row("Ventana de contratos", $"{league.ContractDays} días al acabar la temporada");
        if (info.PastRuleVotes.Count == 0)
        {
            table.AddChild(Ui.Paragraph("Al acabar cada temporada sale una propuesta al azar para cambiar una de estas normas, y la votan todos los equipos.", 17, Ui.TextMuted));
            return;
        }
        table.AddChild(Ui.Caption("Votaciones anteriores", 17));
        foreach (var x in info.PastRuleVotes)
        {
            bool yes = x.Approved == true;
            int Of(string vote) => x.Votes.Values.Count(o => o == vote);
            var h = TableRow(table, null, 11);
            h.AddChild(Cell($"T{x.Season}", 50, 20, Ui.TextMuted, Ui.Black));
            h.AddChild(Fitted(Ui.Label(x.Proposal.Name, 20, Ui.Text, Ui.Bold)));
            h.AddChild(Ui.Label($"{Of(RuleVote.For)} a favor · {Of(RuleVote.Against)} en contra", 18, Ui.TextSecondary));
            h.AddChild(Cell(yes ? "Aprobada" : "Rechazada", 130, 20, yes ? Ui.Success : Ui.Danger, Ui.Black, HorizontalAlignment.Right));
        }
    }
}
