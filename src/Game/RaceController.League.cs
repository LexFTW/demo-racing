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

    private static Dictionary<CarStat, double> StatsOf(LeagueCarResponse car) =>
        CarDevelopment.Stats.ToDictionary(s => s, s => car.Stats.TryGetValue(s.ToString(), out var v) ? v : 0);

    /// <summary>
    /// League cars: pace on this circuit from each car's stats (the circuit and the era weigh them), and how
    /// much the drivers count in this era. Quick races use the real grid, stretched to the starting era's weights.
    /// </summary>
    private static Dictionary<string, double>? LeagueCarPace(TrackDefinition track)
    {
        var era = Eras.Get(Menu.GameSession.EraId);
        Drivers.SkillScale = era.DriverScale;
        Teams.QuickCarScale = QuickCarScale;
        Teams.Traits = null;
        if (Menu.GameSession.Cars is not { Count: > 0 } cars) return null;
        var weights = CarDevelopment.EraWeights(track.SpeedKmh, era);
        int Lv(LeagueCarResponse c, Facility f) => c.Facilities.TryGetValue(f.ToString(), out var l) ? l : Eras.StartLevel;
        Teams.Traits = cars.ToDictionary(c => c.CarId, c => new CarTraits(Eras.MedicalNoise(Lv(c, Facility.Medical), era), Eras.TyreWearFactor(Lv(c, Facility.DataCentre), era)));
        var pace = CarDevelopment.GridPace(cars.Select(c => (c.CarId, (IReadOnlyDictionary<CarStat, double>)StatsOf(c), c.SimulatorLevel)).ToList(), weights, era);
        foreach (var c in cars) pace[c.CarId] *= Eras.AcademyPace(Lv(c, Facility.YouthAcademy), era);
        return pace;
    }

    /// <summary>The real grid's car gaps (SD ~0.5 %) stretched to the starting era's car share.</summary>
    private static double QuickCarScale =>
        Eras.Get(null).PacePerPoint * Era.CarPointsSd / 0.0052;

    /// <summary>
    /// League races: which cars break down, where, and what breaks: each car's failure chance comes from
    /// its parts' reliability and wear; the roll is fixed by the weekend's seed.
    /// </summary>
    private Dictionary<string, MechanicalFailure>? LeagueFailures(TrackDefinition track)
    {
        if (Menu.GameSession.Cars is not { Count: > 0 } cars) return null;
        var result = new Dictionary<string, MechanicalFailure>();
        foreach (var car in cars)
        {
            var parts = car.Parts.Select(p => (Part: p, Chance: CarDevelopment.FailureChance(p.Reliability, p.Condition))).ToList();
            double chance = 1 - parts.Aggregate(1.0, (keep, p) => keep * (1 - p.Chance));
            if (Online.LocalGameApi.Roll($"{Seed}-{car.CarId}-fail") >= chance) continue;
            double pick = Online.LocalGameApi.Roll($"{Seed}-{car.CarId}-part") * parts.Sum(p => p.Chance);
            var broken = parts.First();
            foreach (var p in parts) { broken = p; if ((pick -= p.Chance) <= 0) break; }
            double at = 1.5 + Online.LocalGameApi.Roll($"{Seed}-{car.CarId}-lap") * System.Math.Max(0.5, TotalLaps - 2.5);
            var type = System.Enum.Parse<CarPartType>(broken.Part.Type);
            result[car.CarId] = new MechanicalFailure(at, broken.Part.Type, CarDevelopment.Name(type));
        }
        return result;
    }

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
        }).ToList();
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
