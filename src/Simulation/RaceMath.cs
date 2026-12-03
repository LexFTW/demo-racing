using System;

namespace DemoRacing.Simulation;

/// <summary>Small numeric helpers shared by the simulation and the track geometry.</summary>
public static class RaceMath
{
    public static double Clamp(double value, double min, double max) => Math.Min(max, Math.Max(min, value));

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    public static double Smoothstep(double t) => t * t * (3 - 2 * t);

    /// <summary>JavaScript-compatible <c>Math.round</c> (halves round towards +infinity).</summary>
    public static double JsRound(double v) => Math.Floor(v + 0.5);

    /// <summary>Wraps a progress value into [0, 1).</summary>
    public static double WrapProgress(double p) => ((p % 1) + 1) % 1;

    /// <summary>Forward distance (0..1) travelled from <paramref name="from"/> to <paramref name="to"/>, wrapping past 1.</summary>
    public static double ForwardProgressDistance(double from, double to) => WrapProgress(to - from);

    /// <summary>True if wrapped progress <paramref name="p"/> lies in the wrap-aware inclusive range [start, end].</summary>
    public static bool ProgressInRange(double p, double start, double end) =>
        ForwardProgressDistance(start, p) <= ForwardProgressDistance(start, end);

    /// <summary>Shortest-path angular difference between two headings, in (-PI, PI].</summary>
    public static double HeadingDelta(double a, double b)
    {
        double diff = b - a;
        while (diff > Math.PI) diff -= Math.PI * 2;
        while (diff < -Math.PI) diff += Math.PI * 2;
        return diff;
    }

    /// <summary>Interpolated lookup into a per-sample table at fractional lap progress (0..1, wraps).</summary>
    public static double SampleLoop(double[] table, double progress)
    {
        double p = WrapProgress(progress);
        int count = table.Length;
        double exact = p * count;
        int i0 = (int)Math.Floor(exact) % count;
        int i1 = (i0 + 1) % count;
        double t = exact - Math.Floor(exact);
        return table[i0] + (table[i1] - table[i0]) * t;
    }

    /// <summary>Race distance in laps: completed laps plus current-lap progress.</summary>
    public static double RaceDistance(RaceCarState car) => car.Lap - 1 + car.Progress;
}
