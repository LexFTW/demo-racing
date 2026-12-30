using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Paddock: the league's home, as F1's My Team hub (see <see cref="BuildPaddock"/>). Alerts take you
/// straight to what needs attention (new parts, worn parts, an idle factory, the era vote…).
/// </summary>
public partial class LeagueScreen
{
    /// <summary>Something that needs attention: a tile on the Paddock and a badge on its section's icon.</summary>
    private sealed record Alert(string Section, string Text, Color Color, Page Target);

    private List<Alert> Alerts()
    {
        var list = new List<Alert>();
        var mine = MyTeam;
        var league = _league;
        if (mine == null || league == null) return list;
        // The preseason's decisions (and, all season, how the board's objective is going).
        if (_preseason is { Open: true } pre)
            list.Add(new("Paddock", pre.Phase switch
            {
                PreseasonPhase.Test when pre.Test is { } test => $"Test de pretemporada · día {test.Day} de {pre.TestDays}: " + (test.Sessions.Any(s => !s.Done) ? "hay que decidir en pista"
                    : test.NextSession switch { 1 => "el coche espera para salir", 2 => "queda la tanda de la tarde", _ => "terminado por hoy" }),
                PreseasonPhase.Test => $"Test de pretemporada: día {pre.Day} de {pre.TestDays}",
                PreseasonPhase.Launch => "Pretemporada: hoy es la presentación del coche",
                _ => "Pretemporada: reunión con la junta, elige el objetivo",
            }, Ui.Warning, Page.Preseason));
        else if (league.Status == LeagueStatus.Season && _preseason is { CurrentObjective: { } obj } season)
        {
            int target = LocalGameApi.ObjectiveTerms(obj).Place;
            bool onTrack = season.CurrentPlace is { } at && at <= target;
            list.Add(new("Junta", $"Objetivo: {LocalGameApi.ObjectiveName(obj).ToLowerInvariant()}" + (season.CurrentPlace is { } now ? $" · vais {now}.º" : ""), season.CurrentPlace == null ? Ui.TextSecondary : onTrack ? Ui.Success : Ui.Danger, Page.Board));
        }
        // What the car brought from the test, until the factory solves it.
        if (league.Status == LeagueStatus.Season && _preseason?.Test?.Carried is { Count: > 0 } carried)
            list.Add(new("Coche", $"{carried[0].Name} · {carried[0].RacesLeft} GP más" + (carried.Count > 1 ? $" (y {carried.Count - 1} más)" : ""), Ui.Danger, Page.Cars));
        if (PendingMessages.Count is var n and > 0)
            list.Add(new("Paddock", $"{n} mensaje{(n > 1 ? "s" : "")} por decidir", Ui.Warning, Page.Messages));
        if (UnreadNotices.Count is var news and > 0)
            list.Add(new("Paddock", $"{news} aviso{(news > 1 ? "s" : "")} nuevo{(news > 1 ? "s" : "")}", Ui.Secondary, Page.Messages));
        if (_dev != null)
        {
            var fitted = _dev.Parts.Where(p => p.FittedTo != null).ToList();
            int better = _dev.Parts.Count(p => p.FittedTo == null && fitted.Any(f => f.Type == p.Type && f.Performance < p.Performance));
            if (better > 0) list.Add(new("Coche", $"{better} pieza{(better > 1 ? "s" : "")} nueva{(better > 1 ? "s" : "")} sin montar", Ui.Success, Page.Cars));
            int worn = fitted.Count(p => p.Condition < 0.7);
            if (worn > 0) list.Add(new("Coche", $"{worn} pieza{(worn > 1 ? "s" : "")} gastada{(worn > 1 ? "s" : "")}", Ui.Warning, Page.Cars));
            bool factoryOpen = league.Status is not (LeagueStatus.Waiting or LeagueStatus.Closed);
            if (factoryOpen && _dev.Projects.Count == 0) list.Add(new("Coche", "La fábrica está parada", Ui.Warning, Page.Factory));
            else if (factoryOpen && _dev.Projects.Count > 0)
            {
                int soonest = _dev.Projects.Min(p => p.DaysLeft);
                list.Add(new("Coche", $"{_dev.Projects.Count} diseño{(_dev.Projects.Count > 1 ? "s" : "")} en marcha · {(soonest <= 1 ? "llega mañana" : $"{soonest} días")}", Ui.TextSecondary, Page.Factory));
            }
            if (league.NextEraId != null && _dev.Prep.Values.Sum() == 0)
                list.Add(new("Coche", $"Prepara el coche de la {Eras.Get(league.NextEraId).Name.ToLowerInvariant()}", Ui.Secondary, Page.Factory));
            if (Enum.GetValues<Facility>().Cast<Facility?>().FirstOrDefault(f => Specialties.Pending(_dev.Specialties, f!.Value, _dev.Facilities.GetValueOrDefault(f.Value.ToString(), 1)) != null) is { } choose)
                list.Add(new("Sede", $"Elige la especialidad: {Eras.Name(choose).ToLowerInvariant()}", Ui.Secondary, Page.Facilities));
            if (_dev.Works is { } works)
                list.Add(new("Sede", $"Obras: {Eras.Name(Enum.Parse<Facility>(works.Facility)).ToLowerInvariant()} ({works.DaysLeft} días)", Ui.TextSecondary, Page.Facilities));
        }
        if (league.Status == LeagueStatus.Offseason)
        {
            int ending = _drivers.Count(d => mine.DriverIds.Contains(d.DriverId) && (d.Leaving || d.ContractUntil <= league.SeasonNumber));
            list.Add(new("Mercado", ending > 0 ? $"Ventana de contratos: {ending} piloto{(ending > 1 ? "s acaban" : " acaba")} contrato" : "Ventana de contratos abierta", Ui.Warning, Page.DriverMarket));
        }
        if (_era?.RuleVote is { Approved: null, YourVote: null } rule)
            list.Add(new("Campeonato", $"A votación: {char.ToLower(rule.Proposal.Name[0])}{rule.Proposal.Name[1..]}", Ui.Warning, Page.Rules));
        if (_era?.Vote is { Open: true, YourVote: null })
            list.Add(new("Campeonato", "Vota la próxima era", Ui.Secondary, Page.Rules));
        if (league.Status == LeagueStatus.DriverAuction)
            list.Add(new("Equipo", "Subasta de pilotos abierta", Ui.Secondary, Page.Auctions));
        int staff = _staff.Count(s => s.LeagueTeamId == mine.Id);
        if (staff < 6 && league.Status != LeagueStatus.DriverAuction)
            list.Add(new("Mercado", $"Personal {staff}/6: hay puestos libres", staff == 0 ? Ui.Warning : Ui.TextSecondary, Page.Market));
        return list;
    }

