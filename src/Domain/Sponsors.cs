using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>Where a sponsor's logo goes on the car (and how much it is worth).</summary>
public enum SponsorSlot { Main, FrontWing, RearWing, Nose }

/// <summary>What a sponsor asks for its race bonus.</summary>
public enum SponsorObjective { Finish, BothFinish, TopTen, Points, BothPoints, TopFive, Podium }

/// <summary>One brand in the sponsors' market (invented; logo = assets/decals/sponsor_&lt;Id&gt;.png).</summary>
public sealed record SponsorBrand(string Id, string Name, string Sector, int Prestige);

/// <summary>A sponsor's offer for one slot: paid on signing, every race, and a bonus when the objective is met.</summary>
public sealed record SponsorTerms(SponsorSlot Slot, long Upfront, long PerRace, long Bonus, SponsorObjective Objective, int Races);

/// <summary>How the player splits an offer's money (Motorsport Manager's negotiation).</summary>
public enum SponsorDeal { Balanced, Upfront, PerRace }

/// <summary>
/// Sponsors as in Motorsport Manager: four places on the car (the sidepods for the main sponsor, the front and
/// rear wings, the nose), each with a contract for some races. Offers come in for every free place: money on
/// signing, every race, and a bonus for a result (finishing, the top ten, points, a podium...). Better teams
/// and better Offices (<see cref="Eras.SponsorFactor"/>) get richer offers, and only they get the most
/// prestigious brands. Every contract pays its fee, but in each Grand Prix the team races for the objective of
/// one sponsor only: that is the only bonus it can earn. The contracts replace the old fixed race sponsorship.
/// </summary>
public static class Sponsors
{
    public static readonly SponsorSlot[] Slots = { SponsorSlot.Main, SponsorSlot.FrontWing, SponsorSlot.RearWing, SponsorSlot.Nose };

    public static readonly IReadOnlyList<SponsorBrand> Brands = new SponsorBrand[]
    {
        new("apex", "Apex Watches", "Relojería", 5),
        new("velo", "Velo Capital", "Banca", 5),
        new("zenith", "Zenith Air", "Aerolínea", 5),
        new("novabank", "Nova Bank", "Banca", 4),
        new("kaizen", "Kaizen Tech", "Tecnología", 4),
        new("meridian", "Meridian", "Telecomunicaciones", 4),
        new("solaris", "Solaris", "Energía", 4),
        new("voltara", "Voltara", "Bebidas energéticas", 3),
        new("northwind", "Northwind", "Logística", 3),
        new("torque", "Torque Oil", "Lubricantes", 3),
        new("quanta", "Quanta", "Software", 3),
        new("pulse", "Pulse Energy", "Bebidas energéticas", 3),
        new("helix", "Helix", "Farmacia", 2),
        new("axion", "Axion", "Electrónica", 2),
        new("orbita", "Orbita", "Satélites", 2),
        new("prisma", "Prisma", "Gafas", 2),
        new("vertex", "Vertex", "Ropa deportiva", 2),
        new("ferro", "Ferro Steel", "Industria", 2),
        new("lumen", "Lumen", "Iluminación", 1),
        new("raptor", "Raptor", "Neumáticos de calle", 1),
        new("glacier", "Glacier", "Agua", 1),
        new("cobalt", "Cobalt", "Baterías", 1),
        new("aurora", "Aurora", "Cosmética", 1),
        new("tempo", "Tempo", "Apuestas deportivas", 1),
    };

    public static SponsorBrand Brand(string id) => Brands.FirstOrDefault(b => b.Id == id) ?? Brands[^1];

    public static string SlotName(SponsorSlot s) => s switch
    {
        SponsorSlot.Main => "Principal (pontones)",
        SponsorSlot.FrontWing => "Alerón delantero",
        SponsorSlot.RearWing => "Alerón trasero",
        _ => "Morro",
    };

