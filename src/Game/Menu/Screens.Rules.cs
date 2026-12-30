using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Campeonato › Reglamento: the season's vote while it is open, the regulation in force and what is wearing it out, the
/// vote for the next one, the sporting rules as the votes have left them, and what was voted before.
/// </summary>
public partial class LeagueScreen
{
    private static Color CauseColor(string cause) => cause switch
    {
        PressureCause.Dominance => Ui.Primary,
        PressureCause.Boredom => Ui.Secondary,
        PressureCause.Money => Ui.Success,
        PressureCause.Safety => Ui.Warning,
        _ => new Color("#9B8CFF"),
    };

    private void BuildRules()
    {
        if (_era == null) { _body.AddChild(Ui.Paragraph("No se ha podido cargar el reglamento.")); return; }
        var info = _era;
        if (info.RuleVote is { Approved: null } open) _body.AddChild(RuleVoteCard(open));
        // A vote under way comes before what is in force.
        bool voting = info.Vote is { Open: true } && info.NextEraId == null;
        if (voting) NextRegulation(info);
        RegulationCard(info);
        _body.AddChild(PressureCard(info));
        if (!voting) NextRegulation(info);
        SportingCards();
        if (info.PastRuleVotes.Count > 0) PastVotes(info.PastRuleVotes);
    }

    // ---------- The regulation ----------

    private void RegulationCard(EraResponse info)
    {
        var era = Eras.Get(info.EraId);
        var rules = _league!.Rules;
        var hero = Ui.Card(new Color(Ui.Secondary, 0.07f), new Color(Ui.Secondary, 0.45f), 26, 18);
        _body.AddChild(hero);
        var hh = Ui.HBox(30, hero);
        var left = Ui.Expand(Ui.VBox(10));
        hh.AddChild(left);
        left.AddChild(Ui.Caption("Reglamento en vigor", 15));
        left.AddChild(Ui.Title(era.Name, 40));
        left.AddChild(Ui.Paragraph(era.Description, 18, Ui.TextSecondary));
        var seasons = Ui.HBox(8, left);
        for (int t = info.EraStartSeason; t <= Math.Max(info.Season, info.LastSeason); t++)
        {
            bool now = t == info.Season;
            var chip = Ui.Card(now ? Ui.Secondary : t < info.Season ? new Color(Ui.Secondary, 0.3f) : new Color(Ui.Warning, 0.3f), null, 14, 4);
            chip.AddChild(Ui.Label($"T{t}", 16, now ? Ui.Background : Ui.Text, Ui.Bold));
            seasons.AddChild(chip);
        }
        int ran = info.Season - info.EraStartSeason + 1;
        seasons.AddChild(Ui.Label(info.LastSeason == info.Season ? "última temporada con este reglamento" : info.LastSeason > 0 ? $"la T{info.LastSeason} será la última"
            : ran == 1 ? "primera temporada con este reglamento" : $"{ran} temporadas con este reglamento", 16, info.LastSeason > 0 ? Ui.Warning : Ui.TextMuted, Ui.Bold));
        left.AddChild(Ui.Caption("Qué decide las carreras", 15));
        left.AddChild(ShareBar(era));
        var money = Ui.HBox(12, left);
        money.AddChild(RuleTile("Tope de gasto", rules.Cap(era) is > 0 and var cap ? Ui.Money(cap) : "Sin tope", Ui.Warning));
        money.AddChild(RuleTile("Desarrollo por temporada", Ui.Money(rules.Allowance(era)), Ui.Success));
        money.AddChild(RuleTile("Coste de piezas", $"{era.CostFactor * 100:0} %", Ui.TextSecondary));

        var right = Ui.VBox(8, hh);
        right.CustomMinimumSize = new Vector2(620, 0);
        right.AddChild(Ui.Caption("Lo que premian los circuitos", 15));
        foreach (var s in CarDevelopment.Stats.OrderByDescending(era.Weight))
            right.AddChild(WeightRow(CarDevelopment.Name(s), era.Weight(s), 1.6));
        right.AddChild(Ui.Caption("Rendimiento de los diseños", 15));
        foreach (var (d, n) in new[] { ("AERO", "Aerodinámica"), ("POWERTRAIN", "Motor"), ("CHASSIS", "Chasis") })
            right.AddChild(WeightRow(n, era.Gain(d), 1.6));
    }

