using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using DemoRacing.Simulation;

namespace DemoRacing.Game;

/// <summary>A league weekend: the chequered flag sends the result to the league (points and race finances).</summary>
public partial class RaceController
{
    private bool _leagueReporting;
    private bool _leagueReported;

    /// <summary>
    /// League cars: pace on this circuit from each car's stats (the circuit and the era weigh them), and how
    /// much the drivers count in this era. Quick races use the real grid, stretched to the starting era's weights.
    /// </summary>
    private static Dictionary<string, double>? LeagueCarPace(TrackDefinition track)
    {
        var era = Eras.Get(Menu.GameSession.EraId);
        Drivers.SkillScale = era.DriverScale;
        Teams.QuickCarScale = QuickCarScale;
        Teams.Traits = LeagueRaceSetup.Traits(Menu.GameSession.Cars, era);
        return LeagueRaceSetup.Pace(Menu.GameSession.Cars, era, track);
    }

    /// <summary>The real grid's car gaps (SD ~0.5 %) stretched to the starting era's car share.</summary>
    private static double QuickCarScale =>
        Eras.Get(null).PacePerPoint * Era.CarPointsSd / 0.0052;

    /// <summary>League races: which cars break down, where, and what breaks (see <see cref="LeagueRaceSetup.Failures"/>).</summary>
    private Dictionary<string, MechanicalFailure>? LeagueFailures(TrackDefinition track) =>
        LeagueRaceSetup.Failures(Menu.GameSession.Cars, Seed, TotalLaps);

    private async void ReportLeagueRace(RaceSnapshot snapshot)
    {
        if (Menu.GameSession.LeagueId is not { } leagueId || Menu.GameSession.Round is not { } round) return;
        _leagueReporting = true;
        var entries = snapshot.Cars.OrderBy(c => c.Position).Select((c, i) => new RaceEntry
        {
            CarId = c.CarId,
            TeamId = c.TeamId,
            DriverId = Drivers.KeyOf(Drivers.Get(c.DriverId)),
            Position = i + 1,
            Retired = c.Retired,
            PitStops = c.PitStopCount,
            FailedPart = c.Retired ? c.FailedPart : null,
        }.WithStats(c)).ToList();
        var result = await Menu.GameServices.Api.SubmitRaceResult(leagueId, new RaceResultRequest { Round = round, TrackId = TrackId, Entries = entries });
        _leagueReporting = false;
        if (!IsInsideTree()) return;
        if (result.IsFailure || result.Value == null)
        {
            _leagueReported = true; // don't retry every frame; the league screen shows the real state
            _hud.SetPodiumNote("No se ha podido guardar el resultado: " + (result.Error?.Message ?? "error desconocido"));
            _hud.SetPodiumButton("VOLVER A LA LIGA");
            return;
        }
        _leagueReported = true;
        var mine = result.Value.Finances.FirstOrDefault(f => f.TeamId == PlayerTeamId);
        string note = $"Ronda {round} · {LeagueCalendar.Get(TrackId).Name}";
        if (mine != null)
            note += $"\n+{mine.Points} pts   ·   Ingresos {Menu.Ui.Money(mine.Income)}   ·   Gastos {Menu.Ui.Money(mine.Expenses)}"
                + $"\nBalance de la carrera: {(mine.Net >= 0 ? "+" : "−")}{Menu.Ui.Money(System.Math.Abs(mine.Net))}   ·   Caja: {Menu.Ui.Money(mine.BalanceAfter)}";
        _hud.SetPodiumNote(note);
        _hud.SetPodiumButton("VOLVER A LA LIGA");
    }
}
