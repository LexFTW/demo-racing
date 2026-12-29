using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The lobby before a live Grand Prix (online leagues). It opens by itself
/// <see cref="LocalGameApi.LobbyMinutes"/> minutes before the start while the manager is in the league,
/// and from the Paddock card until the race: the circuit, the countdown, his drivers, the decisions still
/// open, and who of the other managers is in the lobby and ready. At zero the race starts for everyone in it.
/// Test leagues also get a "bring the Grand Prix forward" button on the Paddock.
/// </summary>
public partial class LeagueScreen
{
    /// <summary>Lobbies already opened by themselves this session (league:round), so closing one keeps it closed.</summary>
    private static readonly HashSet<string> LobbiesShown = new();

    private Control? _lobby;
    private RaceLobbyResponse? _lobbyState;
    private bool _ready;
    private bool _launching;
    /// <summary>Engine time (s) when today's Grand Prix starts, from the timeline's countdown.</summary>
    private double? _raceStartAt;
    private double _lobbyPing;

    private static double Now => Time.GetTicksMsec() / 1000.0;

    private int SecondsToStart => _raceStartAt is { } at ? (int)Math.Ceiling(at - Now) : int.MaxValue;

    private string LobbyKey => $"{_leagueId}:{_timeline?.NextGpRound}";

    /// <summary>Called after loading the timeline: starts the local countdown to the race.</summary>
    private void ArmRaceClock()
    {
        _raceStartAt = _timeline is { LiveRace: true, RaceToday: true, RaceStartsIn: { } s } && _league?.Status == LeagueStatus.Season && MyTeam != null
            ? Now + s
            : null;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (_raceStartAt == null) return;
        int left = SecondsToStart;
        // The lobby comes up by itself in its last minutes (once per Grand Prix).
        if (_lobby == null && left <= LocalGameApi.LobbyMinutes * 60 && !AuctionPhase && LobbiesShown.Add(LobbyKey)) ShowRaceLobby();
        if (_lobby == null || !GodotObject.IsInstanceValid(_lobby)) { _lobby = null; return; }
        if (_countdown != null && GodotObject.IsInstanceValid(_countdown)) PaintClock(left);
        // Keep the place in the lobby (and see the others) every 10 s.
        if (Now - _lobbyPing > 10) { _lobbyPing = Now; _ = Ping(); }
        if (left <= 0 && !_launching) { _launching = true; StartRace(); }
    }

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

    private Label? _countdown;
    private Label? _countdownCaption;
    private Button? _goButton;
    private VBoxContainer? _managers;
    private Button? _readyButton;

