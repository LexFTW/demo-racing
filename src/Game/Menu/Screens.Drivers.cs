using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Equipo › Pilotos, after Motorsport Manager's driver screen but made for a phone: on the left the two
/// drivers as a switch over a big photo with the name, overall and value; on the right one topic at a time
/// (Habilidades, Temporada, Contrato, Coche) in large type, chosen with tabs.
/// </summary>
public partial class LeagueScreen
{
    private int _driverSeat = 1;
    private int _driverTab;
    /// <summary>Opens Pilotos on this tab (0 habilidades … 3 coche).</summary>
    public int InitialDriverTab { init => _driverTab = value; }
    private static readonly string[] DriverTabs = { "HABILIDADES", "TEMPORADA", "CONTRATO", "COCHE" };

    private Control BuildDrivers()
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var mine = MyTeam;
        var team = mine != null ? Teams.All.FirstOrDefault(t => t.Id == mine.TeamId) : null;
        var drivers = mine?.DriverIds.Select(id => _drivers.FirstOrDefault(d => d.DriverId == id)).Where(d => d != null).Select(d => d!).ToList() ?? new();
        if (mine == null || team == null || drivers.Count == 0)
        {
            stage.AddChild(Ui.Paragraph(_league?.Status == LeagueStatus.DriverAuction ? "Todavía no tienes pilotos: consíguelos en Equipo › Subastas." : "Sin pilotos en plantilla."));
            return stage;
        }
        _driverSeat = Math.Clamp(_driverSeat, 1, drivers.Count);
        var d = drivers[_driverSeat - 1];
        var color = new Color(team.Color);

        var row = Ui.HBox(16);
        row.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(row);

        // Left: the switch between the two drivers over the photo card.
        var left = Ui.VBox(10, row);
        left.CustomMinimumSize = new Vector2(640, 0);
        var sw = Ui.HBox(10, left);
        for (int i = 0; i < drivers.Count; i++)
        {
            int seat = i + 1;
            var x = drivers[i];
            var chip = Ui.Chip($"{x.Identity.LastName.ToUpperInvariant()}  {x.Overall}", seat == _driverSeat, () => { _driverSeat = seat; Build(); });
            chip.CustomMinimumSize = new Vector2(0, 66);
            chip.AddThemeFontSizeOverride("font_size", 22);
            chip.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            sw.AddChild(chip);
        }
        left.AddChild(PhotoCard(d, team, mine, color));

