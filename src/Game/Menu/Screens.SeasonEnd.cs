using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The end of a season, as in Motorsport Manager: after the last Grand Prix, the first time the manager
/// opens the league, three full screens celebrate the drivers' champion (with the rest of the podium), the
/// constructors' champion (with its prize) and the season's prizes (the drivers' bonuses for next season and
/// every team's prize money), before the contract window. Remembered per league and season.
/// </summary>
public partial class LeagueScreen
{
    private Control? _seasonEnd;

    private string SeasonEndId => $"season-end-{_leagueId}-{_league?.SeasonNumber}";

    private bool SeasonOver => _league?.Status == LeagueStatus.Offseason && _season is { } s && s.Races.Count > 0 && s.NextRound > s.Calendar.Count;

    /// <summary>Opens the celebration the first time (Build calls it); <paramref name="force"/> opens it again.</summary>
    private void ShowSeasonEnd(bool force = false)
    {
        if (!SeasonOver || (!force && Tutorial.Seen(SeasonEndId))) return;
        if (_seasonEnd != null && GodotObject.IsInstanceValid(_seasonEnd) && _seasonEnd.IsInsideTree()) return;
        var root = new Control { MouseFilter = MouseFilterEnum.Stop };
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _seasonEnd = root;
        int at = 0;
        void Close(bool toContracts)
        {
            Tutorial.MarkSeen(SeasonEndId);
            root.QueueFree();
            _seasonEnd = null;
            if (toContracts) Go(Page.DriverMarket);
        }
        void Paint()
        {
            foreach (var c in root.GetChildren()) { root.RemoveChild(c); c.QueueFree(); }
            var page = at switch { 0 => DriversChampion(), 1 => ConstructorsChampion(), _ => SeasonPrizes() };
            root.AddChild(page.Background);
            if (page.Confetti) root.AddChild(new Confetti());
            var margin = new MarginContainer();
            margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            foreach (var (side, v) in new[] { ("left", 70), ("right", 70), ("top", 40), ("bottom", 36) }) margin.AddThemeConstantOverride($"margin_{side}", v);
            root.AddChild(margin);
            var col = Ui.VBox(20, margin);
            var top = Ui.HBox(18, col);
            top.AddChild(Ui.Label("MC", 38, Ui.Primary, Ui.Black));
            top.AddChild(Ui.Label($"{_league?.Name?.ToUpperInvariant()} · FIN DE LA TEMPORADA {_league?.SeasonNumber}", 22, Ui.TextSecondary, Ui.Bold));
            top.AddChild(Ui.Spacer());
            top.AddChild(Ui.Label($"{at + 1} / 3", 22, Ui.TextSecondary));
            page.Content.SizeFlagsVertical = SizeFlags.ExpandFill;
            col.AddChild(page.Content);
            var nav = Ui.HBox(16, col);
            if (at > 0) nav.AddChild(Ui.Button("‹  " + (at == 1 ? "PILOTOS" : "CONSTRUCTORES"), () => { at--; Paint(); }, Ui.Variant.Ghost, 0, 84));
            else nav.AddChild(Ui.Button("SALTAR", () => Close(false), Ui.Variant.Ghost, 0, 84));
            if (page.Footer != null) nav.AddChild(page.Footer);
            else nav.AddChild(Ui.Spacer());
            nav.AddChild(at < 2
                ? Ui.Button((at == 0 ? "CONSTRUCTORES" : "PREMIOS") + "  ›", () => { at++; Paint(); }, Ui.Variant.Primary, 420, 84)
                : Ui.Button("IR A LA VENTANA DE CONTRATOS  ›", () => Close(true), Ui.Variant.Primary, 600, 84));
        }
        Paint();
        Menu.AddChild(root);
    }

    private sealed record EndPage(Control Background, Control Content, bool Confetti, Control? Footer = null);

    private static ColorRect Backdrop(Color color, Color stripe)
    {
        var bg = new ColorRect { Color = color };
        bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var line = new ColorRect { Color = stripe, CustomMinimumSize = new Vector2(0, 9) };
        line.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
        line.OffsetBottom = 9;
        bg.AddChild(line);
        return bg;
    }

    private Color TeamColor(string? teamId) => Team(teamId) is { } t ? new Color(t.Branding.PrimaryColor) : Ui.TextMuted;

    private static Control EndStat(string value, string label, Color bg)
    {
        var c = Ui.Card(bg, null, 26, 12);
        var v = Ui.VBox(0, c);
        v.AddChild(Ui.Label(value, 50, Ui.Text, Ui.Black, HorizontalAlignment.Center));
        v.AddChild(Ui.Label(label, 18, Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Center));
        return c;
    }

