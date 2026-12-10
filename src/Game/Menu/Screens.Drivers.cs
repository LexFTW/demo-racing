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

        // Middle: the skills (compact segmented bars) over the season.
        var mid = Ui.Expand(Ui.VBox(12));
        row.AddChild(mid);
        var skills = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
        mid.AddChild(skills);
        var kv = Ui.VBox(2, skills);
        var kh = Ui.HBox(10, kv);
        kh.AddChild(Ui.Expand(Ui.Caption("Habilidades", 14)));
        kh.AddChild(Ui.Label("▮ actual   ▯ potencial", 13, Ui.TextMuted));
        foreach (var key in LocalGameApi.DriverStatKeys)
        {
            int now = d.Stats.GetValueOrDefault(key);
            int potential = Math.Max(now, d.PotentialStats.GetValueOrDefault(key, now));
            var h = Ui.HBox(10, kv);
            h.CustomMinimumSize = new Vector2(0, 30);
            var l = Ui.Label(StatLabels[key], 16, Ui.TextSecondary);
            l.CustomMinimumSize = new Vector2(150, 0);
            h.AddChild(l);
            h.AddChild(new SegmentBar { Value = SkillScale(now), Potential = SkillScale(potential), FillColor = Ui.Tone((now - 60) * 3), SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 16), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            var n = Ui.Label(now.ToString(), 17, Ui.Text, Ui.Black, HorizontalAlignment.Right);
            n.CustomMinimumSize = new Vector2(36, 0);
            h.AddChild(n);
            var pl = Ui.Label(potential > now ? $"+{potential - now}" : "", 13, Ui.Success, Ui.Bold);
            pl.CustomMinimumSize = new Vector2(30, 0);
            h.AddChild(pl);
        }

        var season = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
        season.SizeFlagsVertical = SizeFlags.ExpandFill;
        mid.AddChild(season);
        var sv2 = Ui.VBox(8, season);
        sv2.AddChild(Ui.Caption("Temporada", 14));
        var standing = _season?.Drivers.FirstOrDefault(r => r.Id == d.DriverId);
        var results = _season?.Races.OrderBy(r => r.Round).Select(r => (r.Round, Entry: r.Classification.FirstOrDefault(c => c.DriverId == d.DriverId))).Where(x => x.Entry != null).ToList() ?? new();
        var tiles = Ui.HBox(8, sv2);
        tiles.AddChild(StatTile("Mundial", standing != null ? $"{standing.Position}º" : "—"));
        tiles.AddChild(StatTile("Puntos", (standing?.Points ?? 0).ToString()));
        tiles.AddChild(StatTile("Victorias", (standing?.Wins ?? 0).ToString()));
        tiles.AddChild(StatTile("Podios", (standing?.Podiums ?? 0).ToString()));
        tiles.AddChild(StatTile("Abandonos", results.Count(x => x.Entry!.Retired).ToString()));
        var chips = Ui.HBox(6, sv2);
        if (results.Count == 0) chips.AddChild(Ui.Label("Aún no ha corrido esta temporada.", 15, Ui.TextMuted));
        foreach (var (round, e) in results.TakeLast(8))
        {
            var c = Ui.Card(e!.Retired ? new Color(Ui.Danger, 0.2f) : e.Position <= 3 ? new Color(Ui.Warning, 0.22f) : e.Position <= 10 ? new Color(Ui.Success, 0.16f) : Ui.Surface, null, 8, 4);
            c.CustomMinimumSize = new Vector2(60, 0);
            var cv = Ui.VBox(0, c);
            cv.AddChild(Ui.Label(e.Retired ? "AB" : $"{e.Position}º", 18, e.Retired ? Ui.Danger : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            cv.AddChild(Ui.Label($"R{round}", 12, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
            chips.AddChild(c);
        }
        var best = LocalGameApi.DriverStatKeys.OrderByDescending(k => d.Stats.GetValueOrDefault(k)).Take(2).ToList();
        var weak = LocalGameApi.DriverStatKeys.OrderBy(k => d.Stats.GetValueOrDefault(k)).First();
        var traits = Ui.HBox(8, sv2);
        foreach (var k in best) traits.AddChild(TraitChip("▲ " + Strength(k), Ui.Success));
        traits.AddChild(TraitChip("▼ " + StatLabels[weak], Ui.Warning));

        // Right: the contract and the car.
        var side = Ui.VBox(12, row);
        side.CustomMinimumSize = new Vector2(560, 0);
        var contract = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
        side.AddChild(contract);
        var ctv = Ui.VBox(6, contract);
        ctv.AddChild(Ui.Caption("Contrato", 14));
        long salary = d.MarketValue / 5;
        int races = Math.Max(1, _league!.Calendar.Count);
        var signing = _auctions.FirstOrDefault(a => a.DriverId == d.DriverId)?.Winner;
        ContractRow(ctv, "Salario", $"{Ui.Money(salary)} por temporada", Ui.Text);
        ContractRow(ctv, "Por carrera", Ui.Money(salary / races), Ui.TextSecondary);
        ContractRow(ctv, "Fichaje", signing == null ? "—" : signing.Amount > 0 ? $"{Ui.Money(signing.Amount)} en la subasta" : "asiento libre asignado", Ui.TextSecondary);
        ContractRow(ctv, "Valor de mercado", Ui.Money(d.MarketValue), Ui.Success);
        ContractRow(ctv, "Duración", "sin fecha de fin", Ui.TextSecondary);
        var engineer = _staff.FirstOrDefault(s => s.LeagueTeamId == mine.Id && s.Role == StaffRole.RaceEngineer && s.Assignment?.Kind == "driver" && s.Assignment.DriverSlot == _driverSeat);
        if (engineer != null)
            ContractRow(ctv, "Ingeniero de pista", $"{StaffName(engineer)} ({Overall(engineer)})", Ui.Tone(Overall(engineer)));
        else
            ctv.AddChild(Ui.Button("SIN INGENIERO DE PISTA · FICHAR  ›", () => { _marketFilter = StaffRole.RaceEngineer; Go(Page.Market); }, Ui.Variant.Ghost, 0, 46));

        side.AddChild(CarSummary(mine, _driverSeat));
        return stage;
    }

    private static void ContractRow(VBoxContainer into, string label, string value, Color color)
    {
        var h = Ui.HBox(10, into);
        h.AddChild(Ui.Expand(Ui.Label(label, 16, Ui.TextMuted)));
        h.AddChild(Ui.Label(value, 17, color, Ui.Bold, HorizontalAlignment.Right));
    }

    private static Control TraitChip(string text, Color color)
    {
        var c = Ui.Card(new Color(color, 0.12f), new Color(color, 0.5f), 10, 4);
        c.AddChild(Ui.Label(text, 14, color, Ui.Bold));
        return c;
    }

    /// <summary>The driver's car: pace against the grid, failure risk and the six parts, with a link to the garage.</summary>
    private Control CarSummary(LeagueTeamResponse mine, int slot)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 20, 12);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        var v = Ui.VBox(4, card);
        var car = _cars.FirstOrDefault(c => c.LeagueTeamId == mine.Id && c.Slot == slot);
        var head = Ui.HBox(10, v);
        head.AddChild(Ui.Expand(Ui.Caption($"Coche {slot}", 14)));
        if (car == null || _dev == null) { v.AddChild(Ui.Label("Sin coche asignado.", 16, Ui.TextMuted)); return card; }
        double delta = (GridPace(CarDevelopment.EraWeights(Domain.Track.TrackLibrary.Get(NextTrackId).SpeedKmh, CurrentEra))[car.CarId] - 1) * 100;
        head.AddChild(Ui.Label($"{(delta >= 0 ? "+" : "")}{delta:0.00} % ritmo", 16, delta >= 0 ? Ui.Success : Ui.Danger, Ui.Bold));
        double fail = CarDevelopment.CarFailureChance(_dev.Parts.Where(p => p.FittedTo == slot)
            .Select(p => new CarDevelopment.FittedPart(Enum.Parse<CarPartType>(p.Type), p.Performance, p.Reliability, p.Condition)));
        v.AddChild(Ui.Label($"Riesgo de avería por carrera: {fail:P0}", 15, fail > 0.15 ? Ui.Danger : fail > 0.09 ? Ui.Warning : Ui.TextMuted));
        foreach (var t in CarDevelopment.Parts)
        {
            var part = Fitted(t, slot);
            var h = Ui.HBox(8, v);
            var n = Ui.Label(CarDevelopment.Name(t), 15, Ui.TextSecondary);
            n.CustomMinimumSize = new Vector2(150, 0);
            h.AddChild(n);
            h.AddChild(Ui.Label(part == null ? "—" : part.Performance > 0 ? $"+{part.Performance}" : "0", 15, part?.Performance > 0 ? Ui.Success : Ui.TextSecondary, Ui.Bold));
            var m = Ui.Meter(part?.Condition ?? 0, ConditionTone(part?.Condition ?? 0), 0, 8);
            m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(m);
            h.AddChild(Ui.Label(part == null ? "" : $"{part.Condition:P0}", 14, Ui.TextMuted));
        }
        v.AddChild(Ui.Button("VER EN EL GARAJE  ›", () => { _carSlot = slot; _partSel = null; Go(Page.Cars); }, Ui.Variant.Ghost, 0, 46));
        return card;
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
