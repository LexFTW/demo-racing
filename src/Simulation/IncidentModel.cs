using System;

namespace DemoRacing.Simulation;

/// <summary>What race control does about a car stopped on track.</summary>
public enum IncidentResponse { LocalYellow, Vsc, SafetyCar }

/// <summary>A car that has just crashed out: where, how fast and in what conditions, for race control.</summary>
public sealed record CrashReport(string CarId, double Progress, bool InRunOff, double Kmh, bool OpeningLap, double Wetness, bool Contact, bool Breakdown = false);

/// <summary>
/// Crashes and race control, with no scripted incident: a car only crashes out from something that happened
/// on track, and the flags depend on where and how.
/// <list type="bullet">
/// <item>A driver who goes off (a <see cref="MistakeKind.OffTrack"/> from <see cref="BattleModel"/>: battling,
/// or alone in the wet) usually rejoins; sometimes he finds the barrier. That is much likelier where the corner
/// has no run-off (walls) and the faster the corner, and twice as likely in the wet.</item>
/// <item>The opening lap: a bunched field into the first braking zones. Cars right behind another can touch:
/// most are just a spin, some a crash out.</item>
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
    /// <summary>Per braking zone on the opening lap: chance of contact for a car right on the tail of another.</summary>
    public const double OpeningContact = 0.02;
    /// <summary>Gap (s) to the car ahead within which opening-lap contact can happen.</summary>
    public const double ContactGap = 0.35;
    /// <summary>Opening lap braking zones in which contact can happen (the first corners, where the pack is tight).</summary>
    public const int OpeningCorners = 4;
    /// <summary>Of the contacts, how many put the car out (the rest are a spin).</summary>
    public const double ContactCrash = 0.4;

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

    /// <summary>Chance of contact for a car into an opening-lap braking zone <paramref name="gap"/> s behind another.</summary>
    public static double ContactChance(double gap, double aggression, int cornerIndex)
    {
        if (gap >= ContactGap || cornerIndex >= OpeningCorners) return 0;
        double close = 1 - gap / ContactGap;
        double first = cornerIndex == 0 ? 1.8 : 1;   // Turn 1 is where it all happens
        return OpeningContact * close * first * (0.6 + aggression / 100.0);
    }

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
