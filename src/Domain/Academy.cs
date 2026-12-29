using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>
/// The team's own academy: youngsters of 16 and 17 signed each season, who race in the junior categories while the
/// team trains them. From 18 they can take a seat, go on loan or be sold; at 21 they leave. Its level (the
/// Academia of the team's base) gives the places, how many candidates come, how good, how well they are read and trained.
/// </summary>
public static class Academy
{
    public const int DebutAge = 18, LeaveAge = 21;
    public const long SignFee = 800_000;
    /// <summary>What each youngster at home costs per Grand Prix.</summary>
    public const long PerRace = 100_000;
    public const int JuniorGrid = 20;

    public static int Slots(int level) => level >= 5 ? 3 : level >= 3 ? 2 : 1;
    public static int Candidates(int level) => level >= 4 ? 4 : 3;
    /// <summary>
    /// Points off their potential against the youngsters who make it on their own: every team brings up boys, and
    /// the grid mustn't fill with stars. The best academies almost make up for it.
    /// </summary>
    public static int Rough(int level) => level switch { <= 1 => 5, 2 => 4, 3 => 4, 4 => 3, _ => 2 };

    /// <summary>What a team wants for lending him a car: nothing if he is as good as its worse driver, more the greener he is (null = not even paid).</summary>
    public static long? LoanFee(int overall, int worse) => (worse - overall) switch { <= 2 => 0, <= 12 and var gap => (gap - 2) * 300_000L, _ => null };
    public static double Training(int level) => 1 + 0.08 * (level - 1);

    /// <summary>The scouts' reading of a potential: narrower with a better academy and with every season at home.</summary>
    public static (int Low, int High) Range(int overall, int potential, int level, int seasons, double rollLow, double rollHigh)
    {
        int wide = Math.Max(1, (level switch { <= 1 => 7, 2 => 6, 3 => 5, 4 => 3, _ => 2 }) - seasons);
        int Side(double roll) => (int)Math.Ceiling(wide * (0.3 + 0.7 * roll));
        int low = Math.Clamp(potential - Side(rollLow), Math.Min(overall, potential), 99);
        return (low, Math.Min(99, potential + Side(rollHigh)));
    }

    /// <summary>Where he finishes a junior race: against what is normal at his age, with a good deal of luck.</summary>
    public static int JuniorPosition(int overall, int age, double roll)
    {
        double ahead = overall - (64 + 4 * (age - 16));
        return (int)Math.Clamp(Math.Round(10 - ahead * 0.9 + (roll - 0.5) * 12), 1, JuniorGrid);
    }

    public static int JuniorXp(int position) => 30 + 3 * (JuniorGrid - position);

    /// <summary>What another team pays for him: half on what he is, half on what he looks like becoming.</summary>
    public static long Price(int overall, int low, int high, double factor = 1) =>
        Math.Max(400_000, (long)Math.Round((0.5 * overall + 0.25 * (low + high) - 65) * 600_000 * 0.45 * factor / 100_000) * 100_000);

    // ---------- What he works on ----------

    public static readonly IReadOnlyList<(string Id, string Name, string What, string[] Stats)> Focuses = new[]
    {
        ("ALL", "Completo", "un poco de todo", Array.Empty<string>()),
        ("SPEED", "Velocidad", "ritmo, frenada y salidas", new[] { "pace", "braking", "starts" }),
        ("RACING", "Cuerpo a cuerpo", "pilotaje y defensa", new[] { "racecraft", "defending" }),
        ("HEAD", "Cabeza", "consistencia y neumáticos", new[] { "consistency", "tyreManagement" }),
    };

    /// <summary>The stat a training point goes to: of his focus, the one with most to gain (when it's full, any other).</summary>
    public static string? Pick(string focus, IReadOnlyDictionary<string, int> stats, IReadOnlyDictionary<string, int> potential)
    {
        var mine = Focuses.FirstOrDefault(f => f.Id == focus).Stats ?? Array.Empty<string>();
        return mine.Where(k => DriverProgression.Headroom(stats, potential, k) > 0).OrderByDescending(k => DriverProgression.Headroom(stats, potential, k)).FirstOrDefault()
            ?? DriverProgression.AiPick(stats, potential);
    }
}
