using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Equipo › Pilotos, after Motorsport Manager's driver screen: the drivers to pick on the left, the chosen
/// one's helmet as a portrait with name, stars and value, the skills as segmented bars with the potential
/// still to come, and their season (championship, results race by race), engineer and strengths on the right.
/// </summary>
public partial class LeagueScreen
{
    private int _driverSeat = 1;

    private Control BuildDrivers()
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var mine = MyTeam;
        var team = mine != null ? Teams.All.FirstOrDefault(t => t.Id == mine.TeamId) : null;
        var drivers = mine?.DriverIds.Select(id => _drivers.FirstOrDefault(d => d.DriverId == id)).Where(d => d != null).Select(d => d!).ToList() ?? new();
        if (mine == null || team == null || drivers.Count == 0)
        {
            var p = Ui.Paragraph(_league?.Status == LeagueStatus.DriverAuction ? "Todavía no tienes pilotos: consíguelos en Equipo › Subastas." : "Sin pilotos en plantilla.");
            stage.AddChild(p);
            return stage;
        }
        _driverSeat = Math.Clamp(_driverSeat, 1, drivers.Count);
        var d = drivers[_driverSeat - 1];
        var color = new Color(team.Color);

        var row = Ui.HBox(14);
        row.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(row);

        // The drivers to choose from.
        var pick = Ui.VBox(10, row);
        pick.CustomMinimumSize = new Vector2(330, 0);
        for (int i = 0; i < drivers.Count; i++)
        {
            int seat = i + 1;
            var x = drivers[i];
            bool sel = seat == _driverSeat;
            var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 118) };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
            {
                var box = Ui.Box(sel ? new Color(color, 0.25f) : st == "hover" ? Ui.SurfaceHover : Ui.Panel, 8, 0, 0, sel ? color : Ui.Border, sel ? 3 : 2);
                box.BorderWidthLeft = sel ? 10 : 2;
                b.AddThemeStyleboxOverride(st, box);
            }
            var bv = Ui.VBox(2);
            bv.MouseFilter = MouseFilterEnum.Ignore;
            bv.SetAnchorsPreset(LayoutPreset.FullRect);
            bv.OffsetLeft = 24; bv.OffsetRight = -104; bv.OffsetTop = 12; bv.OffsetBottom = -10;
            b.AddChild(bv);
            var xd = Drivers.All.FirstOrDefault(y => y.Key == x.DriverId || y.RosterId == x.DriverId);
            if (DriverArt.Portrait(xd?.RosterId ?? x.DriverId, team.Id, $"{x.Identity.FirstName} {x.Identity.LastName}") is { } thumb)
            {
                var t = new TextureRect { Texture = thumb, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
                t.SetAnchorsPreset(LayoutPreset.RightWide);
                t.OffsetLeft = -96; t.OffsetRight = -4; t.OffsetTop = 4; t.OffsetBottom = -4;
                b.AddChild(t);
            }
            bv.AddChild(Ui.Caption($"Piloto {seat}", 14));
            var nh = Ui.HBox(8, bv);
            nh.AddChild(Ui.Expand(Ui.Label(x.Identity.LastName.ToUpperInvariant(), 24, Ui.Text, Ui.Black)));
            nh.AddChild(Ui.Label(x.Overall.ToString(), 28, Ui.Tone((x.Overall - 60) * 3), Ui.Black));
            bv.AddChild(Ui.Stars(x.Overall, 17));
            foreach (var c in bv.GetChildren()) if (c is Control ctl) ctl.MouseFilter = MouseFilterEnum.Ignore;
            b.Pressed += () => { _driverSeat = seat; Build(); };
            pick.AddChild(b);
        }
        pick.AddChild(Ui.Spacer(false));
        pick.AddChild(Ui.Button("PERSONAL  ›", () => Go(Page.Personal), Ui.Variant.Ghost, 0, 54));

        // Portrait: helmet, name, nationality, age, stars and value.
        var portrait = new PanelContainer { CustomMinimumSize = new Vector2(560, 0) };
        var pbox = Ui.Box(new Color(0.09f, 0.1f, 0.13f, 0.97f), 10, 0, 0, new Color(color, 0.8f), 2);
        pbox.BorderWidthTop = 8;
        portrait.AddThemeStyleboxOverride("panel", pbox);
        row.AddChild(portrait);
        var pv = Ui.VBox(0, portrait);
        // The driver's photo in the suit of the team, over a backdrop in its colour.
        var photoBox = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 300), ClipContents = true };
        pv.AddChild(photoBox);
        var glow = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Gradient = new Gradient { Colors = new[] { new Color(color, 0.75f), new Color(color.Darkened(0.6f), 0.0f) }, Offsets = new[] { 0f, 1f } },
                Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.75f), FillTo = new Vector2(0.5f, 0f), Width = 256, Height = 256,
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
        };
        glow.SetAnchorsPreset(LayoutPreset.FullRect);
        photoBox.AddChild(glow);
        var domainDriver = Drivers.All.FirstOrDefault(x => x.Key == d.DriverId || x.RosterId == d.DriverId);
        if (DriverArt.Portrait(domainDriver?.RosterId ?? d.DriverId, team.Id, $"{d.Identity.FirstName} {d.Identity.LastName}") is { } photo)
        {
            var img = new TextureRect { Texture = photo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore };
            img.SetAnchorsPreset(LayoutPreset.FullRect);
            img.OffsetTop = 12;
            photoBox.AddChild(img);
        }
        else
        {
            var initials = Ui.Label(Ui.Initials($"{d.Identity.FirstName} {d.Identity.LastName}"), 120, new Color(1, 1, 1, 0.5f), Ui.Black, HorizontalAlignment.Center);
            initials.SetAnchorsPreset(LayoutPreset.FullRect);
            initials.VerticalAlignment = VerticalAlignment.Center;
            photoBox.AddChild(initials);
        }
        var name = Ui.Card(new Color(0, 0, 0, 0.35f), new Color(0, 0, 0, 0), 22, 12);
        pv.AddChild(name);
        var nv = Ui.VBox(2, name);
        var nameRow = Ui.HBox(10, nv);
        var nameCol = Ui.Expand(Ui.VBox(0));
        nameRow.AddChild(nameCol);
        nameCol.AddChild(Ui.Label(d.Identity.FirstName, 20, Ui.TextSecondary));
        nameCol.AddChild(Ui.Label(d.Identity.LastName.ToUpperInvariant(), 36, Ui.Text, Ui.Black));
        var ovr = Ui.VBox(0, nameRow);
        ovr.AddChild(Ui.Label(d.Overall.ToString(), 48, Ui.Text, Ui.Black, HorizontalAlignment.Right));
        ovr.AddChild(Ui.Label("MEDIA", 13, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        var meta = Ui.HBox(10, nv);
        var flag = Ui.Card(new Color(1, 1, 1, 0.9f), new Color(1, 1, 1, 0.9f), 6, 1);
        flag.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        flag.AddChild(Ui.Label(d.Identity.Country.Code, 14, new Color(0.08f, 0.09f, 0.12f), Ui.Black));
        meta.AddChild(flag);
        meta.AddChild(Ui.Expand(Ui.Label($"{d.Identity.Country.Name} · {DateTime.UtcNow.Year - int.Parse(d.Identity.DateOfBirth[..4])} años", 17, Ui.TextSecondary)));
        if (Team(mine.TeamId) is { } info) meta.AddChild(Ui.TeamTag(info.Branding.Abbreviation, info.Branding.PrimaryColor, null, 16));
        var stars = Ui.HBox(16, nv);
        var sv = Ui.VBox(0, stars);
        sv.AddChild(Ui.Label("ACTUAL", 12, Ui.TextMuted, Ui.Bold));
        sv.AddChild(Ui.Stars(d.Overall, 20));
        var pot = Ui.VBox(0, stars);
        pot.AddChild(Ui.Label("POTENCIAL", 12, Ui.TextMuted, Ui.Bold));
        var potStars = Ui.Stars(Math.Max(d.Overall, d.Potential), 20);
        potStars.Modulate = new Color(1, 1, 1, 0.55f);
        pot.AddChild(potStars);
        stars.AddChild(Ui.Spacer());
        var val = Ui.VBox(0, stars);
        val.AddChild(Ui.Label("VALOR", 12, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        val.AddChild(Ui.Label(Ui.Money(d.MarketValue), 22, Ui.Success, Ui.Black, HorizontalAlignment.Right));

        // Skills: segmented bars, the potential still to come lighter.
        var right = Ui.Expand(Ui.VBox(12));
        row.AddChild(right);
        var skills = Ui.Card(Ui.Panel, Ui.Border, 22, 14);
        skills.SizeFlagsVertical = SizeFlags.ExpandFill;
        right.AddChild(skills);
        var kv = Ui.VBox(6, skills);
        kv.Alignment = BoxContainer.AlignmentMode.Center;
        var kh = Ui.HBox(10, kv);
        kh.AddChild(Ui.Expand(Ui.Caption("Habilidades", 15)));
        kh.AddChild(Ui.Label("▮ actual   ▯ potencial", 14, Ui.TextMuted));
        foreach (var key in LocalGameApi.DriverStatKeys)
        {
            int now = d.Stats.GetValueOrDefault(key);
            int potential = Math.Max(now, d.PotentialStats.GetValueOrDefault(key, now));
            var h = Ui.HBox(12, kv);
            h.CustomMinimumSize = new Vector2(0, 40);
            var l = Ui.Label(StatLabels[key], 19, Ui.TextSecondary);
            l.CustomMinimumSize = new Vector2(180, 0);
            h.AddChild(l);
            h.AddChild(new SegmentBar { Value = SkillScale(now), Potential = SkillScale(potential), FillColor = Ui.Tone((now - 60) * 3), SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 28), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            var n = Ui.Label(now.ToString(), 20, Ui.Text, Ui.Black, HorizontalAlignment.Right);
            n.CustomMinimumSize = new Vector2(44, 0);
            h.AddChild(n);
            var pl = Ui.Label(potential > now ? $"+{potential - now}" : "", 15, Ui.Success, Ui.Bold);
            pl.CustomMinimumSize = new Vector2(40, 0);
            h.AddChild(pl);
        }

        // Season, last results, engineer and strengths.
        var bottom = Ui.HBox(12, right);
        var season = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
        season.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        bottom.AddChild(season);
        var sv2 = Ui.VBox(8, season);
        sv2.AddChild(Ui.Caption("Temporada", 15));
        var standing = _season?.Drivers.FirstOrDefault(r => r.Id == d.DriverId);
        var results = _season?.Races.OrderBy(r => r.Round).Select(r => (r.Round, Entry: r.Classification.FirstOrDefault(c => c.DriverId == d.DriverId))).Where(x => x.Entry != null).ToList() ?? new();
        var tiles = Ui.HBox(8, sv2);
        tiles.AddChild(StatTile("Mundial", standing != null ? $"{standing.Position}º" : "—"));
        tiles.AddChild(StatTile("Puntos", (standing?.Points ?? 0).ToString()));
        tiles.AddChild(StatTile("Victorias", (standing?.Wins ?? 0).ToString()));
        tiles.AddChild(StatTile("Podios", (standing?.Podiums ?? 0).ToString()));
        tiles.AddChild(StatTile("Abandonos", results.Count(x => x.Entry!.Retired).ToString()));
        sv2.AddChild(Ui.Caption("Últimas carreras", 14));
        var chips = Ui.HBox(6, sv2);
        if (results.Count == 0) chips.AddChild(Ui.Label("Aún no ha corrido esta temporada.", 16, Ui.TextMuted));
        foreach (var (round, e) in results.TakeLast(8))
        {
            var c = Ui.Card(e!.Retired ? new Color(Ui.Danger, 0.2f) : e.Position <= 3 ? new Color(Ui.Warning, 0.22f) : e.Position <= 10 ? new Color(Ui.Success, 0.16f) : Ui.Surface, null, 8, 4);
            c.CustomMinimumSize = new Vector2(64, 0);
            var cv = Ui.VBox(0, c);
            cv.AddChild(Ui.Label(e.Retired ? "AB" : $"{e.Position}º", 19, e.Retired ? Ui.Danger : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            cv.AddChild(Ui.Label($"R{round}", 12, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
            chips.AddChild(c);
        }

        var side = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
        side.CustomMinimumSize = new Vector2(420, 0);
        bottom.AddChild(side);
        var dv = Ui.VBox(6, side);
        dv.AddChild(Ui.Caption("Ingeniero de pista", 14));
        var engineer = _staff.FirstOrDefault(s => s.LeagueTeamId == mine.Id && s.Role == StaffRole.RaceEngineer && s.Assignment?.Kind == "driver" && s.Assignment.DriverSlot == _driverSeat);
        if (engineer != null)
        {
            var eh = Ui.HBox(10, dv);
            eh.AddChild(Ui.Badge(Ui.Initials(StaffName(engineer)), Ui.Tone(Overall(engineer)), 44));
            eh.AddChild(Ui.Expand(Ui.Label(StaffName(engineer), 18, Ui.Text, Ui.Bold)));
            eh.AddChild(Ui.Label(Overall(engineer).ToString(), 22, Ui.Tone(Overall(engineer)), Ui.Black));
        }
        else dv.AddChild(Ui.Button("SIN INGENIERO · FICHAR  ›", () => { _marketFilter = StaffRole.RaceEngineer; Go(Page.Market); }, Ui.Variant.Ghost, 0, 50));
        dv.AddChild(Ui.Caption("Puntos fuertes", 14));
        var best = LocalGameApi.DriverStatKeys.OrderByDescending(k => d.Stats.GetValueOrDefault(k)).Take(2).ToList();
        var weak = LocalGameApi.DriverStatKeys.OrderBy(k => d.Stats.GetValueOrDefault(k)).First();
        foreach (var k in best) dv.AddChild(Ui.Label($"▲ {Strength(k)}", 17, Ui.Success, Ui.Bold));
        dv.AddChild(Ui.Label($"▼ Mejorable: {StatLabels[weak].ToLowerInvariant()}", 17, Ui.Warning));
        return stage;
    }

    /// <summary>Skills run about 60 to 99: the bars show that range so differences can be seen.</summary>
    private static float SkillScale(int v) => Mathf.Clamp((v - 50) / 50f, 0, 1);

    private static string Strength(string key) => key switch
    {
        "pace" => "Rápido a una vuelta",
        "braking" => "Frenada tardía",
        "racecraft" => "Gran pilotaje en carrera",
        "defending" => "Difícil de adelantar",
        "consistency" => "Muy constante",
        "tyreManagement" => "Cuida los neumáticos",
        "starts" => "Sale como un cohete",
        _ => StatLabels.GetValueOrDefault(key, key),
    };

    private static Control StatTile(string label, string value)
    {
        var c = Ui.Card(Ui.Surface, null, 12, 6);
        c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(0, c);
        v.AddChild(Ui.Label(value, 26, Ui.Text, Ui.Black, HorizontalAlignment.Center));
        v.AddChild(Ui.Label(label.ToUpperInvariant(), 12, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        return c;
    }
}

/// <summary>A skill as 20 segments (Motorsport Manager): filled up to the value, outlined up to the potential.</summary>
public partial class SegmentBar : Control
{
    public float Value, Potential;
    public Color FillColor = Ui.Success;

    public override void _Draw()
    {
        const int n = 20;
        float gap = 4, w = (Size.X - gap * (n - 1)) / n;
        for (int i = 0; i < n; i++)
        {
            var r = new Rect2(i * (w + gap), 0, w, Size.Y);
            float at = (i + 1f) / n;
            if (at <= Value + 0.001f) DrawRect(r, FillColor);
            else if (at <= Potential + 0.001f) { DrawRect(r, new Color(FillColor, 0.15f)); DrawRect(r, new Color(FillColor, 0.8f), false, 2); }
            else DrawRect(r, new Color(1, 1, 1, 0.07f));
        }
    }
}
