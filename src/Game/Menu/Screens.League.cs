using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The league, laid out for phones (as Motorsport Manager Mobile / F1 Clash): a slim header with your
/// money, the page, and a bottom bar of five icons: Paddock (home), Coche, Equipo, Campeonato and Sede.
/// Sections with several pages show a segmented control at the top instead of stacking everything.
/// </summary>
public partial class LeagueScreen : MenuScreen
{
    public enum Page { Report, Preseason, Summary, Messages, Calendar, Cars, Personal, Standings, Market, Auctions, Finances, Factory, Facilities, Rules, Drivers, Sponsors, Livery, DriverMarket, Board, Academy }

    /// <summary>
    /// The six sections of the bottom bar, each with its pages (the first one opens by default). The driver
    /// auction is not among them: while it runs it is the only screen of the league, and afterwards it is gone.
    /// </summary>
    private static readonly (string Name, string Icon, Page[] Pages)[] Sections =
    {
        ("Paddock", "home", new[] { Page.Summary, Page.Messages, Page.Report, Page.Preseason }),
        ("Coche", "car", new[] { Page.Cars, Page.Factory, Page.Livery }),
        ("Equipo", "users", new[] { Page.Drivers, Page.Academy, Page.Personal }),
        ("Mercado", "market", new[] { Page.DriverMarket, Page.Market }),
        ("Campeonato", "trophy", new[] { Page.Calendar, Page.Standings, Page.Rules }),
        ("Sede", "factory", new[] { Page.Facilities, Page.Sponsors, Page.Finances, Page.Board }),
    };

    private static string PageName(Page p) => p switch
    {
        Page.Cars => "Piezas",
        Page.Factory => "Fábrica",
        Page.Drivers => "Pilotos",
        Page.Personal => "Personal",
        Page.Academy => "Academia",
        Page.Market => "Personal",
        Page.DriverMarket => "Pilotos",
        Page.Auctions => "Subastas",
        Page.Calendar => "Calendario",
        Page.Standings => "Clasificación",
        Page.Rules => "Reglamento",
        Page.Facilities => "Instalaciones",
        Page.Finances => "Finanzas",
        Page.Sponsors => "Patrocinios",
        Page.Livery => "Pintura",
        Page.Messages => "Mensajes",
        Page.Preseason => "Pretemporada",
        Page.Report => "Informe",
        Page.Board => "Junta",
        _ => "Paddock",
    };

    private readonly string _leagueId;
    private Page _page;
    private LeagueResponse? _league;
    private List<LeagueTeamResponse> _leagueTeams = new();
    private List<TeamResponse> _teams = new();
    private List<ParticipantResponse> _participants = new();
    private List<LeagueStaffMarketItemResponse> _staff = new();
    /// <summary>The staff auctions of the free members, by member id.</summary>
    private Dictionary<string, StaffAuctionResponse> _staffAuctions = new();
    private List<LeagueDriverResponse> _drivers = new();
    private List<DriverAuctionResponse> _auctions = new();
    private SeasonResponse? _season;
    private EraResponse? _era;
    private TimelineResponse? _timeline;
    private VBoxContainer _body = null!;

    public LeagueScreen(string leagueId, Page page = Page.Summary)
    {
        _leagueId = leagueId;
        _page = page;
    }

    public override string? LeagueId => _leagueId;

    /// <summary>The league has its own single-row header (with the menu in it): the app's would take a row from every page.</summary>
    public override bool ShowHeader => false;

    private LeagueTeamResponse? MyTeam => _leagueTeams.FirstOrDefault(t => t.AssignedPlayerId == Menu.User?.UserId);
    private TeamResponse? Team(string? teamId) => _teams.FirstOrDefault(t => t.Id == teamId);
    private TeamResponse? TeamOfLeagueTeam(string? leagueTeamId) => Team(_leagueTeams.FirstOrDefault(t => t.Id == leagueTeamId)?.TeamId);

