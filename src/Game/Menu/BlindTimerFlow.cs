using System;
using System.Threading.Tasks;
using DemoRacing.Online;

namespace DemoRacing.Game.Menu;

/// <summary>
/// «Cronómetro a ciegas» with the server: opens the game full screen for one team and one negotiation,
/// with that negotiation's target, sends the attempt and hands the saved attempt back. A team that has
/// already played sees its result again (no second attempt). <see cref="Practice"/> plays without saving.
/// <code>
/// await BlindTimerFlow.PlayForStaff(Menu, leagueId, myTeamId, staffMember, attempt => { ... });
/// var order = await Menu.Api.GetNegotiationPriority(leagueId, staffMember.ContestId); // who negotiates first
/// </code>
/// </summary>
public static class BlindTimerFlow
{
    /// <param name="done">The attempt was saved.</param>
    /// <param name="closed">The manager left the game (×), saved or not.</param>
    public static async Task Play(MainMenu menu, string leagueId, string leagueTeamId, string negotiationId, Action<BlindTimerAttemptResponse>? done = null, Action? closed = null)
    {
        var challenge = await menu.Call(menu.Api.GetBlindTimer(leagueId, negotiationId, leagueTeamId));
        if (challenge == null) return;
        var game = new BlindTimer { TargetSeconds = challenge.TargetMs / 1000.0 };
        game.Closed += () => { menu.CloseDialog(); closed?.Invoke(); };
        if (challenge.YourAttempt is { } played)
        {
            game.Footnote = "Ya has hecho tu intento en esta negociación";
            game.ShowPlayed(played.ElapsedMs);
            menu.OpenFullScreen(game);
            return;
        }
        game.Footnote = "Guardando…";
        game.Finished += async ms =>
        {
            var r = await menu.Api.SubmitBlindTimer(leagueId, leagueTeamId, negotiationId, new BlindTimerAttemptRequest { ElapsedMs = (int)Math.Round(ms) });
            if (!Godot.GodotObject.IsInstanceValid(game)) return;
            if (!r.IsSuccess)
            {
                game.SetFootnote(r.Error?.Message ?? "No se ha podido guardar el intento");
                return;
            }
            game.SetFootnote("Intento guardado · quien más se acerque negocia primero. Toca × para volver");
            done?.Invoke(r.Value!);
        };
        menu.OpenFullScreen(game);
    }

    /// <summary>The contest for a staff member on the market (his shared negotiation, <see cref="LeagueStaffMarketItemResponse.ContestId"/>).</summary>
    public static Task PlayForStaff(MainMenu menu, string leagueId, string leagueTeamId, LeagueStaffMarketItemResponse staff, Action<BlindTimerAttemptResponse>? done = null, Action? closed = null) =>
        Play(menu, leagueId, leagueTeamId, staff.ContestId, done, closed);

    /// <summary>The game alone, nothing saved, with OTRA VEZ to try again.</summary>
    public static void Practice(MainMenu menu, double targetSeconds = 10)
    {
        var game = new BlindTimer { TargetSeconds = targetSeconds, Title = "Cronómetro a ciegas · práctica", Footnote = "Práctica: no cuenta para ninguna negociación. Toca × para salir." };
        game.Closed += menu.CloseDialog;
        game.Finished += _ =>
        {
            var again = Ui.Button("OTRA VEZ", () => Practice(menu, targetSeconds), Ui.Variant.Primary, 320, 72);
            again.SetAnchorsAndOffsetsPreset(Godot.Control.LayoutPreset.CenterBottom);
            again.OffsetTop = -130; again.OffsetBottom = -58; again.OffsetLeft = -160; again.OffsetRight = 160;
            game.AddChild(again);
        };
        menu.OpenFullScreen(game);
    }
}
