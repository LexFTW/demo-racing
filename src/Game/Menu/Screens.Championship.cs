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

        var strip = new TouchScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Auto, VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(0, 520) };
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
        card.CustomMinimumSize = new Vector2(next ? 440 : 380, 500);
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

    private void BuildStandings()
    {
        if (_season == null) { _body.AddChild(Ui.Paragraph("No se ha podido cargar la clasificación.")); return; }
        var head = Ui.HBox(12, _body);
        head.AddChild(Ui.Expand(Ui.Title(_constructors ? "Mundial de constructores" : "Mundial de pilotos", 32)));
        if (SeasonOver) head.AddChild(Ui.Button("PREMIOS DE LA TEMPORADA", () => ShowSeasonEnd(true), Ui.Variant.Secondary, 0, 60));
        head.AddChild(Ui.Chip("PILOTOS", !_constructors, () => { _constructors = false; Build(); }, 180));
        head.AddChild(Ui.Chip("CONSTRUCTORES", _constructors, () => { _constructors = true; Build(); }, 240));
        var rows = _constructors ? _season.Teams : _season.Drivers;
        if (rows.Count == 0)
        {
            _body.AddChild(Ui.Paragraph("Todavía no se ha disputado ninguna carrera de esta temporada."));
            BuildHistory();
            return;
        }
        string? mineTeam = MyTeam?.TeamId;
        string Name(StandingRow r) => _constructors ? Team(r.TeamId)?.Name ?? r.Id : FullDriverName(r.Id);

        // The podium: 2nd, 1st, 3rd, in team colours.
        var podium = Ui.HBox(14, _body);
        podium.Alignment = BoxContainer.AlignmentMode.Center;
        foreach (var (pos, height) in new[] { (2, 150), (1, 200), (3, 120) })
        {
            if (rows.FirstOrDefault(r => r.Position == pos) is not { } r) continue;
            var color = new Color(Team(r.TeamId)?.Branding.PrimaryColor ?? "#888888");
            var col = Ui.VBox(6, podium);
            col.CustomMinimumSize = new Vector2(420, 0);
            col.Alignment = BoxContainer.AlignmentMode.End;
            col.AddChild(Ui.Label(Name(r), pos == 1 ? 26 : 22, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            col.AddChild(Ui.Label(_constructors ? $"{r.Wins} victorias · {r.Podiums} podios" : $"{Team(r.TeamId)?.Name} · {r.Wins} victorias", 15, Ui.TextSecondary, null, HorizontalAlignment.Center));
            var block = Ui.Card(new Color(color, 0.32f), color, 10, 8);
            block.CustomMinimumSize = new Vector2(0, height);
            var bv = Ui.VBox(0, block);
            bv.Alignment = BoxContainer.AlignmentMode.Center;
            bv.AddChild(Ui.Label(pos.ToString(), pos == 1 ? 64 : 52, pos == 1 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            bv.AddChild(Ui.Label($"{r.Points} PTS", 20, Ui.Text, Ui.Bold, HorizontalAlignment.Center));
            col.AddChild(block);
        }

        // The rest of the table, gap to the leader included.
        int leader = rows[0].Points;
        var header = Ui.HBox(14, _body);
        void Col(string text, float width, HorizontalAlignment align = HorizontalAlignment.Center)
        {
            var l = Ui.Label(text, 14, Ui.TextMuted, Ui.Bold, align);
            l.CustomMinimumSize = new Vector2(width, 0);
            if (width == 0) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            header.AddChild(l);
        }
        Col("POS", 60); Col(_constructors ? "EQUIPO" : "PILOTO", 0, HorizontalAlignment.Left); Col("VICT.", 80); Col("PODIOS", 90); Col("DIF.", 90); Col("PTS", 90);
        foreach (var r in rows)
        {
            var team = Team(r.TeamId);
            bool ours = r.TeamId == mineTeam;
            var color = new Color(team?.Branding.PrimaryColor ?? "#888888");
            var card = Ui.Card(ours ? new Color(color, 0.18f) : Ui.Panel, ours ? color : Ui.Border, 14, 6);
            _body.AddChild(card);
            var h = Ui.HBox(14, card);
            var pos = Ui.Label(r.Position.ToString(), 22, r.Position <= 3 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Center);
            pos.CustomMinimumSize = new Vector2(60, 0);
            h.AddChild(pos);
            h.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(6, 36) });
            var name = Ui.Expand(Ui.VBox(0));
            h.AddChild(name);
            name.AddChild(Ui.Label(Name(r), 19, Ui.Text, Ui.Bold));
            if (!_constructors) name.AddChild(Ui.Label(team?.Name ?? "", 14, Ui.TextSecondary));
            void Cell(string text, float width, Color? c = null)
            {
                var l = Ui.Label(text, 19, c ?? Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Center);
                l.CustomMinimumSize = new Vector2(width, 0);
                h.AddChild(l);
            }
            Cell(r.Wins.ToString(), 80);
            Cell(r.Podiums.ToString(), 90);
            Cell(r.Points == leader ? "—" : $"−{leader - r.Points}", 90, Ui.TextMuted);
            Cell(r.Points.ToString(), 90, Ui.Text);
        }
        _body.AddChild(Ui.Paragraph($"Puntos: {string.Join("-", ChampionshipPoints.Table)} del 1º al 10º. Empates: victorias, podios y mejor resultado.", 15, Ui.TextMuted));
        BuildHistory();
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
