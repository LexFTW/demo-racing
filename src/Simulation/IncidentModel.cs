using System;

namespace DemoRacing.Simulation;

/// <summary>What race control does about a car stopped on track.</summary>
public enum IncidentResponse { LocalYellow, Vsc, SafetyCar }

/// <summary>A car that has just crashed out: where, how fast and in what conditions, for race control.</summary>
public sealed record CrashReport(string CarId, double Progress, bool InRunOff, double Kmh, bool OpeningLap, double Wetness, bool Contact, bool Breakdown = false);

/// <summary>What a touch between two cars did.</summary>
public enum ContactOutcome { Touch, Spin, Damage, Out }

/// <summary>Two cars touched: the one who hit (<paramref name="AttackerId"/>), the one hit, what it did, and how much of it was the attacker's doing (0..1, for the stewards).</summary>
public sealed record ContactReport(string AttackerId, string VictimId, int Lap, ContactOutcome Outcome, double Blame, bool OpeningLap);

/// <summary>
/// Crashes and race control, with no scripted incident: a car only crashes out from something that happened
/// on track, and the flags depend on where and how.
/// <list type="bullet">
/// <item>A driver who goes off (a <see cref="MistakeKind.OffTrack"/> from <see cref="BattleModel"/>: battling,
/// or alone in the wet) usually rejoins; sometimes he finds the barrier. That is much likelier where the corner
/// has no run-off (walls) and the faster the corner, and twice as likely in the wet.</item>
/// <item>Contact: only between cars that physically meet on the road (<see cref="TrafficModel.Touches"/>), side by
/// side or nose to tail. Most only rub wheels; the harder ones are a touch, a spin, damage or a crash out.</item>
/// <item>Race control: a car parked in a gravel trap mostly needs only a local yellow while the marshals
/// recover it; one in the barrier or in the middle of the road calls a VSC or the safety car; the opening lap
/// (debris, a bunched field) and rain make the safety car likelier.</item>
/// <item>League races: a broken part usually limps back to the pits, but now and then the car stops out on
/// the circuit (a VSC while it is moved away).</item>
/// </list>
/// Tuned for the game's 30-lap races: about one race in three sees a crash, a safety car in about one in four.
/// </summary>
public static class IncidentModel
{
    /// <summary>Chance that an off where there is run-off ends in the barrier.</summary>
    public const double RunOffCrash = 0.12;
    /// <summary>Chance that an off where there is none (walls, a street circuit) ends in the barrier.</summary>
    public const double WallCrash = 0.30;
    /// <summary>Chance an off ends in a crash out.</summary>
    /// <param name="inRunOff">The corner has run-off (gravel, asphalt) where the car goes.</param>
    /// <param name="kmh">Speed through the corner.</param>
    /// <param name="wetness">Water on the track (0..1).</param>
    /// <param name="consistency">The driver's consistency (0..100): good drivers catch it.</param>
    public static double CrashChance(bool inRunOff, double kmh, double wetness, double consistency)
    {
        double speed = Math.Clamp(kmh / 180.0, 0.6, 1.7);
        double wet = 1 + Math.Clamp(wetness, 0, 1);
        double skill = 1.3 - consistency / 170.0;
        return Math.Clamp((inRunOff ? RunOffCrash : WallCrash) * speed * wet * skill, 0, 0.8);
    }

    /// <summary>When two cars' bodywork meets: chance that it is a contact, and not a matter of centimetres.</summary>
    public const double TouchChance = 0.04;

    /// <summary>
    /// Chance that two cars that have come together (<see cref="TrafficModel.Touches"/>) do hit each other: into a
    /// braking zone, with an aggressive driver, in the wet and in the opening lap's crowd it is likelier; teammates take care.
    /// </summary>
    public static double ContactChance(double aggression, bool braking, bool rear, double wetness, bool opening, bool teammates) =>
        Math.Clamp(TouchChance * (0.5 + aggression / 100.0) * (braking ? 1.6 : 1) * (rear ? 0.6 : 1) * (1 + Math.Clamp(wetness, 0, 1))
            * (opening ? 1.25 : 1) * (teammates ? 0.25 : 1), 0, 0.6);

