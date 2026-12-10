using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The league (the web's LeagueLayout): header with the league and your team, the page, and the
/// bottom navigation (Resumen, Calendario, Coches, Personal, Clasificación, Mercado, Subastas, Finanzas).
/// </summary>
public partial class LeagueScreen : MenuScreen
{
    public enum Page { Summary, Calendar, Cars, Personal, Standings, Market, Auctions, Finances }

    private readonly string _leagueId;
    private Page _page;
    private LeagueResponse? _league;
    private List<LeagueTeamResponse> _leagueTeams = new();
    private List<TeamResponse> _teams = new();
    private List<ParticipantResponse> _participants = new();
    private List<LeagueStaffMarketItemResponse> _staff = new();
    private List<LeagueDriverResponse> _drivers = new();
    private List<DriverAuctionResponse> _auctions = new();
    private SeasonResponse? _season;
    private EraResponse? _era;
    private VBoxContainer _body = null!;

    public LeagueScreen(string leagueId, Page page = Page.Summary)
    {
        _leagueId = leagueId;
        _page = page;
    }

    public override string? LeagueId => _leagueId;

    private LeagueTeamResponse? MyTeam => _leagueTeams.FirstOrDefault(t => t.AssignedPlayerId == Menu.User?.UserId);
    private TeamResponse? Team(string? teamId) => _teams.FirstOrDefault(t => t.Id == teamId);
    private TeamResponse? TeamOfLeagueTeam(string? leagueTeamId) => Team(_leagueTeams.FirstOrDefault(t => t.Id == leagueTeamId)?.TeamId);

    public override async Task Refresh()
    {
        _league = await Menu.Call(Menu.Api.GetLeague(_leagueId));
        if (_league == null) { Menu.Go(new HomeScreen()); return; }
        if (_league.Status == LeagueStatus.Waiting) { Menu.Go(new LobbyScreen(_leagueId)); return; }
        _leagueTeams = await Menu.Call(Menu.Api.GetLeagueTeams(_leagueId)) ?? new();
        _teams = await Menu.Call(Menu.Api.GetTeams()) ?? new();
        _participants = await Menu.Call(Menu.Api.GetParticipants(_leagueId)) ?? new();
        _staff = await Menu.Call(Menu.Api.GetStaffMarket(_leagueId)) ?? new();
        if (_staff.Count == 0) _staff = await Menu.Call(Menu.Api.GenerateStaff(_leagueId), false) ?? new();
        _drivers = await Menu.Call(Menu.Api.GetLeagueDrivers(_leagueId), false) ?? new();
        _season = await Menu.Call(Menu.Api.GetSeason(_leagueId), false);
        await LoadCars();
        _era = await Menu.Call(Menu.Api.GetEra(_leagueId, MyTeam?.Id), false);
        if (_page == Page.Auctions || _league.Status == LeagueStatus.DriverAuction) await LoadAuctions();
        Build();
    }

    private async Task LoadAuctions()
    {
        _auctions = await Menu.Call(Menu.Api.GetDriverAuctions(_leagueId, MyTeam?.Id), false) ?? new();
        if (_auctions.Count == 0 && _league?.Status == LeagueStatus.DriverAuction)
        {
            await Menu.Call(Menu.Api.GenerateDriverAuctions(_leagueId), false);
            _auctions = await Menu.Call(Menu.Api.GetDriverAuctions(_leagueId, MyTeam?.Id), false) ?? new();
        }
    }

    public override void OnRealtime(RealtimeMessage message)
    {
        switch (message.Type)
        {
            case "DriverBidPlaced":
                if (message.Payload.TryGetProperty("bidderTeamId", out var bidder) && bidder.GetString() != MyTeam?.Id
                    && message.Payload.TryGetProperty("auction", out var a) && a.TryGetProperty("maskedCode", out var code))
                    Menu.Toast($"Nueva puja en Piloto #{code.GetString()}");
                break;
            case "DriverAuctionRoundChanged":
                if (message.Payload.TryGetProperty("round", out var round)) Menu.Toast($"Comienza la ronda {round.GetInt32()}");
                break;
            case "PartsBuilt":
                if (message.Payload.TryGetProperty("leagueTeamId", out var lt) && lt.GetString() == MyTeam?.Id)
                    Menu.Toast("Piezas nuevas en el almacén: ve a Coches para montarlas", MainMenu.ToastKind.Success);
                break;
            case "EraVoteClosed":
                if (message.Payload.TryGetProperty("eraId", out var era)) Menu.Toast($"Nueva era votada: {Eras.Get(era.GetString()).Name}. ¡Prepara el coche!", MainMenu.ToastKind.Success);
                break;
            case "EraChanged":
                if (message.Payload.TryGetProperty("eraId", out var changed)) Menu.Toast($"Empieza la {Eras.Get(changed.GetString()).Name}", MainMenu.ToastKind.Success);
                break;
            case "RaceResultRecorded":
                if (message.Payload.TryGetProperty("round", out var r)) Menu.Toast($"Resultado de la ronda {r.GetInt32()} guardado", MainMenu.ToastKind.Success);
                break;
            case "DriverAuctionsResolved":
                Menu.Toast("Subastas resueltas: ya conoces a tus pilotos", MainMenu.ToastKind.Success);
                break;
        }
    }

    private void Build()
    {
        Ui.Clear(this);
        AddChild(BuildHeader());
        _body = Ui.VBox(16);
        var scroll = Ui.Scroll(_body);
        AddChild(scroll);
        AddChild(BuildNav());
        switch (_page)
        {
            case Page.Personal: BuildPersonal(); break;
            case Page.Market: BuildMarket(); break;
            case Page.Auctions: BuildAuctions(); break;
            case Page.Finances: BuildFinances(); break;
            case Page.Calendar: BuildCalendar(); break;
            case Page.Standings: BuildStandings(); break;
            case Page.Cars: BuildCars(); break;
            default: BuildSummary(); break;
        }
    }

    private Control BuildHeader()
    {
        var h = Ui.HBox(18);
        h.AddChild(Ui.Button("‹", () => Menu.Go(new HomeScreen()), Ui.Variant.Ghost, 64, 60));
        h.AddChild(Ui.Title(_league!.Name, 34));
        h.AddChild(Ui.Label($"T{_league.SeasonNumber} · {Eras.Get(_league.EraId).Name}", 20, Ui.TextSecondary, Ui.Bold));
        h.AddChild(HomeScreen.StatusPill(_league.Status));
        h.AddChild(Ui.Spacer());
        if (MyTeam is { } mine && Team(mine.TeamId) is { } t)
        {
            h.AddChild(Ui.TeamTag(t.Branding.Abbreviation, t.Branding.PrimaryColor, t.Name, 22));
            h.AddChild(Ui.Label("  " + Ui.Money(mine.Finances.TransferBudget), 22, Ui.Success, Ui.Bold));
        }
        return h;
    }

    private Control BuildNav()
    {
        var bar = Ui.Card(new Color(0.05f, 0.07f, 0.1f, 0.98f), Ui.Border, 10, 6);
        var h = Ui.HBox(6, bar);
        void Item(string label, Page page, bool enabled)
        {
            bool active = page == _page;
            var b = new Button { Text = label.ToUpperInvariant(), FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 66), Disabled = !enabled, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            var bg = active ? new Color(Ui.Primary, 0.18f) : new Color(0, 0, 0, 0);
            foreach (var s in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            {
                var box = Ui.Box(s == "hover" && !active ? new Color(1, 1, 1, 0.05f) : bg, 8, 6, 6);
                if (active) { box.BorderColor = Ui.Primary; box.BorderWidthBottom = 4; }
                b.AddThemeStyleboxOverride(s, box);
            }
            b.AddThemeFontSizeOverride("font_size", 19);
            b.AddThemeColorOverride("font_color", active ? Ui.Text : Ui.TextSecondary);
            b.Pressed += () => { _page = page; _ = Refresh(); };
            h.AddChild(b);
        }
        Item("Resumen", Page.Summary, true);
        Item("Calendario", Page.Calendar, true);
        Item("Coches", Page.Cars, true);
        Item("Personal", Page.Personal, true);
        Item("Clasificación", Page.Standings, true);
        Item("Mercado", Page.Market, true);
        Item("Subastas", Page.Auctions, true);
        Item("Finanzas", Page.Finances, true);
        return bar;
    }

    private void Go(Page page)
    {
        _page = page;
        _ = Refresh();
    }

    // ---------- Resumen ----------

    private void BuildSummary()
    {
        var league = _league!;
        var mine = MyTeam;
        var row = Ui.HBox(18, _body);

        var stage = Ui.Card(Ui.Panel, new Color(Ui.Primary, 0.4f), 28, 22);
        stage.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        stage.SizeFlagsStretchRatio = 1.4f;
        row.AddChild(stage);
        var sv = Ui.VBox(14, stage);
        sv.AddChild(Ui.Caption("Fase actual", 16));
        sv.AddChild(Ui.Title(HomeScreen.StatusLabel(league.Status), 34));
        var (text, action, target) = league.Status switch
        {
            LeagueStatus.DriverAuction => ("Los 22 pilotos salen a subasta a ciegas. Cada ronda revela más datos: puja con cabeza, solo puedes fichar a dos.", "IR A SUBASTAS", Page.Auctions),
            LeagueStatus.StaffNegotiations => ("La liga está en la fase de negociación del personal. Completa tu ingeniería, departamentos y pit crew.", "IR AL MERCADO", Page.Market),
            LeagueStatus.Preseason => ("La pretemporada está en marcha. Revisa tu plantilla y tus finanzas antes del primer Gran Premio.", "VER PERSONAL", Page.Personal),
            LeagueStatus.Season => (NextRoundText(), "VER CALENDARIO", Page.Calendar),
            LeagueStatus.Offseason => (ChampionText() + $" Premios de constructores: de {Ui.Money(Eras.ConstructorsPrize(1))} al campeón a {Ui.Money(Eras.ConstructorsPrize(11))} al último.", "VER CLASIFICACIÓN", Page.Standings),
            _ => (ChampionText(), "VER CLASIFICACIÓN", Page.Standings),
        };
        sv.AddChild(Ui.Paragraph(text, 21));
        var actions = Ui.HBox(14, sv);
        if (action.Length > 0) actions.AddChild(Ui.Button(action + "  ›", () => Go(target), Ui.Variant.Primary, 280, 70));
        if (league.Status == LeagueStatus.Season && mine != null && NextRound is { } next)
            actions.AddChild(Ui.Button($"CORRER RONDA {next.Round}  ›", () => Menu.LaunchRace(_leagueId, mine.TeamId,
                Lineup(), next.TrackId, next.Round, Cars(), league.EraId), Ui.Variant.Primary, 320, 70));
        if (league.Status == LeagueStatus.Preseason && mine != null)
            actions.AddChild(Ui.Button("TEST DE PRETEMPORADA  ›", () => Menu.LaunchRace(_leagueId, mine.TeamId,
                Lineup(), _league!.Calendar.FirstOrDefault(), null, Cars(), league.EraId), Ui.Variant.Primary, 340, 70));
        if (LastRace is { } last && mine != null) sv.AddChild(LastRaceCard(last, mine));
        if (_era != null) sv.AddChild(EraCard(_era, mine));
        if (GameServices.Local is { } local && league.OwnerId == Menu.User?.UserId && league.Status != LeagueStatus.Season)
        {
            sv.AddChild(new ColorRect { Color = Ui.Border, CustomMinimumSize = new Vector2(0, 2) });
            sv.AddChild(Ui.Paragraph("Servidor local: online, los plazos y el resto de managers hacen avanzar la liga. Aquí puedes pasar de fase tú mismo.", 17, Ui.TextMuted));
            sv.AddChild(Ui.Button(league.Status is LeagueStatus.Offseason or LeagueStatus.Closed ? $"EMPEZAR LA TEMPORADA {league.SeasonNumber + 1}" : "AVANZAR A LA SIGUIENTE FASE", async () =>
            {
                var r = await Menu.Call(local.AdvanceLeagueStage(_leagueId));
                if (r != null) { Menu.Toast($"Fase: {HomeScreen.StatusLabel(r.Status)}", MainMenu.ToastKind.Success); await Refresh(); }
            }, Ui.Variant.Ghost, 0, 62));
        }

        var side = Ui.VBox(18, row);
        side.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        if (mine == null) { side.AddChild(Ui.Paragraph("No se ha encontrado la escudería asignada a tu usuario.")); return; }
        var f = mine.Finances;
        side.AddChild(SummaryCard("Finanzas", new[]
        {
            ("Caja", Ui.Money(f.Balance)),
            ("Presupuesto de fichajes", Ui.Money(f.TransferBudget)),
            ("Presupuesto de desarrollo", Ui.Money(f.DevelopmentBudget)),
            ("Nómina de pilotos disponible", Ui.Money(f.DriverPayroll.Remaining)),
            ("Nómina de personal disponible", Ui.Money(f.StaffPayroll.Remaining) + " / sem."),
        }, "VER FINANZAS", () => Go(Page.Finances)));
        var myStaff = _staff.Where(s => s.LeagueTeamId == mine.Id).ToList();
        side.AddChild(SummaryCard("Personal", new[]
        {
            ("Pilotos en plantilla", $"{mine.DriverIds.Count} / 2"),
            ("Empleados", $"{myStaff.Count} / 6"),
            ("Pilotos", mine.DriverIds.Count == 0 ? "—" : string.Join(", ", mine.DriverIds.Select(DriverName))),
        }, "VER PLANTILLA", () => Go(Page.Personal)));
        if (_season is { } season)
        {
            var me = season.Teams.FirstOrDefault(t => t.Id == mine.TeamId);
            side.AddChild(SummaryCard("Temporada", new[]
            {
                ("Carreras", $"{season.Races.Count} / {season.Calendar.Count}"),
                ("Constructores", me == null ? "—" : $"{me.Position}º · {me.Points} pts"),
                ("Líder", season.Teams.FirstOrDefault() is { } lead ? $"{Team(lead.Id)?.Name} · {lead.Points} pts" : "—"),
            }, "CLASIFICACIÓN", () => Go(Page.Standings)));
        }
    }

    private string DriverName(string driverId) =>
        _drivers.FirstOrDefault(d => d.DriverId == driverId) is { } d ? $"{d.Identity.FirstName[..1]}. {d.Identity.LastName}" : driverId;

    private static Control SummaryCard(string title, IEnumerable<(string Label, string Value)> rows, string action, Action onPressed)
    {
        var card = Ui.Card();
        var v = Ui.VBox(8, card);
        var head = Ui.HBox(10, v);
        head.AddChild(Ui.Expand(Ui.Title(title, 26)));
        head.AddChild(Ui.Button(action + "  ›", onPressed, Ui.Variant.Ghost, 0, 52));
        foreach (var (label, value) in rows)
        {
            var h = Ui.HBox(10, v);
            h.AddChild(Ui.Expand(Ui.Label(label, 20, Ui.TextSecondary)));
            h.AddChild(Ui.Label(value, 21, Ui.Text, Ui.Bold));
        }
        return card;
    }

    // ---------- Finanzas ----------

    private void BuildFinances()
    {
        var mine = MyTeam;
        if (mine == null) { _body.AddChild(Ui.Paragraph("No hay datos financieros disponibles todavía.")); return; }
        var f = mine.Finances;
        _body.AddChild(Ui.Title($"Finanzas — {Team(mine.TeamId)?.Name}", 32));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 18);
        _body.AddChild(grid);
        grid.AddChild(MoneyCard("Caja", f.Balance, "Lo que dejan las carreras: ingresos menos gastos de cada Gran Premio."));
        grid.AddChild(MoneyCard("Presupuesto de fichajes", f.TransferBudget, "Para pujar por pilotos en las subastas."));
        grid.AddChild(MoneyCard("Presupuesto de desarrollo", f.DevelopmentBudget, "Para desarrollar las piezas del coche."));
        grid.AddChild(PayrollCard("Nómina de pilotos", f.DriverPayroll, "por temporada"));
        grid.AddChild(PayrollCard("Nómina de personal", f.StaffPayroll, "por semana"));
        BuildRaceFinances(mine);
    }

    private static Control MoneyCard(string title, long amount, string note)
    {
        var card = Ui.Card();
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(8, card);
        v.AddChild(Ui.Caption(title, 18));
        v.AddChild(Ui.Label(Ui.Money(amount), 44, Ui.Text, Ui.Black));
        v.AddChild(Ui.Paragraph(note, 18, Ui.TextMuted));
        return card;
    }

    private static Control PayrollCard(string title, Payroll p, string period)
    {
        var card = Ui.Card();
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(8, card);
        v.AddChild(Ui.Caption($"{title} ({period})", 18));
        v.AddChild(Ui.Label(Ui.Money(p.Remaining) + " restante", 40, Ui.Text, Ui.Black));
        double used = p.Available > 0 ? (double)p.Committed / p.Available : 0;
        v.AddChild(Ui.Meter(used, used > 0.9 ? Ui.Danger : used > 0.7 ? Ui.Warning : Ui.Success, 0, 14));
        var h = Ui.HBox(10, v);
        h.AddChild(Ui.Expand(Ui.Label($"Comprometida: {Ui.Money(p.Committed)}", 19, Ui.TextSecondary)));
        h.AddChild(Ui.Label($"Disponible: {Ui.Money(p.Available)}", 19, Ui.TextSecondary));
        return card;
    }
}
