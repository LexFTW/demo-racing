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

    private Label? _countdown;
    private Label? _countdownCaption;
    private MeterBar? _countdownBar;
    /// <summary>The lobby's one button: ready while it counts down, off to the race once it starts.</summary>
    private Button? _goButton;
    private Label? _readyNote;
    private VBoxContainer? _managers;
    private Label? _managersHead;

    /// <summary>
    /// Opens the lobby (the Paddock card, or by itself at its time): a page like the league's others, over them, with
    /// the Grand Prix and its countdown, my team and its objective, and the managers.
    /// </summary>
    private void ShowRaceLobby(bool fromCard = false)
    {
        if (_lobby != null && GodotObject.IsInstanceValid(_lobby)) return;
        if (NextRound is not { } round || MyTeam is not { } mine) return;
        LobbiesShown.Add(LobbyKey);
        _launching = SecondsToStart <= 0 && !fromCard;
        var root = new Control { MouseFilter = MouseFilterEnum.Stop };
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _lobby = root;
        var back = new Backdrop { MouseFilter = MouseFilterEnum.Ignore };
        back.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        root.AddChild(back);
        var col = Ui.VBox(14, Menu.AddPage(root));

        // The league's header; its arrow leaves the lobby.
        var status = Ui.HBox(10);
        foreach (var (text, tone) in new[] { ("SALA PREVIA", Ui.Success), ("LIGA DE PRUEBAS", Ui.Warning) })
        {
            if (tone == Ui.Warning && _league?.TestMode != true) continue;
            var pill = Pill(text, tone);
            pill.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            status.AddChild(pill);
        }
        col.AddChild(BuildHeader(() => CloseLobby(true), status));

        var cols = Ui.HBox(16, col);
        cols.SizeFlagsVertical = SizeFlags.ExpandFill;
        Control Column(Control c, float share) { c.SizeFlagsHorizontal = SizeFlags.ExpandFill; c.SizeFlagsStretchRatio = share; cols.AddChild(c); return c; }
        Column(LobbyStage(round, mine), 1.2f);
        Column(LobbyTeam(mine), 0.95f);

        // The managers, and the button.
        var right = Ui.VBox(10);
        Column(right, 0.85f);
        var mh = Ui.HBox(12, right);
        mh.AddChild(Ui.Expand(Ui.Title("Managers", 26)));
        _managersHead = Ui.Label("", 18, Ui.TextSecondary, Ui.Bold);
        mh.AddChild(_managersHead);
        _managers = Ui.VBox(8);
        right.AddChild(Ui.Scroll(_managers));
        _readyNote = Ui.Paragraph("", 17, Ui.TextSecondary);
        right.AddChild(_readyNote);
        _goButton = Ui.Button("", () =>
        {
            if (SecondsToStart <= 0) { StartRace(); return; }
            _ready = !_ready;
            PaintClock(SecondsToStart);
            _ = Ping();
        }, Ui.Variant.Primary, 0, 88);
        _goButton.AddThemeFontSizeOverride("font_size", 26);
        right.AddChild(_goButton);

        PaintClock(SecondsToStart);
        PaintManagers();
        _lobbyPing = Now;
        _ = Ping();
    }

    /// <summary>The Grand Prix: where it is, what the circuit asks for, and the time left.</summary>
    private Control LobbyStage(CalendarRound round, LeagueTeamResponse mine)
    {
        var track = TrackLibrary.Get(round.TrackId);
        var stage = new Control { ClipContents = true };
        var ground = new MailStripes { Tint = TeamInkOf(mine.TeamId), Strength = 1.2f, MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(ground);
        var pad = new MarginContainer();
        pad.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride("margin_" + side, 28);
        stage.AddChild(pad);
        var v = Ui.VBox(16, pad);
        var head = Ui.VBox(6, v);
        head.AddChild(Ui.Label($"RONDA {round.Round} DE {_season?.Calendar.Count} · {round.Country.ToUpperInvariant()}", 19, Ui.TextSecondary, Ui.Black));
        // The Grand Prix's whole name, as big as fits the column.
        var name = Fitted(Ui.Title(round.Name, 50));
        name.Resized += () =>
        {
            float full = Ui.Wide.GetStringSize(name.Text, HorizontalAlignment.Left, -1, 36).X;
            int size = full <= 0 ? 36 : Math.Clamp((int)(36 * (name.Size.X - 4) / full), 20, 36);
            if (name.GetThemeFontSize("font_size") != size) name.AddThemeFontSizeOverride("font_size", size);
        };
        head.AddChild(name);
        var mid = Ui.HBox(20, v);
        mid.SizeFlagsVertical = SizeFlags.ExpandFill;
        var facts = Ui.VBox(8, mid);
        facts.CustomMinimumSize = new Vector2(250, 0);
        facts.Alignment = BoxContainer.AlignmentMode.Center;
        var asks = CarDevelopment.EraWeights(track.SpeedKmh, Eras.Get(_league?.EraId)).OrderByDescending(kv => kv.Value).Take(2).Select(kv => CarDevelopment.Name(kv.Key)).ToList();
        int laps = LeagueRaceSetup.TotalLaps(round.TrackId);
        foreach (var (label, value) in new[] { ("Vueltas", laps.ToString()), ("Distancia", $"{LeagueRaceSetup.RaceKm(round.TrackId):0} km"), ("Lo que más pide", string.Join(" y ", asks.Select((a, i) => i == 0 ? a : a.ToLowerInvariant()))) })
        {
            var tile = Ui.Card(PanelBg, null, 18, 10);
            facts.AddChild(tile);
            var tv = Ui.VBox(2, tile);
            var val = Ui.Paragraph(value, value.Length > 10 ? 20 : 30, Ui.Text);
            val.AddThemeFontOverride("font", Ui.Black);
            tv.AddChild(val);
            tv.AddChild(Ui.Label(label, 16, Ui.TextMuted, Ui.Bold));
        }
        mid.AddChild(new TrackOutline(track) { Thickness = 8, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(200, 180) });

        var clock = Ui.Card(PanelBg, null, 24, 14);
        v.AddChild(clock);
        var cv = Ui.VBox(10, clock);
        var ch = Ui.HBox(22, cv);
        _countdown = Ui.Label("--:--", 78, Ui.Text, Ui.Black);
        ch.AddChild(_countdown);
        var ct = Ui.Expand(Ui.VBox(2, ch));
        ct.Alignment = BoxContainer.AlignmentMode.Center;
        _countdownCaption = Ui.Label("PARA LA SALIDA", 20, Ui.Text, Ui.Black);
        ct.AddChild(_countdownCaption);
        if ((_timeline?.RaceStartsAt ?? _lobbyState?.StartsAt) is { Length: > 0 } at) ct.AddChild(Fitted(Ui.Label($"Salida a las {at}", 19, Ui.TextSecondary)));
        _countdownBar = new MeterBar { CustomMinimumSize = new Vector2(0, 10), SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        cv.AddChild(_countdownBar);
        return stage;
    }

    /// <summary>A team's colour to paint a ground with (a near-white or black one gives way to a neutral blue).</summary>
    private Color TeamInkOf(string teamId)
    {
        var c = TeamColor(teamId);
        return c.S < 0.15f ? new Color("#4b6a8c") : c;
    }

    /// <summary>My cars, whose objective they race for and what is still to decide.</summary>
    private Control LobbyTeam(LeagueTeamResponse mine)
    {
        var v = Ui.VBox(10);
        v.AddChild(Ui.Title("Tu equipo", 26));
        var color = TeamColor(mine.TeamId);
        var pair = Ui.HBox(10, v);
        foreach (var id in mine.DriverIds)
        {
            if (_drivers.FirstOrDefault(d => d.DriverId == id || d.Id == id) is not { } d) continue;
            var card = Ui.Card(Ui.Panel.Blend(new Color(color, 0.14f)), new Color(color, 0.6f), 14, 12);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            pair.AddChild(card);
            var h = Ui.HBox(14, card);
            h.AddChild(DriverPhoto(d, mine.TeamId, 84));
            var dv = Ui.Expand(Ui.VBox(3, h));
            dv.Alignment = BoxContainer.AlignmentMode.Center;
            dv.AddChild(Fitted(Ui.Label(d.Identity.FirstName, 17, Ui.TextSecondary)));
            dv.AddChild(Fitted(Ui.Label(d.Identity.LastName.ToUpperInvariant(), 21, Ui.Text, Ui.Black)));
            int overall = LocalGameApi.RaceOverall(d);
            dv.AddChild(Fitted(Ui.Label($"Media {overall}{(d.Role == 1 ? " · n.º 1" : "")}", 17, Ui.Tone((overall - 60) * 3), Ui.Bold)));
        }
        var body = Ui.VBox(10);
        v.AddChild(Ui.Scroll(body));
        if (_sponsors is { Contracts.Count: > 0 })
        {
            // Whose objective they race for: until the lights go out.
            var goals = Ui.VBox(8, body);
            void PaintGoals()
            {
                if (!GodotObject.IsInstanceValid(goals) || _sponsors is not { } sp) return;
                Ui.Clear(goals);
                goals.AddChild(TargetHead(sp));
                goals.AddChild(TargetPicker(PaintGoals));
            }
            PaintGoals();
        }
        int open = PendingMessages.Count(m => m.Kind == "pre");
        var tone = open > 0 ? Ui.Warning : Ui.Success;
        var note = Ui.Card(Ui.Panel.Blend(new Color(tone, 0.1f)), new Color(tone, 0.6f), 20, 14);
        v.AddChild(note);
        var nh = Ui.HBox(14, note);
        var nt = Ui.Expand(Ui.VBox(2, nh));
        nt.AddChild(Ui.Label(open > 0 ? $"Te queda{(open > 1 ? "n" : "")} {open} decisi{(open > 1 ? "ones" : "ón")}" : "Todo decidido", 20, Ui.Text, Ui.Black));
        nt.AddChild(Ui.Paragraph(open > 0 ? "Si no decides, se aplica la opción por defecto." : "El coche y los pilotos salen como los tienes ahora.", 17, Ui.TextSecondary));
        if (open > 0) nh.AddChild(Ui.Button("DECIDIR  ›", () => { CloseLobby(false); Go(Page.Messages); }, Ui.Variant.Secondary, 180, 60));
        return v;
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
        var tone = live ? Ui.Success : s <= 60 ? Ui.Warning : Ui.Text;
        _countdown.Text = live ? "¡YA!" : $"{s / 60:00}:{s % 60:00}";
        _countdown.AddThemeColorOverride("font_color", tone);
        if (_countdownCaption != null) _countdownCaption.Text = live ? "LUCES FUERA" : "PARA LA SALIDA";
        if (_countdownBar != null)
        {
            _countdownBar.Value = Mathf.Clamp(1 - s / (LocalGameApi.LobbyMinutes * 60f), 0, 1);
            _countdownBar.FillColor = live ? Ui.Success : Ui.Warning;
            _countdownBar.QueueRedraw();
        }
        if (_goButton == null) return;
        // Painted only when it changes: a button restyled every frame never shows its pressed state.
        string text = live ? "IR AL GRAN PREMIO  ›" : _ready ? "✓  LISTO" : "ESTOY LISTO";
        if (_goButton.Text == text) return;
        _goButton.Text = text;
        Ui.Style(_goButton, live || !_ready ? Ui.Variant.Primary : Ui.Variant.Success);
        if (_readyNote != null) _readyNote.Text = live ? "La carrera ya está en marcha." : _ready ? "Al dar la salida entras solo en el Gran Premio." : "Avisa a los demás de que estás. La carrera sale a su hora igualmente.";
    }

    private void PaintManagers()
    {
        if (_managers == null || !GodotObject.IsInstanceValid(_managers)) return;
        Ui.Clear(_managers);
        var state = _lobbyState;
        if (state == null) { _managers.AddChild(Ui.Label("Cargando…", 20, Ui.TextMuted)); return; }
        if (_managersHead != null) _managersHead.Text = $"{state.Managers.Count(m => m.Ready)} de {state.Managers.Count} listos";
        foreach (var m in state.Managers)
        {
            var color = TeamColor(m.TeamId);
            var card = Ui.Card(Ui.Panel.Blend(new Color(color, 0.14f)), new Color(color, m.Present ? 0.7f : 0.25f), 16, 10);
            _managers.AddChild(card);
            var h = Ui.HBox(14, card);
            h.AddChild(new AvatarView(m.Name, m.Avatar, 56));
            var v = Ui.Expand(Ui.VBox(3, h));
            v.Alignment = BoxContainer.AlignmentMode.Center;
            v.AddChild(Fitted(Ui.Label(m.Name, 20, m.Present ? Ui.Text : Ui.TextMuted, Ui.Black)));
            v.AddChild(Fitted(Ui.Label((Team(m.TeamId)?.Name ?? "") + (m.PlayerId == Menu.User?.UserId ? " · tú" : ""), 17, Ui.TextSecondary, Ui.Bold)));
            var pill = Pill(m.Ready ? "LISTO" : m.Present ? "EN LA SALA" : "FUERA", m.Ready ? Ui.Success : m.Present ? Ui.Secondary : Ui.TextMuted);
            pill.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.AddChild(pill);
        }
        if (state.AiTeams == 0) return;
        // The rest of the grid.
        var ai = Ui.Card(Ui.Panel, Ui.Border, 16, 12);
        _managers.AddChild(ai);
        var av = Ui.VBox(8, ai);
        av.AddChild(Ui.Label($"{state.AiTeams} escudería{(state.AiTeams == 1 ? "" : "s")} de la IA", 17, Ui.TextSecondary, Ui.Bold));
        var tags = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        tags.AddThemeConstantOverride("h_separation", 6);
        tags.AddThemeConstantOverride("v_separation", 6);
        av.AddChild(tags);
        foreach (var t in _leagueTeams.Where(t => state.Managers.All(m => m.LeagueTeamId != t.Id)))
        {
            var tag = new PanelContainer { CustomMinimumSize = new Vector2(66, 36) };
            tag.AddThemeStyleboxOverride("panel", Ui.Box(new Color(TeamColor(t.TeamId), 0.2f), 6, 4, 2, new Color(TeamColor(t.TeamId), 0.7f)));
            tag.AddChild(Ui.Label(Team(t.TeamId)?.Branding.Abbreviation ?? "?", 16, Ui.Text, Ui.Bold, HorizontalAlignment.Center));
            tags.AddChild(tag);
        }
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