    public static string ObjectiveName(SponsorObjective o) => o switch
    {
        SponsorObjective.Finish => "Terminar la carrera con un coche",
        SponsorObjective.BothFinish => "Terminar la carrera con los dos coches",
        SponsorObjective.TopTen => "Un coche entre los diez primeros",
        SponsorObjective.Points => "Sumar puntos",
        SponsorObjective.BothPoints => "Sumar puntos con los dos coches",
        SponsorObjective.TopFive => "Un coche entre los cinco primeros",
        _ => "Subir al podio",
    };

    /// <summary>The objective in a few words, for the cards where it's chosen.</summary>
    public static string ObjectiveShort(SponsorObjective o) => o switch
    {
        SponsorObjective.Finish => "Acabar con un coche",
        SponsorObjective.BothFinish => "Acabar con los dos",
        SponsorObjective.TopTen => "Un coche en el top 10",
        SponsorObjective.Points => "Sumar puntos",
        SponsorObjective.BothPoints => "Puntos con los dos",
        SponsorObjective.TopFive => "Un coche en el top 5",
        _ => "Subir al podio",
    };

    /// <summary>Per-race value of a slot for a mid-table team before the Offices: about 3.2 M for the four.</summary>
    public static long SlotValue(SponsorSlot s) => s switch
    {
        SponsorSlot.Main => 1_600_000,
        SponsorSlot.FrontWing => 650_000,
        SponsorSlot.RearWing => 600_000,
        _ => 350_000,
    };

    /// <summary>Most prestigious brand a team can attract from its place in the constructors' table (1..11; 0 = no race yet).</summary>
    public static int MaxPrestige(int constructorsPosition) =>
        constructorsPosition <= 0 ? 3 : constructorsPosition <= 2 ? 5 : constructorsPosition <= 5 ? 4 : constructorsPosition <= 8 ? 3 : 2;

    /// <summary>Whether a race result meets an objective. <paramref name="cars"/>: the team's cars (position, retired).</summary>
    public static bool Met(SponsorObjective o, IReadOnlyList<(int Position, bool Retired)> cars)
    {
        var finished = cars.Where(c => !c.Retired).Select(c => c.Position).ToList();
        return o switch
        {
            SponsorObjective.Finish => finished.Count >= 1,
            SponsorObjective.BothFinish => finished.Count >= 2,
            SponsorObjective.TopTen or SponsorObjective.Points => finished.Any(p => p <= 10),
            SponsorObjective.BothPoints => finished.Count(p => p <= 10) >= 2,
            SponsorObjective.TopFive => finished.Any(p => p <= 5),
            _ => finished.Any(p => p <= 3),
        };
    }

    /// <summary>How hard an objective is (the bonus grows with it).</summary>
    private static double Difficulty(SponsorObjective o) => o switch
    {
        SponsorObjective.Finish => 0.15,
        SponsorObjective.BothFinish => 0.3,
        SponsorObjective.TopTen or SponsorObjective.Points => 0.5,
        SponsorObjective.BothPoints => 0.8,
        SponsorObjective.TopFive => 0.85,
        _ => 1.0,
    };

    /// <summary>Roughly how often a team in this place (1..11; 0 = no race yet) meets an objective, 0..1.</summary>
    public static double Chance(SponsorObjective o, int constructorsPosition)
    {
        int place = constructorsPosition <= 0 ? 6 : Math.Min(constructorsPosition, 11);
        // At the front of the table, and what each place further back takes away.
        var (best, step) = o switch
        {
            SponsorObjective.Finish => (0.98, 0.0),
            SponsorObjective.BothFinish => (0.8, 0.005),
            SponsorObjective.TopTen or SponsorObjective.Points => (0.98, 0.07),
            SponsorObjective.BothPoints => (0.85, 0.09),
            SponsorObjective.TopFive => (0.95, 0.11),
            _ => (0.85, 0.12),
        };
        return Math.Clamp(best - step * (place - 1), 0.02, 1);
    }

