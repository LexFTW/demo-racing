using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace DemoRacing.Domain;

/// <summary>What recovers energy on the car: nothing, the 2009 KERS (a push of a few seconds a lap) or today's big battery.</summary>
public enum HybridKind { None, Kers, Battery }

/// <summary>What helps a car within a second of the one ahead: nothing, the DRS or 2026's Overtake Mode.</summary>
public enum OvertakeAid { None, Drs, Boost }

/// <summary>
/// What a regulation changes on the track: refuelling, whether the tyres can be changed, the energy recovery and the
/// help to overtake. The race, the strategies, the AI and the screens all read it from here.
/// </summary>
public sealed record RaceRules
{
    /// <summary>The cars start with the fuel of their first stint and take the rest in the pits.</summary>
    public bool Refuelling { get; init; }
    /// <summary>False: one set for the whole race (as in 2005); only the rain, a damaged or a destroyed tyre allow a change.</summary>
    public bool TyreChanges { get; init; } = true;
    public HybridKind Hybrid { get; init; } = HybridKind.Battery;
    public OvertakeAid Overtake { get; init; } = OvertakeAid.Boost;

    /// <summary>The 2026 rules: quick races and everything that doesn't say otherwise.</summary>
    public static readonly RaceRules Default = new();

    /// <summary>Is the two dry compounds rule in force? (It makes no sense with a single set.)</summary>
    [JsonIgnore] public bool TwoCompounds => TyreChanges;

    [JsonIgnore] public string HybridName => Hybrid switch { HybridKind.None => "Sin híbrido", HybridKind.Kers => "KERS", _ => "Batería" };
    [JsonIgnore] public string OvertakeName => Overtake switch { OvertakeAid.None => "Sin ayudas", OvertakeAid.Drs => "DRS", _ => "Modo adelantamiento" };
    [JsonIgnore] public string RefuelName => Refuelling ? "Repostaje" : "Sin repostaje";
    [JsonIgnore] public string TyreName => TyreChanges ? "Cambio libre" : "Un juego por carrera";

    /// <summary>The four of them under what each is about, for a row of figures.</summary>
    [JsonIgnore] public IReadOnlyList<(string What, string Value)> Named => new[]
    {
        ("Gasolina", RefuelName), ("Neumáticos", TyreName), ("Energía", HybridName), ("Para adelantar", OvertakeName),
    };

    /// <summary>In a sentence: "repostaje, cambio libre de neumáticos, KERS y DRS".</summary>
    [JsonIgnore] public string Summary =>
        $"{(Refuelling ? "repostaje" : "sin repostaje")}, {(TyreChanges ? "cambio libre de neumáticos" : "un solo juego de neumáticos")}, "
        + $"{Hybrid switch { HybridKind.None => "sin híbrido", HybridKind.Kers => "KERS", _ => "batería" }} y {Overtake switch { OvertakeAid.None => "sin ayudas para adelantar", OvertakeAid.Drs => "DRS", _ => "modo adelantamiento" }}";

    /// <summary>What it means in the race, thing by thing: name and explanation.</summary>
    public IEnumerable<(string Name, string Text)> Explained()
    {
        yield return Refuelling
            ? ("Repostaje", "Sales con la gasolina de la primera tanda y repostas en cada parada: más kilos, más segundos parado.")
            : ("Sin repostaje", "Sales con la gasolina de toda la carrera.");
        yield return TyreChanges
            ? ("Dos compuestos", "Cambias cuando quieras, pero en seco hay que usar dos distintos.")
            : ("Un juego por carrera", "Las gomas aguantan más, pero no se cambian salvo lluvia, daños o neumático destrozado.");
        yield return Hybrid switch
        {
            HybridKind.None => ("Sin híbrido", "Ni batería ni recarga: solo el motor."),
            HybridKind.Kers => ("KERS", "Unos segundos de potencia extra por vuelta: repartidos, guardados o todos de golpe."),
            _ => ("Batería", "Se carga frenando y se gasta en las rectas."),
        };
        yield return Overtake switch
        {
            OvertakeAid.None => ("Sin ayudas", "Nada para el que ataca: adelantar cuesta más."),
            OvertakeAid.Drs => ("DRS", "A menos de un segundo, el alerón trasero se abre en las zonas de DRS. No con la pista mojada."),
            _ => ("Modo adelantamiento", "A menos de un segundo, energía extra en la recta."),
        };
    }
}