    private static Control BonusChip(int bonus, string text)
    {
        var chip = Ui.Card(new Color(Ui.Warning, 0.16f), Ui.Warning, 20, 10);
        chip.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        var h = Ui.HBox(14, chip);
        h.AddChild(Ui.Label($"BONUS +{bonus}", 24, Ui.Warning, Ui.Black));
        h.AddChild(Ui.Label(text, 24, Ui.Text));
        return chip;
    }

    private EndPage DriversChampion()
    {
        var bg = Backdrop(new Color("1a0f10"), Ui.Primary);
        var rows = _season!.Drivers.OrderBy(r => r.Position).ToList();
        var h = Ui.HBox(54);
        var champ = rows.First();
        var d = LeagueDriverOf(champ.Id);
        var photo = Ui.Card(TeamColor(champ.TeamId).Darkened(0.55f), new Color("FFC940"), 0, 0);
        photo.CustomMinimumSize = new Vector2(600, 680);
        photo.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        photo.ClipContents = true;
        if (d != null && DriverArt.Portrait(d.DriverId, champ.TeamId, FullName(d)) is { } tex)
            photo.AddChild(new TextureRect { Texture = tex, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered });
        else photo.AddChild(Ui.Label(d != null ? Ui.Initials(FullName(d)) : "?", 160, Ui.Text, Ui.Black, HorizontalAlignment.Center));
        h.AddChild(photo);
        var v = Ui.Expand(Ui.VBox(20));
        v.Alignment = BoxContainer.AlignmentMode.Center;
        h.AddChild(v);
        v.AddChild(Ui.Label("CAMPEÓN DEL MUNDO", 30, new Color("FFC940"), Ui.Black));
        v.AddChild(Ui.Label(d?.Identity.FirstName.ToUpperInvariant() ?? "", 66, Ui.Text, Ui.Black));
        var last = Ui.Label(d?.Identity.LastName.ToUpperInvariant() ?? champ.Id, 118, Ui.Text, Ui.Black);
        v.AddChild(last);
        v.AddChild(Ui.Label($"{Team(champ.TeamId)?.Name ?? champ.TeamId}{(MyTeam?.TeamId == champ.TeamId ? " · tu equipo" : "")}", 26, Ui.TextSecondary));
        var stats = Ui.HBox(16, v);
        var tile = new Color("26161a");
        stats.AddChild(EndStat(champ.Points.ToString(), "PUNTOS", tile));
        stats.AddChild(EndStat(champ.Wins.ToString(), "VICTORIAS", tile));
        stats.AddChild(EndStat(champ.Podiums.ToString(), "PODIOS", tile));
        if (rows.Count > 1) stats.AddChild(EndStat($"+{champ.Points - rows[1].Points}", "SOBRE EL 2.º", tile));
        if (d is { SeasonBonus: > 0 }) v.AddChild(BonusChip(d.SeasonBonus, $"en todas sus estadísticas durante la T{_league!.SeasonNumber + 1}"));
        v.AddChild(Ui.Caption("Podio del Mundial", 18));
        var podium = Ui.HBox(14, v);
        foreach (var r in rows.Skip(1).Take(2))
        {
            var x = LeagueDriverOf(r.Id);
            var card = Ui.Card(Ui.Panel, null, 20, 12);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var ch = Ui.HBox(16, card);
            ch.AddChild(Ui.Label(r.Position.ToString(), 40, r.Position == 2 ? new Color("C9CED6") : new Color("D08A4E"), Ui.Black));
            var cv = Ui.VBox(0);
            ch.AddChild(cv);
            cv.AddChild(Ui.Label(x != null ? ShortName(x) : r.Id, 26, Ui.Text, Ui.Bold));
            cv.AddChild(Ui.Label($"{Team(r.TeamId)?.Name} · {r.Points} pts{(x is { SeasonBonus: > 0 } ? $" · +{x.SeasonBonus}" : "")}", 20, Ui.TextSecondary));
            podium.AddChild(card);
        }
        return new EndPage(bg, h, true);
    }

