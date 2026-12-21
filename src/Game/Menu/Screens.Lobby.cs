using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Sala de espera (the web's "started" page): league card with invitation code and start button,
/// participants with their teams, and the team picker for whoever hasn't chosen yet.
/// </summary>
public partial class LobbyScreen : MenuScreen
{
    private readonly string _leagueId;
    private LeagueResponse? _league;
    private List<ParticipantResponse> _participants = new();
    private List<LeagueTeamResponse> _leagueTeams = new();
    private List<TeamResponse> _teams = new();
    private bool _pickerShown;

    private const float TeamColumn = 330;

    public LobbyScreen(string leagueId) => _leagueId = leagueId;
    public override string? LeagueId => _leagueId;

    public override async Task Refresh()
    {
        _league = await Menu.Call(Menu.Api.GetLeague(_leagueId));
        if (_league == null) { Menu.Go(new HomeScreen()); return; }
        if (_league.Status != LeagueStatus.Waiting) { Menu.Go(new LeagueScreen(_leagueId)); return; }
        _participants = await Menu.Call(Menu.Api.GetParticipants(_leagueId)) ?? new();
        _leagueTeams = await Menu.Call(Menu.Api.GetLeagueTeams(_leagueId)) ?? new();
        _teams = await Menu.Call(Menu.Api.GetTeams()) ?? new();
        if (_participants.All(p => p.Id != Menu.User?.UserId)) { Menu.Go(new HomeScreen()); return; }
        Build();
        if (!_pickerShown && MyTeam() == null) { _pickerShown = true; OpenPicker(); }
    }

    public override void OnRealtime(RealtimeMessage message)
    {
        if (message.Type is "ParticipantJoined" or "LeagueTeamAssigned" or "LeagueStarted") _ = Refresh();
    }

    private LeagueTeamResponse? MyTeam() => _leagueTeams.FirstOrDefault(t => t.AssignedPlayerId == Menu.User?.UserId);
    private TeamResponse? Team(string teamId) => _teams.FirstOrDefault(t => t.Id == teamId);

    private void Build()
    {
        var league = _league!;
        Ui.Clear(this);
        var row = Ui.HBox(22, this);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;

        // League card.
        var card = Ui.Card(Ui.Panel, null, 28, 24);
        card.CustomMinimumSize = new Vector2(540, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsStretchRatio = 0.75f;
        row.AddChild(card);
        var col = Ui.VBox(16, card);
        col.AddChild(HomeScreen.StatusPill(league.Status));
        col.AddChild(Ui.Title(league.Name, 40));
        if (!string.IsNullOrEmpty(league.Description)) col.AddChild(Ui.Paragraph(league.Description!, 20, Ui.TextMuted));

        var code = Ui.Card(Ui.Surface, null, 20, 14);
        var ch = Ui.HBox(14, code);
        var cv = Ui.VBox(2, ch);
        cv.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        cv.AddChild(Ui.Caption(league.Type == "private" ? "Código de invitación" : "Liga pública · código", 16));
        cv.AddChild(Ui.Label(league.JoinCode ?? "—", 40, Ui.Text, Ui.Black));
        ch.AddChild(Ui.Button("COPIAR", () =>
        {
            DisplayServer.ClipboardSet(league.JoinCode ?? "");
            Menu.Toast("Código copiado", MainMenu.ToastKind.Success);
        }, Ui.Variant.Ghost, 150, 60));
        col.AddChild(code);

        var mine = MyTeam();
        var teamRow = Ui.HBox(14, col);
        teamRow.AddChild(Ui.Caption("Tu escudería", 16));
        if (mine != null && Team(mine.TeamId) is { } t) teamRow.AddChild(Ui.TeamTag(t.Branding.Abbreviation, t.Branding.PrimaryColor, t.Name, 22));
        else teamRow.AddChild(Ui.Label("Sin elegir", 22, Ui.Warning, Ui.Bold));
        col.AddChild(Ui.Button(mine == null ? "ELEGIR ESCUDERÍA" : "CAMBIAR ESCUDERÍA", OpenPicker, Ui.Variant.Secondary, 0, 64));

        bool isOwner = league.OwnerId == Menu.User?.UserId;
        bool full = _participants.Count >= league.MaxPlayers;
        bool allTeams = _participants.All(p => _leagueTeams.Any(lt => lt.AssignedPlayerId == p.Id));
        if (GameServices.Local != null && isOwner && !full)
            col.AddChild(Ui.Button($"RELLENAR CON IA ({league.MaxPlayers - _participants.Count})", async () =>
            {
                await Menu.Call(GameServices.Local.FillWithBots(_leagueId));
                await Refresh();
            }, Ui.Variant.Ghost, 0, 64));
        col.AddChild(Ui.Spacer(false));
        int empty = league.MaxPlayers - _participants.Count;
        string? reason = !full && !league.FillWithAi ? "No se puede iniciar la liga hasta que todos los jugadores se hayan unido"
            : !allTeams ? "No se puede iniciar la liga hasta que todos los jugadores hayan elegido equipo"
            : !isOwner ? "Esperando a que el creador inicie la liga" : null;
        if (reason != null) col.AddChild(Ui.Paragraph(reason, 18, Ui.TextMuted));
        else if (empty > 0) col.AddChild(Ui.Paragraph(empty == 1 ? "La plaza que falta la llevará la IA del juego." : $"Las {empty} plazas que faltan las llevará la IA del juego.", 18, Ui.TextMuted));
        var start = Ui.Button(empty > 0 && league.FillWithAi ? $"INICIAR LIGA  ·  {empty} CON IA" : "INICIAR LIGA", async () =>
        {
            var started = await Menu.Call(Menu.Api.StartLeague(_leagueId));
            if (started != null) Menu.Go(new LeagueScreen(_leagueId));
        }, Ui.Variant.Primary, 0, 78);
        start.Disabled = reason != null;
        col.AddChild(start);

        // Participants.
        var list = Ui.Card();
        list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(list);
        var lv = Ui.VBox(10, list);
        var head = Ui.HBox(12, lv);
        head.AddChild(Ui.Expand(Ui.Title("Participantes", 32)));
        head.AddChild(Ui.Label($"{_participants.Count} / {league.MaxPlayers}", 26, Ui.TextSecondary, Ui.Bold));
        var cols = Ui.HBox(12, lv);
        cols.AddChild(Ui.Expand(Ui.Caption("Nombre", 15)));
        var tc = Ui.Caption("Equipo", 15); tc.CustomMinimumSize = new Vector2(TeamColumn, 0); cols.AddChild(tc);
        var rc = Ui.Caption("Rol", 15); rc.CustomMinimumSize = new Vector2(110, 0); cols.AddChild(rc);
        var rows = Ui.VBox(8);
        lv.AddChild(Ui.Scroll(rows));
        foreach (var p in _participants)
        {
            var r = Ui.Card(p.Id == Menu.User?.UserId ? new Color(Ui.Secondary, 0.1f) : Ui.Surface, null, 16, 10);
            var h = Ui.HBox(14, r);
            // The manager's Google photo (initials until it loads, or when there's none).
            h.AddChild(!p.IsBot && p.Avatar.Length > 0 ? new AvatarView(p.FullName, p.Avatar, 50) : Ui.Badge(Ui.Initials(p.FullName), p.IsBot ? Ui.TextMuted : Ui.Secondary, 50));
            var nameLabel = Ui.Expand(Ui.Label(p.FullName, 22, Ui.Text, Ui.Bold));
            nameLabel.ClipText = true;
            nameLabel.CustomMinimumSize = new Vector2(120, 0);
            h.AddChild(nameLabel);
            var teamCell = Ui.HBox(0);
            teamCell.CustomMinimumSize = new Vector2(TeamColumn, 50);
            teamCell.ClipContents = true;
            var assigned = _leagueTeams.FirstOrDefault(lt => lt.AssignedPlayerId == p.Id);
            if (assigned != null && Team(assigned.TeamId) is { } at)
            {
                var tag = Ui.TeamTag(at.Branding.Abbreviation, at.Branding.PrimaryColor, at.Name, 20);
                tag.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                teamCell.AddChild(tag);
            }
            h.AddChild(teamCell);
            var role = Ui.Label(league.OwnerId == p.Id ? "OWNER" : p.IsBot ? "IA" : "", 18, Ui.Warning, Ui.Bold);
            role.CustomMinimumSize = new Vector2(110, 0);
            h.AddChild(role);
            rows.AddChild(r);
        }
        for (int i = _participants.Count; i < league.MaxPlayers; i++)
        {
            var r = Ui.Card(new Color(1, 1, 1, 0.02f), new Color(1, 1, 1, 0.06f), 16, 10);
            var h = Ui.HBox(14, r);
            h.AddChild(Ui.Badge("?", Ui.TextMuted, 50));
            h.AddChild(Ui.Label("Plaza libre", 22, Ui.TextMuted));
            rows.AddChild(r);
        }
    }

    /// <summary>The team picker: the eleven teams, taken ones locked with their manager's name.</summary>
    private void OpenPicker()
    {
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        foreach (var team in _teams)
        {
            var lt = _leagueTeams.FirstOrDefault(x => x.TeamId == team.Id);
            if (lt == null) continue;
            var owner = _participants.FirstOrDefault(p => p.Id == lt.AssignedPlayerId);
            bool mine = owner?.Id == Menu.User?.UserId;
            bool taken = owner != null && !mine;
            var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(300, 150), Disabled = taken };
            var color = new Color(team.Branding.PrimaryColor);
            foreach (var s in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            {
                var box = Ui.Box(s == "hover" ? Ui.SurfaceHover : Ui.Surface, 10, 0, 0, mine ? Ui.Primary : new Color(color, s == "disabled" ? 0.2f : 0.55f));
                box.BorderWidthLeft = 10;
                b.AddThemeStyleboxOverride(s, box);
            }
            var v = Ui.VBox(2);
            v.MouseFilter = MouseFilterEnum.Ignore;
            v.SetAnchorsPreset(LayoutPreset.FullRect);
            v.OffsetLeft = 26; v.OffsetTop = 14; v.OffsetRight = -14; v.OffsetBottom = -10;
            v.AddChild(Ui.Label(team.Branding.Abbreviation, 32, taken ? Ui.TextMuted : Ui.Text, Ui.Black));
            v.AddChild(Ui.Label(team.Name, 21, taken ? Ui.TextMuted : Ui.TextSecondary, Ui.Bold));
            v.AddChild(Ui.Label(mine ? "TU EQUIPO" : taken ? owner!.FullName : team.Country.Name, 17, mine ? Ui.Primary : Ui.TextMuted));
            b.AddChild(v);
            var pick = lt;
            b.Pressed += async () =>
            {
                var r = await Menu.Call(Menu.Api.AssignPlayer(_leagueId, pick.Id, Menu.User!.UserId));
                if (r == null) return;
                Menu.CloseDialog();
                Menu.Toast($"Ahora diriges {team.Name}", MainMenu.ToastKind.Success);
                await Refresh();
            };
            grid.AddChild(b);
        }
        Menu.OpenDialog(grid, 1340, "Elige tu escudería");
    }
}
