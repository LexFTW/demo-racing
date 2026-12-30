using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The end of a season, as in Motorsport Manager: after the last Grand Prix, the first time the manager opens the
/// league, the pages that follow celebrate the drivers' champion, the constructors' champion (its car on the turntable) and the
/// season's prizes (the drivers' bonuses for next season and every team's money), and the teams' vote on the rules, before
/// the contract window. They are
/// pages of the league like the others (its header, tabs and cards), without the bottom bar until they are closed.
/// Remembered per league and season.
/// </summary>
public partial class LeagueScreen
{
    /// <summary>The celebration's page on screen: 0 drivers, 1 constructors, 2 prizes, 3 the vote (null: closed).</summary>
    private int? _endPage;
    /// <summary>The page whose cards have already come in (they fade in once).</summary>
    private int? _endShown;

    private static readonly Color Gold = new("#FFC940"), Silver = new("#C9CED6"), Bronze = new("#D08A4E");

    private string SeasonEndId => $"season-end-{_leagueId}-{_league?.SeasonNumber}";

    private bool SeasonOver => _league?.Status == LeagueStatus.Offseason && _season is { } s && s.Races.Count > 0 && s.NextRound > s.Calendar.Count;

    /// <summary>Whether the celebration takes the screen now: it opens by itself the first time.</summary>
    private bool Celebrating()
    {
        if (!SeasonOver) _endPage = null;
        else if (_endPage == null && !Tutorial.Seen(SeasonEndId)) _endPage = 0;
        return _endPage != null;
    }

    /// <summary>Opens the celebration again (Campeonato › Clasificación).</summary>
    private void ShowSeasonEnd()
    {
        if (!SeasonOver) return;
        (_endPage, _endShown) = (0, null);
        Build();
    }

    private void CloseSeasonEnd(Page to)
    {
        Tutorial.MarkSeen(SeasonEndId);
        (_endPage, _endShown) = (null, null);
        Go(to);
        CheckReveals();
    }

    private Control BuildSeasonEnd()
    {
        int at = _endPage ?? 0;
        var col = Ui.VBox(14);
        col.SizeFlagsVertical = SizeFlags.ExpandFill;
        var tabs = Ui.HBox(8, col);
        void To(int page) { _endPage = page; Build(); }
        foreach (var (name, page) in new[] { ("PILOTOS", 0), ("CONSTRUCTORES", 1), ("PREMIOS", 2), ("VOTACIÓN", 3) }.Where(t => t.Item2 < 3 || HasEndVote))
        {
            var chip = Ui.Chip(name, page == at, () => To(page), 220);
            chip.CustomMinimumSize = new Vector2(230, 60);
            tabs.AddChild(chip);
        }
        tabs.AddChild(Ui.Spacer());
        if (at < (HasEndVote ? 3 : 2))
        {
            tabs.AddChild(Ui.Button("SALTAR", () => CloseSeasonEnd(_page), Ui.Variant.Ghost, 170, 60));
            tabs.AddChild(Ui.Button((at == 0 ? "CONSTRUCTORES" : at == 1 ? "PREMIOS" : "VOTACIÓN") + "  ›", () => To(at + 1), Ui.Variant.Primary, 300, 60));
        }
        else tabs.AddChild(Ui.Button("IR A LA VENTANA DE CONTRATOS  ›", () => CloseSeasonEnd(Page.DriverMarket), Ui.Variant.Primary, 480, 60));
        bool first = _endShown != at;
        _endShown = at;
        col.AddChild(at switch { 0 => DriversChampion(first), 1 => ConstructorsChampion(first), 2 => SeasonPrizes(), _ => SeasonVote() });
        return col;
    }

    private Color TeamColor(string? teamId) => Team(teamId) is { } t ? new Color(t.Branding.PrimaryColor) : Ui.TextMuted;

