using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>
/// Drivers improve as in Motorsport Manager: every Grand Prix earns them experience (XP); each
/// <see cref="XpPerPoint"/> XP is an improvement point, and each point buys +1 in one stat, up to that
/// stat's potential. How fast a driver learns is personal (<see cref="XpRate"/>: young drivers soak it up,
/// veterans much less) and the team's simulator multiplies it (<see cref="Eras.SimulatorXp"/>).
/// </summary>
public static class DriverProgression
{
    /// <summary>XP that makes one improvement point.</summary>
    public const int XpPerPoint = 100;

    /// <summary>
    /// XP a race gives before the driver's rate and the simulator: 30 for taking part, +3 per place ahead
    /// of last on a 22-car grid (a win 93), 20 if he retires (he still learnt something).
    /// </summary>
    public static int RaceXp(int position, bool retired, int gridSize = 22) =>
        retired ? 20 : 30 + 3 * Math.Max(0, gridSize - position);

    /// <summary>
    /// The driver's learning rate in % (100 = normal): by age, ±12 % personal (fixed by <paramref name="roll"/>
    /// in 0..1). Under 23: ~140 %, 23-27: ~115 %, 28-31: ~90 %, 32-35: ~65 %, older ~45 %.
    /// </summary>
    public static int XpRate(int age, double roll)
    {
        double byAge = age < 23 ? 140 : age < 28 ? 115 : age < 32 ? 90 : age < 36 ? 65 : 45;
        return (int)Math.Round(Math.Clamp(byAge + (roll - 0.5) * 24, 30, 160));
    }

    /// <summary>XP a race gives once the driver's rate and the simulator are applied.</summary>
    public static int Earned(int raceXp, int ratePercent, double simulatorFactor) =>
        (int)Math.Round(raceXp * ratePercent / 100.0 * simulatorFactor);

    /// <summary>Room left in a stat before its potential.</summary>
    public static int Headroom(IReadOnlyDictionary<string, int> stats, IReadOnlyDictionary<string, int> potential, string key) =>
        Math.Max(0, potential.GetValueOrDefault(key, 0) - stats.GetValueOrDefault(key, 0));

    /// <summary>
    /// Overall rating after training: the starting overall plus the weight of the trained points (pace counts
    /// four tenths, the seven stats share the rest).
    /// </summary>
    public static int Overall(int baseOverall, IReadOnlyDictionary<string, int> trained, IReadOnlyList<string> keys) =>
        Math.Min(99, baseOverall + (int)Math.Round(0.4 * trained.GetValueOrDefault("pace") + 0.6 * keys.Sum(k => trained.GetValueOrDefault(k)) / keys.Count));

    /// <summary>
    /// Where a computer-run team spends a point: the stat that matters most for lap time and still has room
    /// (pace first, then braking, racecraft, consistency, tyres, defending, starts).
    /// </summary>
    public static string? AiPick(IReadOnlyDictionary<string, int> stats, IReadOnlyDictionary<string, int> potential)
    {
        string[] order = { "pace", "braking", "racecraft", "consistency", "tyreManagement", "defending", "starts" };
        // Spread the points: the stat furthest below its potential among the top three that still have room.
        return order.Where(k => Headroom(stats, potential, k) > 0).Take(3).OrderByDescending(k => Headroom(stats, potential, k)).FirstOrDefault();
    }

    /// <summary>
    /// The driver on race day with his trained points (roster-scale points per stat): each point is worth
    /// <see cref="RosterEntry.Spread"/> on the simulation scale, and pace points also add to his skill.
    /// </summary>
    public static Driver Apply(Driver d, IReadOnlyDictionary<string, int> trained)
    {
        if (trained.Count == 0) return d;
        int T(string k) => (int)Math.Round(trained.GetValueOrDefault(k) * RosterEntry.Spread);
        int C(int v) => Math.Clamp(v, 0, 100);
        var a = d.Abilities;
        return d with
        {
            Skill = d.Skill + trained.GetValueOrDefault("pace") * RosterEntry.SkillPerPoint,
            Abilities = a with
            {
                Pace = C(a.Pace + T("pace")),
                Braking = C(a.Braking + T("braking")),
                Racecraft = C(a.Racecraft + T("racecraft")),
                Defending = C(a.Defending + T("defending")),
                Consistency = C(a.Consistency + T("consistency")),
                TyreManagement = C(a.TyreManagement + T("tyreManagement")),
                Starts = C(a.Starts + T("starts")),
            },
        };
    }
}