    /// <summary>When the league's data was last loaded, and whether something changed since (a realtime event).</summary>
    private DateTime _loadedAt = DateTime.MinValue;
    private bool _stale = true;
    /// <summary>Changing tabs reuses the data loaded this long ago; older, it reloads in the background.</summary>
    private const double CacheSeconds = 45;
    /// <summary>The real teams (branding, names) never change: loaded once per run.</summary>
    private static List<TeamResponse>? _teamCatalog;
    private int _refreshId;

    private bool Fresh => _league != null && !_stale && (DateTime.UtcNow - _loadedAt).TotalSeconds < CacheSeconds;

    /// <summary>
    /// Loads everything the league pages show, in two waves of parallel requests (the second needs your team):
    /// three round trips instead of one per request.
    /// </summary>
    private static bool _serverCatalog;

    public override async Task Refresh()
    {
        int id = ++_refreshId;
        _stale = false;
        string? myId = MyTeam?.Id;
        // Online: the staff catalog as the server has it (the real people are edited in Supabase), once a session.
        if (!Menu.Api.IsLocal && !_serverCatalog && (await Menu.Api.GetStaffCatalog()).Value is { Count: > 0 } catalog)
        {
            LocalGameApi.UseCatalog(catalog);
            _serverCatalog = true;
        }
        var leagueT = Menu.Call(Menu.Api.GetLeague(_leagueId));
        var teamsT = Menu.Call(Menu.Api.GetLeagueTeams(_leagueId));
        var catalogT = _teamCatalog != null ? Task.FromResult<List<TeamResponse>?>(_teamCatalog) : Menu.Call(Menu.Api.GetTeams());
        var participantsT = Menu.Call(Menu.Api.GetParticipants(_leagueId));
        var staffT = Menu.Call(Menu.Api.GetStaffMarket(_leagueId));
        var driversT = Menu.Call(Menu.Api.GetLeagueDrivers(_leagueId), false);
        var seasonT = Menu.Call(Menu.Api.GetSeason(_leagueId), false);
        var carsT = Menu.Call(Menu.Api.GetLeagueCars(_leagueId), false);
        var auctionsT = Menu.Call(Menu.Api.GetStaffAuctions(_leagueId, myId), false);
        await Task.WhenAll(leagueT, teamsT, catalogT, participantsT, staffT, driversT, seasonT, carsT, auctionsT);
        if (id != _refreshId) return; // a newer load is under way
        _league = leagueT.Result;
        if (_league == null) { Menu.Go(new HomeScreen()); return; }
        if (_league.Status == LeagueStatus.Waiting) { Menu.Go(new LobbyScreen(_leagueId)); return; }
        _leagueTeams = teamsT.Result ?? new();
        _teams = catalogT.Result ?? new();
        if (_teams.Count > 0) _teamCatalog = _teams;
        _participants = participantsT.Result ?? new();
        _staff = staffT.Result ?? new();
        if (_staff.Count == 0) _staff = await Menu.Call(Menu.Api.GenerateStaff(_leagueId), false) ?? new();
        _drivers = driversT.Result ?? new();
        _staffAuctions = (auctionsT.Result ?? new()).ToDictionary(a => a.LeagueStaffId);
        _season = seasonT.Result;
        _cars = carsT.Result ?? new();
        CarDecals.UseLeague(_cars);

        if (AuctionPhase) _page = Page.Auctions;
        else if (_page == Page.Auctions) _page = Page.DriverMarket;
        var mine = MyTeam;
        var devT = mine != null ? Menu.Call(Menu.Api.GetDevelopment(_leagueId, mine.Id), false) : Task.FromResult<DevelopmentResponse?>(null);
        // The preseason (its decisions, the test; all season: the board's objective).
        var preT = mine != null && _league is { Status: LeagueStatus.Preseason or LeagueStatus.Season or LeagueStatus.Offseason }
            ? Menu.Call(Menu.Api.GetPreseason(_leagueId, mine.Id), false) : Task.FromResult<PreseasonResponse?>(null);
        var eraT = Menu.Call(Menu.Api.GetEra(_leagueId, mine?.Id), false);
        var timelineT = Menu.Call(Menu.Api.GetTimeline(_leagueId, mine?.Id), false);
        // The sponsors are on the Paddock too: which one's objective counts in the next Grand Prix.
        var sponsorsT = mine != null && _league.Status is (LeagueStatus.Preseason or LeagueStatus.Season) && _page != Page.Sponsors
            ? Menu.Call(Menu.Api.GetSponsors(_leagueId, mine.Id), false) : Task.FromResult<SponsorsResponse?>(null);
        await Task.WhenAll(devT, preT, eraT, timelineT, sponsorsT, LoadMessages(), LoadPageData());
        if (id != _refreshId) return;
        _dev = devT.Result;
        if (_page != Page.Sponsors) _sponsors = sponsorsT.Result;
        _preseason = preT.Result;
        _era = eraT.Result;
        _timeline = timelineT.Result;
        _loadedAt = DateTime.UtcNow;
        ArmRaceClock();
        Build();
        CheckReveals();
    }

