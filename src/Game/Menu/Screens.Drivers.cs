using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Equipo › Pilotos, made for a phone in landscape: on the left the driver's card (photo, name, overall and
/// potential, form and value, and the switch to the other driver at its foot); on the right one topic at a
/// time (Habilidades, Temporada, Contrato, Coche) chosen with small pills, with the experience beside them.
/// Habilidades lists the seven stats as rows: bar, form, the value he races with and + to spend a point.
/// The potential is never shown (no spoilers).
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
            stage.AddChild(Ui.Paragraph(_league?.Status == LeagueStatus.DriverAuction ? "Todavía no tienes pilotos: consíguelos en la subasta." : "Sin pilotos en plantilla."));
            return stage;
        }
        _driverSeat = Math.Clamp(_driverSeat, 1, drivers.Count);
        var d = drivers[_driverSeat - 1];
        var color = new Color(team.Color);

        var row = Ui.HBox(12);
        row.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(row);

        // Left: the driver's card, with the switch to the other one at its foot.
        row.AddChild(DriverCard(d, team, drivers, color));

        // Right: pills for the topic and, on Habilidades, the experience beside them.
        var panel = Ui.Card(Ui.Panel, Ui.Border, 16, 12);
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(panel);
        var right = Ui.VBox(8, panel);
        var top = Ui.HBox(6, right);
        for (int i = 0; i < DriverTabs.Length; i++)
        {
            int tab = i;
            bool on = i == _driverTab;
            var pill = Ui.Button(DriverTabs[i], () => { _driverTab = tab; Build(); }, on ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 48);
            pill.AddThemeFontSizeOverride("font_size", 18);
            pill.CustomMinimumSize = new Vector2(170, 56);
            top.AddChild(pill);
        }
        top.AddChild(Ui.Spacer());
        if (_driverTab == 0) top.AddChild(XpStrip(d));
        var body = Ui.VBox(6);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        right.AddChild(body);
        switch (_driverTab)
        {
            case 0: SkillsTab(body, d); break;
            case 1: SeasonTab(body, d); break;
            case 2: ContractTab(body, d, mine); break;
            default: CarTab(body, mine, _driverSeat); break;
        }
        return stage;
    }

    /// <summary>Photo over the team colour, then name, overall, details, form and value, and the switch.</summary>
    private Control DriverCard(LeagueDriverResponse d, Team team, List<LeagueDriverResponse> drivers, Color color)
    {
        var card = new PanelContainer { CustomMinimumSize = new Vector2(470, 0) };
        var cbox = Ui.Box(new Color(0.09f, 0.1f, 0.13f, 0.97f), 12, 0, 0, new Color(color, 0.8f), 2);
        card.AddThemeStyleboxOverride("panel", cbox);
        var v = Ui.VBox(0, card);

        var photoBox = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 150), ClipContents = true };
        v.AddChild(photoBox);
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
            // Head and shoulders: the top of the photo, covering the box.
            var img = new TextureRect { Texture = photo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
            img.SetAnchorsPreset(LayoutPreset.FullRect);
            img.OffsetTop = 6;
            photoBox.AddChild(img);
        }
        else
        {
            var initials = Ui.Label(Ui.Initials($"{d.Identity.FirstName} {d.Identity.LastName}"), 90, new Color(1, 1, 1, 0.5f), Ui.Black, HorizontalAlignment.Center);
            initials.SetAnchorsPreset(LayoutPreset.FullRect);
            initials.VerticalAlignment = VerticalAlignment.Center;
            photoBox.AddChild(initials);
        }

        var info = Ui.Card(new Color(0, 0, 0, 0.3f), new Color(0, 0, 0, 0), 16, 10);
        v.AddChild(info);
        var iv = Ui.VBox(6, info);
        var nameRow = Ui.HBox(10, iv);
        var nameCol = Ui.Expand(Ui.VBox(0));
        nameRow.AddChild(nameCol);
        nameCol.AddChild(Ui.Label(d.Identity.FirstName, 20, Ui.TextSecondary));
        var last = Ui.Label(d.Identity.LastName.ToUpperInvariant(), 36, Ui.Text, Ui.Black);
        last.ClipText = true;
        nameCol.AddChild(last);
        var ovr = Ui.VBox(0, nameRow);
        // The media he races with: bonus and form included (his base under it when they move it).
        int race = LocalGameApi.RaceOverall(d);
        ovr.AddChild(Ui.Label(race.ToString(), 52, Ui.Tone((race - 60) * 3), Ui.Black, HorizontalAlignment.Right));
        ovr.AddChild(Ui.Label(race != d.Overall ? $"MEDIA · BASE {d.Overall}" : "MEDIA", 16, race > d.Overall ? Ui.Warning : race < d.Overall ? Ui.Danger : Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        iv.AddChild(Ui.Label($"{d.Identity.Country.Code} · {DateTime.UtcNow.Year - int.Parse(d.Identity.DateOfBirth[..4])} años", 19, Ui.TextSecondary));
        var chips = Ui.HBox(6, iv);
        int form = d.Form.Values.Sum();
        chips.AddChild(Tag(form > 0 ? $"FORMA ▲ +{form}" : form < 0 ? $"FORMA ▼ −{-form}" : "FORMA —", form > 0 ? Ui.Success : form < 0 ? Ui.Danger : Ui.TextSecondary));
        chips.AddChild(Tag($"VALOR {Ui.Money(d.MarketValue)}", Ui.TextSecondary));
        if (d.SeasonBonus > 0) chips.AddChild(Tag($"BONUS +{d.SeasonBonus}", Ui.Warning));

        // The switch between the two drivers.
        var sw = new GridContainer { Columns = Math.Max(1, drivers.Count) };
        sw.AddThemeConstantOverride("h_separation", 6);
        var swBox = Ui.Card(new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 8, 8);
        swBox.AddChild(sw);
        v.AddChild(swBox);
        for (int i = 0; i < drivers.Count; i++)
        {
            int seat = i + 1;
            var x = drivers[i];
            var b = Ui.Button($"{x.Identity.LastName.ToUpperInvariant()} {LocalGameApi.RaceOverall(x)}", () => { _driverSeat = seat; Build(); }, seat == _driverSeat ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 50);
            b.AddThemeFontSizeOverride("font_size", 20);
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.ClipText = true;
            sw.AddChild(b);
        }
        return card;
    }

    private static Control Tag(string text, Color color)
    {
        var c = Ui.Card(new Color(color, 0.14f), null, 8, 2);
        c.AddChild(Ui.Label(text, 17, color, Ui.Bold));
        return c;
    }

    /// <summary>Experience in one line: the bar to the next point, the XP and the points to spend.</summary>
    private Control XpStrip(LeagueDriverResponse d)
    {
        var c = Ui.Card(Ui.Surface, Ui.Border, 14, 4);
        c.CustomMinimumSize = new Vector2(0, 56);
        var h = Ui.HBox(10, c);
        h.AddChild(Ui.Label("XP", 16, Ui.TextMuted, Ui.Bold));
        var meter = Ui.Meter(d.Xp / (double)DriverProgression.XpPerPoint, Ui.Secondary, 140, 10);
        meter.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(meter);
        h.AddChild(Ui.Label($"{d.Xp}/{DriverProgression.XpPerPoint}", 18, Ui.Text, Ui.Bold));
        h.AddChild(Ui.Label($"{d.ImprovementPoints} PUNTO{(d.ImprovementPoints == 1 ? "" : "S")}", 18, d.ImprovementPoints > 0 ? Ui.Success : Ui.Warning, Ui.Black));
        foreach (var l in h.GetChildren().OfType<Label>()) l.VerticalAlignment = VerticalAlignment.Center;
        return c;
    }

    /// <summary>
    /// Habilidades: the seven stats as rows: the bar (where he is), the form on top
    /// of it (from the team messages), the value he races with, and + to spend an improvement point.
    /// </summary>
    private void SkillsTab(VBoxContainer v, LeagueDriverResponse d)
    {
        var mine = MyTeam;
        bool own = mine != null && mine.DriverIds.Contains(d.DriverId);
        var head = Ui.HBox(12, v);
        head.AddChild(ColumnHead("HABILIDAD", 170));
        head.AddChild(Ui.Expand(Ui.Label(d.SeasonBonus > 0 ? $"NIVEL  ·  media {LocalGameApi.RaceOverall(d)} (base {d.Overall})  ·  +{d.SeasonBonus} toda la temporada ({d.SeasonBonusReason})" : LocalGameApi.RaceOverall(d) != d.Overall ? $"NIVEL  ·  media {LocalGameApi.RaceOverall(d)} con la forma (base {d.Overall})" : $"NIVEL  ·  media {d.Overall}", 15, d.SeasonBonus > 0 ? Ui.Warning : Ui.TextMuted, Ui.Bold)));
        head.AddChild(ColumnHead("FORMA", 76, HorizontalAlignment.Center));
        head.AddChild(ColumnHead("VALOR", 56, HorizontalAlignment.Right));
        if (own) head.AddChild(ColumnHead("", 58));
        foreach (var key in LocalGameApi.DriverStatKeys)
        {
            int now = d.Stats.GetValueOrDefault(key);
            int potential = Math.Max(now, d.PotentialStats.GetValueOrDefault(key, now));
            int form = d.Form.GetValueOrDefault(key);
            var rowCard = Ui.Card(new Color(1, 1, 1, 0.05f), null, 14, 0);
            rowCard.SizeFlagsVertical = SizeFlags.ExpandFill;
            rowCard.CustomMinimumSize = new Vector2(0, 42);
            v.AddChild(rowCard);
            var h = Ui.HBox(12, rowCard);
            var l = Ui.Label(StatLabels[key], 22, Ui.Text, Ui.Bold);
            l.CustomMinimumSize = new Vector2(170, 0);
            l.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(l);
            // The potential stays hidden (no spoilers): the bar shows only where he is.
            h.AddChild(new StatBar { Value = now, Potential = now, FillColor = Ui.Tone((now - 60) * 3), SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            var f = Ui.Label(form > 0 ? $"▲ +{form}" : form < 0 ? $"▼ −{-form}" : "—", 20, form > 0 ? Ui.Success : form < 0 ? Ui.Danger : Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center);
            f.CustomMinimumSize = new Vector2(76, 0);
            f.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(f);
            // What he races with: the stat, his form and the season bonus.
            var n = Ui.Label(Math.Clamp(now + form + d.SeasonBonus, 0, 100).ToString(), 28, d.SeasonBonus > 0 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Right);
            n.CustomMinimumSize = new Vector2(56, 0);
            n.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(n);
            if (!own) continue;
            bool can = d.ImprovementPoints > 0 && now < potential;
            string stat = key;
            // At his ceiling the + just stays off, without saying where the ceiling is.
            var plus = Ui.Button("+", () => TrainStat(d, stat), can ? Ui.Variant.Primary : Ui.Variant.Ghost, 58, 38);
            plus.Disabled = !can;
            plus.AddThemeFontSizeOverride("font_size", 22);
            plus.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(plus);
        }
    }

    private static Label ColumnHead(string text, float width, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var l = Ui.Label(text, 15, Ui.TextMuted, Ui.Bold, align);
        l.CustomMinimumSize = new Vector2(width, 0);
        return l;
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
        long salary = d.Salary;
        int races = Math.Max(1, _league!.Calendar.Count);
        var signing = _auctions.FirstOrDefault(a => a.DriverId == d.DriverId)?.Winner;
        var tiles = Ui.HBox(12, v);
        tiles.AddChild(StatTile("Salario por temporada", Ui.Money(salary)));
        tiles.AddChild(StatTile("Por carrera", Ui.Money(salary / races)));
        tiles.AddChild(StatTile("Valor de mercado", Ui.Money(d.MarketValue)));
        ContractRow(v, "Fichaje", signing == null ? "—" : signing.Amount > 0 ? $"{Ui.Money(signing.Amount)} en la subasta" : "Asiento libre asignado", Ui.Text);
        ContractRow(v, "Duración", d.Leaving ? $"Rescindió: se va al final de la T{_league!.SeasonNumber}" : d.ContractUntil > 0 ? $"Hasta el final de la T{d.ContractUntil}" : "—",
            d.Leaving || d.ContractUntil <= _league.SeasonNumber ? Ui.Warning : Ui.Text);
        ContractRow(v, "Papel", d.Role == 1 ? "Piloto nº 1" : "Piloto nº 2", Ui.Text);
        var engineer = _staff.FirstOrDefault(s => s.LeagueTeamId == mine.Id && s.Role == StaffRole.RaceEngineer && s.Assignment?.Kind == "driver" && s.Assignment.DriverSlot == _driverSeat);
        if (engineer != null)
            ContractRow(v, "Ingeniero de pista", $"{StaffName(engineer)} · {Overall(engineer)}", Ui.Tone(Overall(engineer)));
        else
        {
            ContractRow(v, "Ingeniero de pista", "Sin asignar", Ui.Warning);
            v.AddChild(Ui.Button("FICHAR INGENIERO DE PISTA  ›", () => { _marketFilter = StaffRole.RaceEngineer; Go(Page.Market); }, Ui.Variant.Secondary, 0, 64));
        }
        v.AddChild(Ui.Paragraph("El salario sale de la nómina de pilotos, repartido entre las carreras. Los contratos se renuevan en la ventana de contratos, al acabar la temporada.", 18, Ui.TextMuted));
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
/// <summary>A stat (50..100 across): the current value filled, the potential as an outline behind it.</summary>
public partial class StatBar : Control
{
    public int Value;
    public int Potential;
    public Color FillColor = new("#30D158");

    public override void _Draw()
    {
        var size = Size;
        float r = size.Y / 2;
        var track = new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.11f) };
        track.SetCornerRadiusAll((int)r);
        DrawStyleBox(track, new Rect2(Vector2.Zero, size));
        // 50..100 across the bar, as the other stat bars (every grid driver is above 50).
        float pw = size.X * Mathf.Clamp((Potential - 50) / 50f, 0, 1), vw = size.X * Mathf.Clamp((Value - 50) / 50f, 0, 1);
        var pot = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0), BorderColor = FillColor };
        pot.SetBorderWidthAll(1);
        pot.SetCornerRadiusAll((int)r);
        DrawStyleBox(pot, new Rect2(Vector2.Zero, new Vector2(Mathf.Max(pw, size.Y), size.Y)));
        var fill = new StyleBoxFlat { BgColor = FillColor };
        fill.SetCornerRadiusAll((int)r);
        DrawStyleBox(fill, new Rect2(Vector2.Zero, new Vector2(Mathf.Max(vw, size.Y), size.Y)));
    }
}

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