    /// <summary>
    /// Of the contacts, the chance of a hard one (<see cref="Outcome"/>) rather than wheels rubbing: the faster the
    /// cars come together (track units per simulated second), under braking and if the other car moved to cover.
    /// </summary>
    public static double HardChance(double closing, bool braking, bool rear, bool defended, double wetness) =>
        Math.Clamp(0.12 + 0.006 * Math.Min(closing, 30) + (braking ? 0.10 : 0) + (rear ? 0.12 : 0) + (defended ? 0.10 : 0) + 0.10 * Math.Clamp(wetness, 0, 1), 0, 0.8);

    /// <summary>Rubbing wheels: how long it upsets both cars (simulated seconds), their pace meanwhile and the damage.</summary>
    public const double RubSeconds = 1.6, RubPace = 0.90, RubDamage = 0.012;
    /// <summary>Sideways speed the cars are thrown apart at, in track units per simulated second: rubbing, and at the hardest.</summary>
    public const double RubShove = 14, HardShove = 34;

    /// <summary>What a contact does (<paramref name="roll"/> uniform 0..1): mostly a touch or a spin, sometimes damage or out.</summary>
    public static ContactOutcome Outcome(double roll) =>
        roll < 0.40 ? ContactOutcome.Touch : roll < 0.68 ? ContactOutcome.Spin : roll < 0.88 ? ContactOutcome.Damage : ContactOutcome.Out;

    /// <summary>How much a contact was the attacker's doing (0..1): his aggression, less if the other car moved under braking.</summary>
    public static double Blame(double aggression, bool defended, bool opening, double roll) =>
        Math.Clamp(0.30 + 0.40 * aggression / 100.0 - (defended ? 0.25 : 0) - (opening ? 0.10 : 0) + 0.35 * roll, 0, 1);

    /// <summary>Pace lost per unit of damage (a broken front wing ~0.5: 2.5 % slower, a stop for a new nose pays).</summary>
    public const double DamagePace = 0.05;
    /// <summary>Extra seconds in the box to change the nose (any damage over <see cref="RepairThreshold"/>).</summary>
    public const double RepairSeconds = 6;
    public const double RepairThreshold = 0.1;

    /// <summary>
    /// Race control's call for a crash (<paramref name="roll"/> uniform 0..1): the chance of a safety car
    /// and of a VSC depend on where the car is and what is going on.
    /// </summary>
    public static IncidentResponse Respond(CrashReport crash, double roll, bool street)
    {
        var (sc, vsc) = Odds(crash, street);
        return roll < sc ? IncidentResponse.SafetyCar : roll < sc + vsc ? IncidentResponse.Vsc : IncidentResponse.LocalYellow;
    }

    /// <summary>The (safety car, VSC) chances for a crash; the rest is a local yellow.</summary>
    public static (double SafetyCar, double Vsc) Odds(CrashReport crash, bool street)
    {
        if (crash.Breakdown)
        {
            // A car broken down beside the road: the marshals push it away under VSC, a safety car if it is in a bad spot.
            double b = street ? 0.45 : 0.12;
            return (b, (1 - b) * 0.6);
        }
        double sc = crash.InRunOff ? 0.12 : 0.55;
        if (crash.Kmh > 220) sc += 0.10;
        if (crash.OpeningLap) sc += 0.25;           // debris and a bunched field
        if (crash.Contact) sc += 0.10;
        if (crash.Wetness > 0.3) sc += 0.10;
        if (street) sc += 0.20;                       // nowhere to put the car
        sc = Math.Clamp(sc, 0, 0.92);
        double vsc = (1 - sc) * (crash.InRunOff ? 0.42 : 0.65);
        return (sc, vsc);
    }

    /// <summary>Race seconds of local yellow while the marshals recover a car from the run-off.</summary>
    public static double YellowSeconds(double roll) => 25 + 25 * roll;

    /// <summary>Race seconds of VSC (about one lap, up to two).</summary>
    public static double VscSeconds(double lapSeconds, double roll) => lapSeconds * (0.9 + 0.8 * roll);

    /// <summary>Pace under the virtual safety car (all cars hold a delta about 40 % slower).</summary>
    public const double VscPace = 0.62;
}
