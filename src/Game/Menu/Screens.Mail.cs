using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// An open message of the inbox, laid out as what it is about: a banner in its colour with a picture (the driver,
/// the part, the building in 3D, the sponsor's logo, the circuit) and, under it, its news as cards instead of a
/// paragraph: the drivers who retire or arrive, how both cars finished, what a part gives, a facility's new level…
/// Everything comes from the message and from what the league screen already has, so messages of leagues under way
/// look the same.
/// </summary>
public partial class LeagueScreen
{
    private enum Mail { Part, Works, Sponsor, Report, Drivers, Contracts, Academy, Test, Board, Money, Rules, Driver, Garage }

    private static Mail MailOf(TeamMessageResponse m) => m switch
    {
        _ when PartOf(m) != null => Mail.Part,
        { Link: "facilities" } => Mail.Works,
        { Sender: "sponsor" } => Mail.Sponsor,
        { Link: "report" } => Mail.Report,
        { Link: "academy" } => Mail.Academy,
        { Link: "preseason" } => Mail.Test,
        { Sender: "board" } or { Link: "board" } => Mail.Board,
        { Link: "finances" } => Mail.Money,
        { Link: "rules" } => Mail.Rules,
        { Sender: "driver" or "teammate" } => Mail.Driver,
        { Link: "contracts" } when m.Subject.Contains("contrato") => Mail.Contracts,
        { Link: "contracts" or "drivers" } => Mail.Drivers,
        { Sender: "hq" } => Mail.Drivers,
        _ => Mail.Garage,
    };

    /// <summary>The part a message is about, if it is about one.</summary>
    private static CarPartType? PartOf(TeamMessageResponse m) =>
        m.PartReveal != null && Enum.TryParse<CarPartType>(m.PartReveal.Type, out var t) ? t
        : m.Subject.StartsWith("Pieza lista") || m.Sender == "chief" && !m.Notice
            ? CarDevelopment.Parts.Cast<CarPartType?>().FirstOrDefault(p => m.Subject.Contains(CarDevelopment.Name(p!.Value), StringComparison.OrdinalIgnoreCase)) : null;

    private static Facility? FacilityOf(TeamMessageResponse m) =>
        m.Link == "facilities" ? Enum.GetValues<Facility>().Cast<Facility?>().FirstOrDefault(f => m.Subject.Contains(Eras.Name(f!.Value))) : null;

    /// <summary>The brand behind a sponsor's message, or null (some promotional events have no brand).</summary>
    private static string? BrandOf(TeamMessageResponse m) =>
        m.Sender == "sponsor" ? Sponsors.Brands.FirstOrDefault(b => b.Name == m.SenderName)?.Id : null;

    private static (string Name, string Icon) MailKind(Mail kind) => kind switch
    {
        Mail.Part => ("Fábrica", "car"),
        Mail.Works => ("Sede", "factory"),
        Mail.Sponsor => ("Patrocinio", "market"),
        Mail.Report => ("Informe de carrera", "grid"),
        Mail.Drivers => ("Mercado de pilotos", "users"),
        Mail.Contracts => ("Contratos", "users"),
        Mail.Academy => ("Academia", "users"),
        Mail.Test => ("Pretemporada", "car"),
        Mail.Board => ("Junta directiva", "trophy"),
        Mail.Money => ("Finanzas", "market"),
        Mail.Rules => ("Reglamento", "trophy"),
        Mail.Driver => ("Piloto", "users"),
        _ => ("Box", "car"),
    };

    private Color TeamInk => new(Team(MyTeam?.TeamId)?.Branding.PrimaryColor ?? "#E10600");

    private Color MailTint(TeamMessageResponse m, Mail kind) => kind switch
    {
        Mail.Driver => TeamInk,
        Mail.Part or Mail.Garage or Mail.Test => Ui.Warning,
        Mail.Sponsor or Mail.Money => Ui.Success,
        Mail.Board => new Color("#C9A24B"),
        _ => Ui.Secondary,
    };

    // ---------- The sender's picture ----------

    /// <summary>What stands for a sender in lists: the part, the brand's logo, or its department's icon on its colour.</summary>
    private Control MailBadge(TeamMessageResponse m, float size)
    {
        var kind = MailOf(m);
        var tint = MailTint(m, kind);
        var box = new PanelContainer { CustomMinimumSize = new Vector2(size, size), SizeFlagsVertical = SizeFlags.ShrinkCenter, SizeFlagsHorizontal = SizeFlags.ShrinkCenter, ClipContents = true };
        string? brand = BrandOf(m);
        box.AddThemeStyleboxOverride("panel", Ui.Box(brand != null ? new Color("#10151d") : Ui.Panel.Blend(new Color(tint, 0.3f)), 10, size * 0.1f, size * 0.1f, new Color(tint, 0.8f)));
        if (kind == Mail.Report && TrackOf(m) is { } circuit) { box.AddChild(new TrackOutline(circuit) { Thickness = 3 }); return box; }
        string path = PartOf(m) is { } part ? $"res://assets/ui/parts/{part}.png" : brand != null ? $"res://assets/decals/sponsor_{brand}.png" : $"res://assets/ui/icons/{MailKind(kind).Icon}.png";
        if (ResourceLoader.Exists(path)) box.AddChild(Picture(path));
        return box;
    }