    /// <summary>Alerts that call for action (not the informative ones) per section, for the bottom bar.</summary>
    private int Badge(string section) => section == "Paddock"
        ? PendingMessages.Count + UnreadNotices.Count
        : Alerts().Count(a => a.Section == section && a.Color != Ui.TextSecondary);

    private static readonly string[] Months = { "enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre" };
    private static readonly string[] Weekdays = { "domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado" };

    private static DateOnly? ParseDate(string? iso) =>
        DateOnly.TryParseExact(iso ?? "", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];

    private static Color PanelBg => new(0.06f, 0.07f, 0.1f, 0.93f);

    /// <summary>
    /// The Paddock as F1's My Team hub: the team's car on a turntable fills the screen; on the left the
    /// big AVANZAR card with today's date and the coming days; alerts as banners on the right; the next
    /// Grand Prix in the bottom-left corner.
    /// </summary>
    private Control BuildPaddock()
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        var mine = MyTeam;
        if (mine != null && Teams.All.FirstOrDefault(t => t.Id == mine.TeamId) is { } team)
        {
            var driver = Drivers.All.FirstOrDefault(d => d.TeamId == team.Id) ?? Drivers.All[0];
            var parts = _cars.FirstOrDefault(c => c.LeagueTeamId == mine.Id && c.Slot == 1)?.Parts;
            var room = new Showroom(team, driver, parts: parts != null ? CarKits.Generations(parts) : null);
            room.SetAnchorsPreset(LayoutPreset.FullRect);
            stage.AddChild(room);
        }

