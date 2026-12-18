using System;

namespace DemoRacing.Simulation;

/// <summary>
/// The people behind a car on race day (league staff; quick races get the average crew):
/// <list type="bullet">
/// <item>Its <b>race engineer</b>: <see cref="Setup"/> narrows the set-up zone sooner in practice,
/// <see cref="Strategy"/> calls a stop for the weather at the right time, and <see cref="Chemistry"/> (races
/// together with this driver, 0-1) is a little pace.</item>
/// <item>The team's <b>pit crew</b>: the time stationary in the box (about 1.9-3.3 s on speed), slow stops
/// (consistency), botched ones (composure) and the wait when both cars come in together (teamwork), worse
/// when tired (<see cref="Fatigue"/>), better after a weekend training (<see cref="Training"/>).</item>
/// </list>
/// Stats are 0-100 (50 = average). <see cref="Traits"/> are the staff's (see <see cref="CrewTrait"/>).
/// </summary>
public sealed record CarCrew
{
    public int Setup { get; init; } = 50;
    public int Strategy { get; init; } = 50;
    public double Chemistry { get; init; }
    public int PitSpeed { get; init; } = 50;
    public int PitConsistency { get; init; } = 50;
    public int PitComposure { get; init; } = 50;
    public int PitTeamwork { get; init; } = 50;
    /// <summary>0 (fresh) to 1 (exhausted): the crew's slips.</summary>
    public double Fatigue { get; init; }
    /// <summary>The crew trained the stops this weekend (a little quicker).</summary>
    public bool Training { get; init; }
    public CrewTrait Traits { get; init; }

    public static readonly CarCrew Average = new();

    /// <summary>How wide the set-up zone is against an average engineer's (1.15 for the worst, 0.85 for the best).</summary>
    public double SetupWidth => (1.15 - 0.3 * Math.Clamp(Setup, 0, 100) / 100.0) * (Traits.HasFlag(CrewTrait.Tuner) ? 0.9 : 1);

    /// <summary>How long the engineer lets a car stay out on the wrong tyre for the weather (lower = sooner).</summary>
    public double WeatherBoldness => (1.3 - 0.6 * Math.Clamp(Strategy, 0, 100) / 100.0) * (Traits.HasFlag(CrewTrait.RainMan) ? 0.75 : 1);

    /// <summary>Pace from the engineer's chemistry with the driver (up to +0.3 %).</summary>
    public double ChemistryPace => 1 + 0.003 * Math.Clamp(Chemistry, 0, 1);

    private double Tired(int stat) => Math.Clamp(stat - 30 * Fatigue, 0, 100) / 100.0;

    /// <summary>
    /// Seconds stationary in the box: 3.25 s (the slowest crew) to 1.85 s (the fastest); now and then a slow
    /// stop (+1-3 s) or a botched one (+5-9 s: a wheel nut, the jack), and the wait behind the teammate.
    /// </summary>
    /// <param name="rolls">Three numbers in [0, 1) (the race's random generator).</param>
    /// <param name="pressure">A close fight (more botches if the crew lacks composure).</param>
    /// <param name="queue">The teammate is still in the box (double stack).</param>
    public double StationarySeconds(double r1, double r2, double r3, bool pressure, bool queue)
    {
        double speed = Math.Clamp(PitSpeed + (Training ? 8 : 0), 0, 100) / 100.0;
        double t = 3.25 - 1.4 * speed - (Traits.HasFlag(CrewTrait.FastHands) ? 0.25 : 0) + 0.3 * Fatigue;
        double slow = 0.10 * (1.3 - Tired(PitConsistency));
        double botch = Traits.HasFlag(CrewTrait.Flawless) ? 0 : 0.012 * (1.5 - Tired(PitComposure)) * (pressure ? 1.5 : 1) * (Traits.HasFlag(CrewTrait.Nerves) && pressure ? 2 : 1);
        if (r1 < botch) t += 5 + 4 * r2;
        else if (r1 < botch + slow) t += 1 + 2 * r2;
        if (queue) t += 2.5 * (1.3 - Math.Clamp(PitTeamwork, 0, 100) / 100.0) + r3;
        return Math.Max(1.8, t);
    }
}

/// <summary>Staff traits that act on race day (the rest act in the factory).</summary>
[Flags]
public enum CrewTrait
{
    None = 0,
    /// <summary>Engineer: the set-up zone 10 % narrower.</summary>
    Tuner = 1,
    /// <summary>Engineer: calls the rain (and the dry) a lap sooner.</summary>
    RainMan = 2,
    /// <summary>Pit crew: 0.25 s quicker.</summary>
    FastHands = 4,
    /// <summary>Pit crew: never botches a stop.</summary>
    Flawless = 8,
    /// <summary>Pit crew: twice the botches in a close fight.</summary>
    Nerves = 16,
}
