using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;

namespace DemoRacing.Online;

/// <summary>
/// How a league weekend sets up its cars, the same on the phone and on the server (a live online weekend):
/// each car's pace on the circuit from its developed parts (the circuit and the era weigh its stats), its
/// traits from the team's facilities, and which cars break down and where (fixed by the weekend's seed).
/// </summary>
public static class LeagueRaceSetup
{
    /// <summary>Laps of a league Grand Prix on this circuit.</summary>
    public static int TotalLaps(string trackId) => TrackLibrary.RaceLapsOf(trackId);

    /// <summary>Race distance (km) on this circuit.</summary>
    public static double RaceKm(string trackId) => TrackLibrary.RaceLapsOf(trackId) * TrackLibrary.RealLapKm(trackId);

    /// <summary>The weekend's seed for a league round (the same on every device).</summary>
    public static uint Seed(int round) => 20260101u + (uint)(round * 7919);

    private static Dictionary<CarStat, double> StatsOf(LeagueCarResponse car) =>
        CarDevelopment.Stats.ToDictionary(s => s, s => car.Stats.TryGetValue(s.ToString(), out var v) ? v : 0);

    private static int Level(LeagueCarResponse c, Facility f) => c.Facilities.TryGetValue(f.ToString(), out var l) ? l : Eras.StartLevel;

    /// <summary>Each car's pace multiplier on this circuit (null = the default grid).</summary>
    public static Dictionary<string, double>? Pace(IReadOnlyList<LeagueCarResponse>? cars, Era era, TrackDefinition track)
    {
        if (cars is not { Count: > 0 }) return null;
        var weights = CarDevelopment.EraWeights(track.SpeedKmh, era);
        var pace = CarDevelopment.GridPace(cars.Select(c => (c.CarId, (IReadOnlyDictionary<CarStat, double>)StatsOf(c), c.SimulatorLevel)).ToList(), weights, era);
        return pace;
    }

    /// <summary>Each car's medical noise and tyre wear from its team's facilities (null = none).</summary>
    public static Dictionary<string, CarTraits>? Traits(IReadOnlyList<LeagueCarResponse>? cars, Era era) =>
        cars is not { Count: > 0 } ? null
            : cars.ToDictionary(c => c.CarId, c =>
            {
                var t = TraitsOf(Level(c, Facility.Simulator), Level(c, Facility.DataCentre), c.Specialties, era);
                return t with { TyreWear = t.TyreWear * c.TyreWear };
            });

    /// <summary>What a base does for its cars in the race: steadier laps and tyres that last longer.</summary>
    public static CarTraits TraitsOf(int driversCentre, int dataCentre, IReadOnlyDictionary<string, string> specialties, Era era) => new(
        Eras.LapNoise(driversCentre, era) * (Specialties.Has(specialties, Facility.Simulator, "CALM") ? 0.8 : 1),
        Eras.TyreWearFactor(dataCentre, era) * (Specialties.Has(specialties, Facility.DataCentre, "TYRES") ? 0.94 : 1));

    /// <summary>A car's split of dry sets for the weekend: its team's choice, or the computer's for its team.</summary>
    public static (int Soft, int Medium, int Hard) TyreSplit(LeagueCarResponse car, double tyreEnergy) =>
        car.TyreAllocation is { Length: 3 } a && TyreAllocation.Valid(a[0], a[1], a[2]) ? (a[0], a[1], a[2]) : TyreAllocation.ForAi(car.TeamId, tyreEnergy);

    /// <summary>The weekend's sets for every car, new (practice starts with them).</summary>
    public static Dictionary<string, IReadOnlyList<TyreSet>>? WeekendSets(IReadOnlyList<LeagueCarResponse>? cars, double tyreEnergy) =>
        cars is not { Count: > 0 } ? null : cars.ToDictionary(c => c.CarId, c => (IReadOnlyList<TyreSet>)TyreAllocation.Build(TyreSplit(c, tyreEnergy)));

    /// <summary>Each car's race engineer and pit crew (null = the average crew for all).</summary>
    /// <summary>Each car's consumption from its fuel supplier (null = all standard).</summary>
    public static Dictionary<string, double>? FuelEfficiency(IReadOnlyList<LeagueCarResponse>? cars) =>
        cars is not { Count: > 0 } ? null : cars.ToDictionary(c => c.CarId, c => c.FuelEfficiency);

    public static Dictionary<string, CarCrew>? Crew(IReadOnlyList<LeagueCarResponse>? cars) =>
        cars is not { Count: > 0 } ? null : cars.Where(c => c.Crew != null).ToDictionary(c => c.CarId, c => c.Crew!);

    /// <summary>
    /// Which cars break down, where, and what breaks: each car's failure chance comes from its parts'
    /// reliability and wear; the roll is fixed by the weekend's seed.
    /// </summary>
    public static Dictionary<string, MechanicalFailure>? Failures(IReadOnlyList<LeagueCarResponse>? cars, uint seed, int totalLaps)
    {
        if (cars is not { Count: > 0 }) return null;
        var result = new Dictionary<string, MechanicalFailure>();
        foreach (var car in cars)
        {
            // The fuel supplier's oil and fuel can be gentler on the engine and gearbox.
            var parts = car.Parts.Select(p => (Part: p, Chance: CarDevelopment.FailureChance(p.Reliability, p.Condition)
                * car.Breakdowns * (p.Type is nameof(CarPartType.Engine) or nameof(CarPartType.Gearbox) ? car.PowerUnitCare : 1))).ToList();
            if (parts.Count == 0) continue;
            double chance = 1 - parts.Aggregate(1.0, (keep, p) => keep * (1 - p.Chance));
            if (LocalGameApi.Roll($"{seed}-{car.CarId}-fail") >= chance) continue;
            double pick = LocalGameApi.Roll($"{seed}-{car.CarId}-part") * parts.Sum(p => p.Chance);
            var broken = parts.First();
            foreach (var p in parts) { broken = p; if ((pick -= p.Chance) <= 0) break; }
            double at = 1.5 + LocalGameApi.Roll($"{seed}-{car.CarId}-lap") * Math.Max(0.5, totalLaps - 2.5);
            var type = Enum.Parse<CarPartType>(broken.Part.Type);
            result[car.CarId] = new MechanicalFailure(at, broken.Part.Type, CarDevelopment.Name(type));
        }
        return result;
    }
}