        var left = Ui.VBox(0);
        left.SetAnchorsPreset(LayoutPreset.LeftWide);
        left.OffsetLeft = 6; left.OffsetTop = 6; left.OffsetRight = 700; left.OffsetBottom = -6;
        stage.AddChild(left);
        left.AddChild(AdvanceCard());
        if (TestTools() is { } tools) left.AddChild(tools);
        left.AddChild(UpcomingList());
        left.AddChild(Ui.Spacer(false));
        if (NextGpCard() is { } gp) left.AddChild(gp);

        var right = Ui.VBox(12);
        right.SetAnchorsPreset(LayoutPreset.RightWide);
        right.OffsetLeft = -720; right.OffsetTop = 6; right.OffsetRight = -6; right.OffsetBottom = -6;
        stage.AddChild(right);
        // Pending messages first (decisions with a deadline), then what else needs attention.
        if (MessagesCard() is { } messages) right.AddChild(messages);
        foreach (var alert in Alerts().Where(a => a.Color != Ui.TextSecondary && a.Target != Page.Messages).Take(PendingMessages.Count + UnreadNotices.Count > 0 ? 1 : 3)) right.AddChild(AlertBanner(alert));
        right.AddChild(Ui.Spacer(false));
        if (LastRace is { } last && mine != null)
        {
            var card = LastRaceCard(last, mine);
            right.AddChild(card);
        }
        return stage;
    }

    /// <summary>
    /// The day card: today's date in big type and what it allows: the Grand Prix on race day (from its hour,
    /// live for everyone), otherwise the countdown to it; local leagues can skip to the next day.
    /// </summary>
    private Control AdvanceCard()
    {
        var league = _league!;
        var mine = MyTeam;
        var tl = _timeline;
        var today = ParseDate(tl?.Today ?? league.CurrentDate);
        string title, sub;
        Action? action = null;
        bool primary = true;
        if (league.Status == LeagueStatus.Season && tl is { RaceToday: true, LiveRace: true } && NextRound is { } live)
        {
            // Online: the Grand Prix is at its hour for everyone; its lobby opens the last minutes.
            title = tl.RaceOpen ? "GRAN PREMIO EN MARCHA" : tl.LobbyOpen ? "SALA PREVIA ABIERTA" : $"GRAN PREMIO HOY · {tl.RaceStartsAt}";
            sub = tl.RaceOpen || tl.LobbyOpen ? $"{live.Name} · sale a las {tl.RaceStartsAt}" : $"{live.Name} · la sala previa abre {LocalGameApi.LobbyMinutes} minutos antes";
            if (tl.LobbyOpen && mine != null) action = () => ShowRaceLobby(true);
        }
        else if (league.Status == LeagueStatus.Season && tl is { RaceToday: true } && NextRound is { } next)
        {
            title = tl.RaceOpen ? "IR AL GRAN PREMIO" : $"GRAN PREMIO HOY · {tl.RaceHour:00}:00";
            sub = next.Name;
            if (tl.RaceOpen && mine != null)
                action = () => GoToRace(() => Menu.LaunchRace(_leagueId, mine.TeamId, Lineup(), next.TrackId, next.Round, Cars(), league.EraId, Trained()));
        }
        else
        {
            var gp = tl?.Entries.FirstOrDefault(e => e.Kind == TimelineKind.GrandPrix);
            sub = league.Status == LeagueStatus.Season && tl?.NextGpInDays is { } days && gp != null
                ? $"{(NextRound is { } coming ? LeagueCalendar.Get(coming.TrackId).Name : gp.Title)} en {days} día{(days > 1 ? "s" : "")} · {tl.RaceHour:00}:00"
                : PhaseText(league);
            if (tl is { CanSkip: true } && league.Status != LeagueStatus.Waiting)
            {
                title = "AVANZAR UN DÍA";
                action = async () =>
                {
                    var r = await Menu.Call(Menu.Api.AdvanceTime(_leagueId, MyTeam?.Id));
                    if (r != null) await Refresh();
                };
            }
            else { title = "HOY"; primary = false; }
        }

        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, sub.Length > 60 ? 236 : 196) };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
        {
            var box = Ui.Box(st is "pressed" or "hover_pressed" ? new Color(Ui.Primary, 0.35f) : st == "hover" ? new Color(0.12f, 0.08f, 0.1f, 0.96f) : PanelBg, 4, 0, 0);
            box.BorderColor = primary ? Ui.Primary : Ui.Border;
            box.SetBorderWidthAll(3);
            box.BorderWidthTop = 8;
            b.AddThemeStyleboxOverride(st, box);
        }
        var h = Ui.HBox(24);
        h.MouseFilter = MouseFilterEnum.Ignore;
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.OffsetLeft = 28; h.OffsetRight = -24; h.OffsetTop = 16; h.OffsetBottom = -14;
        var info = Ui.VBox(6);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        info.Alignment = BoxContainer.AlignmentMode.Center;
        h.AddChild(info);
        info.AddChild(Ui.Title(title, 38));
        if (sub.Length > 0) info.AddChild(Ui.Paragraph(sub, 19, Ui.TextSecondary));
        if (today is { } d)
        {
            var date = Ui.HBox(10, info);
            date.AddChild(Ui.Label(d.Day.ToString(), 64, Ui.Text, Ui.Black));
            var md = Ui.VBox(0, date);
            md.Alignment = BoxContainer.AlignmentMode.Center;
            md.AddChild(Ui.Label(Cap(Months[d.Month - 1]), 22, Ui.Text, Ui.Bold));
            md.AddChild(Ui.Label($"{Cap(Weekdays[tl?.Weekday ?? (int)d.DayOfWeek])} · día {(tl?.Day ?? 0) + 1}", 20, Ui.TextSecondary));
        }
        if (action != null) h.AddChild(Ui.Label("›", 80, primary ? Ui.Primary : Ui.TextMuted, Ui.Black));
        foreach (var c in h.GetChildren()) if (c is Control ctl) ctl.MouseFilter = MouseFilterEnum.Ignore;
        b.AddChild(h);
        if (action != null) b.Pressed += action; else b.Disabled = true;
        return b;
    }

    private string PhaseText(LeagueResponse league) => league.Status switch
    {
        LeagueStatus.DriverAuction => $"Subasta de pilotos, ronda {Math.Min(4, 1 + ((_timeline?.Day ?? 0) - league.SeasonStartDay) * 4 / Math.Max(1, league.AuctionDays))} de 4.",
        LeagueStatus.StaffNegotiations => "Ficha a tu personal en Mercado › Personal.",
        LeagueStatus.Preseason => $"Pretemporada: presentación, test y junta antes del {LeagueCalendar.Get(league.Calendar.FirstOrDefault() ?? "").Name}.",
        LeagueStatus.Offseason or LeagueStatus.Closed => ChampionText(),
        _ => "",
    };

    /// <summary>The coming days: date, a coloured mark and what happens.</summary>
    private Control UpcomingList()
    {
        var card = Ui.Card(PanelBg, new Color(0, 0, 0, 0), 22, 10);
        var v = Ui.VBox(2, card);
        var entries = _timeline?.Entries ?? new List<TimelineEntry>();
        if (entries.Count == 0)
        {
            v.AddChild(Ui.Label(_league!.Status == LeagueStatus.Season ? "Sin eventos próximos" : "El calendario arranca con la temporada", 18, Ui.TextMuted));
            return card;
        }
        string? lastDate = null;
        foreach (var e in entries.Take(TestTools() != null ? 4 : 5))
        {
            var row = Ui.HBox(14, v);
            row.CustomMinimumSize = new Vector2(0, 50);
            var d = ParseDate(e.Date);
            string when = e.InDays == 0 ? "HOY" : e.InDays == 1 ? "MAÑANA" : d == null ? "" : $"{d.Value.Day} {Months[d.Value.Month - 1][..3]}";
            var day = Ui.Label(e.Date == lastDate ? "" : when, 19, e.InDays == 0 ? Ui.Primary : Ui.TextSecondary, Ui.Bold);
            day.CustomMinimumSize = new Vector2(104, 0);
            day.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(day);
            lastDate = e.Date;
            var color = e.Kind switch
            {
                TimelineKind.GrandPrix => Ui.Primary,
                TimelineKind.Sponsor => Ui.Success,
                TimelineKind.Vote => Ui.Secondary,
                TimelineKind.SeasonEnd => Ui.Warning,
                TimelineKind.Phase => Ui.Warning,
                TimelineKind.Payroll => Ui.Danger,
                _ => Ui.TextSecondary,
            };
            row.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(6, 36), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            var text = Ui.VBox(0, row);
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            text.Alignment = BoxContainer.AlignmentMode.Center;
            text.AddChild(Ui.Label(e.Title, e.Kind == TimelineKind.GrandPrix ? 20 : 19, e.Kind == TimelineKind.GrandPrix ? Ui.Text : Ui.TextSecondary, Ui.Bold));
            if (e.Detail.Length > 0) text.AddChild(Ui.Label(e.Detail, 15, Ui.TextMuted));
        }
        return card;
    }

    /// <summary>PRÓXIMO GRAN PREMIO: its date, the country's code as a flag chip and the name.</summary>
    private Control? NextGpCard()
    {
        var league = _league!;
        var entry = _timeline?.Entries.FirstOrDefault(e => e.Kind == TimelineKind.GrandPrix);
        string? trackId = league.Status == LeagueStatus.Season ? NextRound?.TrackId : league.Calendar.FirstOrDefault();
        if (trackId == null || entry == null || ParseDate(entry.Date) is not { } date) return null;
        var e = LeagueCalendar.Get(trackId);
        var card = Ui.Card(PanelBg, Ui.Primary, 22, 12);
        var v = Ui.VBox(6, card);
        v.AddChild(Ui.Caption($"Próximo Gran Premio · {(entry.InDays == 0 ? "hoy" : entry.InDays == 1 ? "mañana" : $"en {entry.InDays} días")} a las {(entry.InDays == 0 && _timeline?.RaceStartsAt is { } at ? at : $"{league.RaceHour:00}:00")}", 17));
        var h = Ui.HBox(14, v);
        h.AddChild(Ui.Label(date.Day.ToString(), 52, Ui.Text, Ui.Black));
        var md = Ui.VBox(0, h);
        md.Alignment = BoxContainer.AlignmentMode.Center;
        md.AddChild(Ui.Label(Cap(Months[date.Month - 1]), 19, Ui.Text, Ui.Bold));
        md.AddChild(Ui.Label(Cap(Weekdays[entry.Weekday]), 17, Ui.TextSecondary));
        h.AddChild(new ColorRect { Color = Ui.Border, CustomMinimumSize = new Vector2(3, 50), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        var flag = Ui.Card(new Color(1, 1, 1, 0.9f), new Color(1, 1, 1, 0.9f), 8, 2);
        flag.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        flag.AddChild(Ui.Label(e.CountryCode, 17, new Color(0.08f, 0.09f, 0.12f), Ui.Black));
        h.AddChild(flag);
        var nameBox = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        nameBox.AddThemeConstantOverride("separation", 0);
        nameBox.AddChild(Ui.Label(e.Name.ToUpperInvariant(), 21, Ui.Text, Ui.Bold));
        var gpTrack = TrackLibrary.Get(trackId);
        nameBox.AddChild(Ui.Label($"{gpTrack.RaceLaps} VUELTAS · {LeagueRaceSetup.RaceKm(trackId):0} KM", 15, Ui.TextMuted, Ui.Bold));
        h.AddChild(nameBox);
        h.AddChild(new TrackOutline(TrackLibrary.Get(trackId)) { CustomMinimumSize = new Vector2(120, 80) });
        // The weekend's tyres: the split of dry sets for this Grand Prix (the engineer's until you choose).
        if (league.Status == LeagueStatus.Season && MyTeam is { } mine && !(_timeline?.LiveNow ?? false))
        {
            var split = SplitOf(mine, trackId);
            var row = Ui.HBox(10, v);
            row.AddChild(Ui.Label("NEUMÁTICOS", 15, Ui.TextMuted, Ui.Bold));
            foreach (var (letter, n, color) in new[] { ("S", split.Soft, new Color("#ff3b3b")), ("M", split.Medium, new Color("#ffd400")), ("H", split.Hard, new Color("#f2f2f2")) })
                row.AddChild(Ui.Label($"{letter} {n}", 19, color, Ui.Black));
            row.AddChild(Ui.Expand(Ui.Label(mine.TyreAllocation == null ? "· recomendado" : "· tu reparto", 15, Ui.TextMuted)));
            row.AddChild(Ui.Button("ELEGIR ›", () => OpenTyreAllocation(trackId), Ui.Variant.Secondary, 150, 46));
            // Which sponsor's objective they race for: the only bonus of the weekend.
            if (_sponsors is { Contracts.Count: > 0 } sp && Target(sp) is { } goal)
            {
                var gr = Ui.HBox(10, v);
                gr.AddChild(Ui.Label("OBJETIVO", 15, Ui.TextMuted, Ui.Bold));
                gr.AddChild(Fitted(Ui.Label(ObjectiveShort(goal.Objective), 17, sp.TargetChosen ? Ui.Text : Ui.Warning, Ui.Bold)));
                gr.AddChild(Ui.Label("+" + Ui.Money(goal.Bonus), 17, Ui.Success, Ui.Bold));
                var choose = Ui.Button("ELEGIR ›", OpenTargetDialog, Ui.Variant.Secondary, 150, 46);
                choose.Name = "target";
                gr.AddChild(choose);
            }
        }
        return card;
    }

    private (int Soft, int Medium, int Hard) SplitOf(LeagueTeamResponse team, string trackId) =>
        team.TyreAllocation is { Length: 3 } a && Simulation.TyreAllocation.Valid(a[0], a[1], a[2]) ? (a[0], a[1], a[2])
        : Simulation.TyreAllocation.Recommended(TrackLibrary.Get(trackId).TyreEnergy);

    /// <summary>
    /// The tyre split for the Grand Prix (as in Motorsport Manager): ten dry sets between soft, medium and
    /// hard for the whole weekend (practice, qualifying and the race); the rain sets come on top.
    /// </summary>
    private void OpenTyreAllocation(string trackId)
    {
        if (MyTeam is not { } mine) return;
        var counts = new int[3];
        (counts[0], counts[1], counts[2]) = SplitOf(mine, trackId);
        var rec = Simulation.TyreAllocation.Recommended(TrackLibrary.Get(trackId).TyreEnergy);
        var v = Ui.VBox(16);
        v.AddChild(Ui.Paragraph($"Reparte {Simulation.TyreAllocation.DrySets} juegos de seco para todo el fin de semana: libres, clasificación y carrera tiran de los mismos, y lo que gastes en libres no lo tendrás el domingo. "
            + (Eras.Get(_league?.EraId).Race.TwoCompounds ? $"En seco hay que usar dos compuestos en carrera (o +{Simulation.TyreAllocation.TwoCompoundPenalty:0} s)." : "La carrera se corre entera con el juego de la salida: guarda uno nuevo que aguante.") + $" Los de lluvia ({Simulation.TyreAllocation.Intermediates} intermedios y {Simulation.TyreAllocation.FullWets} de lluvia extrema) van aparte.", 17, Ui.TextSecondary));
        var labels = new Label[3];
        var left = Ui.Label("", 18, Ui.Text, Ui.Bold);
        Button save = null!;
        void Redraw()
        {
            for (int i = 0; i < 3; i++) labels[i].Text = counts[i].ToString();
            int rest = Simulation.TyreAllocation.DrySets - counts.Sum();
            left.Text = rest == 0 ? "Reparto completo" : rest > 0 ? $"Quedan {rest} juegos por repartir" : $"Te sobran {-rest} juegos";
            left.AddThemeColorOverride("font_color", rest == 0 ? Ui.Success : Ui.Warning);
            save.Disabled = rest != 0;
        }
        var names = new[] { ("BLANDO", "Más rápido, se gasta antes: la clasificación y los stints cortos.", new Color("#ff3b3b")), ("MEDIO", "El término medio.", new Color("#ffd400")), ("DURO", "Más lento pero aguanta: los stints largos.", new Color("#f2f2f2")) };
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            var (name, hint, color) = names[i];
            var row = Ui.HBox(14, v);
            var info = Ui.Expand(Ui.VBox(0));
            row.AddChild(info);
            info.AddChild(Ui.Label(name, 22, color, Ui.Black));
            info.AddChild(Ui.Label(hint, 15, Ui.TextMuted));
            row.AddChild(Ui.Button("−", () => { if (counts[k] > 0) { counts[k]--; Redraw(); } }, Ui.Variant.Secondary, 64, 56));
            labels[i] = Ui.Label("0", 30, Ui.Text, Ui.Black);
            labels[i].CustomMinimumSize = new Vector2(60, 0);
            labels[i].HorizontalAlignment = HorizontalAlignment.Center;
            row.AddChild(labels[i]);
            row.AddChild(Ui.Button("+", () => { if (counts.Sum() < Simulation.TyreAllocation.DrySets) { counts[k]++; Redraw(); } }, Ui.Variant.Secondary, 64, 56));
        }
        v.AddChild(left);
        var actions = Ui.HBox(12, v);
        actions.AddChild(Ui.Button($"RECOMENDADO  S{rec.Soft} · M{rec.Medium} · H{rec.Hard}", () => { (counts[0], counts[1], counts[2]) = rec; Redraw(); }, Ui.Variant.Ghost, 0, 56));
        actions.AddChild(Ui.Spacer());
        save = Ui.Button("GUARDAR", async () =>
        {
            if (await Menu.Call(Menu.Api.SetTyreAllocation(_leagueId, mine.Id, new TyreAllocationRequest { Soft = counts[0], Medium = counts[1], Hard = counts[2] })) != null)
            {
                Menu.CloseDialog();
                await Refresh();
            }
        }, Ui.Variant.Primary, 220, 56);
        actions.AddChild(save);
        Redraw();
        Menu.OpenDialog(v, 900, "Neumáticos del Gran Premio");
    }

    /// <summary>An alert as the hub's other cards: a stripe in its colour, what happens, where it takes you and an arrow.</summary>
    private Control AlertBanner(Alert alert)
    {
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 92) };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var box = Ui.Box(PanelBg.Blend(new Color(alert.Color, st is "pressed" or "hover_pressed" ? 0.35f : st == "hover" ? 0.22f : 0.14f)), 6, 0, 0);
            box.BorderColor = alert.Color;
            box.BorderWidthLeft = 8;
            b.AddThemeStyleboxOverride(st, box);
        }
        var h = Ui.HBox(12);
        h.MouseFilter = MouseFilterEnum.Ignore;
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.OffsetLeft = 28; h.OffsetRight = -22;
        b.AddChild(h);
        var v = Ui.Expand(Ui.VBox(4, h));
        v.MouseFilter = MouseFilterEnum.Ignore;
        v.Alignment = BoxContainer.AlignmentMode.Center;
        v.AddChild(Ui.Label(alert.Text, 21, Colors.White, Ui.Black));
        v.AddChild(Ui.Label(AlertHint(alert.Target), 16, Ui.TextSecondary));
        h.AddChild(Ui.Label("›", 40, alert.Color, Ui.Black));
        b.Pressed += () => Go(alert.Target);
        return b;
    }

    private static string AlertHint(Page target) => target switch
    {
        Page.Cars => "Coche › Piezas",
        Page.Factory => "Coche › Fábrica",
        Page.Rules => "Campeonato › Reglamento",
        Page.Auctions => "Subasta de pilotos",
        Page.Messages => "Paddock › Mensajes",
        Page.DriverMarket => "Mercado › Pilotos",
        Page.Market => "Mercado › Personal",
        Page.Facilities => "Sede › Instalaciones",
        Page.Board => "Sede › Junta",
        Page.Preseason => "Paddock › Pretemporada",
        _ => "",
    };

}