    /// <summary>What only some pages need (sponsors, the transfer market, the auction).</summary>
    private async Task LoadPageData()
    {
        if (_page == Page.Sponsors) await LoadSponsors();
        if (_page == Page.DriverMarket) await LoadMarket();
        if (_page == Page.Academy) await LoadAcademy();
        if (_page == Page.Report) await LoadReport();
        if (AuctionPhase) await LoadAuctions();
    }

    /// <summary>A tab: shown at once from what is loaded (only its own extra data is fetched); if the data is old
    /// or something changed, it reloads behind it.</summary>
    private async Task Show()
    {
        if (_league == null) { await Refresh(); return; }
        bool fresh = Fresh;
        if (_page is Page.Sponsors or Page.DriverMarket or Page.Academy or Page.Report) await LoadPageData();
        Build();
        if (!fresh) await Refresh();
    }

    /// <summary>The league's first stage: until the driver auction ends, it is all there is.</summary>
    private bool AuctionPhase => _league?.Status == LeagueStatus.DriverAuction;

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
        // Something changed in the league: the next tab reloads behind the page.
        _stale = true;
        switch (message.Type)
        {
            case "DriverBidPlaced":
                if (message.Payload.TryGetProperty("bidderTeamId", out var bidder) && bidder.GetString() != MyTeam?.Id
                    && message.Payload.TryGetProperty("auction", out var a) && a.TryGetProperty("maskedCode", out var code))
                {
                    // Beaten in a dispute: say so, and reload so you can answer straight away.
                    bool beatenMe = message.Payload.TryGetProperty("beatenTeamId", out var beatenTeam) && beatenTeam.ValueKind == System.Text.Json.JsonValueKind.String && beatenTeam.GetString() == MyTeam?.Id;
                    bool disputed = a.TryGetProperty("disputed", out var dsp) && dsp.ValueKind == System.Text.Json.JsonValueKind.True;
                    Menu.Toast(beatenMe ? $"Te han superado en la disputa por Piloto #{code.GetString()}: puedes volver a pujar" : $"Nueva puja en Piloto #{code.GetString()}",
                        beatenMe ? MainMenu.ToastKind.Error : MainMenu.ToastKind.Info);
                    if (disputed && AuctionPhase) _ = Refresh();
                }
                break;
            case "StaffBidPlaced":
                // Only when it outbids you: the AI bids often, and every refresh would make it move again.
                if (message.Payload.TryGetProperty("leagueTeamId", out var sb) && sb.GetString() != MyTeam?.Id
                    && message.Payload.TryGetProperty("leagueStaffId", out var sid) && _staffAuctions.TryGetValue(sid.GetString() ?? "", out var was) && was.TopTeamId == MyTeam?.Id)
                {
                    var who = _staff.FirstOrDefault(x => x.Id == sid.GetString());
                    Menu.Toast($"Te han superado en la subasta de {(who != null ? StaffName(who) : "un miembro del personal")}", MainMenu.ToastKind.Error);
                    if (_page == Page.Market) _ = Refresh();
                }
                break;
            case "StaffAuctionsClosed":
                if (_page is Page.Market or Page.Personal) _ = Refresh();
                break;
            case "DriverAuctionRoundChanged":
            {
                // The round just closed gave its drivers away: yours first.
                int sold = 0;
                string? mineWon = null;
                if (message.Payload.TryGetProperty("awarded", out var aw) && aw.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var x in aw.EnumerateArray())
                    {
                        sold++;
                        if (x.TryGetProperty("teamId", out var tid) && tid.GetString() == MyTeam?.Id && x.TryGetProperty("driver", out var dn))
                            mineWon = mineWon == null ? dn.GetString() : $"{mineWon} y {dn.GetString()}";
                    }
                if (mineWon != null) Menu.Toast($"¡Has fichado a {mineWon}!", MainMenu.ToastKind.Success);
                int disputes = message.Payload.TryGetProperty("disputed", out var dsp) && dsp.ValueKind == System.Text.Json.JsonValueKind.Array ? dsp.GetArrayLength() : 0;
                if (disputes > 0) Menu.Toast($"{disputes} piloto{(disputes == 1 ? "" : "s")} en disputa: se ve la puja más alta, supérala o se la lleva", MainMenu.ToastKind.Info);
                if (message.Payload.TryGetProperty("round", out var round))
                    Menu.Toast(sold > 0 ? $"Comienza la ronda {round.GetInt32()} · {sold} piloto{(sold == 1 ? "" : "s")} adjudicado{(sold == 1 ? "" : "s")}" : $"Comienza la ronda {round.GetInt32()}");
                _ = Refresh();
                break;
            }
            case "CarPresented":
                if (message.Payload.TryGetProperty("teamId", out var shown) && shown.GetString() is { } presenter && presenter != MyTeam?.TeamId)
                {
                    Menu.Toast($"{Team(presenter)?.Name} ha presentado su coche", MainMenu.ToastKind.Info);
                    if (_page == Page.Preseason) _ = Refresh();
                }
                break;
            case "PreseasonTestDay":
                if (message.Payload.TryGetProperty("day", out var testDay)) Menu.Toast($"Test de pretemporada: tiempos del día {testDay.GetInt32()}", MainMenu.ToastKind.Info);
                if (_page == Page.Preseason) _ = Refresh();
                break;
            case "PartsBuilt":
                if (message.Payload.TryGetProperty("leagueTeamId", out var lt) && lt.GetString() == MyTeam?.Id)
                    Menu.Toast("Piezas nuevas en el almacén: ve a Coches para montarlas", MainMenu.ToastKind.Success);
                break;
            case "RuleVoteCast":
                if (_page == Page.Rules || _endPage == 3) _ = Refresh();
                break;
            case "RuleVoteClosed":
                if (message.Payload.TryGetProperty("name", out var norm) && message.Payload.TryGetProperty("approved", out var passed))
                    Menu.Toast($"{(passed.GetBoolean() ? "Norma aprobada" : "Norma rechazada")}: {norm.GetString()}", MainMenu.ToastKind.Info);
                break;
            case "EraEnding":
                Menu.Toast("La FIA cambiará el reglamento: la próxima temporada será la última con este", MainMenu.ToastKind.Info);
                break;
            case "EraVoteClosed":
                if (message.Payload.TryGetProperty("eraId", out var era)) Menu.Toast($"Nueva era votada: {Eras.Get(era.GetString()).Name}. ¡Prepara el coche!", MainMenu.ToastKind.Success);
                break;
            case "EraChanged":
                if (message.Payload.TryGetProperty("eraId", out var changed)) Menu.Toast($"Empieza la {Eras.Get(changed.GetString()).Name}", MainMenu.ToastKind.Success);
                break;
            case "MessageReceived":
                if (message.Payload.TryGetProperty("leagueTeamId", out var mt) && mt.GetString() == MyTeam?.Id)
                {
                    Menu.Toast("Tienes un mensaje nuevo de tu equipo", MainMenu.ToastKind.Info);
                    _ = ReloadMessages();
                }
                break;
            case "RaceLobbyChanged":
                OnLobbyChanged(message.Payload);
                break;
            case "RaceScheduled":
                Menu.Toast("Gran Premio adelantado: la sala previa se abre en breve");
                _ = Refresh();
                break;
            case "RaceResultRecorded":
                if (message.Payload.TryGetProperty("round", out var r)) Menu.Toast($"Resultado de la ronda {r.GetInt32()} guardado: el informe de los ingenieros está en Paddock › Informe", MainMenu.ToastKind.Success);
                _report = null;
                if (_page == Page.Report) _ = Refresh();
                break;
            case "DriverAuctionsResolved":
                Menu.Toast("Subasta resuelta: ya conoces a tus pilotos y se abre el mercado de fichajes", MainMenu.ToastKind.Success);
                _ = Refresh();
                break;
            case "TransferOffered":
                if (message.Payload.TryGetProperty("sellerTeamId", out var st) && st.GetString() == MyTeam?.Id)
                {
                    Menu.Toast("Te han hecho una oferta por un piloto: míralo en Mercado › Pilotos");
                    if (_page == Page.DriverMarket) _ = Refresh();
                }
                break;
            case "TransferAnswered":
                if (message.Payload.TryGetProperty("buyerTeamId", out var bt) && bt.GetString() == MyTeam?.Id
                    && message.Payload.TryGetProperty("status", out var status))
                {
                    Menu.Toast(status.GetString() == TransferStatus.Accepted ? "¡Han aceptado tu oferta! Ya es tu piloto" : "Han rechazado tu oferta",
                        status.GetString() == TransferStatus.Accepted ? MainMenu.ToastKind.Success : MainMenu.ToastKind.Info);
                    _ = Refresh();
                }
                break;
        }
    }

    private async Task ReloadMessages()
    {
        await LoadMessages();
        if (_page is Page.Summary or Page.Messages) Build();
    }

    private void Build()
    {
        if (_page != Page.Livery) { CarLivery.EndPreview(); _livLoaded = false; }
        // Rebuilding the page (after a tap, a refresh) keeps where its list was scrolled to.
        int keep = _builtPage == _page ? FindChildren("*", "ScrollContainer", true, false).OfType<ScrollContainer>().Select(x => x.ScrollVertical).DefaultIfEmpty(0).Max() : 0;
        // The inbox has two (the list and the open message): each goes back to its own place.
        var inbox = _builtPage == Page.Messages && _page == Page.Messages
            ? FindChildren("Mail*", "ScrollContainer", true, false).OfType<ScrollContainer>().ToDictionary(x => x.Name.ToString(), x => x.ScrollVertical) : null;
        _builtPage = _page;
        KeepCampus();
        Ui.Clear(this);
        AddChild(BuildHeader());
        _body = Ui.VBox(16);
        if (AuctionPhase)
        {
            // Everyone starts from the same place: no car, team or money screens until the drivers are shared out.
            _page = Page.Auctions;
            AddChild(BuildAuctionStage());
            // How the auction works: step by step, by itself the first time ("?" opens it again).
            Tutorial.ShowOnce(Menu, Tutorial.AuctionId, "Subasta de pilotos", Tutorial.Auction);
            return;
        }
        if (_page == Page.Auctions) _page = Page.DriverMarket;
        // The season is over: its champions and prizes come first, the first time.
        if (Celebrating())
        {
            AddChild(BuildSeasonEnd());
            return;
        }
        var section = Sections.First(x => x.Pages.Contains(_page));
        // The preseason's tab goes away once the season is under way, and the race report waits for the league's first race.
        var tabs = section.Pages.Where(p => p != Page.Preseason || p == _page || _league?.Status is not (LeagueStatus.Season or LeagueStatus.Offseason or LeagueStatus.Closed))
            .Where(p => p != Page.Report || p == _page || _league?.SeasonNumber > 1 || _season?.Races.Count > 0).ToArray();
        if (tabs.Length > 1) AddChild(BuildTabs(tabs));
        if (_page == Page.Summary) AddChild(BuildPaddock());
        else if (_page == Page.Facilities) AddChild(BuildHq());
        else if (_page == Page.Cars) AddChild(BuildCarStage());
        else if (_page == Page.Livery) AddChild(BuildLiveryPage());
        else if (_page == Page.Drivers) AddChild(BuildDrivers());
        else if (_page == Page.Sponsors) AddChild(BuildSponsorStage());
        else if (_page == Page.Standings) AddChild(BuildStandings());
        else if (_page == Page.Rules) AddChild(BuildRules());
        else if (_page == Page.Messages) AddChild(BuildMessagesPage());
        else if (_page == Page.Preseason && MyTeam != null && _preseason?.Test != null) AddChild(BuildPreseasonPage());
        else AddChild(Ui.Scroll(_body));
        AddChild(BuildNav());
        if (keep > 0) RestoreScroll(keep, inbox);
        switch (_page)
        {
            case Page.Factory: BuildFactoryPage(); break;
            case Page.Messages: break;
            case Page.Preseason when MyTeam == null || _preseason?.Test == null: BuildPreseason(); break;
            case Page.Report: BuildReport(); break;
            case Page.Board: BuildBoard(); break;
            case Page.Facilities: break;
            case Page.Personal: BuildPersonal(); break;
            case Page.Academy: BuildAcademy(); break;
            case Page.Market: BuildMarket(); break;
            case Page.DriverMarket: BuildDriverMarket(); break;
            case Page.Finances: BuildFinances(); break;
            case Page.Sponsors: break;
            case Page.Calendar: BuildCalendar(); break;
            case Page.Standings: break;
            case Page.Cars: break;
            case Page.Summary: break;
            default: break;
        }
    }

    private Page? _builtPage;

    private async void RestoreScroll(int value, Dictionary<string, int>? named = null)
    {
        // The new content has no size until it is laid out: wait for that, then put the list back.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!IsInsideTree()) return;
        foreach (var sc in FindChildren("*", "ScrollContainer", true, false).OfType<ScrollContainer>()) sc.ScrollVertical = named == null ? value : named.GetValueOrDefault(sc.Name.ToString());
    }

    /// <param name="back">Where the arrow goes (null = out of the league).</param>
    /// <param name="status">What stands for the league's status pill (null = its status).</param>
    private Control BuildHeader(Action? back = null, Control? status = null)
    {
        var h = Ui.HBox(18);
        h.AddChild(Ui.Button("‹", back ?? (() => Menu.Go(new HomeScreen())), Ui.Variant.Ghost, 64, 60));
        var name = Ui.Title(_league!.Name, 30);
        // A long name is cut with dots instead of pushing the money off the screen.
        float wide = Ui.Wide.GetStringSize(name.Text, fontSize: (int)(30 * 0.72f)).X + 4;
        name.CustomMinimumSize = new Vector2(Mathf.Min(wide, 460), 0);
        if (wide > 460) { name.ClipText = true; name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; }
        h.AddChild(name);
        h.AddChild(Ui.Label($"T{_league.SeasonNumber} · {Eras.Get(_league.EraId).Name}", 20, Ui.TextSecondary, Ui.Bold));
        h.AddChild(status ?? HomeScreen.StatusPill(_league.Status));
        h.AddChild(Ui.Spacer());
        h.AddChild(new UpdateBadge());
        if (MyTeam is { } mine && Team(mine.TeamId) is { } t)
        {
            h.AddChild(Ui.TeamTag(t.Branding.Abbreviation, t.Branding.PrimaryColor, t.Name, 22));
            h.AddChild(MoneyPill("CAJA", mine.Finances.Balance, Ui.Success));
            h.AddChild(MoneyPill("DESARROLLO", mine.Finances.DevelopmentBudget, Ui.Secondary));
        }
        if (Menu.User is { } u) h.AddChild(new AvatarView(u.FullName, u.Avatar, 52));
        h.AddChild(Ui.Button("MENÚ", Menu.OpenSettings, Ui.Variant.Ghost, 120, 60));
        return h;
    }

    /// <summary>Money always in sight (as the currencies of a mobile game).</summary>
    private static Control MoneyPill(string label, long amount, Color color)
    {
        var card = Ui.Card(new Color(color, 0.12f), new Color(color, 0.5f), 14, 6);
        card.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var v = Ui.VBox(1, card);
        v.AddChild(Ui.Label(label, 14, Ui.TextSecondary, Ui.Bold));
        v.AddChild(Ui.Label(Ui.Money(amount), 22, color, Ui.Bold));
        return card;
    }

    /// <summary>The bottom bar: six big icon buttons.</summary>
    private Control BuildNav()
    {
        var bar = Ui.Card(new Color(0.05f, 0.07f, 0.1f, 0.98f), Ui.Border, 10, 4);
        var h = Ui.HBox(6, bar);
        var current = Sections.First(x => x.Pages.Contains(_page));
        foreach (var section in Sections)
        {
            bool active = section.Name == current.Name;
            var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 84), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            {
                var box = Ui.Box(active ? new Color(Ui.Primary, 0.16f) : st == "hover" ? new Color(1, 1, 1, 0.05f) : new Color(0, 0, 0, 0), 10, 6, 6);
                if (active) { box.BorderColor = Ui.Primary; box.BorderWidthTop = 4; }
                b.AddThemeStyleboxOverride(st, box);
            }
            var v = Ui.VBox(2);
            v.MouseFilter = MouseFilterEnum.Ignore;
            v.SetAnchorsPreset(LayoutPreset.FullRect);
            v.Alignment = BoxContainer.AlignmentMode.Center;
            var icon = new TextureRect
            {
                Texture = GD.Load<Texture2D>($"res://assets/ui/icons/{section.Icon}.png"),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(0, 38),
                Modulate = active ? Ui.Text : Ui.TextSecondary,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            v.AddChild(icon);
            var label = Ui.Label(section.Name.ToUpperInvariant(), 16, active ? Ui.Text : Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Center);
            label.MouseFilter = MouseFilterEnum.Ignore;
            v.AddChild(label);
            int badge = Badge(section.Name);
            if (badge > 0)
            {
                var dot = Ui.Card(Ui.Primary, Ui.Primary, 8, 0);
                dot.MouseFilter = MouseFilterEnum.Ignore;
                dot.AddChild(Ui.Label(badge.ToString(), 14, Colors.White, Ui.Bold, HorizontalAlignment.Center));
                dot.SetAnchorsPreset(LayoutPreset.CenterTop);
                dot.OffsetLeft = 22; dot.OffsetTop = 6;
                b.AddChild(v);
                b.AddChild(dot);
            }
            else b.AddChild(v);
            var target = section.Pages[0];
            b.Pressed += () => Go(target);
            h.AddChild(b);
        }
        return bar;
    }

    /// <summary>The section's pages as a segmented control.</summary>
    private Control BuildTabs(Page[] pages)
    {
        var h = Ui.HBox(8);
        foreach (var p in pages)
        {
            var chip = Ui.Chip(PageName(p).ToUpperInvariant(), p == _page, () => Go(p), 220);
            chip.CustomMinimumSize = new Vector2(220, 60);
            h.AddChild(chip);
        }
        return h;
    }

    private void Go(Page page)
    {
        // Leaving the sponsors (or tapping their tab again) closes what was open there.
        if (_page == Page.Sponsors) _sponsorSel = null;
        _page = page;
        _ = Show();
    }

    private string DriverName(string driverId) =>
        _drivers.FirstOrDefault(d => d.DriverId == driverId) is { } d ? $"{d.Identity.FirstName[..1]}. {d.Identity.LastName}" : driverId;
}