    /// <summary>The objective a team that knows what it can do races for: the one worth the most on average (index, −1 = none).</summary>
    public static int Best(IReadOnlyList<(SponsorObjective Objective, long Bonus)> contracts, int constructorsPosition) =>
        contracts.Count == 0 ? -1 : Enumerable.Range(0, contracts.Count).OrderByDescending(i => Chance(contracts[i].Objective, constructorsPosition) * contracts[i].Bonus).First();

    /// <summary>The objective when nobody chooses: the easiest one (index, −1 = none).</summary>
    public static int Safest(IReadOnlyList<(SponsorObjective Objective, long Bonus)> contracts) =>
        contracts.Count == 0 ? -1 : Enumerable.Range(0, contracts.Count).OrderBy(i => Difficulty(contracts[i].Objective)).ThenByDescending(i => contracts[i].Bonus).First();

    /// <summary>Objectives a team in this place could reasonably be asked for.</summary>
    private static SponsorObjective[] FairObjectives(int constructorsPosition) => constructorsPosition switch
    {
        <= 0 => new[] { SponsorObjective.Finish, SponsorObjective.BothFinish, SponsorObjective.TopTen },
        <= 3 => new[] { SponsorObjective.BothPoints, SponsorObjective.TopFive, SponsorObjective.Podium },
        <= 6 => new[] { SponsorObjective.Points, SponsorObjective.BothPoints, SponsorObjective.TopFive },
        <= 9 => new[] { SponsorObjective.BothFinish, SponsorObjective.TopTen, SponsorObjective.Points },
        _ => new[] { SponsorObjective.Finish, SponsorObjective.BothFinish, SponsorObjective.TopTen },
    };

    /// <summary>
    /// An offer from <paramref name="brand"/> for <paramref name="slot"/>: the slot's value, ±25 % by the
    /// team's place, more for a prestigious brand, times the Offices' factor. 70 % of it is the fee and 20 % a race
    /// comes on signing (so a short contract doesn't pay the premium of a long one); the bonus, by how hard the
    /// objective is, is where the big money is, and only one sponsor's counts each race. 3 to 8 races.
    /// <paramref name="roll"/> gives values in 0..1.
    /// </summary>
    public static SponsorTerms Offer(SponsorBrand brand, SponsorSlot slot, int constructorsPosition, double officesFactor, Func<string, double> roll)
    {
        double standing = constructorsPosition <= 0 ? 1 : 1.25 - 0.05 * (Math.Min(constructorsPosition, 11) - 1);
        double prestige = 0.8 + 0.1 * brand.Prestige;
        double spread = 0.9 + 0.2 * roll("value");
        double value = SlotValue(slot) * standing * prestige * spread * officesFactor;
        long perRace = Round(value * 0.7);
        var fair = FairObjectives(constructorsPosition);
        var objective = fair[(int)(roll("objective") * fair.Length) % fair.Length];
        long bonus = Round(value * Difficulty(objective) * 1.5);
        int races = 3 + (int)(roll("races") * 6);
        return new SponsorTerms(slot, Round(value * 0.2 * races), perRace, bonus, objective, races);
    }

    /// <summary>The terms after the player's choice: more on signing (less overall) or more per race (more overall, but later).</summary>
    public static SponsorTerms Negotiate(SponsorTerms t, SponsorDeal deal) => deal switch
    {
        SponsorDeal.Upfront => t with { Upfront = Round(t.Upfront * 1.8), PerRace = Round(t.PerRace * 0.72) },
        SponsorDeal.PerRace => t with { Upfront = Round(t.Upfront * 0.35), PerRace = Round(t.PerRace * 1.25) },
        _ => t,
    };

    /// <summary>Total a contract is worth if every bonus is won.</summary>
    public static long Total(SponsorTerms t) => t.Upfront + (t.PerRace + t.Bonus) * t.Races;

    private static long Round(double v) => (long)Math.Round(v / 10_000) * 10_000;
}
