using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

/// <summary>
/// The stewards (race direction) and the contacts between cars. A touch that did nothing much may only be
/// noted; anything else is investigated: the car that hit is flagged "under investigation", and after a lap
/// or two the stewards decide from how much it was his doing (<see cref="ContactReport.Blame"/>) and what
/// it caused:
/// <list type="bullet">
/// <item>racing incident: no further action;</item>
/// <item>guilty of a touch: a warning (the second warning of the race is 5 s);</item>
/// <item>guilty of a spin: 5 s; of damage or putting the other car out: 10 s.</item>
/// </list>
/// The car under investigation can give the place back (it lets the other car by); once it is behind it
/// again the stewards drop the case. Time penalties are added at the flag.
/// </summary>
public sealed class Stewards
{
    private sealed class Case
    {
        public required ContactReport Report;
        public double DecideAt;
        public double Roll;
    }

    private readonly List<Case> _open = new();
    private readonly Func<double> _roll;

    public Stewards(Func<double> roll) => _roll = roll;

    /// <summary>Investigations still open.</summary>
    public int Open => _open.Count;

    /// <summary>A contact on track: returns race direction's message (null = only noted).</summary>
    public string? Report(ContactReport report, RaceCarState attacker, RaceCarState victim, double now)
    {
        string a = Surname(attacker), v = Surname(victim);
        if (report.Outcome == ContactOutcome.Touch && report.Blame < 0.55 && _roll() < 0.6)
            return $"Dirección de carrera: toque entre {a} y {v} en la vuelta {report.Lap}, anotado. Sin investigación.";
        if (attacker.UnderInvestigation || attacker.Retired) return null;
        _open.Add(new Case { Report = report, DecideAt = now + 60 + 90 * _roll(), Roll = _roll() });
        attacker.UnderInvestigation = true;
        attacker.InvestigationWith = victim.CarId;
        return $"Dirección de carrera investiga el incidente entre {a} y {v} en la vuelta {report.Lap}";
    }

    /// <summary>Decides the cases due; returns race direction's messages and the cars concerned.</summary>
    public List<(string Message, string CarId)> Update(IReadOnlyList<RaceCarState> cars, double now)
    {
        var said = new List<(string, string)>();
        foreach (var c in _open.ToList())
        {
            var attacker = cars.First(x => x.CarId == c.Report.AttackerId);
            var victim = cars.First(x => x.CarId == c.Report.VictimId);
            string a = Surname(attacker), v = Surname(victim);
            // The place given back: the other car is ahead again.
            if (attacker.GiveBackTo == victim.CarId && !victim.Retired && victim.Position < attacker.Position)
            {
                Close(c, attacker);
                said.Add(($"Dirección de carrera: {a} devuelve la posición a {v}. Sin más acción.", attacker.CarId));
                continue;
            }
            if (attacker.Retired)
            {
                Close(c, attacker);
                continue;
            }
            if (now < c.DecideAt) continue;
            Close(c, attacker);
            if (c.Roll >= c.Report.Blame)
            {
                said.Add(($"Dirección de carrera: incidente de carrera entre {a} y {v}. Sin más acción.", attacker.CarId));
                continue;
            }
            double penalty = PenaltyFor(c.Report.Outcome, attacker);
            if (penalty <= 0)
            {
                attacker.Warnings++;
                said.Add(($"Dirección de carrera: advertencia a {a} por el toque con {v}.", attacker.CarId));
                continue;
            }
            attacker.PenaltySeconds += penalty;
            attacker.Penalties++;
            string why = c.Report.Outcome switch
            {
                ContactOutcome.Out => $"provocar el abandono de {v}",
                ContactOutcome.Damage => $"provocar una colisión con {v}",
                ContactOutcome.Spin => $"hacer trompear a {v}",
                _ => $"reincidir tras una advertencia (toque con {v})",
            };
            said.Add(($"Dirección de carrera: {penalty:0} s de penalización a {a} por {why}.", attacker.CarId));
        }
        return said;
    }

    /// <summary>0 = a warning; the second warning of a race is 5 s.</summary>
    private static double PenaltyFor(ContactOutcome outcome, RaceCarState attacker) => outcome switch
    {
        ContactOutcome.Out or ContactOutcome.Damage => 10,
        ContactOutcome.Spin => 5,
        _ => attacker.Warnings >= 1 ? 5 : 0,
    };

    private void Close(Case c, RaceCarState attacker)
    {
        _open.Remove(c);
        attacker.UnderInvestigation = false;
        attacker.InvestigationWith = null;
        attacker.GiveBackTo = null;
    }

    /// <summary>The car under investigation offers to give the place back (it lets the other one by).</summary>
    public bool GiveBack(RaceCarState attacker, IReadOnlyList<RaceCarState> cars)
    {
        if (!attacker.UnderInvestigation || attacker.InvestigationWith is not { } id) return false;
        var victim = cars.FirstOrDefault(c => c.CarId == id);
        if (victim == null || victim.Retired || victim.Position < attacker.Position) return false;
        attacker.GiveBackTo = id;
        return true;
    }

    private static string Surname(RaceCarState c) => Drivers.Get(c.DriverId).Name.Split(' ')[^1];
}