/// <summary>The circuit's outline, drawn from its centre line (the Paddock's next Grand Prix).</summary>
public partial class TrackOutline : Control
{
    private readonly Vector2[] _points;

    /// <summary>Of the line (thinner on a small picture).</summary>
    public float Thickness { get; init; } = 6;

    public TrackOutline(TrackDefinition track)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _points = track.CenterLine.Where((_, i) => i % 3 == 0).Select(p => new Vector2((float)p.X, (float)p.Y)).ToArray();
    }

    public override void _Draw()
    {
        if (_points.Length < 3) return;
        var min = _points.Aggregate((a, b) => new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y)));
        var max = _points.Aggregate((a, b) => new Vector2(Mathf.Max(a.X, b.X), Mathf.Max(a.Y, b.Y)));
        var span = max - min;
        float room = Thickness * 3.3f;
        float scale = Mathf.Min((Size.X - room) / Mathf.Max(span.X, 1), (Size.Y - room) / Mathf.Max(span.Y, 1));
        var offset = (Size - span * scale) / 2;
        var pts = _points.Select(p => (p - min) * scale + offset).Append((_points[0] - min) * scale + offset).ToArray();
        DrawPolyline(pts, new Color(1, 1, 1, 0.9f), Thickness, true);
        DrawCircle(pts[0], Thickness * 1.5f, Ui.Primary);
    }
}
