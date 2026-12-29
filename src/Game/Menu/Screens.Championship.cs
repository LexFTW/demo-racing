using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Campeonato: the calendar as a strip of Grand Prix cards with each circuit's outline, the standings with a
/// podium on top, and the regulations of the era with the vote for the next one.
/// </summary>
public partial class LeagueScreen
{
    private DateOnly RoundDate(int round) =>
        _league is { } l && round - 1 < l.RaceDays.Count
            ? LeagueSchedule.GameDate(l.SeasonNumber, l.SeasonStartDay, l.RaceDays[round - 1])
            : new DateOnly(LeagueCalendar.FirstYear, 1, 1);

    /// <summary>
    /// The weekday a round is raced on. The league runs on real days while its dates are the game's (the season starts
    /// on 1 January), so the weekday comes from today's real one, not from the date.
    /// </summary>
    private int? RoundWeekday(int round) =>
        _timeline is { } tl && _league is { } l && round - 1 < l.RaceDays.Count ? (((tl.Weekday + l.RaceDays[round - 1] - tl.Day) % 7) + 7) % 7 : null;

    // ---------- Calendario ----------

    private void BuildCalendar()
    {
        if (_season == null) { _body.AddChild(Ui.Paragraph("No se ha podido cargar el calendario.")); return; }
        var mine = MyTeam;
        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Expand(Ui.Title($"Temporada {LeagueCalendar.FirstYear + _league!.SeasonNumber - 1}", 32)));
        head.AddChild(Ui.Label($"{_season.Races.Count} de {_season.Calendar.Count} Grandes Premios · {_league.RaceHour:00}:00", 20, Ui.TextSecondary, Ui.Bold));
        if (_league.Status is not (LeagueStatus.Season or LeagueStatus.Offseason or LeagueStatus.Closed))
            _body.AddChild(Ui.Paragraph("Las carreras puntúan cuando la liga entra en temporada.", 17, Ui.TextMuted));

        // Season progress: a dot per round.
        var dots = Ui.HBox(6, _body);
        foreach (var r in _season.Calendar)
            dots.AddChild(new ColorRect
            {
                Color = r.Status == RoundStatus.Done ? Ui.TextSecondary : r.Status == RoundStatus.Next ? Ui.Primary : new Color(1, 1, 1, 0.12f),
                CustomMinimumSize = new Vector2(0, 8), SizeFlagsHorizontal = SizeFlags.ExpandFill,
            });

