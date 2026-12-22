using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Online;

/// <summary>
/// The fuel companies (invented brands). Each contract brings something different: power on the straights
/// (car points on top speed and acceleration), lower consumption (lighter starting loads, less saving), a
/// gentler fuel on the engine and gearbox (fewer failures) or money each race. Power costs money; the green
/// fuels pay. Each company supplies at most <see cref="MaxTeams"/> teams; without a contract the team runs
/// the standard fuel (nothing for or against).
/// </summary>
public static class FuelSuppliers
{
    public const int MaxTeams = 3;
    public const string Standard = "STANDARD";
    /// <summary>What it costs to change supplier once the season has started (the old contract's break fee).</summary>
    public const long ChangeFee = 400_000;

    /// <param name="Power">Car points added to top speed and acceleration.</param>
    /// <param name="Efficiency">Fuel burned against the standard (0.96 = 4 % less).</param>
    /// <param name="Reliability">Engine and gearbox failure chance against the standard (0.8 = 20 % fewer).</param>
    /// <param name="PerRace">Money each Grand Prix (positive: the supplier pays; negative: the team pays).</param>
    public sealed record Supplier(string Id, string Name, string Tagline, double Power, double Efficiency, double Reliability, long PerRace);

    public static readonly IReadOnlyList<Supplier> All = new[]
    {
        new Supplier("VORTEX", "Vortex Racing Fuels", "Mezcla de competición: más potencia, más consumo.", 1.2, 1.02, 1.0, -180_000),
        new Supplier("HELION", "Helion Energy", "Equilibrio: algo de potencia y algo menos de consumo.", 0.6, 0.98, 1.0, -60_000),
        new Supplier("VERDA", "Verda Sustainable", "100 % sostenible: el que menos gasta, y paga por llevar su marca.", 0, 0.95, 1.0, 220_000),
        new Supplier("DURATEC", "Duratec Lubricants", "Combustible y aceite suaves con el motor: menos averías de motor y caja.", 0, 1.0, 0.7, 90_000),
    };

    public static readonly Supplier StandardFuel = new(Standard, "Combustible estándar", "Sin contrato: ni ventajas ni pagos.", 0, 1.0, 1.0, 0);

    public static Supplier Get(string? id) => All.FirstOrDefault(s => s.Id == id) ?? StandardFuel;

    /// <summary>What the contract gives, as short lines for the screen.</summary>
    public static IEnumerable<string> Effects(Supplier s)
    {
        if (s.Power > 0) yield return $"+{s.Power:0.#} punta y aceleración";
        if (s.Efficiency < 1) yield return $"−{(1 - s.Efficiency) * 100:0} % de consumo";
        if (s.Efficiency > 1) yield return $"+{(s.Efficiency - 1) * 100:0} % de consumo";
        if (s.Reliability < 1) yield return $"−{(1 - s.Reliability) * 100:0} % de averías de motor y caja";
        if (s.PerRace != 0) yield return s.PerRace > 0 ? $"Te paga {s.PerRace / 1000} k$ por GP" : $"Cuesta {-s.PerRace / 1000} k$ por GP";
    }
}

/// <summary>One fuel company as the team's screen shows it.</summary>
public sealed class FuelSupplierResponse
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Tagline { get; set; } = "";
    public List<string> Effects { get; set; } = new();
    public double Power { get; set; }
    public double Efficiency { get; set; }
    public double Reliability { get; set; }
    public long PerRace { get; set; }
    /// <summary>Teams it supplies (and the most it can).</summary>
    public int Teams { get; set; }
    public int MaxTeams { get; set; }
    public bool Mine { get; set; }
}

/// <summary>GET /league-teams/{id}/{teamId}/fuel-supplier.</summary>
public sealed class FuelSuppliersResponse
{
    public string Current { get; set; } = FuelSuppliers.Standard;
    /// <summary>What a change costs now (0 before the season's first race).</summary>
    public long ChangeFee { get; set; }
    public List<FuelSupplierResponse> Suppliers { get; set; } = new();
}

public sealed class FuelSupplierRequest
{
    public string SupplierId { get; set; } = "";
}