    /// <summary>Opens the lobby (the Paddock card, or by itself at its time).</summary>
    private void ShowRaceLobby(bool fromCard = false)
    {
        if (_lobby != null && GodotObject.IsInstanceValid(_lobby)) return;
        if (NextRound is not { } round || MyTeam is not { } mine) return;
        LobbiesShown.Add(LobbyKey);
        _launching = SecondsToStart <= 0 && !fromCard;
        var root = new Control { MouseFilter = MouseFilterEnum.Stop };
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _lobby = root;
        var team = Team(mine.TeamId);
        var color = team != null ? new Color(team.Branding.PrimaryColor) : Ui.Primary;
        root.AddChild(Backdrop(Ui.Background, color));

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (var (side, v) in new[] { ("left", 60), ("right", 60), ("top", 40), ("bottom", 36) }) margin.AddThemeConstantOverride($"margin_{side}", v);
        root.AddChild(margin);
        var col = Ui.VBox(22, margin);

        var top = Ui.HBox(18, col);
        top.AddChild(Ui.Label("MC", 38, Ui.Primary, Ui.Black));
        top.AddChild(Ui.Label($"{_league?.Name?.ToUpperInvariant()} · SALA PREVIA", 22, Ui.TextSecondary, Ui.Bold));
        if (_league?.TestMode == true) top.AddChild(Pill("LIGA DE PRUEBAS", Ui.Warning));
        top.AddChild(Ui.Spacer());
        top.AddChild(Ui.Button("SALIR", () => CloseLobby(true), Ui.Variant.Ghost, 180, 70));

        var cols = Ui.HBox(26, col);
        cols.SizeFlagsVertical = SizeFlags.ExpandFill;

        // The Grand Prix and the countdown.
        var gp = Ui.VBox(14, cols);
        gp.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        gp.SizeFlagsStretchRatio = 1.25f;
        gp.AddChild(Ui.Label($"RONDA {round.Round} DE {_season?.Calendar.Count} · {round.Country.ToUpperInvariant()}", 22, color.Luminance < 0.25f ? Ui.TextSecondary : color, Ui.Bold));
        var name = Ui.Label(round.Name, 60, Ui.Text, Ui.Black);
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        name.CustomMinimumSize = new Vector2(300, 0);
        gp.AddChild(name);
        gp.AddChild(new TrackOutline(TrackLibrary.Get(round.TrackId)) { CustomMinimumSize = new Vector2(0, 200), SizeFlagsVertical = SizeFlags.ExpandFill });
        var clock = Ui.HBox(20, gp);
        _countdown = Ui.Label("--:--", 110, Ui.Text, Ui.Black);
        clock.AddChild(_countdown);
        var cv = Ui.VBox(2, clock);
        cv.Alignment = BoxContainer.AlignmentMode.Center;
        _countdownCaption = Ui.Label("PARA LA SALIDA", 22, Ui.TextSecondary, Ui.Bold);
        cv.AddChild(_countdownCaption);
        cv.AddChild(Ui.Label($"Salida a las {_timeline?.RaceStartsAt}", 22, Ui.TextMuted));
        _goButton = Ui.Button("IR AL GRAN PREMIO  ›", StartRace, Ui.Variant.Primary, 0, 96);
        _goButton.AddThemeFontSizeOverride("font_size", 28);
        gp.AddChild(_goButton);

        // My team: the drivers and the decisions still open.
        var mid = Ui.Card(Ui.Panel, Ui.Border, 26, 22);
        mid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        cols.AddChild(mid);
        var mv = Ui.VBox(16, mid);
        mv.AddChild(Ui.Caption("Tu equipo", 20));
        foreach (var id in mine.DriverIds)
        {
            if (_drivers.FirstOrDefault(d => d.DriverId == id || d.Id == id) is not { } d) continue;
            var row = Ui.HBox(16, mv);
            row.AddChild(DriverPhoto(d, mine.TeamId, 96));
            var dv = Ui.VBox(2, row);
            dv.Alignment = BoxContainer.AlignmentMode.Center;
            dv.AddChild(Ui.Label(FullName(d), 28, Ui.Text, Ui.Bold));
            dv.AddChild(Ui.Label(d.Role == 1 ? "Primer piloto" : d.Role == 2 ? "Segundo piloto" : "Piloto", 20, Ui.TextSecondary));
        }
        if (_sponsors is { Contracts.Count: > 0 })
        {
            // Whose objective they race for: until the lights go out.
            var goals = Ui.VBox(8, mv);
            void PaintGoals()
            {
                if (!GodotObject.IsInstanceValid(goals) || _sponsors is not { } sp) return;
                Ui.Clear(goals);
                goals.AddChild(TargetHead(sp));
                goals.AddChild(TargetPicker(PaintGoals));
            }
            PaintGoals();
        }
        mv.AddChild(Ui.Spacer(false));
        var open = PendingMessages.Count(m => m.Kind == "pre");
        if (open > 0)
        {
            var warn = Ui.Paragraph($"Te queda{(open > 1 ? "n" : "")} {open} decisi{(open > 1 ? "ones" : "ón")} antes de la carrera. Si no decides, se aplica la opción por defecto.", 21, Ui.Warning);
            mv.AddChild(warn);
            mv.AddChild(Ui.Button("DECIDIR AHORA", () => { CloseLobby(false); Go(Page.Messages); }, Ui.Variant.Secondary, 0, 80));
        }
        else mv.AddChild(Ui.Paragraph("Todo decidido. El coche y los pilotos salen como los tienes ahora.", 21, Ui.TextSecondary));

        // The other managers.
        var right = Ui.Card(Ui.Panel, Ui.Border, 26, 22);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        cols.AddChild(right);
        var rv = Ui.VBox(14, right);
        rv.AddChild(Ui.Caption("Managers en la sala", 20));
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        rv.AddChild(scroll);
        _managers = Ui.VBox(10);
        _managers.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_managers);
        _readyButton = Ui.Button("ESTOY LISTO", () => { _ready = !_ready; PaintReady(); _ = Ping(); }, Ui.Variant.Success, 0, 86);
        rv.AddChild(_readyButton);