        var strip = new TouchScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Auto, VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(0, 640) };
        _body.AddChild(strip);
        var row = Ui.HBox(14, strip);
        Control? focus = null;
        foreach (var round in _season.Calendar)
        {
            var card = RoundCard(round, mine);
            row.AddChild(card);
            if (round.Status == RoundStatus.Next) focus = card;
        }
        if (focus != null)
            Callable.From(() => { if (IsInstanceValid(strip) && IsInstanceValid(focus)) strip.ScrollHorizontal = (int)Mathf.Max(0, focus.Position.X - 40); }).CallDeferred();
        _body.AddChild(Ui.Label("Desliza para ver toda la temporada", 15, Ui.TextMuted));
    }

    /// <summary>A Grand Prix: round and date, name and country, the circuit, then its result or what is next.</summary>
    private Control RoundCard(CalendarRound round, LeagueTeamResponse? mine)
    {
        bool done = round.Status == RoundStatus.Done;
        bool next = round.Status == RoundStatus.Next;
        var date = RoundDate(round.Round);
        var card = Ui.Card(next ? new Color(Ui.Primary, 0.14f) : Ui.Panel, next ? Ui.Primary : Ui.Border, 20, 14);
        card.CustomMinimumSize = new Vector2(next ? 440 : 380, 620);
        if (done) card.Modulate = new Color(1, 1, 1, 0.82f);
        var v = Ui.VBox(6, card);
        var top = Ui.HBox(10, v);
        top.AddChild(Ui.Expand(Ui.Caption($"Ronda {round.Round}", 15)));
        top.AddChild(Ui.Label($"{date.Day} {Months[date.Month - 1][..3]} · {Cap(LeagueSchedule.WeekdayNames[RoundWeekday(round.Round) ?? (int)date.DayOfWeek])}", 16, next ? Ui.Primary : Ui.TextSecondary, Ui.Bold));
        v.AddChild(Ui.Label(round.Name.ToUpperInvariant(), 24, Ui.Text, Ui.Black));
        var country = Ui.HBox(8, v);
        var flag = Ui.Card(new Color(1, 1, 1, 0.9f), new Color(1, 1, 1, 0.9f), 6, 1);
        flag.AddChild(Ui.Label(LeagueCalendar.Get(round.TrackId).CountryCode, 14, new Color(0.08f, 0.09f, 0.12f), Ui.Black));
        country.AddChild(flag);
        country.AddChild(Ui.Label(round.Country, 16, Ui.TextSecondary));
        // (A round already run on a circuit the game no longer has: no drawing.)
        v.AddChild(TrackLibrary.All.TryGetValue(round.TrackId, out var track)
            ? new TrackOutline(track) { CustomMinimumSize = new Vector2(0, 220), SizeFlagsVertical = SizeFlags.ExpandFill }
            : new Control { CustomMinimumSize = new Vector2(0, 220), SizeFlagsVertical = SizeFlags.ExpandFill });

        if (done)
        {
            var race = _season!.Races.FirstOrDefault(r => r.Round == round.Round);
            if (round.WinnerDriverId != null)
            {
                var w = Ui.HBox(8, v);
                w.AddChild(Ui.Label("🏆", 18, Ui.Warning));
                w.AddChild(Ui.Expand(Ui.Label(FullDriverName(round.WinnerDriverId), 18, Ui.Warning, Ui.Bold)));
                if (Team(round.WinnerTeamId) is { } wt) w.AddChild(Ui.TeamTag(wt.Branding.Abbreviation, wt.Branding.PrimaryColor, null, 15));
            }
            if (race?.Finances.FirstOrDefault(f => f.TeamId == mine?.TeamId) is { } money)
                v.AddChild(Ui.Label($"Tu equipo: +{money.Points} pts · {Signed(money.Net)}", 16, money.Net >= 0 ? Ui.Success : Ui.Danger));
        }
        else if (next && mine != null && _league!.Status == LeagueStatus.Season && _timeline is { RaceOpen: true })
            v.AddChild(Ui.Button("CORRER  ›", () =>
            {
                // Online the weekend is live for everyone: through its lobby.
                if (_timeline.LiveRace) ShowRaceLobby(true);
                else GoToRace(() => Menu.LaunchRace(_leagueId, mine.TeamId, Lineup(), round.TrackId, round.Round, Cars(), null, Trained()));
            }, Ui.Variant.Primary, 0, 58));
        else if (next)
            v.AddChild(Ui.Label(_timeline?.NextGpInDays is { } days && days > 0 ? $"SIGUIENTE · EN {days} DÍA{(days > 1 ? "S" : "")}" : "SIGUIENTE", 17, Ui.Primary, Ui.Bold, HorizontalAlignment.Center));
        else
            v.AddChild(Ui.Label("PRÓXIMAMENTE", 15, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        return card;
    }

    // ---------- Clasificación ----------

    /// <summary>The three on the podium on the left (in their suit, or their car), the whole table on the right.</summary>
    private Control BuildStandings()
    {
        var page = Ui.HBox(18);
        page.SizeFlagsVertical = SizeFlags.ExpandFill;
        var side = Ui.VBox(12, page);
        side.CustomMinimumSize = new Vector2(690, 0);
        if (_season == null) { side.AddChild(Ui.Paragraph("No se ha podido cargar la clasificación.")); return page; }
        side.AddChild(Ui.Title(_constructors ? "Mundial de constructores" : "Mundial de pilotos", 32));
        var tabs = Ui.HBox(8, side);
        tabs.AddChild(Ui.Expand(Ui.Chip("PILOTOS", !_constructors, () => { _constructors = false; Build(); })));
        tabs.AddChild(Ui.Expand(Ui.Chip("CONSTRUCTORES", _constructors, () => { _constructors = true; Build(); })));
        var rows = _constructors ? _season.Teams : _season.Drivers;
        // The table (and the champions of other years) scrolls on its own.
        var right = Ui.Expand(Ui.VBox(6, page));
        var table = Ui.VBox(6);
        if (rows.Count == 0)
        {
            side.AddChild(Ui.Paragraph("Todavía no se ha disputado ninguna carrera de esta temporada."));
            BuildHistory(table);
            right.AddChild(Ui.Scroll(table));
            return page;
        }
        string? mineTeam = MyTeam?.TeamId;
        string Name(StandingRow r) => _constructors ? Team(r.TeamId)?.Name ?? r.Id : FullDriverName(r.Id);
        int leader = rows[0].Points;

        foreach (var r in rows.Take(3)) side.AddChild(PodiumCard(r, Name(r), leader));
        if (SeasonOver) side.AddChild(Ui.Button("PREMIOS DE LA TEMPORADA  ›", () => ShowSeasonEnd(true), Ui.Variant.Primary, 0, 60));

        var header = Ui.HBox(14);
        var hm = new MarginContainer();
        foreach (var edge in new[] { "left", "right" }) hm.AddThemeConstantOverride("margin_" + edge, 16);
        hm.AddChild(header);
        right.AddChild(hm);
        void Col(string text, float width, HorizontalAlignment align = HorizontalAlignment.Center)
        {
            var l = Ui.Label(text, 16, Ui.TextMuted, Ui.Bold, align);
            l.CustomMinimumSize = new Vector2(width, 0);
            if (width == 0) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            header.AddChild(l);
        }
        Col("POS", 56); Col(_constructors ? "EQUIPO" : "PILOTO", 0, HorizontalAlignment.Left); Col("VICT.", 90); Col("PODIOS", 100); Col("DIF.", 90); Col("PTS", 90);
        right.AddChild(Ui.Scroll(table));
        foreach (var r in rows)
        {
            var team = Team(r.TeamId);
            bool ours = r.TeamId == mineTeam;
            var color = new Color(team?.Branding.PrimaryColor ?? "#888888");
            var card = Ui.Card(ours ? new Color(color, 0.22f) : Ui.Panel, ours ? color : Ui.Border, 14, _constructors ? 9 : 5);
            table.AddChild(card);
            var h = Ui.HBox(14, card);
            h.AddChild(Cell(r.Position.ToString(), 56, 21, r.Position <= 3 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            h.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(6, 30), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            var name = Cell(Name(r), 0, 20, Ui.Text, Ui.Bold);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            h.AddChild(name);
            if (!_constructors) h.AddChild(Cell(team?.Name ?? "", 210, 17, Ui.TextSecondary));
            h.AddChild(Cell(r.Wins.ToString(), 90, 19, r.Wins > 0 ? Ui.Text : Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
            h.AddChild(Cell(r.Podiums.ToString(), 100, 19, r.Podiums > 0 ? Ui.Text : Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
            h.AddChild(Cell(r.Points == leader ? r.Position == 1 ? "—" : "=" : $"−{leader - r.Points}", 90, 19, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
            h.AddChild(Cell(r.Points.ToString(), 90, 22, Ui.Text, Ui.Black, HorizontalAlignment.Center));
        }
        table.AddChild(Ui.Paragraph("Empates: cuentan las victorias, los podios y el mejor resultado.", 17, Ui.TextMuted));
        BuildHistory(table);
        return page;
    }

    /// <summary>One of the top three: the driver in his suit, or the team's car in its colours.</summary>
    private Control PodiumCard(StandingRow r, string name, int leader)
    {
        var team = Team(r.TeamId);
        var color = new Color(team?.Branding.PrimaryColor ?? "#888888");
        bool first = r.Position == 1;
        var card = Ui.Card(Ui.Panel.Blend(new Color(color, 0.22f)), new Color(color, first ? 1 : 0.6f), 18, 10);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = first ? 1.35f : 1;
        var h = Ui.HBox(16, card);
        h.AddChild(Cell(r.Position.ToString(), 44, first ? 56 : 42, first ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Center));
        float size = first ? 132 : 96;
        if (!_constructors && LeagueDriverOf(r.Id) is { } d) h.AddChild(DriverPhoto(d, r.TeamId, size));
        var t = Ui.Expand(Ui.VBox(4, h));
        t.Alignment = BoxContainer.AlignmentMode.Center;
        if (_constructors && Teams.All.FirstOrDefault(x => x.Id == r.TeamId) is { } car)
        {
            var picture = CarLivery.Picture(CarLivery.For(car));
            picture.CustomMinimumSize = new Vector2(0, first ? 86 : 58);
            t.AddChild(picture);
        }
        var label = Cell(name, 0, first ? 26 : 22, Ui.Text, Ui.Black);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        t.AddChild(label);
        string wins = $"{r.Wins} victoria{(r.Wins == 1 ? "" : "s")}";
        t.AddChild(Ui.Label(_constructors ? $"{wins} · {r.Podiums} podio{(r.Podiums == 1 ? "" : "s")}" : $"{team?.Name} · {wins}", 17, Ui.TextSecondary));
        var pts = Ui.VBox(0, h);
        pts.Alignment = BoxContainer.AlignmentMode.Center;
        pts.AddChild(Ui.Label(r.Points.ToString(), first ? 42 : 34, Ui.Text, Ui.Black, HorizontalAlignment.Right));
        pts.AddChild(Ui.Label(first ? "PUNTOS" : r.Points == leader ? "IGUALADO" : $"−{leader - r.Points}", 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        return card;
    }

    // ---------- Reglamento ----------

    /// <summary>
    /// The era in force: how much is car and how much driver, which stats the circuits reward, the
    /// departments and the money rules; then the vote for the next era, candidates side by side.
    /// </summary>
    private void BuildRules()
    {
        if (_era == null) { _body.AddChild(Ui.Paragraph("No se ha podido cargar el reglamento.")); return; }
        var info = _era;
        var era = Eras.Get(info.EraId);
        var mine = MyTeam;
        int seasonOfEra = info.Season - info.EraStartSeason + 1;

        var hero = Ui.Card(new Color(Ui.Secondary, 0.07f), new Color(Ui.Secondary, 0.45f), 26, 18);
        _body.AddChild(hero);
        var hh = Ui.HBox(30, hero);
        var left = Ui.Expand(Ui.VBox(10));
        hh.AddChild(left);
        left.AddChild(Ui.Caption("Reglamento en vigor", 15));
        left.AddChild(Ui.Title(era.Name, 40));
        left.AddChild(Ui.Paragraph(era.Description, 18, Ui.TextSecondary));
        var seasons = Ui.HBox(8, left);
        for (int i = 1; i <= Eras.Length; i++)
        {
            var chip = Ui.Card(i == seasonOfEra ? Ui.Secondary : i < seasonOfEra ? new Color(Ui.Secondary, 0.3f) : new Color(1, 1, 1, 0.06f), null, 14, 4);
            chip.AddChild(Ui.Label($"T{info.EraStartSeason + i - 1}", 16, i == seasonOfEra ? Ui.Background : Ui.TextSecondary, Ui.Bold));
            seasons.AddChild(chip);
        }
        seasons.AddChild(Ui.Label(info.SeasonsLeft > 0 ? $"temporada {seasonOfEra} de {Eras.Length}" : "última temporada de la era", 16, Ui.TextMuted));
        left.AddChild(Ui.Caption("Qué decide las carreras", 15));
        left.AddChild(ShareBar(era));
        var money = Ui.HBox(12, left);
        money.AddChild(RuleTile("Tope de gasto", era.BudgetCap > 0 ? Ui.Money(era.BudgetCap) : "Sin tope", Ui.Warning));
        money.AddChild(RuleTile("Desarrollo por temporada", Ui.Money(era.SeasonAllowance), Ui.Success));
        money.AddChild(RuleTile("Coste de piezas", $"{era.CostFactor * 100:0} %", Ui.TextSecondary));

        var right = Ui.VBox(8, hh);
        right.CustomMinimumSize = new Vector2(620, 0);
        right.AddChild(Ui.Caption("Lo que premian los circuitos", 15));
        foreach (var s in CarDevelopment.Stats.OrderByDescending(era.Weight))
            right.AddChild(WeightRow(CarDevelopment.Name(s), era.Weight(s), 1.6));
        right.AddChild(Ui.Caption("Rendimiento de los diseños", 15));
        foreach (var (d, n) in new[] { ("AERO", "Aerodinámica"), ("POWERTRAIN", "Motor"), ("CHASSIS", "Chasis") })
            right.AddChild(WeightRow(n, era.Gain(d), 1.6));

        if (info.NextEraId is { } next)
        {
            var card = Ui.Card(new Color(Ui.Success, 0.08f), new Color(Ui.Success, 0.5f), 22, 14);
            _body.AddChild(card);
            var h = Ui.HBox(14, card);
            h.AddChild(Ui.Expand(Ui.Label($"Próxima era desde la temporada {info.Season + 1}: {Eras.Get(next).Name} · {Eras.Get(next).ShareLabel}", 21, Ui.Success, Ui.Bold)));
            h.AddChild(Ui.Button("PREPARAR EL COCHE NUEVO  ›", () => Go(Page.Factory), Ui.Variant.Secondary, 0, 58));
        }
        else if (info.Vote is { Open: true } vote)
        {
            var vh = Ui.HBox(12, _body);
            vh.AddChild(Ui.Expand(Ui.Title("Vota la próxima era", 28)));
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
                v.AddChild(Ui.Paragraph(EraRules(e), 14, Ui.TextMuted));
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
                        if (r != null) { Menu.Toast($"Has votado por la {e.Name}", MainMenu.ToastKind.Success); await Refresh(); }
                    }, yours ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 56));
            }
            _body.AddChild(Ui.Paragraph("Los equipos de la IA votan al cerrar, por la era que más valora sus instalaciones. La nueva era reinicia todos los coches.", 15, Ui.TextMuted));
        }
        else if (info.SeasonsLeft > 0)
            _body.AddChild(Ui.Paragraph($"La votación de la próxima era se abrirá en la temporada {info.EraStartSeason + Eras.Length - 1}.", 17, Ui.TextMuted));
        SportingRules();
    }

    /// <summary>What doesn't change with the era: the points, the weekend and the season's calendar.</summary>
    private void SportingRules()
    {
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
        var bars = Ui.HBox(8, points);
        bars.CustomMinimumSize = new Vector2(0, 170);
        for (int i = 0; i < ChampionshipPoints.Table.Count; i++)
        {
            var col = Ui.Expand(Ui.VBox(4, bars));
            col.Alignment = BoxContainer.AlignmentMode.End;
            col.AddChild(Ui.Label(ChampionshipPoints.Table[i].ToString(), 19, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            var bar = new Panel { CustomMinimumSize = new Vector2(0, 6 + ChampionshipPoints.Table[i] * 4.2f) };
            bar.AddThemeStyleboxOverride("panel", Ui.Box(i < 3 ? Ui.Warning : new Color(Ui.Secondary, 0.7f), 4, 0, 0));
            col.AddChild(bar);
            col.AddChild(Ui.Label($"{i + 1}.º", 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        }
        points.AddChild(Ui.Paragraph("Puntúan los dos coches, en pilotos y en constructores. Un abandono no puntúa.", 17, Ui.TextMuted));

        var weekend = Block("El Gran Premio");
        Rule(weekend, $"{Simulation.TyreAllocation.DrySets} juegos", "de seco para todo el fin de semana: libres, clasificación y carrera.");
        Rule(weekend, "2 tipos", $"de seco obligatorios en carrera, o +{Simulation.TyreAllocation.TwoCompoundPenalty:0} s al acabar.");
        Rule(weekend, "Lluvia", $"{Simulation.TyreAllocation.Intermediates} juegos intermedios y {Simulation.TyreAllocation.FullWets} de lluvia extrema aparte.");

        var league = _league!;
        var year = Block("La temporada");
        string days = string.Join(" y ", league.RaceWeekdays.OrderBy(d => (d + 6) % 7).Select(d => LeagueSchedule.WeekdayNames[d]));
        Rule(year, $"{league.Calendar.Count} GP", $"{(days.Length > 0 ? $"en {days}, " : "")}a las {league.RaceHour:00}:00.");
        Rule(year, $"{league.ContractDays} días", "de mercado de contratos al terminar la última carrera.");
        Rule(year, $"{Eras.Length} temp.", "dura cada reglamento. En la última se vota el siguiente y todos los coches empiezan de cero.");
    }

    /// <summary>The car/driver split as one bar: the car's share in red, the driver's in blue.</summary>
    private static Control ShareBar(Era e, bool compact = false)
    {
        var v = Ui.VBox(4);
        var bar = Ui.HBox(0, v);
        bar.AddThemeConstantOverride("separation", 0);
        foreach (var (share, color, label) in new[] { (e.CarShare, Ui.Primary, "COCHE"), (1 - e.CarShare, Ui.Secondary, "PILOTO") })
        {
            var seg = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = (float)share, CustomMinimumSize = new Vector2(0, compact ? 30 : 44) };
            seg.AddThemeStyleboxOverride("panel", Ui.Box(color, 4, 10, 2));
            seg.AddChild(Ui.Label($"{label} {share * 100:0} %", compact ? 14 : 18, Colors.White, Ui.Black, HorizontalAlignment.Center));
            bar.AddChild(seg);
        }
        return v;
    }

    private static Control RuleTile(string label, string value, Color color)
    {
        var c = Ui.Card(Ui.Panel, Ui.Border, 16, 10);
        c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(2, c);
        v.AddChild(Ui.Label(label, 14, Ui.TextMuted, Ui.Bold));
        v.AddChild(Ui.Label(value, 24, color, Ui.Black));
        return c;
    }

    /// <summary>A factor (1 = neutral) as a bar and a signed percentage.</summary>
    private static Control WeightRow(string label, double factor, double max)
    {
        var h = Ui.HBox(10);
        var l = Ui.Label(label, 17, Ui.TextSecondary);
        l.CustomMinimumSize = new Vector2(200, 0);
        h.AddChild(l);
        var color = factor > 1.04 ? Ui.Success : factor < 0.96 ? Ui.Warning : Ui.TextSecondary;
        var m = Ui.Meter(factor / max, color, 0, 10);
        m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(m);
        var val = Ui.Label(Math.Abs(factor - 1) < 0.005 ? "=" : $"{(factor - 1) * 100:+0;-0} %", 17, color, Ui.Bold, HorizontalAlignment.Right);
        val.CustomMinimumSize = new Vector2(80, 0);
        h.AddChild(val);
        return h;
    }
}