        // Right: one topic at a time.
        var right = Ui.Expand(Ui.VBox(10));
        row.AddChild(right);
        var tabs = Ui.HBox(10, right);
        for (int i = 0; i < DriverTabs.Length; i++)
        {
            int tab = i;
            var chip = Ui.Chip(DriverTabs[i], i == _driverTab, () => { _driverTab = tab; Build(); });
            chip.CustomMinimumSize = new Vector2(0, 66);
            chip.AddThemeFontSizeOverride("font_size", 21);
            chip.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            tabs.AddChild(chip);
        }
        var panel = Ui.Card(Ui.Panel, Ui.Border, 28, 20);
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        right.AddChild(panel);
        var body = Ui.VBox(14, panel);
        switch (_driverTab)
        {
            case 0: SkillsTab(body, d); break;
            case 1: SeasonTab(body, d); break;
            case 2: ContractTab(body, d, mine); break;
            default: CarTab(body, mine, _driverSeat); break;
        }
        return stage;
    }

    /// <summary>The photo in the team's suit over the team colour, then name, country, age, overall, stars and value.</summary>
    private Control PhotoCard(LeagueDriverResponse d, Team team, LeagueTeamResponse mine, Color color)
    {
        var portrait = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        var pbox = Ui.Box(new Color(0.09f, 0.1f, 0.13f, 0.97f), 10, 0, 0, new Color(color, 0.8f), 2);
        pbox.BorderWidthTop = 8;
        portrait.AddThemeStyleboxOverride("panel", pbox);
        var pv = Ui.VBox(0, portrait);
        var photoBox = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 200), ClipContents = true };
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
            img.OffsetTop = 10;
            photoBox.AddChild(img);
        }
        else
        {
            var initials = Ui.Label(Ui.Initials($"{d.Identity.FirstName} {d.Identity.LastName}"), 120, new Color(1, 1, 1, 0.5f), Ui.Black, HorizontalAlignment.Center);
            initials.SetAnchorsPreset(LayoutPreset.FullRect);
            initials.VerticalAlignment = VerticalAlignment.Center;
            photoBox.AddChild(initials);
        }
        var name = Ui.Card(new Color(0, 0, 0, 0.35f), new Color(0, 0, 0, 0), 24, 12);
        pv.AddChild(name);
        var nv = Ui.VBox(4, name);
        var nameRow = Ui.HBox(10, nv);
        var nameCol = Ui.Expand(Ui.VBox(0));
        nameRow.AddChild(nameCol);
        nameCol.AddChild(Ui.Label(d.Identity.FirstName, 22, Ui.TextSecondary));
        nameCol.AddChild(Ui.Label(d.Identity.LastName.ToUpperInvariant(), 40, Ui.Text, Ui.Black));
        nameCol.AddChild(Ui.Label($"{d.Identity.Country.Code} · {DateTime.UtcNow.Year - int.Parse(d.Identity.DateOfBirth[..4])} años · {Team(mine.TeamId)?.Name}", 20, Ui.TextSecondary));
        var ovr = Ui.VBox(0, nameRow);
        ovr.AddChild(Ui.Label(d.Overall.ToString(), 60, Ui.Text, Ui.Black, HorizontalAlignment.Right));
        ovr.AddChild(Ui.Stars(d.Overall, 22));
        return portrait;
    }

    /// <summary>
    /// Habilidades: the experience bar and the improvement points (Motorsport Manager style), then each stat
    /// against its potential with a big + to spend a point on it.
    /// </summary>
    private void SkillsTab(VBoxContainer v, LeagueDriverResponse d)
    {
        var mine = MyTeam;
        bool own = mine != null && mine.DriverIds.Contains(d.DriverId);
        int simLevel = mine?.Facilities.GetValueOrDefault(Facility.Simulator.ToString(), Eras.StartLevel) ?? Eras.StartLevel;
        double sim = Eras.SimulatorXp(simLevel, CurrentEra);

        // Experience strip: XP towards the next point, the driver's learning rate, the simulator, the points.
        var xp = Ui.Card(Ui.Surface, Ui.Border, 18, 12);
        v.AddChild(xp);
        var xr = Ui.HBox(16, xp);
        var xv = Ui.Expand(Ui.VBox(4));
        xr.AddChild(xv);
        var xh = Ui.HBox(10, xv);
        xh.AddChild(Ui.Expand(Ui.Label("EXPERIENCIA", 18, Ui.TextSecondary, Ui.Black)));
        xh.AddChild(Ui.Label($"{d.Xp} / {DriverProgression.XpPerPoint} XP", 20, Ui.Text, Ui.Bold));
        xv.AddChild(Ui.Meter(d.Xp / (double)DriverProgression.XpPerPoint, Ui.Secondary, 0, 14));
        var rate = d.XpRate > 0 ? d.XpRate : 100;
        xv.AddChild(Ui.Label($"Obtención {rate} %  ·  Simulador nv {simLevel} +{(sim - 1) * 100:0} %{(d.LastXp > 0 ? $"  ·  última carrera +{d.LastXp} XP" : "")}", 17,
            rate >= 110 ? Ui.Success : rate < 80 ? Ui.Warning : Ui.TextSecondary));
        var pts = Ui.Card(d.ImprovementPoints > 0 ? new Color(Ui.Success, 0.18f) : new Color(1, 1, 1, 0.04f), d.ImprovementPoints > 0 ? Ui.Success : Ui.Border, 18, 8);
        pts.CustomMinimumSize = new Vector2(170, 0);
        xr.AddChild(pts);
        var pv = Ui.VBox(0, pts);
        pv.AddChild(Ui.Label(d.ImprovementPoints.ToString(), 40, d.ImprovementPoints > 0 ? Ui.Success : Ui.TextMuted, Ui.Black, HorizontalAlignment.Center));
        pv.AddChild(Ui.Label("PUNTOS DE MEJORA", 13, Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Center));

        var head = Ui.HBox(12, v);
        head.AddChild(Ui.Expand(Ui.Label($"Media {d.Overall} · potencial {Math.Max(d.Overall, d.Potential)}", 22, Ui.Text, Ui.Bold)));
        head.AddChild(Ui.Label("▮ actual   ▯ potencial", 17, Ui.TextMuted));
        foreach (var key in LocalGameApi.DriverStatKeys)
        {
            int now = d.Stats.GetValueOrDefault(key);
            int potential = Math.Max(now, d.PotentialStats.GetValueOrDefault(key, now));
            int trained = d.Trained.GetValueOrDefault(key);
            var h = Ui.HBox(14, v);
            h.SizeFlagsVertical = SizeFlags.ExpandFill;
            var l = Ui.Label(StatLabels[key], 22, Ui.TextSecondary);
            l.CustomMinimumSize = new Vector2(200, 0);
            l.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(l);
            h.AddChild(new SegmentBar { Value = SkillScale(now), Potential = SkillScale(potential), FillColor = Ui.Tone((now - 60) * 3), SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 26), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            var n = Ui.Label(trained > 0 ? $"{now}" : now.ToString(), 28, trained > 0 ? Ui.Success : Ui.Text, Ui.Black, HorizontalAlignment.Right);
            n.CustomMinimumSize = new Vector2(56, 0);
            n.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(n);
            if (!own) continue;
            bool can = d.ImprovementPoints > 0 && now < potential;
            string stat = key;
            var plus = Ui.Button(now >= potential ? "MAX" : "+", () => TrainStat(d, stat), can ? Ui.Variant.Primary : Ui.Variant.Ghost, 84, 56);
            plus.Disabled = !can;
            plus.AddThemeFontSizeOverride("font_size", now >= potential ? 16 : 30);
            plus.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(plus);
        }
        if (own && d.ImprovementPoints == 0)
            v.AddChild(Ui.Paragraph("Cada Gran Premio da experiencia (más cuanto mejor acabe); cada 100 XP es un punto para subir una estadística hasta su potencial.", 16, Ui.TextMuted));
    }

    private async void TrainStat(LeagueDriverResponse d, string stat)
    {
        if (MyTeam is not { } mine) return;
        var updated = await Menu.Call(Menu.Api.TrainDriver(_leagueId, d.DriverId, new TrainDriverRequest { LeagueTeamId = mine.Id, Stat = stat }));
        if (updated == null || !IsInsideTree()) return;
        int i = _drivers.FindIndex(x => x.DriverId == d.DriverId);
        if (i >= 0) _drivers[i] = updated;
        Build();
    }

    private void SeasonTab(VBoxContainer v, LeagueDriverResponse d)
    {
        var standing = _season?.Drivers.FirstOrDefault(r => r.Id == d.DriverId);
        var results = _season?.Races.OrderBy(r => r.Round).Select(r => (r.Round, Entry: r.Classification.FirstOrDefault(c => c.DriverId == d.DriverId))).Where(x => x.Entry != null).ToList() ?? new();
        var tiles = Ui.HBox(12, v);
        tiles.AddChild(StatTile("Mundial", standing != null ? $"{standing.Position}º" : "—"));
        tiles.AddChild(StatTile("Puntos", (standing?.Points ?? 0).ToString()));
        tiles.AddChild(StatTile("Victorias", (standing?.Wins ?? 0).ToString()));
        tiles.AddChild(StatTile("Podios", (standing?.Podiums ?? 0).ToString()));
        tiles.AddChild(StatTile("Abandonos", results.Count(x => x.Entry!.Retired).ToString()));
        v.AddChild(Ui.Caption("Carrera a carrera", 18));
        if (results.Count == 0) { v.AddChild(Ui.Paragraph("Aún no ha corrido esta temporada.", 22, Ui.TextMuted)); return; }
        var grid = new GridContainer { Columns = 5 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 12);
        v.AddChild(grid);
        foreach (var (round, e) in results)
        {
            var c = Ui.Card(e!.Retired ? new Color(Ui.Danger, 0.2f) : e.Position <= 3 ? new Color(Ui.Warning, 0.22f) : e.Position <= 10 ? new Color(Ui.Success, 0.16f) : Ui.Surface, null, 12, 8);
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var cv = Ui.VBox(0, c);
            cv.AddChild(Ui.Label(e.Retired ? "ABANDONO" : $"{e.Position}º", e.Retired ? 20 : 30, e.Retired ? Ui.Danger : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            cv.AddChild(Ui.Label(_season!.Calendar.FirstOrDefault(r => r.Round == round)?.Name ?? $"Ronda {round}", 16, Ui.TextSecondary, null, HorizontalAlignment.Center));
            grid.AddChild(c);
        }
    }

    private void ContractTab(VBoxContainer v, LeagueDriverResponse d, LeagueTeamResponse mine)
    {
        long salary = d.MarketValue / 5;
        int races = Math.Max(1, _league!.Calendar.Count);
        var signing = _auctions.FirstOrDefault(a => a.DriverId == d.DriverId)?.Winner;
        var tiles = Ui.HBox(12, v);
        tiles.AddChild(StatTile("Salario por temporada", Ui.Money(salary)));
        tiles.AddChild(StatTile("Por carrera", Ui.Money(salary / races)));
        tiles.AddChild(StatTile("Valor de mercado", Ui.Money(d.MarketValue)));
        ContractRow(v, "Fichaje", signing == null ? "—" : signing.Amount > 0 ? $"{Ui.Money(signing.Amount)} en la subasta" : "Asiento libre asignado", Ui.Text);
        ContractRow(v, "Duración", "Sin fecha de fin", Ui.Text);
        var engineer = _staff.FirstOrDefault(s => s.LeagueTeamId == mine.Id && s.Role == StaffRole.RaceEngineer && s.Assignment?.Kind == "driver" && s.Assignment.DriverSlot == _driverSeat);
        if (engineer != null)
            ContractRow(v, "Ingeniero de pista", $"{StaffName(engineer)} · {Overall(engineer)}", Ui.Tone(Overall(engineer)));
        else
        {
            ContractRow(v, "Ingeniero de pista", "Sin asignar", Ui.Warning);
            v.AddChild(Ui.Button("FICHAR INGENIERO DE PISTA  ›", () => { _marketFilter = StaffRole.RaceEngineer; Go(Page.Market); }, Ui.Variant.Secondary, 0, 64));
        }
        v.AddChild(Ui.Paragraph("El salario es una quinta parte de su valor de mercado y sale de la nómina de pilotos, repartido entre las carreras.", 18, Ui.TextMuted));
    }

    /// <summary>The driver's car: pace against the grid, failure risk and the six parts, with a link to the garage.</summary>
    private void CarTab(VBoxContainer v, LeagueTeamResponse mine, int slot)
    {
        var car = _cars.FirstOrDefault(c => c.LeagueTeamId == mine.Id && c.Slot == slot);
        if (car == null || _dev == null) { v.AddChild(Ui.Paragraph("Sin coche asignado.", 22, Ui.TextMuted)); return; }
        double delta = (GridPace(CarDevelopment.EraWeights(Domain.Track.TrackLibrary.Get(NextTrackId).SpeedKmh, CurrentEra))[car.CarId] - 1) * 100;
        double fail = CarDevelopment.CarFailureChance(_dev.Parts.Where(p => p.FittedTo == slot)
            .Select(p => new CarDevelopment.FittedPart(Enum.Parse<CarPartType>(p.Type), p.Performance, p.Reliability, p.Condition)));
        var tiles = Ui.HBox(12, v);
        var fitted = _dev.Parts.Where(p => p.FittedTo == slot).ToList();
        tiles.AddChild(StatTile($"Estado medio · coche {slot}", fitted.Count == 0 ? "—" : $"{fitted.Average(p => p.Condition):P0}"));
        tiles.AddChild(StatTile("Ritmo frente a la parrilla", $"{(delta >= 0 ? "+" : "")}{delta:0.00} %"));
        tiles.AddChild(StatTile("Riesgo de avería", $"{fail:P0}"));
        foreach (var t in CarDevelopment.Parts)
        {
            var part = Fitted(t, slot);
            var h = Ui.HBox(14, v);
            h.SizeFlagsVertical = SizeFlags.ExpandFill;
            var n = Ui.Label(CarDevelopment.Name(t), 22, Ui.TextSecondary);
            n.CustomMinimumSize = new Vector2(230, 0);
            h.AddChild(n);
            var g = Ui.Label(part == null ? "—" : part.Performance > 0 ? $"+{part.Performance}" : "0", 24, part?.Performance > 0 ? Ui.Success : Ui.Text, Ui.Black);
            g.CustomMinimumSize = new Vector2(50, 0);
            h.AddChild(g);
            var m = Ui.Meter(part?.Condition ?? 0, ConditionTone(part?.Condition ?? 0), 0, 14);
            m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(m);
            var c = Ui.Label(part == null ? "" : $"{part.Condition:P0}", 22, Ui.Text, Ui.Bold, HorizontalAlignment.Right);
            c.CustomMinimumSize = new Vector2(80, 0);
            h.AddChild(c);
        }
        v.AddChild(Ui.Button("VER EN EL GARAJE  ›", () => { _carSlot = slot; _partSel = null; Go(Page.Cars); }, Ui.Variant.Secondary, 0, 64));
    }

    private static void ContractRow(VBoxContainer into, string label, string value, Color color)
    {
        var card = Ui.Card(Ui.Surface, null, 18, 12);
        into.AddChild(card);
        var h = Ui.HBox(12, card);
        h.AddChild(Ui.Expand(Ui.Label(label, 21, Ui.TextSecondary)));
        h.AddChild(Ui.Label(value, 24, color, Ui.Bold, HorizontalAlignment.Right));
    }

    private static Control TraitChip(string text, Color color)
    {
        var c = Ui.Card(new Color(color, 0.12f), new Color(color, 0.5f), 14, 8);
        c.AddChild(Ui.Label(text, 19, color, Ui.Bold));
        return c;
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
        var c = Ui.Card(Ui.Surface, null, 14, 10);
        c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(2, c);
        v.AddChild(Ui.Label(value, 34, Ui.Text, Ui.Black, HorizontalAlignment.Center));
        v.AddChild(Ui.Label(label.ToUpperInvariant(), 15, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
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
