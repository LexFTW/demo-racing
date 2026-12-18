using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Simulation;

namespace DemoRacing.Online;

/// <summary>
/// Staff traits: one or two per person at most (many have none), fixed for life (from the person's id), some
/// of them bad. The race-day ones become <see cref="CrewTrait"/>; the factory ones act in the league.
/// </summary>
public static class StaffTraits
{
    public sealed record Trait(string Code, string Role, string Name, string Description, bool Negative, CrewTrait Crew = CrewTrait.None);

    public static readonly Trait[] All =
    {
        new("AFINADOR", StaffRole.RaceEngineer, "Afinador", "Encuentra el reglaje antes: la zona buena se estrecha más rápido.", false, CrewTrait.Tuner),
        new("LLUVIA", StaffRole.RaceEngineer, "Mago de la lluvia", "Llama a boxes por el tiempo una vuelta antes que nadie.", false, CrewTrait.RainMan),
        new("MOTIVADOR", StaffRole.RaceEngineer, "Motivador", "Crea química con su piloto el doble de rápido.", false),
        new("TESTARUDO", StaffRole.RaceEngineer, "Testarudo", "Le cuesta conectar: la química con el piloto crece a la mitad.", true),
        new("MANOS_RAPIDAS", StaffRole.PitCrew, "Manos rápidas", "Paradas 0,25 s más rápidas.", false, CrewTrait.FastHands),
        new("INFALIBLE", StaffRole.PitCrew, "Infalible", "Nunca hace una parada desastrosa.", false, CrewTrait.Flawless),
        new("INCANSABLE", StaffRole.PitCrew, "Incansable", "Se cansa la mitad entrenando.", false),
        new("NERVIOS", StaffRole.PitCrew, "Nervios", "Con un rival cerca, el doble de paradas desastrosas.", true, CrewTrait.Nerves),
        new("CUIDADOSO", StaffRole.DepartmentChief, "Cuidadoso", "Las piezas de su departamento se desgastan un 15 % menos.", false),
        new("AMBICIOSO", StaffRole.DepartmentChief, "Ambicioso", "La fábrica puede llevar un diseño más a la vez.", false),
        new("VISIONARIO", StaffRole.DepartmentChief, "Visionario", "Trabajando en la próxima era, avanza un 50 % más.", false),
        new("DERROCHADOR", StaffRole.DepartmentChief, "Derrochador", "Los diseños de su departamento cuestan un 20 % más.", true),
    };

    public static Trait? Get(string code) => All.FirstOrDefault(t => t.Code == code);

    /// <summary>A person's traits: about half have one, a few two (never two bad ones, never a contradiction).</summary>
    public static List<string> For(string role, string staffId)
    {
        var pool = All.Where(t => t.Role == role).ToList();
        var result = new List<string>();
        if (pool.Count == 0) return result;
        double r = LocalGameApi.Roll(staffId + "trait");
        int count = r < 0.45 ? 0 : r < 0.88 ? 1 : 2;
        for (int i = 0; i < count; i++)
        {
            var options = pool.Where(t => !result.Contains(t.Code) && !(t.Negative && result.Any(c => Get(c)!.Negative))).ToList();
            if (options.Count == 0) break;
            // Good traits are three times as common as bad ones.
            double total = options.Sum(t => t.Negative ? 1 : 3);
            double pick = LocalGameApi.Roll($"{staffId}trait{i}") * total;
            var chosen = options[^1];
            foreach (var t in options) { chosen = t; if ((pick -= t.Negative ? 1 : 3) <= 0) break; }
            result.Add(chosen.Code);
        }
        return result;
    }

    public static CrewTrait Crew(IEnumerable<string> codes) =>
        codes.Select(Get).Where(t => t != null).Aggregate(CrewTrait.None, (f, t) => f | t!.Crew);
}