    private static TextureRect Picture(string path) => new()
    {
        Texture = GD.Load<Texture2D>(path), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        TextureFilter = TextureFilterEnum.LinearWithMipmaps, MouseFilter = MouseFilterEnum.Ignore,
    };

    // ---------- The open message ----------

    private Control MailView(TeamMessageResponse m)
    {
        var kind = MailOf(m);
        var tint = MailTint(m, kind);
        var column = Ui.VBox(16);
        column.AddChild(MailBanner(m, kind, tint));
        MailBody(column, m, kind, tint);

        if (m.Raise is { } raise) RaiseBlock(column, m, raise);
        else if (m.Notice)
        {
            if (LinkOf(m) is not { } link) return column;
            var go = Ui.HBox(0, column);
            go.AddChild(Ui.Button(link.Label + "  ›", () => Go(link.Page), Ui.Variant.Primary, 380, 68));
        }
        else if (m.AnsweredOptionId == null) MailOptions(column, m);
        else MailDecided(column, m);
        return column;
    }

    /// <summary>The banner: its colour in stripes, what it is about in big type, and its picture on the right.</summary>
    private Control MailBanner(TeamMessageResponse m, Mail kind, Color tint)
    {
        var frame = new PanelContainer { CustomMinimumSize = new Vector2(0, 224), ClipChildren = CanvasItem.ClipChildrenMode.AndDraw, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        frame.AddThemeStyleboxOverride("panel", Ui.Box(new Color("#0d131b"), 14, 0, 0));
        frame.AddChild(new MailStripes { Tint = tint, MouseFilter = MouseFilterEnum.Ignore });
        var stage = new Control { MouseFilter = MouseFilterEnum.Ignore };
        frame.AddChild(stage);
        if (MailArt(m, kind, tint) is { } art)
        {
            art.AnchorLeft = 0.6f; art.AnchorRight = 1; art.AnchorTop = 0; art.AnchorBottom = 1;
            art.OffsetLeft = art.OffsetTop = art.OffsetRight = art.OffsetBottom = 0;
            stage.AddChild(art);
        }

        var text = Ui.VBox(10);
        text.AnchorRight = 0.62f; text.AnchorBottom = 1;
        text.OffsetLeft = 30; text.OffsetTop = 20; text.OffsetBottom = -20;
        text.Alignment = BoxContainer.AlignmentMode.Center;
        stage.AddChild(text);
        var tags = Ui.HBox(12, text);
        var chip = Ui.Card(tint.Darkened(tint.Luminance > 0.5f ? 0.05f : 0), null, 14, 4);
        chip.AddChild(Ui.Label(MailKind(kind).Name.ToUpperInvariant(), 16, CarLivery.Ink(tint), Ui.Black));
        tags.AddChild(chip);
        if (MailDate(m) is { Length: > 0 } date) tags.AddChild(Ui.Label(date, 17, Ui.TextSecondary, Ui.Bold));
        if (m.AnsweredOptionId == null && m.ExpiresInSeconds > 0)
            tags.AddChild(Pill($"{(m.Kind == "pre" ? "DECIDE ANTES DEL GP" : "DECIDE EN")} · {Left(m.ExpiresInSeconds)}", Ui.Warning));

        var subject = Ui.Label(m.Subject, m.Subject.Length > 44 ? 32 : 40, Ui.Text, Ui.Black);
        subject.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        subject.CustomMinimumSize = new Vector2(200, 0);
        text.AddChild(subject);
        var from = Ui.HBox(12, text);
        from.AddChild(SenderPicture(m, 46));
        string role = SenderRole(m);
        from.AddChild(Ui.Label(role.Length > 0 && role != MailKind(kind).Name ? $"{m.SenderName} · {role}" : m.SenderName, 19, Ui.TextSecondary, Ui.Bold));
        return frame;
    }

    /// <summary>The day it came, as the league's calendar has it.</summary>
    private string MailDate(TeamMessageResponse m)
    {
        if (_league is not { } league || m.Day < league.SeasonStartDay) return "";
        var d = LeagueSchedule.GameDate(league.SeasonNumber, league.SeasonStartDay, m.Day);
        return $"{d.Day} {Months[d.Month - 1]}";
    }

    private Control? MailArt(TeamMessageResponse m, Mail kind, Color tint)
    {
        var team = Teams.All.FirstOrDefault(t => t.Id == MyTeam?.TeamId);
        Control Padded(Control c, int x, int y)
        {
            var pad = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
            foreach (var (side, v) in new[] { ("left", x), ("right", x), ("top", y), ("bottom", y) }) pad.AddThemeConstantOverride("margin_" + side, v);
            pad.AddChild(c);
            return pad;
        }
        if (PartOf(m) is { } part) return Padded(Picture($"res://assets/ui/parts/{part}.png"), 20, 6);
        Control Building(Facility f, int level)
        {
            // The view of the base melts into the banner instead of ending at an edge.
            var box = new Control { MouseFilter = MouseFilterEnum.Ignore };
            var view = new HqPlotView(f, level, team, TeamInk);
            view.SetAnchorsPreset(LayoutPreset.FullRect);
            box.AddChild(view);
            var melt = new SideFade { Tint = MailStripes.At(tint, 0.6f), MouseFilter = MouseFilterEnum.Ignore };
            melt.SetAnchorsPreset(LayoutPreset.FullRect);
            box.AddChild(melt);
            return box;
        }
        if (FacilityOf(m) is { } facility) return Building(facility, LevelIn(m, facility));
        if (kind == Mail.Academy) return Building(Facility.YouthAcademy, _dev?.Facilities.GetValueOrDefault(nameof(Facility.YouthAcademy), 1) ?? 1);
        if (BrandOf(m) is { } brand && ResourceLoader.Exists($"res://assets/decals/sponsor_{brand}.png")) return Padded(Picture($"res://assets/decals/sponsor_{brand}.png"), 70, 60);
        if (kind == Mail.Driver && _drivers.FirstOrDefault(d => d.DriverId == (m.Sender == "teammate" ? m.TeammateId : m.DriverId) || FullName(d) == m.SenderName) is { } who
            && (DriverArt.Portrait(who.DriverId, MyTeam?.TeamId ?? "", FullName(who)) ?? DriverArt.Portrait("", MyTeam?.TeamId ?? "", "")) is { } photo)
            return new BustView(photo);
        if (kind is Mail.Report or Mail.Test && TrackOf(m) is { } track) return Padded(new TrackOutline(track), 60, 12);
        if (kind is Mail.Drivers or Mail.Contracts or Mail.Rules) return Padded(new TextureRect
        {
            Texture = GD.Load<Texture2D>($"res://assets/ui/icons/{MailKind(kind).Icon}.png"), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Modulate = new Color(tint, 0.5f), TextureFilter = TextureFilterEnum.LinearWithMipmaps, MouseFilter = MouseFilterEnum.Ignore,
        }, 20, 34);
        return team == null ? null : Padded(CarLivery.Picture(CarLivery.For(team)), 24, 30);
    }

    private TrackDefinition? TrackOf(TeamMessageResponse m)
    {
        string? id = m.TrackId.Length > 0 ? m.TrackId : MailOf(m) == Mail.Test ? "bahrain-circuit" : MailRace(m)?.TrackId;
        return id != null && TrackLibrary.All.TryGetValue(id, out var t) ? t : null;
    }

    /// <summary>The race of this season a message came after, if it did.</summary>
    private RaceReportResponse? MailRace(TeamMessageResponse m) =>
        m.Kind != "pre" && _league is { } l && m.Day >= l.SeasonStartDay ? _season?.Races.FirstOrDefault(r => r.Round == m.Round) : null;

    private static int LevelIn(TeamMessageResponse m, Facility f) =>
        Regex.Match(m.Body, @"nivel (\d)") is { Success: true } level ? int.Parse(level.Groups[1].Value) : 3;

    // ---------- What it says ----------

    private void MailBody(VBoxContainer v, TeamMessageResponse m, Mail kind, Color tint)
    {
        switch (kind)
        {
            case Mail.Part when m.PartReveal is { } p: PartNews(v, p); return;
            case Mail.Works when FacilityOf(m) is { } f && m.Subject.StartsWith("Obras terminadas"): WorksNews(v, m, f); return;
            case Mail.Sponsor when m.Notice: MailText(v, m.Body, tint); SponsorNews(v, m); return;
            case Mail.Report when MailRace(m) is { } race: RaceNews(v, race, true); return;
            case Mail.Drivers or Mail.Academy or Mail.Contracts: DriversNews(v, m, kind, tint); return;
            case Mail.Test: MailText(v, m.Body, tint); TestNews(v, m); return;
            case Mail.Driver when m.Notice: MailText(v, m.Body, tint); DriverFacts(v, m); return;
            case Mail.Board when Regex.Match(m.Body, @"Terminamos (\d+)\.º.* era ([^:.]+)(?:: la junta (paga|retira) (.+?)\.$)?") is { Success: true } said:
                Tiles(v, ("Terminamos", said.Groups[1].Value + ".º", Ui.Text), ("El objetivo", Cap(said.Groups[2].Value), Ui.TextSecondary),
                    (said.Groups[3].Value == "retira" ? "La junta retira" : "La junta paga", said.Groups[4].Success ? said.Groups[4].Value : "0 $", said.Groups[3].Value == "retira" ? Ui.Danger : Ui.Success));
                return;
        }
        MailText(v, m.Body, tint);
        // What a decision is about: the Grand Prix coming, or how the last one went.
        if (m.Notice || m.Raise != null) return;
        if (m.Kind == "pre" && TrackOf(m) is { } next) v.AddChild(GpStrip(next, m.TrackId));
        else if (MailRace(m) is { } raced) RaceNews(v, raced, false);
    }

    /// <summary>Somebody's words as a quote, everything else as a paragraph; both on their own card.</summary>
    private static void MailText(VBoxContainer v, string text, Color tint)
    {
        bool said = text.StartsWith('«');
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var box = Ui.Box(Ui.Panel, 10, 26, 18, null);
        box.BorderColor = said ? tint : Ui.Border;
        box.BorderWidthLeft = said ? 8 : 0;
        card.AddThemeStyleboxOverride("panel", box);
        card.AddChild(Ui.Paragraph(text, said ? 25 : 21, said ? Ui.Text : Ui.TextSecondary));
        v.AddChild(card);
    }

    private static HBoxContainer Tiles(VBoxContainer v, params (string Label, string Value, Color Tone)[] tiles) => Tiles(v, 36, tiles);

    private static HBoxContainer Tiles(VBoxContainer v, int size, params (string Label, string Value, Color Tone)[] tiles)
    {
        var row = Ui.HBox(12, v);
        foreach (var (label, value, tone) in tiles)
        {
            var c = Ui.Card(Ui.Panel, Ui.Border, 22, 14);
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var cv = Ui.VBox(4, c);
            cv.AddChild(Ui.Label(value, size, tone, Ui.Black));
            cv.AddChild(Ui.Label(label, 17, Ui.TextMuted, Ui.Bold));
            row.AddChild(c);
        }
        return row;
    }

    /// <summary>A new part: its gain, the units and where it landed in what was forecast.</summary>
    private static void PartNews(VBoxContainer v, PartRevealResponse p)
    {
        var verdict = p.Gain > p.MaxGain || p.Correlation.StartsWith("por encima") || p.Correlation.Contains("más alto") ? Ui.Success
            : p.Correlation.StartsWith("por debajo") || p.Correlation.Contains("más bajo") ? Ui.Danger : Ui.Secondary;
        Tiles(v, ("Sobre tu mejor pieza", $"+{p.Gain}", Ui.Success), (p.Units == 1 ? "Unidad lista" : "Unidades listas", p.Units.ToString(), Ui.Text), ("Lo previsto", $"+{p.MinGain} a +{p.MaxGain}", Ui.TextSecondary));
        var card = Ui.Card(Ui.Panel.Blend(new Color(verdict, 0.1f)), new Color(verdict, 0.6f), 22, 14);
        v.AddChild(card);
        var cv = Ui.VBox(10, card);
        var h = Ui.HBox(12, cv);
        h.AddChild(Ui.Expand(Ui.Label((p.Aero ? "Del túnel a la pista: " : "Ha salido ") + p.Correlation, 22, Ui.Text, Ui.Black)));
        if (p.Aero) h.AddChild(Ui.Label(p.TunnelHours > 0 ? $"{p.TunnelHours} h de túnel" : "Sin horas de túnel", 17, Ui.TextSecondary, Ui.Bold));
        cv.AddChild(new ForecastBar { From = p.MinGain, To = p.MaxGain, Value = p.Gain, Tone = verdict, CustomMinimumSize = new Vector2(0, 44) });
    }

    /// <summary>A facility's new level: what it gives now and what the next one would.</summary>
    private void WorksNews(VBoxContainer v, TeamMessageResponse m, Facility f)
    {
        int level = LevelIn(m, f);
        var card = Ui.Card(Ui.Panel, Ui.Border, 26, 18);
        v.AddChild(card);
        var cv = Ui.VBox(10, card);
        var h = Ui.HBox(14, cv);
        h.AddChild(Ui.Label($"Nivel {level}", 32, Ui.Text, Ui.Black));
        h.AddChild(new StarsView { Rating = level, CustomMinimumSize = new Vector2(170, 30), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore });
        cv.AddChild(Ui.Paragraph($"Desde hoy: {Eras.Effect(f, level, CurrentEra)}.", 23, Ui.Success));
        if (level < Eras.MaxLevel) cv.AddChild(Ui.Paragraph($"En el nivel {level + 1}: {Eras.Effect(f, level + 1, CurrentEra)}.", 19, Ui.TextSecondary));
        cv.AddChild(Ui.Paragraph(m.Body.Contains("especialidad") ? "La sede queda libre para otra obra, y ya puedes elegir su especialidad." : "La sede queda libre para empezar otra obra.", 19, m.Body.Contains("especialidad") ? Ui.Warning : Ui.TextMuted));
    }

    /// <summary>Under a driver's news: who he is now for the team.</summary>
    private void DriverFacts(VBoxContainer v, TeamMessageResponse m)
    {
        if (_drivers.FirstOrDefault(x => FullName(x) == m.SenderName) is not { } d) return;
        bool mine = MyTeam?.DriverIds.Contains(d.DriverId) == true;
        int overall = LocalGameApi.RaceOverall(d);
        Tiles(v, ("Media", overall.ToString(), Ui.Tone((overall - 60) * 3)), ("Años", AgeOf(d).ToString(), Ui.Text),
            mine ? ("Contrato", $"Hasta la T{d.ContractUntil}", d.ContractUntil <= _league?.SeasonNumber ? Ui.Warning : Ui.Text) : ("Equipo", Team(_leagueTeams.FirstOrDefault(t => t.DriverIds.Contains(d.DriverId))?.TeamId)?.Name ?? "Libre", Ui.Text),
            ("Salario por temporada", Ui.Money(mine ? d.Salary : LocalGameApi.DriverSalary(d)), Ui.TextSecondary));
    }

    /// <summary>A contract over: what it left, from the message's own figures.</summary>
    private static void SponsorNews(VBoxContainer v, TeamMessageResponse m)
    {
        var races = Regex.Match(m.Body, @"Tras (\d+) carrera");
        var paid = Regex.Match(m.Body, @"dejado (.+?) en total");
        if (!races.Success || !paid.Success) return;
        var won = Regex.Match(m.Body, @"con (\d+) bonus");
        Tiles(v, ("Te ha dejado", paid.Groups[1].Value, Ui.Success), ("Carreras juntos", races.Groups[1].Value, Ui.Text),
            ("Bonus conseguidos", won.Success ? won.Groups[1].Value : m.Body.Contains("un bonus") ? "1" : "0", Ui.Warning));
    }

    /// <summary>How both cars finished; and, for the engineers' report, the podium.</summary>
    private void RaceNews(VBoxContainer v, RaceReportResponse race, bool podium)
    {
        var ours = race.Classification.Where(c => c.TeamId == MyTeam?.TeamId).OrderBy(c => c.Position).ToList();
        if (ours.Count == 0) return;
        if (!podium) v.AddChild(Ui.Caption($"Así acabó el {LeagueCalendar.Get(race.TrackId).Name}", 16));
        var row = Ui.HBox(12, v);
        foreach (var e in ours)
        {
            var tone = e.Retired ? Ui.Danger : e.Points > 0 ? Ui.Success : Ui.TextSecondary;
            var card = Ui.Card(Ui.Panel.Blend(new Color(tone, 0.08f)), new Color(tone, 0.5f), 18, 12);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(card);
            var h = Ui.HBox(16, card);
            if (LeagueDriverOf(e.DriverId) is { } d) h.AddChild(DriverPhoto(d, MyTeam?.TeamId, podium ? 112 : 78));
            var t = Ui.Expand(Ui.VBox(5, h));
            t.Alignment = BoxContainer.AlignmentMode.Center;
            t.AddChild(Fitted(Ui.Label(FullDriverName(e.DriverId), 22, Ui.Text, Ui.Black)));
            int gained = e.Grid - e.Position;
            t.AddChild(Fitted(Ui.Label(e.Retired ? (e.FailedPart != null && Enum.TryParse<CarPartType>(e.FailedPart, out var broke) ? $"Avería: {CarDevelopment.Name(broke).ToLowerInvariant()}" : "No acabó la carrera")
                : e.Grid <= 0 ? "" : gained == 0 ? $"Salía {e.Grid}.º y ahí acabó" : $"Salía {e.Grid}.º · {(gained > 0 ? "▲" : "▼")} {Math.Abs(gained)}", 18, e.Retired ? Ui.Danger : gained > 0 ? Ui.Success : gained < 0 ? Ui.Warning : Ui.TextSecondary, Ui.Bold)));
            if (podium && e.BestLapMs > 0) t.AddChild(Ui.Label($"Mejor vuelta {LocalGameApi.LapText(e.BestLapMs)}", 17, Ui.TextMuted));
            var r = Ui.VBox(0, h);
            r.Alignment = BoxContainer.AlignmentMode.Center;
            r.AddChild(Ui.Label(e.Retired ? "KO" : $"{e.Position}.º", podium ? 56 : 40, tone, Ui.Black, HorizontalAlignment.Right));
            if (e.Points > 0) r.AddChild(Ui.Label($"+{e.Points} pts", 18, Ui.Success, Ui.Bold, HorizontalAlignment.Right));
        }
        if (!podium) return;
        var top = Ui.Card(Ui.Panel, Ui.Border, 22, 14);
        v.AddChild(top);
        var th = Ui.HBox(26, top);
        th.AddChild(Ui.Label("PODIO", 17, Ui.TextMuted, Ui.Black));
        foreach (var e in race.Classification.Where(c => !c.Retired).OrderBy(c => c.Position).Take(3))
        {
            var ph = Ui.Expand(Ui.HBox(10, th));
            ph.AddChild(Ui.Label(e.Position.ToString(), 28, e.Position == 1 ? Ui.Warning : Ui.Text, Ui.Black));
            ph.AddChild(new ColorRect { Color = new Color(Team(e.TeamId)?.Branding.PrimaryColor ?? "#888888"), CustomMinimumSize = new Vector2(6, 30), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            ph.AddChild(Fitted(Ui.Label(FullDriverName(e.DriverId), 19, Ui.Text, Ui.Bold)));
        }
        v.AddChild(Ui.Paragraph("En el informe tienes el ritmo, los errores y dónde está el coche frente a la parrilla.", 19, Ui.TextSecondary));
    }

    /// <summary>The Grand Prix a decision is about: its drawing, name and when it is.</summary>
    private Control GpStrip(TrackDefinition track, string trackId)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 22, 10);
        var h = Ui.HBox(20, card);
        h.AddChild(new TrackOutline(track) { CustomMinimumSize = new Vector2(130, 84) });
        var t = Ui.Expand(Ui.VBox(4, h));
        t.Alignment = BoxContainer.AlignmentMode.Center;
        t.AddChild(Ui.Label(LeagueCalendar.Get(trackId).Name, 23, Ui.Text, Ui.Black));
        t.AddChild(Ui.Label($"{track.RaceLaps} vueltas · {LeagueRaceSetup.RaceKm(trackId):0} km", 18, Ui.TextSecondary));
        if (NextRound?.TrackId == trackId && _timeline?.NextGpInDays is { } days)
            h.AddChild(Pill(days <= 0 ? "HOY" : days == 1 ? "MAÑANA" : $"EN {days} DÍAS", Ui.Primary));
        return card;
    }

    /// <summary>The people a message names, each on a card: who retires, who arrives, whose contract is ending.</summary>
    private void DriversNews(VBoxContainer v, TeamMessageResponse m, Mail kind, Color tint)
    {
        string all = m.Subject + " " + m.Body;
        var named = _drivers.Where(d => all.Contains(FullName(d))).OrderBy(d => m.Body.IndexOf(FullName(d), StringComparison.Ordinal) is var at && at < 0 ? 0 : at).ToList();
        // The window's opening names those whose contract ends: show both of yours, with theirs.
        if (named.Count == 0 && kind == Mail.Contracts && MyTeam is { } mine) named = mine.DriverIds.Select(LeagueDriverOf).OfType<LeagueDriverResponse>().ToList();

        // "…: A (41, Alpine), B (34)." is a list of names: the cards say it better, if they are all there.
        int colon = m.Body.IndexOf(": ", StringComparison.Ordinal);
        bool list = colon > 0 && m.Body.IndexOf('(') > colon && kind == Mail.Drivers;
        bool complete = list && named.Count >= m.Body[colon..].Split("), ").Length && !m.Body.Contains(" y más");
        MailText(v, complete ? m.Body[..colon] + "." : m.Body, tint);
        if (named.Count == 0) return;

        var grid = new HFlowContainer();
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        v.AddChild(grid);
        foreach (var d in named.Take(8)) grid.AddChild(DriverNewsCard(m, d));
    }

    private Control DriverNewsCard(TeamMessageResponse m, LeagueDriverResponse d)
    {
        var lt = _leagueTeams.FirstOrDefault(t => t.DriverIds.Contains(d.DriverId));
        var team = Team(lt?.TeamId);
        var color = team != null ? new Color(team.Branding.PrimaryColor) : Ui.SurfaceLight;
        var card = new PanelContainer { CustomMinimumSize = new Vector2(318, 346), ClipChildren = CanvasItem.ClipChildrenMode.AndDraw };
        card.AddThemeStyleboxOverride("panel", Ui.Box(Ui.Background2, 12, 0, 0));
        var col = Ui.VBox(0, card);
        var stage = new Control { CustomMinimumSize = new Vector2(0, 216), ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
        col.AddChild(stage);
        var back = new MailStripes { Tint = color, Strength = 1.5f, MouseFilter = MouseFilterEnum.Ignore };
        back.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(back);
        if ((DriverArt.Portrait(d.DriverId, team?.Id ?? "", FullName(d)) ?? DriverArt.Portrait("", team?.Id ?? "", "")) is { } photo)
        {
            var pic = new TextureRect { Texture = photo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
            pic.SetAnchorsPreset(LayoutPreset.FullRect);
            stage.AddChild(pic);
        }
        var (tag, tone) = d.Retiring ? ("SE RETIRA", Ui.Warning)
            : lt?.Id == MyTeam?.Id && lt != null ? (d.ContractUntil <= _league?.SeasonNumber ? "ACABA CONTRATO" : $"HASTA LA T{d.ContractUntil}", d.ContractUntil <= _league?.SeasonNumber ? Ui.Warning : Ui.Success)
            : lt == null ? ("LIBRE", Ui.Success) : ("", Ui.Text);
        if (tag.Length > 0)
        {
            var chip = Ui.Card(new Color(0.03f, 0.04f, 0.06f, 0.88f), tone, 12, 4);
            chip.Position = new Vector2(10, 10);
            chip.AddChild(Ui.Label(tag, 16, tone, Ui.Black));
            stage.AddChild(chip);
        }
        col.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(0, 5) });
        var pad = new MarginContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        foreach (var (side, px) in new[] { ("left", 16), ("right", 14), ("top", 10), ("bottom", 12) }) pad.AddThemeConstantOverride("margin_" + side, px);
        col.AddChild(pad);
        var h = Ui.HBox(8, pad);
        var t = Ui.Expand(Ui.VBox(3, h));
        t.Alignment = BoxContainer.AlignmentMode.Center;
        t.AddChild(Fitted(Ui.Label(d.Identity.FirstName, 18, Ui.TextSecondary)));
        t.AddChild(Fitted(Ui.Label(d.Identity.LastName.ToUpperInvariant(), 24, Ui.Text, Ui.Black)));
        t.AddChild(Fitted(Ui.Label($"{AgeOf(d)} años · {team?.Name ?? "sin equipo"}", 17, Ui.TextSecondary)));
        if (AgeOf(d) <= 23 && !d.Retiring) t.AddChild(Fitted(Ui.Label(Cap(LocalGameApi.PotentialText(d)), 17, Ui.Secondary, Ui.Bold)));
        var o = Ui.VBox(0, h);
        o.Alignment = BoxContainer.AlignmentMode.Center;
        int overall = LocalGameApi.RaceOverall(d);
        o.AddChild(Ui.Label(overall.ToString(), 42, Ui.Tone((overall - 60) * 3), Ui.Black, HorizontalAlignment.Center));
        o.AddChild(Ui.Label("MEDIA", 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        return card;
    }

    /// <summary>The preseason test's sheet for the day of the message: the quickest and ours.</summary>
    private void TestNews(VBoxContainer v, TeamMessageResponse m)
    {
        var day = Regex.Match(m.Subject, @"día (\d)");
        if (!day.Success || _preseason == null) return;
        var laps = _preseason.Laps.Where(l => l.Day == int.Parse(day.Groups[1].Value)).OrderBy(l => l.LapMs).ToList();
        if (laps.Count == 0) return;
        var card = Ui.Card(Ui.Panel, Ui.Border, 22, 14);
        v.AddChild(card);
        var cv = Ui.VBox(6, card);
        for (int i = 0; i < laps.Count; i++)
        {
            bool ours = laps[i].TeamId == MyTeam?.TeamId;
            if (i >= 5 && !ours) continue;
            var team = Team(laps[i].TeamId);
            var row = Ui.Card(ours ? new Color(TeamInk, 0.2f) : new Color(0, 0, 0, 0), ours ? TeamInk : new Color(0, 0, 0, 0), 12, 5);
            cv.AddChild(row);
            var h = Ui.HBox(14, row);
            h.AddChild(Cell($"{i + 1}", 44, 21, i < 3 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            h.AddChild(new ColorRect { Color = new Color(team?.Branding.PrimaryColor ?? "#888888"), CustomMinimumSize = new Vector2(6, 28), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            h.AddChild(Ui.Expand(Ui.Label(team?.Name ?? "", 20, Ui.Text, Ui.Bold)));
            h.AddChild(Ui.Label(i == 0 ? LocalGameApi.LapText(laps[0].LapMs) : $"+{(laps[i].LapMs - laps[0].LapMs) / 1000.0:0.000}".Replace(',', '.'), 20, ours ? Ui.Text : Ui.TextSecondary, Ui.Bold));
        }
    }

    // ---------- Deciding ----------

    /// <summary>The choices side by side, each with what it does.</summary>
    private void MailOptions(VBoxContainer v, TeamMessageResponse m)
    {
        v.AddChild(Ui.Caption("¿Qué haces?", 17));
        var row = Ui.HBox(12, v);
        foreach (var o in m.Options)
        {
            var b = new Button { FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
            {
                var box = Ui.Box(st == "normal" ? Ui.Surface : Ui.SurfaceHover, 12, 0, 0);
                box.BorderWidthTop = 6;
                box.BorderColor = Ui.Primary;
                b.AddThemeStyleboxOverride(st, box);
            }
            var pad = new MarginContainer();
            foreach (var (side, px) in new[] { ("left", 20), ("right", 18), ("top", 22), ("bottom", 16) }) pad.AddThemeConstantOverride("margin_" + side, px);
            pad.SetAnchorsPreset(LayoutPreset.FullRect);
            b.AddChild(pad);
            var bv = Ui.VBox(12, pad);
            var label = Ui.Paragraph(o.Label, 22, Ui.Text);
            label.AddThemeFontOverride("font", Ui.Bold);
            bv.AddChild(label);
            bv.AddChild(EffectList(o));
            bv.AddChild(Ui.Spacer(false));
            bv.AddChild(Ui.Label(o.Default ? "Por defecto si no contestas" : "", 16, Ui.TextMuted));
            // A button doesn't grow with what it holds: it takes the height its text needs at its width.
            void Fit() => b.CustomMinimumSize = new Vector2(0, Mathf.Max(196, pad.GetCombinedMinimumSize().Y));
            pad.MinimumSizeChanged += Fit;
            Fit();
            IgnoreMouse(pad);
            b.Pressed += () => _ = ChooseOption(m, o, null);
            row.AddChild(b);
        }
    }

    /// <summary>What a choice does, a line each: up in green, down in red.</summary>
    private static Control EffectList(TeamMessageOption o)
    {
        var v = Ui.VBox(6);
        if (o.Effects.Count == 0) v.AddChild(Ui.Label("Sin efectos", 18, Ui.TextMuted, Ui.Bold));
        foreach (var e in o.Effects)
        {
            var h = Ui.HBox(10, v);
            h.AddChild(Ui.Label(e.Tone == "good" ? "▲" : e.Tone == "bad" ? "▼" : "•", 17, Tone(e.Tone), Ui.Bold));
            h.AddChild(Ui.Paragraph(e.Text, 19, Tone(e.Tone)));
        }
        return v;
    }

    /// <summary>What was decided, and what they answered.</summary>
    private void MailDecided(VBoxContainer v, TeamMessageResponse m)
    {
        var chosen = m.Options.FirstOrDefault(o => o.Id == m.AnsweredOptionId);
        if (chosen != null)
        {
            var tone = m.Expired ? Ui.TextSecondary : Ui.Success;
            var card = Ui.Card(Ui.Panel.Blend(new Color(tone, 0.1f)), new Color(tone, 0.6f), 24, 16);
            v.AddChild(card);
            var cv = Ui.VBox(8, card);
            cv.AddChild(Ui.Label(m.Expired ? "SE ACABÓ EL TIEMPO · SE APLICÓ LA OPCIÓN POR DEFECTO" : "✓  TU DECISIÓN", 17, tone, Ui.Black));
            cv.AddChild(Ui.Paragraph(chosen.Label, 25, Ui.Text));
            cv.AddChild(EffectChips(chosen));
        }
        if (string.IsNullOrEmpty(m.Reply)) return;
        var h = Ui.HBox(14, v);
        h.AddChild(SenderPicture(m, 64));
        var bubble = Ui.Card(Ui.Surface, null, 22, 14);
        bubble.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        bubble.AddChild(Ui.Paragraph(m.Reply!, 22, Ui.Text));
        h.AddChild(bubble);
    }
}

/// <summary>A dark ground washed with a colour towards the right, with slanted stripes (banners and driver cards).</summary>
public partial class MailStripes : Control
{
    public Color Tint = Colors.White;
    public float Strength = 1;

    /// <summary>The ground's colour at a point of its width (0..1).</summary>
    public static Color At(Color tint, float x, float strength = 1) => new Color("#0d131b").Lerp(tint, Mathf.Min((0.12f + 0.3f * x) * strength, 1));

    public override void _Draw()
    {
        var (near, far) = (At(Tint, 0, Strength), At(Tint, 1, Strength));
        DrawPolygon(new[] { Vector2.Zero, new Vector2(Size.X, 0), Size, new Vector2(0, Size.Y) }, new[] { near, far, far, near });
        float lean = Size.Y * 0.45f, w = Mathf.Max(26, Size.X * 0.03f);
        for (int i = 0; i < 5; i++)
        {
            float x = Size.X * (0.5f + 0.13f * i);
            DrawColoredPolygon(new[] { new Vector2(x + lean, 0), new Vector2(x + lean + w * (1 + i * 0.35f), 0), new Vector2(x + w * (1 + i * 0.35f), Size.Y), new Vector2(x, Size.Y) }, new Color(1, 1, 1, 0.035f));
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }
}

/// <summary>A colour that covers the left edge of a picture and fades into it.</summary>
public partial class SideFade : Control
{
    public Color Tint;

    public override void _Draw()
    {
        float w = Size.X * 0.45f;
        var clear = new Color(Tint, 0);
        DrawPolygon(new[] { Vector2.Zero, new Vector2(w, 0), new Vector2(w, Size.Y), new Vector2(0, Size.Y) }, new[] { Tint, clear, clear, Tint });
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }
}

/// <summary>A driver's portrait from the head down, cut by the bottom of its box.</summary>
public partial class BustView : Control
{
    private readonly TextureRect _photo;

    public BustView(Texture2D photo)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        _photo = new TextureRect { Texture = photo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspect, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_photo);
    }

    public override void _Notification(int what)
    {
        if (what != NotificationResized || _photo == null) return;
        float w = Mathf.Min(Size.X * 0.7f, Size.Y * 1.35f), h = w * _photo.Texture.GetHeight() / Mathf.Max(1, _photo.Texture.GetWidth());
        _photo.Size = new Vector2(w, h);
        _photo.Position = new Vector2((Size.X - w) / 2, -h * 0.04f);
    }
}

/// <summary>What was forecast of a part, as a stretch of a line, and where it landed.</summary>
public partial class ForecastBar : Control
{
    public int From, To, Value;
    public Color Tone = Colors.White;

    public override void _Draw()
    {
        float lo = Mathf.Min(From, Value) - 2, hi = Mathf.Max(To, Value) + 2, y = 12;
        float X(float v) => (v - lo) / (hi - lo) * Size.X;
        void Bar(float a, float b, Color c)
        {
            var box = new StyleBoxFlat { BgColor = c };
            box.SetCornerRadiusAll(6);
            DrawStyleBox(box, new Rect2(a, y - 6, Mathf.Max(12, b - a), 12));
        }
        Bar(0, Size.X, new Color(1, 1, 1, 0.08f));
        Bar(X(From), X(To), new Color(1, 1, 1, 0.28f));
        DrawCircle(new Vector2(X(Value), y), 12, Tone);
        DrawCircle(new Vector2(X(Value), y), 5, Colors.White);
        void Text(float v, string text, Color c) => DrawString(Ui.Bold, new Vector2(X(v) - 60, Size.Y - 3), text, HorizontalAlignment.Center, 120, 16, c);
        if (From != Value) Text(From, $"+{From}", Ui.TextMuted);
        if (To != Value) Text(To, $"+{To}", Ui.TextMuted);
        Text(Value, $"+{Value}", Tone);
    }
}

/// <summary>One building of the base in 3D, as it is at a level, with the camera drifting round it.</summary>
public partial class HqPlotView : SubViewportContainer
{
    private readonly Camera3D _cam = new() { Fov = 26, Near = 5, Far = 400, Current = true };
    private float _time;

    public HqPlotView(Facility facility, int level, Team? team, Color colour)
    {
        Stretch = true;
        MouseFilter = MouseFilterEnum.Ignore;
        var vp = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa2X };
        AddChild(vp);
        var world = new HqScenery(facility, level, team, colour);
        vp.AddChild(world);
        world.AddChild(_cam);
        Place();
    }

    public override void _Process(double delta) { _time += (float)Math.Min(delta, 0.1); Place(); }

    private void Place()
    {
        float yaw = 0.45f + 0.35f * Mathf.Sin(_time * 0.16f);
        var target = new Vector3(0, 3.5f, 0);
        _cam.LookAtFromPosition(target + new Vector3(Mathf.Sin(yaw) * 0.86f, 0.5f, Mathf.Cos(yaw) * 0.86f) * 66, target, Vector3.Up);
    }
}