    private EndPage ConstructorsChampion()
    {
        var rows = _season!.Teams.OrderBy(r => r.Position).ToList();
        var champ = rows.First();
        var color = TeamColor(champ.Id);
        var bg = Backdrop(color.Darkened(0.85f), color);
        var h = Ui.HBox(60);
        var v = Ui.Expand(Ui.VBox(20));
        v.Alignment = BoxContainer.AlignmentMode.Center;
        h.AddChild(v);
        v.AddChild(Ui.Label("CAMPEONES DE CONSTRUCTORES", 30, color.Lightened(0.2f), Ui.Black));
        v.AddChild(Ui.Label((Team(champ.Id)?.Name ?? champ.Id).ToUpperInvariant(), 120, Ui.Text, Ui.Black));
        var pair = _season.Drivers.Where(r => r.TeamId == champ.Id).OrderBy(r => r.Position).Select(r => LeagueDriverOf(r.Id)).OfType<LeagueDriverResponse>().Select(ShortName).ToList();
        bool mine = MyTeam?.TeamId == champ.Id;
        v.AddChild(Ui.Label(string.Join(" y ", pair) + (mine ? " · tu equipo" : ""), 28, Ui.TextSecondary));
        var stats = Ui.HBox(16, v);
        var tile = color.Darkened(0.7f);
        stats.AddChild(EndStat(champ.Points.ToString(), "PUNTOS", tile));
        stats.AddChild(EndStat(champ.Wins.ToString(), "VICTORIAS", tile));
        int doubles = _season.Races.Count(r => r.Classification.Where(e => e.Position <= 2).Count(e => e.TeamId == champ.Id) == 2);
        stats.AddChild(EndStat(doubles.ToString(), "DOBLETES", tile));
        var prize = Ui.Card(new Color(Ui.Success, 0.14f), Ui.Success, 26, 14);
        prize.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        var ph = Ui.HBox(18, prize);
        ph.AddChild(Ui.Label("PREMIO", 22, Ui.Success, Ui.Black));
        ph.AddChild(Ui.Label(Ui.Money(Eras.ConstructorsPrize(1)), 46, Ui.Text, Ui.Black));
        ph.AddChild(Ui.Label(mine ? "ingresado en tu caja" : "para el campeón", 24, Ui.TextSecondary));
        v.AddChild(prize);

        // The podium: three steps in the teams' colours.
        var steps = Ui.VBox(12);
        steps.CustomMinimumSize = new Vector2(690, 0);
        steps.Alignment = BoxContainer.AlignmentMode.Center;
        h.AddChild(steps);
        steps.AddChild(Ui.Caption("Podio de constructores", 18));
        var row = Ui.HBox(14, steps);
        row.CustomMinimumSize = new Vector2(0, 460);
        foreach (int pos in new[] { 2, 1, 3 })
        {
            var r = rows.FirstOrDefault(x => x.Position == pos);
            if (r == null) continue;
            var c = Ui.Expand(Ui.VBox(8));
            c.CustomMinimumSize = new Vector2(220, 0);
            c.SizeFlagsStretchRatio = 1;
            c.Alignment = BoxContainer.AlignmentMode.End;
            c.AddChild(Ui.Label(Team(r.Id)?.Name ?? r.Id, 26, Ui.Text, pos == 1 ? Ui.Black : Ui.Bold, HorizontalAlignment.Center));
            c.AddChild(Ui.Label($"{r.Points} pts · {Ui.Money(Eras.ConstructorsPrize(pos))}", 20, Ui.TextSecondary, null, HorizontalAlignment.Center));
            var step = new ColorRect { Color = TeamColor(r.Id), CustomMinimumSize = new Vector2(0, pos == 1 ? 300 : pos == 2 ? 225 : 165) };
            var n = Ui.Label(pos.ToString(), pos == 1 ? 72 : 56, Ui.Text, Ui.Black, HorizontalAlignment.Center);
            n.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
            n.OffsetTop = 12;
            n.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.6f));
            n.AddThemeConstantOverride("outline_size", 8);
            step.AddChild(n);
            c.AddChild(step);
            row.AddChild(c);
        }
        return new EndPage(bg, h, true);
    }

    private EndPage SeasonPrizes()
    {
        var bg = Backdrop(Ui.Background, Ui.Primary);
        var h = Ui.HBox(24);
        var left = Ui.VBox(14);
        left.CustomMinimumSize = new Vector2(780, 0);
        h.AddChild(left);
        left.AddChild(Ui.Caption($"Pilotos · bonus para la T{_league!.SeasonNumber + 1}", 18));
        var standing = _season!.Drivers.ToDictionary(r => r.Id);
        foreach (var d in _drivers.Where(x => x.SeasonBonus > 0)
                     .OrderByDescending(x => x.SeasonBonus).ThenBy(x => standing.TryGetValue(x.DriverId, out var r) ? r.Position : 99))
        {
            standing.TryGetValue(d.DriverId, out var r);
            bool champ = r?.Position == 1;
            var card = Ui.Card(Ui.Panel, champ ? new Color("FFC940") : Ui.Border, 20, 12);
            var ch = Ui.HBox(18, card);
            var mark = Ui.Card(champ ? new Color("FFC940") : Ui.Surface, null, 0, 0);
            mark.CustomMinimumSize = new Vector2(84, 84);
            mark.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            var ml = Ui.Label(r is { Position: <= 3 } ? r.Position.ToString() : "J", 34, champ ? Ui.Background : Ui.Text, Ui.Black, HorizontalAlignment.Center);
            ml.VerticalAlignment = VerticalAlignment.Center;
            ml.SizeFlagsVertical = SizeFlags.ExpandFill;
            mark.AddChild(ml);
            ch.AddChild(mark);
            var t = Ui.Expand(Ui.VBox(0));
            ch.AddChild(t);
            t.AddChild(Ui.Label((d.SeasonBonusReason ?? "").ToUpperInvariant(), 18, Ui.TextSecondary, Ui.Bold));
            t.AddChild(Ui.Label(FullName(d), 30, Ui.Text, Ui.Black));
            if (r != null) t.AddChild(Ui.Label($"{Team(r.TeamId)?.Name} · {r.Position}.º · {r.Points} pts · {r.Wins} victoria{(r.Wins == 1 ? "" : "s")}", 20, Ui.TextSecondary));
            var bonus = Ui.Card(new Color(Ui.Warning, 0.16f), Ui.Warning, 16, 6);
            bonus.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            bonus.AddChild(Ui.Label($"+{d.SeasonBonus}", 30, Ui.Warning, Ui.Black));
            ch.AddChild(bonus);
            left.AddChild(card);
        }
        left.AddChild(Ui.Paragraph("El bonus se suma a todas sus estadísticas durante toda la próxima temporada, aparte de la forma.", 20, Ui.TextMuted));

        var table = Ui.Card(Ui.Panel, Ui.Border, 22, 16);
        table.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(table);
        var tv = Ui.VBox(6, table);
        var head = Ui.HBox(12, tv);
        head.AddChild(Cell("POS", 60, 18, Ui.TextMuted, Ui.Bold));
        var hn = Cell("CONSTRUCTORES", 0, 18, Ui.TextMuted, Ui.Bold);
        hn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(hn);
        head.AddChild(Cell("PUNTOS", 120, 18, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        head.AddChild(Cell("PREMIO", 170, 18, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        foreach (var r in _season.Teams.OrderBy(x => x.Position))
        {
            bool mine = MyTeam?.TeamId == r.Id;
            var line = Ui.Card(mine ? new Color(Ui.Secondary, 0.16f) : new Color(0, 0, 0, 0), null, 12, 4);
            var lh = Ui.HBox(12, line);
            lh.AddChild(Cell(r.Position.ToString(), 48, 24, Ui.Text, Ui.Black));
            lh.AddChild(new ColorRect { Color = TeamColor(r.Id), CustomMinimumSize = new Vector2(10, 30), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            var n = Cell((Team(r.Id)?.Name ?? r.Id) + (mine ? " · tú" : ""), 0, 24, Ui.Text, Ui.Bold);
            n.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            lh.AddChild(n);
            lh.AddChild(Cell(r.Points.ToString(), 120, 24, Ui.TextSecondary, null, HorizontalAlignment.Right));
            lh.AddChild(Cell(Ui.Money(Eras.ConstructorsPrize(r.Position)), 170, 24, Ui.Success, Ui.Black, HorizontalAlignment.Right));
            tv.AddChild(line);
        }

        Control? footer = null;
        if (MyTeam is { } my && _season.Teams.FirstOrDefault(t => t.Id == my.TeamId) is { } me)
        {
            var f = Ui.Expand(Ui.Card(new Color(Ui.Success, 0.12f), Ui.Success, 22, 12));
            f.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            var myDriver = _season.Drivers.Where(x => x.TeamId == my.TeamId).OrderBy(x => x.Position).FirstOrDefault();
            f.AddChild(Ui.Paragraph($"Tu temporada: {me.Position}.º en constructores{(myDriver != null ? $", tu mejor piloto {myDriver.Position}.º" : "")} · premio {Ui.Money(Eras.ConstructorsPrize(me.Position))} ingresado · caja {Ui.Money(my.Finances.Balance)}", 22, Ui.Text));
            footer = f;
        }
        return new EndPage(bg, h, false, footer);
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
            for (int i = 0; i < 70; i++)
                _bits.Add((new Vector2(rng.Next(0, 1920), rng.Next(-1080, 1080)), 90 + rng.Next(0, 140), (float)(rng.NextDouble() * 4 - 2), (float)rng.NextDouble() * 6, Colors[i % Colors.Length]));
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