    /// <summary>What is wearing the regulation out: one bar that fills up by causes; full, the FIA changes it.</summary>
    private Control PressureCard(EraResponse info)
    {
        double total = info.Pressure.Sum(p => p.Points);
        bool announced = info.LastSeason > 0;
        var tone = announced || total >= 80 ? Ui.Warning : Ui.TextSecondary;
        var card = Ui.Card(Ui.Panel, announced ? new Color(Ui.Warning, 0.6f) : Ui.Border, 26, 18);
        var v = Ui.VBox(12, card);
        var head = Ui.HBox(16, v);
        var titles = Ui.Expand(Ui.VBox(4, head));
        titles.AddChild(Ui.Label("Presión sobre la FIA", 24, Ui.Text, Ui.Black));
        string cause = (info.Pressure.FirstOrDefault(p => p.Id == info.Cause)?.Name ?? "Desgaste").ToLowerInvariant();
        titles.AddChild(Ui.Paragraph(announced
            ? info.LastSeason == info.Season ? $"La FIA ya ha dicho basta (motivo principal: {cause}). La temporada que viene se corre con otro reglamento."
                : $"La FIA ya ha dicho basta (motivo principal: {cause}). La T{info.LastSeason} será la última con este reglamento: en ella votaréis el siguiente."
            : "Sube con cada carrera, por lo que va mal en el campeonato. Si está llena al acabar una temporada, la FIA anuncia un reglamento nuevo.", 17, Ui.TextSecondary));
        head.AddChild(Ui.Label(announced ? "100 %" : $"{Math.Min(100, total):0} %", 44, tone, Ui.Black));

        var bar = Ui.HBox(0, v);
        bar.AddThemeConstantOverride("separation", 2);
        void Segment(double share, Color color)
        {
            if (share < 0.004) return;
            var seg = new Panel { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = (float)share, CustomMinimumSize = new Vector2(0, 26) };
            seg.AddThemeStyleboxOverride("panel", Ui.Box(color, 4, 0, 0));
            bar.AddChild(seg);
        }
        double full = Math.Max(PressureCause.Full, total);
        foreach (var p in info.Pressure) Segment(p.Points / full, CauseColor(p.Id));
        if (!announced) Segment((full - total) / full, new Color(1, 1, 1, 0.07f));

        var tiles = Ui.HBox(12, v);
        foreach (var p in info.Pressure)
        {
            var t = Ui.VBox(2);
            t.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            tiles.AddChild(t);
            var name = Ui.HBox(8, t);
            name.AddChild(new ColorRect { Color = CauseColor(p.Id), CustomMinimumSize = new Vector2(14, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            name.AddChild(Ui.Label(p.Name, 19, Ui.Text, Ui.Bold));
            name.AddChild(Ui.Label($"{p.Points:0}", 19, p.Points >= 0.5 ? CauseColor(p.Id) : Ui.TextMuted, Ui.Black));
            t.AddChild(Ui.Paragraph(p.Description, 15, Ui.TextMuted));
        }
        return card;
    }

    /// <summary>The regulation already voted, or the vote with its three proposals side by side.</summary>
    private void NextRegulation(EraResponse info)
    {
        var mine = MyTeam;
        if (info.NextEraId is { } next)
        {
            var card = Ui.Card(new Color(Ui.Success, 0.08f), new Color(Ui.Success, 0.5f), 22, 14);
            _body.AddChild(card);
            var h = Ui.HBox(14, card);
            h.AddChild(Ui.Expand(Ui.Label($"Reglamento desde la T{info.Season + 1}: {Eras.Get(next).Name} · {Eras.Get(next).ShareLabel}", 21, Ui.Success, Ui.Bold)));
            h.AddChild(Ui.Button("PREPARAR EL COCHE NUEVO  ›", () => Go(Page.Factory), Ui.Variant.Secondary, 0, 58));
            return;
        }
        if (info.Vote is not { Open: true } vote) return;
        var vh = Ui.HBox(12, _body);
        vh.AddChild(Ui.Expand(Ui.Title("Vota el próximo reglamento", 28)));
        vh.AddChild(Ui.Label($"Se cierra tras la ronda {vote.ClosesAfterRound}", 18, Ui.Warning, Ui.Bold));
        var cards = Ui.HBox(14, _body);
        int total = Math.Max(1, vote.Tally.Values.Sum());
        foreach (var id in vote.Candidates)
        {
            var e = Eras.Get(id);
            bool yours = vote.YourVote == id;
            var c = Ui.Card(yours ? new Color(Ui.Primary, 0.1f) : Ui.Panel, yours ? Ui.Primary : Ui.Border, 20, 14);
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            cards.AddChild(c);
            var v = Ui.VBox(8, c);
            v.AddChild(Ui.Label(e.Name, 24, Ui.Text, Ui.Black));
            v.AddChild(ShareBar(e, compact: true));
            v.AddChild(Ui.Paragraph(e.Description, 15, Ui.TextSecondary));
            v.AddChild(Ui.Paragraph(EraRules(e, _league!.Rules), 14, Ui.TextMuted));
            v.AddChild(Ui.Spacer(false));
            int votes = vote.Tally.GetValueOrDefault(id);
            var th = Ui.HBox(10, v);
            th.AddChild(Ui.Label($"{votes} voto{(votes == 1 ? "" : "s")}", 17, Ui.TextSecondary, Ui.Bold));
            var m = Ui.Meter(votes / (double)total, yours ? Ui.Primary : Ui.Secondary, 0, 10);
            m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            th.AddChild(m);
            if (mine != null)
                v.AddChild(Ui.Button(yours ? "TU VOTO" : "VOTAR", async () =>
                {
                    var r = await Menu.Call(Menu.Api.VoteEra(_leagueId, new EraVoteRequest { LeagueTeamId = mine.Id, EraId = id }));
                    if (r != null) { Menu.Toast($"Has votado: {e.Name}", MainMenu.ToastKind.Success); await Refresh(); }
                }, yours ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 56));
        }
        _body.AddChild(Ui.Paragraph("Los equipos de la IA votan al cerrar, por el que más valora sus instalaciones. El reglamento nuevo reinicia todos los coches.", 15, Ui.TextMuted));
    }

    // ---------- The season's vote ----------

    /// <summary>What a proposal changes in numbers: what, how it is now, how it would be.</summary>
    private List<(string What, string Now, string Then)> Changes(SportingNorm norm)
    {
        var era = Eras.Get(_league!.NextEraId ?? _league.EraId);
        var (a, b) = (_league.Rules, norm.Apply(_league.Rules));
        var list = new List<(string, string, string)>();
        string Table(IReadOnlyList<int> p) => string.Join("-", p);
        string Yes(bool x) => x ? "Sí" : "No";
        if (!a.Points.SequenceEqual(b.Points)) list.Add(("Puntos por posición", Table(a.Points), Table(b.Points)));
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
        SportingNorm.Money => "DINERO", SportingNorm.Development => "DESARROLLO", SportingNorm.Calendar => "CALENDARIO", _ => "PUNTOS",
    };

    /// <summary>The proposal, what it would change, how the others vote and the three buttons.</summary>
    private Control RuleVoteCard(RuleVoteResponse vote)
    {
        var norm = vote.Proposal;
        var card = Ui.Card(PanelBg.Blend(new Color(Ui.Warning, 0.05f)), new Color(Ui.Warning, 0.6f), 28, 22);
        var h = Ui.HBox(36, card);
        var left = Ui.Expand(Ui.VBox(12, h));
        var tags = Ui.HBox(12, left);
        tags.AddChild(Pill("A VOTACIÓN", Ui.Warning));
        tags.AddChild(Pill(NormKind(norm.Kind), Ui.Secondary));
        tags.AddChild(Ui.Label($"se aplicaría desde la T{vote.Season + 1}", 17, Ui.TextMuted, Ui.Bold));
        var title = Ui.Label(norm.Name, norm.Name.Length > 40 ? 32 : 38, Ui.Text, Ui.Black);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.CustomMinimumSize = new Vector2(300, 0);
        left.AddChild(title);
        left.AddChild(Ui.Paragraph(norm.Description, 20, Ui.TextSecondary));

        var change = Ui.HBox(16, left);
        if (norm.IsSwap)
        {
            Control Circuit(string? id, string what, Color tone)
            {
                var c = Ui.Card(Ui.Panel, new Color(tone, 0.6f), 18, 12);
                c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                var ch = Ui.HBox(16, c);
                if (id != null && TrackLibrary.All.TryGetValue(id, out var track))
                    ch.AddChild(new TrackOutline(track) { Thickness = 4, CustomMinimumSize = new Vector2(190, 120) });
                var t = Ui.Expand(Ui.VBox(4, ch));
                t.Alignment = BoxContainer.AlignmentMode.Center;
                t.AddChild(Ui.Label(what, 17, tone, Ui.Black));
                t.AddChild(Ui.Paragraph(LeagueCalendar.Get(id ?? "").Name, 22, Ui.Text));
                return c;
            }
            change.AddChild(Circuit(norm.CircuitOut, "SALE", Ui.Danger));
            change.AddChild(Circuit(norm.CircuitIn, "ENTRA", Ui.Success));
        }
        else
            foreach (var (what, now, then) in Changes(norm))
            {
                var c = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
                c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                change.AddChild(c);
                var cv = Ui.VBox(8, c);
                cv.AddChild(Ui.Label(what, 16, Ui.TextMuted, Ui.Bold));
                foreach (var (when, text, tone) in new[] { ("Ahora", now, Ui.TextSecondary), ("Sería", then, Ui.Success) })
                {
                    var line = Ui.HBox(12, cv);
                    line.AddChild(Cell(when, 70, 17, Ui.TextMuted, Ui.Bold));
                    line.AddChild(Fitted(Ui.Label(text, 23, tone, Ui.Black)));
                }
            }

        var right = Ui.VBox(14, h);
        right.CustomMinimumSize = new Vector2(960, 0);
        var columns = Ui.HBox(12, right);
        var mine = MyTeam;
        foreach (var (id, name, tone) in new[] { (RuleVote.For, "A favor", Ui.Success), (RuleVote.Abstain, "Abstención", Ui.TextSecondary), (RuleVote.Against, "En contra", Ui.Danger) })
        {
            bool yours = vote.YourVote == id;
            var c = Ui.Card(Ui.Panel.Blend(new Color(tone, yours ? 0.16f : 0.05f)), yours ? tone : new Color(tone, 0.3f), 16, 14);
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            columns.AddChild(c);
            var v = Ui.VBox(10, c);
            var top = Ui.HBox(10, v);
            top.AddChild(Ui.Expand(Ui.Label(name, 21, tone, Ui.Black)));
            var voters = vote.Votes.Where(x => x.Value == id).Select(x => _leagueTeams.FirstOrDefault(t => t.Id == x.Key)).OfType<LeagueTeamResponse>().ToList();
            top.AddChild(Ui.Label(voters.Count.ToString(), 30, Ui.Text, Ui.Black));
            var who = new HFlowContainer { CustomMinimumSize = new Vector2(0, 124) };
            who.AddThemeConstantOverride("h_separation", 16);
            who.AddThemeConstantOverride("v_separation", 8);
            v.AddChild(who);
            foreach (var t in voters)
                if (Team(t.TeamId) is { } team) who.AddChild(Ui.TeamTag(team.Branding.Abbreviation, team.Branding.PrimaryColor, null, 18));
            if (mine == null) continue;
            v.AddChild(Ui.Button(yours ? "TU VOTO" : id == RuleVote.For ? "A FAVOR" : id == RuleVote.Against ? "EN CONTRA" : "ABSTENERSE", async () =>
            {
                var r = await Menu.Call(Menu.Api.VoteRule(_leagueId, new RuleVoteRequest { LeagueTeamId = mine.Id, Vote = id }));
                if (r != null) { Menu.Toast($"Tu voto: {name.ToLowerInvariant()}", MainMenu.ToastKind.Success); await Refresh(); }
            }, yours ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 62));
        }
        right.AddChild(Ui.Paragraph("Sale adelante con más votos a favor que en contra. Puedes cambiar tu voto hasta que se cierre la ventana de contratos; si no votas, te abstienes.", 16, Ui.TextMuted));
        return card;
    }

    private bool HasEndVote => _era is { RuleVote.Approved: null } or { LastSeason: > 0 } && _era.LastSeason == _league?.SeasonNumber + 1;

    /// <summary>The last page of the season's end: the FIA's announcement, if there is one, and the vote.</summary>
    private Control SeasonVote()
    {
        var v = Ui.VBox(16);
        if (_era is { } info)
        {
            if (info.RuleVote is { Approved: null } vote) v.AddChild(RuleVoteCard(vote));
            v.AddChild(PressureCard(info));
        }
        return Ui.Scroll(v);
    }

    /// <summary>What each season voted, the latest first.</summary>
    private void PastVotes(List<RuleVoteResponse> votes)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 24, 16);
        _body.AddChild(card);
        var v = Ui.VBox(8, card);
        v.AddChild(Ui.Label("Votaciones anteriores", 22, Ui.Text, Ui.Black));
        foreach (var x in votes)
        {
            var h = Ui.HBox(16, v);
            bool yes = x.Approved == true;
            h.AddChild(Cell($"T{x.Season}", 60, 20, Ui.Secondary, Ui.Black));
            h.AddChild(Cell(yes ? "Aprobada" : "Rechazada", 130, 18, yes ? Ui.Success : Ui.Danger, Ui.Bold));
            h.AddChild(Fitted(Ui.Label(x.Proposal.Name, 20, Ui.Text, Ui.Bold)));
            int Of(string vote) => x.Votes.Values.Count(o => o == vote);
            h.AddChild(Ui.Label($"{Of(RuleVote.For)} a favor · {Of(RuleVote.Against)} en contra" + (x.YourVote switch { RuleVote.For => " · tú, a favor", RuleVote.Against => " · tú, en contra", _ => "" }), 18, Ui.TextSecondary));
        }
    }

    // ---------- The sporting rules ----------

    /// <summary>What doesn't change with the regulation: the points, the weekend, the money and the season's calendar.</summary>
    private void SportingCards()
    {
        var league = _league!;
        var rules = league.Rules;
        var row = Ui.HBox(16, _body);
        VBoxContainer Block(string title, float ratio = 1)
        {
            var card = Ui.Card(Ui.Panel, Ui.Border, 24, 16);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            card.SizeFlagsStretchRatio = ratio;
            row.AddChild(card);
            var v = Ui.VBox(10, card);
            v.AddChild(Ui.Label(title, 22, Ui.Text, Ui.Black));
            return v;
        }
        void Rule(VBoxContainer into, string what, string text)
        {
            var h = Ui.HBox(14, into);
            var w = Cell(what, 150, 20, Ui.Secondary, Ui.Black);
            w.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            h.AddChild(w);
            h.AddChild(Ui.Paragraph(text, 18, Ui.TextSecondary));
        }

        var points = Block("Puntos por carrera");
        var bars = Ui.HBox(rules.Points.Count > 10 ? 4 : 8, points);
        bars.CustomMinimumSize = new Vector2(0, 170);
        float scale = 105f / Math.Max(1, rules.Points[0]);
        for (int i = 0; i < rules.Points.Count; i++)
        {
            var col = Ui.Expand(Ui.VBox(4, bars));
            col.Alignment = BoxContainer.AlignmentMode.End;
            col.AddChild(Ui.Label(rules.Points[i].ToString(), 19, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            var bar = new Panel { CustomMinimumSize = new Vector2(0, 6 + rules.Points[i] * scale) };
            bar.AddThemeStyleboxOverride("panel", Ui.Box(i < 3 ? Ui.Warning : new Color(Ui.Secondary, 0.7f), 4, 0, 0));
            col.AddChild(bar);
            col.AddChild(Ui.Label($"{i + 1}.º", 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        }
        var extra = new List<string>();
        if (rules.PolePoint) extra.Add("+1 por la pole");
        if (rules.FastestLapPoint) extra.Add("+1 por la vuelta rápida acabando en los puntos");
        if (rules.DoubleFinale) extra.Add("la última carrera vale doble");
        if (extra.Count > 0) points.AddChild(Ui.Paragraph(Cap(string.Join(", ", extra)) + ".", 18, Ui.Success));
        points.AddChild(Ui.Paragraph("Puntúan los dos coches, en pilotos y en constructores. Un abandono no puntúa.", 17, Ui.TextMuted));

        var weekend = Block("El Gran Premio");
        Rule(weekend, $"{Simulation.TyreAllocation.DrySets} juegos", "de seco para todo el fin de semana: libres, clasificación y carrera.");
        Rule(weekend, "2 tipos", $"de seco obligatorios en carrera, o +{Simulation.TyreAllocation.TwoCompoundPenalty:0} s al acabar.");
        Rule(weekend, "Lluvia", $"{Simulation.TyreAllocation.Intermediates} juegos intermedios y {Simulation.TyreAllocation.FullWets} de lluvia extrema aparte.");
        Rule(weekend, "Túnel", rules.TunnelScale == 0 ? $"{Hours(rules.TunnelGrant(1, 11))} de túnel de viento para cada equipo tras cada GP."
            : $"de {Hours(rules.TunnelGrant(1, 11))} para el líder a {Hours(rules.TunnelGrant(11, 11))} para el último tras cada GP.");

        var year = Block("La temporada");
        string days = string.Join(" y ", league.RaceWeekdays.OrderBy(d => (d + 6) % 7).Select(d => LeagueSchedule.WeekdayNames[d]));
        Rule(year, $"{league.Calendar.Count} GP", $"{(days.Length > 0 ? $"en {days}, " : "")}a las {league.RaceHour:00}:00.");
        Rule(year, "Premios", $"de constructores: {Ui.Money(rules.Prize(1))} al campeón y {Ui.Money(rules.Prize(11))} al último.");
        Rule(year, $"{league.ContractDays} días", "de mercado de contratos al terminar la última carrera.");
        Rule(year, "1 votación", "al acabar cada temporada: una propuesta al azar para cambiar alguna de estas normas.");
    }
}