    /// <summary>The stage both champions share: a picture that fills it, confetti, and a sheet on each side.</summary>
    private static (Control Stage, VBoxContainer Left, VBoxContainer Right) EndStage(Control picture, bool enter)
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        picture.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(picture);
        stage.AddChild(new Confetti());
        var left = Ui.VBox(12);
        left.SetAnchorsPreset(LayoutPreset.LeftWide);
        left.OffsetLeft = 8; left.OffsetTop = 8; left.OffsetRight = 728; left.OffsetBottom = -8;
        stage.AddChild(enter ? Enter(left, 0.15f) : left);
        var right = Ui.VBox(12);
        right.SetAnchorsPreset(LayoutPreset.RightWide);
        right.OffsetLeft = -700; right.OffsetTop = 8; right.OffsetRight = -8; right.OffsetBottom = -8;
        stage.AddChild(enter ? Enter(right, 0.45f) : right);
        return (stage, left, right);
    }

    /// <summary>The champion's sheet: the title won, the name, the season's numbers two by two.</summary>
    private VBoxContainer ChampionSheet(VBoxContainer into, string title, string? over, string name, string? teamId, string? under, params (string Label, string Value, Color Tone)[] numbers)
    {
        var card = Ui.Card(PanelBg, Gold, 26, 20);
        into.AddChild(card);
        var v = Ui.VBox(12, card);
        var chip = Ui.Card(Gold, null, 16, 5);
        chip.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        chip.AddChild(Ui.Label(title, 18, Ui.Background, Ui.Black));
        v.AddChild(chip);
        var names = Ui.VBox(0, v);
        if (over != null) names.AddChild(Ui.Label(over, 30, Ui.TextSecondary, Ui.Bold));
        names.AddChild(Fitted(Ui.Label(name.ToUpperInvariant(), name.Length > 11 ? 48 : 62, Ui.Text, Ui.Black)));
        var who = Ui.HBox(12, v);
        if (Team(teamId) is { } t) who.AddChild(Ui.TeamTag(t.Branding.Abbreviation, t.Branding.PrimaryColor, under ?? t.Name, 21));
        if (MyTeam?.TeamId == teamId) who.AddChild(Pill("TU EQUIPO", Ui.Success));
        for (int i = 0; i < numbers.Length; i += 2) Tiles(v, numbers.Skip(i).Take(2).ToArray());
        return v;
    }

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    private Control DriversChampion(bool enter)
    {
        var rows = _season!.Drivers.OrderBy(r => r.Position).ToList();
        var champ = rows.First();
        var d = LeagueDriverOf(champ.Id);
        var back = new Control { MouseFilter = MouseFilterEnum.Ignore };
        var ground = new MailStripes { Tint = TeamColor(champ.TeamId), Strength = 1.5f, MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        back.AddChild(ground);
        if ((DriverArt.Portrait(d?.DriverId ?? "", champ.TeamId, d != null ? FullName(d) : "") ?? DriverArt.Portrait("", champ.TeamId, "")) is { } photo)
        {
            var bust = new BustView(photo);
            bust.SetAnchorsPreset(LayoutPreset.FullRect);
            back.AddChild(bust);
        }
        var (stage, left, right) = EndStage(back, enter);
        var sheet = ChampionSheet(left, "CAMPEÓN DEL MUNDO", d?.Identity.FirstName, d?.Identity.LastName ?? champ.Id, champ.TeamId, null,
            ("Puntos", champ.Points.ToString(), Ui.Text), rows.Count > 1 && rows[1].Points == champ.Points ? ("A puntos con el 2.º", "Empate", Ui.Text) : ("Sobre el 2.º", rows.Count > 1 ? $"+{champ.Points - rows[1].Points}" : "—", Ui.Text),
            ("Victorias", champ.Wins.ToString(), Ui.Text), ("Podios", champ.Podiums.ToString(), Ui.Text));
        if (d is { SeasonBonus: > 0 }) sheet.AddChild(BonusLine(d.SeasonBonus));

        right.AddChild(StageCaption("Podio del Mundial"));
        foreach (var r in rows.Skip(1).Take(2)) right.AddChild(EndRow(r, FullDriverName(r.Id), champ.Points));
        // Where ours ended, if they aren't up there already.
        var mine = rows.Where(r => r.TeamId == MyTeam?.TeamId && r.Position > 3).ToList();
        if (mine.Count > 0)
        {
            right.AddChild(StageCaption("Tus pilotos"));
            foreach (var r in mine) right.AddChild(EndRow(r, FullDriverName(r.Id), champ.Points));
        }
        return stage;
    }

    private Control BonusLine(int bonus)
    {
        var chip = Ui.Card(new Color(Ui.Warning, 0.16f), Ui.Warning, 18, 10);
        var h = Ui.HBox(14, chip);
        h.AddChild(Ui.Label($"+{bonus}", 30, Ui.Warning, Ui.Black));
        h.AddChild(Ui.Paragraph($"en todas sus estadísticas durante la T{_league!.SeasonNumber + 1}", 19, Ui.Text));
        return chip;
    }

    /// <summary>A small heading over the picture, on its own dark plate so it reads on any colour.</summary>
    private static Control StageCaption(string text)
    {
        var plate = Ui.Card(PanelBg, null, 14, 6);
        plate.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        plate.AddChild(Ui.Label(text.ToUpperInvariant(), 17, Ui.TextSecondary, Ui.Black));
        return plate;
    }

    /// <summary>Somebody else in the table: place, photo or car, name, points; on a dark plate in their colour.</summary>
    private Control EndRow(StandingRow r, string name, int leader, bool car = false)
    {
        var team = Team(r.TeamId);
        var color = TeamColor(r.TeamId);
        var card = Ui.Card(PanelBg.Blend(new Color(color, 0.22f)), color, 18, 10);
        var h = Ui.HBox(16, card);
        h.AddChild(Cell(r.Position.ToString(), 76, r.Position > 9 ? 38 : 44, r.Position switch { 1 => Gold, 2 => Silver, 3 => Bronze, _ => Ui.Text }, Ui.Black, HorizontalAlignment.Center));
        if (car && Teams.All.FirstOrDefault(x => x.Id == r.TeamId) is { } model)
        {
            var picture = CarLivery.Picture(CarLivery.For(model));
            picture.CustomMinimumSize = new Vector2(220, 74);
            h.AddChild(picture);
        }
        else if (!car && LeagueDriverOf(r.Id) is { } d) h.AddChild(DriverPhoto(d, r.TeamId, 92));
        var t = Ui.Expand(Ui.VBox(4, h));
        t.Alignment = BoxContainer.AlignmentMode.Center;
        t.AddChild(Fitted(Ui.Label(name, 24, Ui.Text, Ui.Black)));
        t.AddChild(Fitted(Ui.Label(car ? $"{Count(r.Wins, "victoria", "victorias")} · {Ui.Money(_league!.Rules.Prize(r.Position))}" : $"{team?.Name} · {Count(r.Wins, "victoria", "victorias")}", 17, Ui.TextSecondary)));
        if (!car && LeagueDriverOf(r.Id) is { SeasonBonus: > 0 } b) t.AddChild(Ui.Label($"+{b.SeasonBonus} la próxima temporada", 17, Ui.Warning, Ui.Bold));
        var p = Ui.VBox(0, h);
        p.Alignment = BoxContainer.AlignmentMode.Center;
        p.AddChild(Ui.Label(r.Points.ToString(), 34, Ui.Text, Ui.Black, HorizontalAlignment.Right));
        p.AddChild(Ui.Label(r.Points == leader ? "PUNTOS" : $"a {leader - r.Points}", 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        return card;
    }

    private Control ConstructorsChampion(bool enter)
    {
        var rows = _season!.Teams.OrderBy(r => r.Position).ToList();
        var champ = rows.First();
        // Their car on the turntable, as on the Paddock.
        Control picture;
        if (Teams.All.FirstOrDefault(t => t.Id == champ.Id) is { } team)
        {
            var parts = _cars.FirstOrDefault(c => c.TeamId == champ.Id && c.Slot == 1)?.Parts;
            picture = new Showroom(team, Drivers.All.FirstOrDefault(x => x.TeamId == team.Id) ?? Drivers.All[0], parts: parts != null ? CarKits.Generations(parts) : null);
        }
        else picture = new MailStripes { Tint = TeamColor(champ.Id), Strength = 1.5f, MouseFilter = MouseFilterEnum.Ignore };
        var (stage, left, right) = EndStage(picture, enter);

        var pair = _season.Drivers.Where(r => r.TeamId == champ.Id).OrderBy(r => r.Position).Select(r => LeagueDriverOf(r.Id)).OfType<LeagueDriverResponse>().Select(ShortName).Take(2).ToList();
        int doubles = _season.Races.Count(r => r.Classification.Where(e => e.Position <= 2).Count(e => e.TeamId == champ.Id) == 2);
        ChampionSheet(left, "CAMPEONES DE CONSTRUCTORES", null, Team(champ.Id)?.Name ?? champ.Id, champ.Id, pair.Count > 0 ? string.Join(" y ", pair) : null,
            ("Puntos", champ.Points.ToString(), Ui.Text), ("Victorias", champ.Wins.ToString(), Ui.Text),
            ("Dobletes", doubles.ToString(), Ui.Text), (MyTeam?.TeamId == champ.Id ? "Premio, ya en tu caja" : "Premio", Ui.Money(_league!.Rules.Prize(1)), Ui.Success));

        right.AddChild(StageCaption("Podio de constructores"));
        foreach (var r in rows.Skip(1).Take(2)) right.AddChild(EndRow(r, Team(r.Id)?.Name ?? r.Id, champ.Points, true));
        if (rows.FirstOrDefault(r => r.Id == MyTeam?.TeamId && r.Position > 3) is { } me)
        {
            right.AddChild(StageCaption("Tu equipo"));
            right.AddChild(EndRow(me, Team(me.Id)?.Name ?? me.Id, champ.Points, true));
        }
        return stage;
    }

    /// <summary>Your season in figures and the drivers with a bonus on the left; every team's prize on the right.</summary>
    private Control SeasonPrizes()
    {
        var page = Ui.HBox(18);
        page.SizeFlagsVertical = SizeFlags.ExpandFill;
        var side = Ui.VBox(12);
        var sideScroll = Ui.Scroll(side);
        sideScroll.SizeFlagsHorizontal = SizeFlags.Fill;
        sideScroll.CustomMinimumSize = new Vector2(860, 0);
        page.AddChild(sideScroll);

        if (MyTeam is { } my && _season!.Teams.FirstOrDefault(t => t.Id == my.TeamId) is { } me)
        {
            side.AddChild(Ui.Title("Tu temporada", 30));
            var best = _season.Drivers.Where(x => x.TeamId == my.TeamId).OrderBy(x => x.Position).FirstOrDefault();
            Tiles(side, ("Constructores", $"{me.Position}.º", me.Position <= 3 ? Gold : Ui.Text), ("Tu mejor piloto", best != null ? $"{best.Position}.º" : "—", best is { Position: <= 3 } ? Gold : Ui.Text),
                ("Premio, ya en tu caja", Ui.Money(_league!.Rules.Prize(me.Position)), Ui.Success));
            if (_preseason?.CurrentObjective is { } objective)
            {
                var terms = _preseason.Agreed;
                bool met = me.Position <= terms.Place;
                var tone = met ? Ui.Success : Ui.Danger;
                var board = Ui.Card(Ui.Panel.Blend(new Color(tone, 0.1f)), new Color(tone, 0.6f), 22, 12);
                side.AddChild(board);
                var bh = Ui.HBox(14, board);
                bh.AddChild(Ui.Expand(Ui.Label($"La junta pedía {LocalGameApi.ObjectiveName(objective).ToLowerInvariant()}: {(met ? "cumplido" : "no cumplido")}", 20, Ui.Text, Ui.Bold)));
                long money = met ? terms.Bonus : -terms.Penalty;
                if (money != 0) bh.AddChild(Ui.Label(Signed(money), 26, tone, Ui.Black));
                if (terms.Challenge != "")
                {
                    var won = terms.ChallengeMet ? Ui.Success : Ui.TextMuted;
                    var extra = Ui.Card(Ui.Panel.Blend(new Color(won, 0.1f)), new Color(won, 0.6f), 22, 12);
                    side.AddChild(extra);
                    var eh = Ui.HBox(14, extra);
                    eh.AddChild(Ui.Expand(Ui.Label($"Reto extra: {terms.Challenge.ToLowerInvariant()}", 20, Ui.Text, Ui.Bold)));
                    eh.AddChild(Ui.Label(terms.ChallengeMet ? Signed(terms.ChallengePrize) : "no conseguido", terms.ChallengeMet ? 26 : 19, won, Ui.Black));
                }
            }
        }

        var standing = _season!.Drivers.ToDictionary(r => r.Id);
        side.AddChild(Ui.Title($"Bonus para la T{_league!.SeasonNumber + 1}", 30));
        foreach (var d in _drivers.Where(x => x.SeasonBonus > 0)
                     .OrderByDescending(x => x.SeasonBonus).ThenBy(x => standing.TryGetValue(x.DriverId, out var r) ? r.Position : 99))
        {
            standing.TryGetValue(d.DriverId, out var r);
            string? teamId = r?.TeamId ?? _leagueTeams.FirstOrDefault(t => t.DriverIds.Contains(d.DriverId))?.TeamId;
            bool champ = r?.Position == 1;
            var card = Ui.Card(Ui.Panel.Blend(new Color(TeamColor(teamId), 0.12f)), champ ? Gold : new Color(TeamColor(teamId), 0.6f), 16, 10);
            side.AddChild(card);
            var h = Ui.HBox(16, card);
            h.AddChild(DriverPhoto(d, teamId, 84));
            var t = Ui.Expand(Ui.VBox(4, h));
            t.Alignment = BoxContainer.AlignmentMode.Center;
            t.AddChild(Fitted(Ui.Label(d.SeasonBonusReason ?? "", 17, champ ? Gold : Ui.TextSecondary, Ui.Bold)));
            t.AddChild(Fitted(Ui.Label(FullName(d), 24, Ui.Text, Ui.Black)));
            if (r != null) t.AddChild(Fitted(Ui.Label($"{Team(teamId)?.Name} · {r.Points} pts · {Count(r.Wins, "victoria", "victorias")}", 17, Ui.TextSecondary)));
            h.AddChild(Ui.Label($"+{d.SeasonBonus}", 42, Ui.Warning, Ui.Black));
        }
        side.AddChild(Ui.Paragraph("El bonus se suma a todas sus estadísticas durante la próxima temporada, aparte de la forma.", 17, Ui.TextMuted));

        // The table, as in Campeonato › Clasificación, with the money each place takes.
        var right = Ui.Expand(Ui.VBox(6, page));
        var hm = new MarginContainer();
        foreach (var edge in new[] { "left", "right" }) hm.AddThemeConstantOverride("margin_" + edge, 16);
        right.AddChild(hm);
        var head = Ui.HBox(14, hm);
        head.AddChild(Cell("POS", 56, 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        var hn = Cell("CONSTRUCTORES", 0, 16, Ui.TextMuted, Ui.Bold);
        hn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(hn);
        head.AddChild(Cell("PTS", 100, 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        head.AddChild(Cell("PREMIO", 150, 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        var table = Ui.VBox(6);
        right.AddChild(Ui.Scroll(table));
        foreach (var r in _season.Teams.OrderBy(x => x.Position))
        {
            bool mine = MyTeam?.TeamId == r.Id;
            var color = TeamColor(r.Id);
            var line = Ui.Card(mine ? new Color(color, 0.22f) : Ui.Panel, mine ? color : Ui.Border, 14, 9);
            table.AddChild(line);
            var lh = Ui.HBox(14, line);
            lh.AddChild(Cell(r.Position.ToString(), 56, 21, r.Position <= 3 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            lh.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(6, 30), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            var n = Cell(Team(r.Id)?.Name ?? r.Id, 0, 20, Ui.Text, Ui.Bold);
            n.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            lh.AddChild(n);
            lh.AddChild(Cell(r.Points.ToString(), 100, 22, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            lh.AddChild(Cell(Ui.Money(_league!.Rules.Prize(r.Position)), 150, 21, Ui.Success, Ui.Black, HorizontalAlignment.Right));
        }
        return page;
    }

    /// <summary>Confetti falling over the celebration.</summary>
    private sealed partial class Confetti : Control
    {
        private readonly List<(Vector2 P, float Speed, float Spin, float Angle, Color C)> _bits = new();
        private static readonly Color[] Colors = { new("FFC940"), new("E10600"), new("27F4D2"), new("FFFFFF"), new("FFB020") };

        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            var rng = new Random(7);
            for (int i = 0; i < 80; i++)
                _bits.Add((new Vector2(rng.Next(0, 2400), rng.Next(-1080, 1080)), 90 + rng.Next(0, 140), (float)(rng.NextDouble() * 4 - 2), (float)rng.NextDouble() * 6, Colors[i % Colors.Length]));
        }

        public override void _Process(double delta)
        {
            float w = Math.Max(Size.X, 1), h = Math.Max(Size.Y, 1);
            for (int i = 0; i < _bits.Count; i++)
            {
                var b = _bits[i];
                var p = b.P + new Vector2(MathF.Sin(b.Angle) * 20 * (float)delta, b.Speed * (float)delta);
                if (p.Y > h + 30) p = new Vector2(p.X % w, -30);
                _bits[i] = (p, b.Speed, b.Spin, b.Angle + b.Spin * (float)delta, b.C);
            }
            QueueRedraw();
        }

        public override void _Draw()
        {
            foreach (var b in _bits)
            {
                DrawSetTransform(b.P, b.Angle, Vector2.One);
                DrawRect(new Rect2(-7, -12, 14, 24), new Color(b.C, 0.85f));
            }
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }
    }
}