        Menu.AddChild(root);
        PaintClock(SecondsToStart);
        PaintReady();
        PaintManagers();
        _lobbyPing = Now;
        _ = Ping();
    }

    private void CloseLobby(bool leave)
    {
        if (_lobby != null && GodotObject.IsInstanceValid(_lobby)) _lobby.QueueFree();
        _lobby = null;
        _countdown = null;
        if (leave && MyTeam is { } mine) _ = Menu.Api.EnterRaceLobby(_leagueId, new RaceLobbyRequest { LeagueTeamId = mine.Id, Leave = true });
    }

    private void PaintClock(int left)
    {
        if (_countdown == null) return;
        bool live = left <= 0;
        int s = Math.Max(0, left);
        _countdown.Text = live ? "¡YA!" : $"{s / 60:00}:{s % 60:00}";
        _countdown.AddThemeColorOverride("font_color", live ? Ui.Success : s <= 60 ? Ui.Warning : Ui.Text);
        if (_countdownCaption != null) _countdownCaption.Text = live ? "LUCES FUERA" : "PARA LA SALIDA";
        if (_goButton != null)
        {
            _goButton.Disabled = !live;
            _goButton.Text = live ? "IR AL GRAN PREMIO  ›" : "LA SALIDA AÚN NO SE HA DADO";
        }
    }

    private void PaintReady()
    {
        if (_readyButton == null || !GodotObject.IsInstanceValid(_readyButton)) return;
        _readyButton.Text = _ready ? "✓  LISTO" : "ESTOY LISTO";
    }

    private void PaintManagers()
    {
        if (_managers == null || !GodotObject.IsInstanceValid(_managers)) return;
        Ui.Clear(_managers);
        var state = _lobbyState;
        if (state == null) { _managers.AddChild(Ui.Label("Cargando…", 20, Ui.TextMuted)); return; }
        foreach (var m in state.Managers)
        {
            var team = Team(m.TeamId);
            var row = Ui.HBox(14, _managers);
            var bar = new ColorRect { Color = team != null ? new Color(team.Branding.PrimaryColor) : Ui.SurfaceLight, CustomMinimumSize = new Vector2(8, 64) };
            row.AddChild(bar);
            row.AddChild(new AvatarView(m.Name, m.Avatar, 56));
            var v = Ui.VBox(0, row);
            v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            v.Alignment = BoxContainer.AlignmentMode.Center;
            v.AddChild(Ui.Label(m.PlayerId == Menu.User?.UserId ? $"{m.Name} (tú)" : m.Name, 22, m.Present ? Ui.Text : Ui.TextMuted, Ui.Bold));
            v.AddChild(Ui.Label(team?.Name ?? "", 18, Ui.TextSecondary));
            var pill = Pill(m.Ready ? "LISTO" : m.Present ? "EN LA SALA" : "FUERA", m.Ready ? Ui.Success : m.Present ? Ui.Secondary : Ui.TextMuted);
            pill.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(pill);
        }
        if (state.AiTeams > 0)
            _managers.AddChild(Ui.Label($"+ {state.AiTeams} escuderías de la IA", 20, Ui.TextMuted));
    }

    /// <summary>Keeps my place in the lobby (with my ready state) and reads who else is there.</summary>
    private async Task Ping()
    {
        if (MyTeam is not { } mine || _lobby == null) return;
        var r = await Menu.Api.EnterRaceLobby(_leagueId, new RaceLobbyRequest { LeagueTeamId = mine.Id, Ready = _ready });
        if (r.IsSuccess) { _lobbyState = r.Value; PaintManagers(); }
        else if (await Menu.Api.GetRaceLobby(_leagueId) is { IsSuccess: true } g) { _lobbyState = g.Value; PaintManagers(); }
    }

    private void OnLobbyChanged(JsonElement payload)
    {
        if (_lobby == null) return;
        try
        {
            _lobbyState = payload.Deserialize<RaceLobbyResponse>(DemoRacing.Online.Json.Options);
            PaintManagers();
        }
        catch (JsonException) { _ = Ping(); }
    }

    /// <summary>The start: off to the Grand Prix (open decisions first take their default).</summary>
    private void StartRace()
    {
        if (SecondsToStart > 0 || NextRound is not { } round || MyTeam is not { } mine || _league == null) return;
        CloseLobby(false);
        // Online: the server runs the weekend, the race scene joins it.
        string? live = _timeline?.LiveRace == true ? mine.Id : null;
        GoToRace(() => Menu.LaunchRace(_leagueId, mine.TeamId, Lineup(), round.TrackId, round.Round, Cars(), _league.EraId, Trained(), live));
    }

    // ---------- Test leagues ----------

    /// <summary>Test leagues, for their creator: bring the next Grand Prix to a few minutes from now.</summary>
    private Control? TestTools()
    {
        if (_league is not { TestMode: true } league || league.OwnerId != Menu.User?.UserId || league.Status == LeagueStatus.Waiting) return null;
        var card = Ui.Card(new Color(0.07f, 0.098f, 0.137f, 0.96f), new Color(Ui.Warning, 0.5f), 20, 12);
        var h = Ui.HBox(14, card);
        var t = Ui.VBox(0, h);
        t.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        t.AddChild(Ui.Label("LIGA DE PRUEBAS", 18, Ui.Warning, Ui.Bold));
        t.AddChild(Ui.Label("Adelanta el próximo GP: la sala previa se abre ya", 17, Ui.TextSecondary));
        Button soon = null!;
        soon = Ui.Button($"GP EN {LocalGameApi.TestRaceMinutes} MIN", async () =>
        {
            soon.Disabled = true;
            var r = await Menu.Call(Menu.Api.BringRaceForward(_leagueId, MyTeam?.Id, LocalGameApi.TestRaceMinutes));
            if (!IsInstanceValid(soon)) return;
            soon.Disabled = false;
            if (r != null)
            {
                LobbiesShown.Remove($"{_leagueId}:{r.NextGpRound}");
                Menu.Toast($"Gran Premio a las {r.RaceStartsAt}: la sala previa ya está abierta", MainMenu.ToastKind.Success);
                await Refresh();
            }
        }, Ui.Variant.Secondary, 240, 66);
        h.AddChild(soon);
        return card;
    }
}
