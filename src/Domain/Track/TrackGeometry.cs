using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Simulation;

namespace DemoRacing.Domain.Track;

/// <summary>
/// Curvature-driven track analysis, ported from the web demo's <c>track.types.ts</c>:
/// corner speed factor, pit zone placement and gravel run-off selection.
/// </summary>
public static class TrackGeometry
{
    private const double PitZoneCurvatureThreshold = 0.018;
    private const double PitZoneSpanFraction = 0.07;
    private const int PitZoneEdgeMargin = 4;
    private const double PitZoneForwardBias = 0.35;

    private const double EscapeZoneCurvatureMin = 0.05;
    private const double EscapeZoneMinSeparationFraction = 0.12;
    private const double EscapeZoneSpanFraction = 0.028;
    private const int MaxEscapeZones = 4;

    /// <summary>Margin added around the track bounds so trackside scenery has room.</summary>
    public const double SceneryMargin = 200;

    public static double[] Curvature(double[] headings)
    {
        int n = headings.Length;
        var c = new double[n];
        for (int i = 0; i < n; i++) c[i] = Math.Abs(RaceMath.HeadingDelta(headings[i], headings[(i + 1) % n]));
        return c;
    }

    public static double[] ComputeHeadings(IReadOnlyList<TrackPoint> line)
    {
        int n = line.Count;
        var h = new double[n];
        for (int i = 0; i < n; i++)
        {
            var p = line[i];
            var next = line[(i + 1) % n];
            h[i] = Math.Atan2(next.Y - p.Y, next.X - p.X);
        }
        return h;
    }

    /// <summary>
    /// Physical speed profile of a lap, the way lap-time simulators do it: the apex speed each bend allows
    /// (lateral grip rising with downforce), then a backward pass for braking zones and a forward pass for
    /// traction out of corners. Track units are scaled to the real circuit length so radii are realistic.
    /// </summary>
    /// <param name="centre">Centre line of the road: lap progress is measured along it.</param>
    /// <param name="offsets">Racing line, as sideways offsets from the centre line: the path the car really drives. Its
    /// bends are wider than the road's, so the car carries more speed and gets on the power as the line opens up.</param>
    /// <returns>Pace multiplier per sample (harmonic-mean normalised, so lap time is unchanged) and km/h.</returns>
    public static (double[] Factor, double[] Kmh) ComputeSpeedProfile(IReadOnlyList<TrackPoint> centre, double[] centreHeadings, double metresPerUnit, IReadOnlyList<double> offsets)
    {
        int n = centre.Count;
        var line = new TrackPoint[n];
        for (int i = 0; i < n; i++)
        {
            // Headings belong to the stretch after each point: square to the road at the point is halfway to the previous one.
            double heading = centreHeadings[i] - RaceMath.HeadingDelta(centreHeadings[(i - 1 + n) % n], centreHeadings[i]) / 2;
            line[i] = new TrackPoint(centre[i].X - Math.Sin(heading) * offsets[i], centre[i].Y + Math.Cos(heading) * offsets[i]);
        }
        var headings = ComputeHeadings(line);

        // Same metres-per-unit on every circuit: a bend that looks the same size is taken at the same speed.
        // The path is shorter than the centre line on the inside of a bend and longer on the outside.
        var step = new double[n];
        double centreStep = 0;
        for (int i = 0; i < n; i++)
        {
            step[i] = Math.Max(1e-3, Dist(line[i], line[(i + 1) % n]) * metresPerUnit);
            centreStep += Dist(centre[i], centre[(i + 1) % n]) * metresPerUnit / n;
        }
        double ds = step.Average();

        // Curvature (1/m) from the heading change over a short window, then smoothed: the traced SVGs are noisy.
        const int window = 4;
        var raw = new double[n];
        for (int i = 0; i < n; i++)
        {
            double along = 0;
            for (int d = -window; d < window; d++) along += (step[((i + d) % n + n) % n] + step[((i + d + 1) % n + n) % n]) / 2;
            raw[i] = Math.Abs(RaceMath.HeadingDelta(headings[((i - window) % n + n) % n], headings[(i + window) % n])) / along;
        }
        var curvature = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int d = -3; d <= 3; d++) sum += raw[((i + d) % n + n) % n];
            curvature[i] = sum / 7;
        }

        const double vTop = 92;        // ~330 km/h
        // Braking grows with speed (downforce): ~3.2 g at 330 km/h easing to ~1.9 g at 80 km/h.
        // Softer than a real F1 car on purpose so the slowdown reads clearly on a phone screen.
        double Brake(double speed) => 12 + 0.22 * speed;
        // Grip set so that lap speeds stay those the rest of the game is balanced on (about 230 km/h on average over
        // the calendar): the racing line's bends are wider than the road's, so they need less of it.
        const double gripBase = 10;    // lateral grip (m/s²) at low speed...
        const double gripAero = 0.23;  // ...plus downforce: a_lat = gripBase + gripAero * v
        double Accel(double v) => 1.5 + 12 * Math.Max(0, 1 - v / vTop);

        var v = new double[n];
        for (int i = 0; i < n; i++)
        {
            double k = curvature[i];
            if (k < 1e-6)
            {
                v[i] = vTop;
                continue;
            }
            double r = 1 / k;
            // Solve v² = (gripBase + gripAero v) r for the apex speed.
            double apex = (gripAero * r + Math.Sqrt(gripAero * gripAero * r * r + 4 * gripBase * r)) / 2;
            v[i] = Math.Min(vTop, apex);
        }

        // Combined grip ("friction circle"): the tyre's grip is shared between cornering and braking /
        // accelerating. Where the car is already turning, less is left to brake with, so braking
        // naturally eases off as the car turns in (trail braking) and power comes in as it unwinds.
        double Remaining(double speed, double k)
        {
            double used = speed * speed * k / (gripBase + gripAero * speed);
            return Math.Sqrt(Math.Max(0.12, 1 - used * used));
        }

        // Two laps of passes so the profile closes cleanly across the start/finish line.
        for (int lap = 0; lap < 2; lap++)
        {
            for (int i = 2 * n - 1; i >= 0; i--) // braking: can we slow down in time for what's ahead?
            {
                int a = i % n, b = (i + 1) % n;
                v[a] = Math.Min(v[a], Math.Sqrt(v[b] * v[b] + 2 * Brake(v[b]) * Remaining(v[b], curvature[b]) * step[a]));
            }
            for (int i = 0; i < 2 * n; i++) // traction: how fast can we be by the next sample?
            {
                int a = i % n, b = (i + 1) % n;
                v[b] = Math.Min(v[b], Math.Sqrt(v[a] * v[a] + 2 * Accel(v[a]) * Remaining(v[a], curvature[a]) * step[a]));
            }
        }

        // Round off the onset of braking and of acceleration (no instant switch from full throttle to full
        // brake): a moving average over ~60 m, only ever lowering speeds so every corner is still respected.
        int half = Math.Max(1, (int)Math.Round(30 / ds));
        var eased = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int d = -half; d <= half; d++) sum += v[((i + d) % n + n) % n];
            eased[i] = Math.Min(v[i], sum / (2 * half + 1));
        }
        v = eased;

        // Lap progress covered per second: the speed over the metres of path each piece of the lap takes. Averaged over
        // a few samples (the middle of the road has kinks in tight hairpins, the car's path doesn't) and kept near 1,
        // so that a car going round the outside doesn't shoot past while the one on the line clips the apex.
        var advance = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int d = -4; d <= 4; d++) sum += step[((i + d) % n + n) % n];
            advance[i] = v[i] / Math.Clamp(sum / 9 / centreStep, 0.8, 1.2);
        }
        double meanInverse = advance.Average(x => 1 / x);
        var factor = advance.Select(x => x * meanInverse).ToArray();
        var kmh = v.Select(x => x * 3.6).ToArray();
        return (factor, kmh);
    }

    /// <summary>
    /// DRS zones: the one or two longest stretches near top speed (at least 5% of a lap). The flap opens a
    /// little after the stretch begins (once the car is out of the previous corner) and closes at its end.
    /// </summary>
    public static IReadOnlyList<DrsZone> ComputeDrsZones(double[] kmh)
    {
        int n = kmh.Length;
        if (n == 0) return Array.Empty<DrsZone>();
        double threshold = kmh.Max() * 0.9;
        int startAt = Array.FindIndex(kmh, x => x < threshold);
        if (startAt < 0) return Array.Empty<DrsZone>();
        var runs = new List<(int Start, int Length)>();
        int run = 0;
        for (int k = 1; k <= n; k++)
        {
            int i = (startAt + k) % n;
            if (kmh[i] >= threshold) run++;
            else if (run > 0)
            {
                runs.Add(((i - run + n) % n, run));
                run = 0;
            }
        }
        return runs
            .Where(r => r.Length >= n * 0.05)
            .OrderByDescending(r => r.Length)
            .Take(2)
            .Select(r => new DrsZone(
                RaceMath.WrapProgress((r.Start + r.Length * 0.12) / n),
                RaceMath.WrapProgress((double)(r.Start + r.Length) / n)))
            .ToList();
    }

    /// <summary>Centres the pit zone on the straight containing the start/finish line (biased forward).</summary>
    public static PitLaneDefinition ComputePitZone(double[] headings, double forwardBias = PitZoneForwardBias)
    {
        int n = headings.Length;
        double[] curvature = Curvature(headings);

        int back = 0;
        while (back < n / 2.0 && curvature[((n - 1 - back) % n + n) % n] <= PitZoneCurvatureThreshold) back++;
        int forward = 0;
        while (forward < n / 2.0 && curvature[forward % n] <= PitZoneCurvatureThreshold) forward++;

        int safeBack = Math.Max(1, back - PitZoneEdgeMargin);
        int safeForward = Math.Max(1, forward - PitZoneEdgeMargin);

        int biasedCenter = (int)RaceMath.JsRound(-safeBack + (safeBack + safeForward) * (0.5 + forwardBias / 2));
        int centerOffset = Math.Max(-safeBack, Math.Min(safeForward, biasedCenter));

        int configuredSpan = Math.Max(1, (int)Math.Floor(n * PitZoneSpanFraction));
        int backSpan = Math.Max(1, Math.Min(configuredSpan, safeBack + centerOffset));
        int forwardSpan = Math.Max(1, Math.Min(configuredSpan, safeForward - centerOffset));

        double ToProgress(int offset) => ((offset % n + n) % n) / (double)n;
        return new PitLaneDefinition(
            EntryProgress: ToProgress(centerOffset - backSpan),
            ExitProgress: ToProgress(centerOffset + forwardSpan),
            CenterProgress: ToProgress(centerOffset));
    }

    /// <summary>Picks up to four of the sharpest, well-separated corners (clear of the pit straight) for gravel traps.</summary>
    public static List<EscapeZoneDefinition> ComputeEscapeZones(double[] headings, PitLaneDefinition pitLane)
    {
        int n = headings.Length;
        double[] raw = Curvature(headings);
        const int windowRadius = 6;
        var smoothed = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int d = -windowRadius; d <= windowRadius; d++) sum += raw[((i + d) % n + n) % n];
            smoothed[i] = sum / (windowRadius * 2 + 1);
        }

        var candidates = new List<(int Index, double Value)>();
        for (int i = 0; i < n; i++)
        {
            if (smoothed[i] < EscapeZoneCurvatureMin) continue;
            double prev = smoothed[(i - 1 + n) % n];
            double next = smoothed[(i + 1) % n];
            if (smoothed[i] >= prev && smoothed[i] >= next) candidates.Add((i, smoothed[i]));
        }
        candidates = candidates.OrderByDescending(c => c.Value).ToList();

        double minSeparation = n * EscapeZoneMinSeparationFraction;
        var chosen = new List<int>();
        foreach (var c in candidates)
        {
            if (chosen.Count >= MaxEscapeZones) break;
            bool tooClose = chosen.Any(idx =>
            {
                int d = Math.Abs(idx - c.Index);
                return Math.Min(d, n - d) < minSeparation;
            });
            if (tooClose) continue;
            if (RaceMath.ProgressInRange(c.Index / (double)n, pitLane.EntryProgress, pitLane.ExitProgress)) continue;
            chosen.Add(c.Index);
        }
        chosen.Sort();

        int span = Math.Max(1, (int)Math.Floor(n * EscapeZoneSpanFraction));
        double ToProgress(int offset) => ((offset % n + n) % n) / (double)n;
        return chosen
            .Select(apex => new EscapeZoneDefinition(ToProgress(apex), ToProgress(apex - span), ToProgress(apex + span)))
            .ToList();
    }

    /// <summary>
    /// Relaxes a closed centre line until no bend is tighter than <paramref name="minRadius"/>: points in
    /// over-tight bends are pulled towards their neighbours (which opens the corner), the whole line gets a
    /// light pass to remove tracing noise, and it is periodically resampled at even arc length. The result is
    /// "inspired by" the real layout rather than identical, but every kit piece joins cleanly.
    /// </summary>
    public static List<TrackPoint> SmoothToMinRadius(IReadOnlyList<TrackPoint> line, double minRadius, int maxIterations = 400, bool allowScale = true, int jitterPasses = 3)
    {
        int n = line.Count;
        var p = line.ToArray();
        const int k = 3; // neighbour offset used to measure the local radius

        double Radius(TrackPoint a, TrackPoint b, TrackPoint c)
        {
            double ab = Dist(a, b), bc = Dist(b, c), ca = Dist(c, a);
            double cross = Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X));
            return cross < 1e-9 ? double.MaxValue : ab * bc * ca / (2 * cross);
        }

        // Light global pass: remove the jitter of the traced SVG.
        for (int pass = 0; pass < jitterPasses; pass++) p = Relax(p, _ => 0.35);

        for (int it = 0; it < maxIterations; it++)
        {
            var radius = new double[n];
            bool tooTight = false;
            for (int i = 0; i < n; i++)
            {
                radius[i] = Radius(p[(i - k + n) % n], p[i], p[(i + k) % n]);
                if (radius[i] < minRadius) tooTight = true;
            }
            if (!tooTight) break;

            // Pull over-tight points (and a soft neighbourhood) towards the local average.
            var weight = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (radius[i] >= minRadius) continue;
                double w = Math.Min(0.5, 0.15 + 0.35 * (1 - radius[i] / minRadius));
                for (int d = -6; d <= 6; d++)
                {
                    int j = (i + d + n) % n;
                    weight[j] = Math.Max(weight[j], w * (1 - Math.Abs(d) / 7.0));
                }
            }
            p = Relax(p, i => weight[i]);
            if (it % 10 == 9) p = Resample(p, n);
        }
        p = Resample(p, n);

        // Hairpins whose two legs are closer than 2x the minimum radius can't be opened by smoothing alone:
        // scale the whole circuit up just enough (real circuits are long and narrow anyway) and relax again.
        double achieved = MinRadius(p, k);
        if (achieved < minRadius * 0.95 && allowScale)
        {
            double scale = Math.Min(2.2, minRadius / Math.Max(achieved, 1));
            double cx = p.Average(q => q.X), cy = p.Average(q => q.Y);
            var scaled = p.Select(q => new TrackPoint(cx + (q.X - cx) * scale, cy + (q.Y - cy) * scale)).ToList();
            return SmoothToMinRadius(scaled, minRadius, maxIterations, allowScale: false, jitterPasses);
        }
        return p.ToList();
    }

    private static double MinRadius(TrackPoint[] p, int k)
    {
        int n = p.Length;
        double min = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var a = p[(i - k + n) % n];
            var b = p[i];
            var c = p[(i + k) % n];
            double cross = Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X));
            if (cross < 1e-9) continue;
            min = Math.Min(min, Dist(a, b) * Dist(b, c) * Dist(c, a) / (2 * cross));
        }
        return min;
    }

    private static double Dist(TrackPoint a, TrackPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>One Laplacian step on a closed polyline with a per-point weight.</summary>
    private static TrackPoint[] Relax(TrackPoint[] p, Func<int, double> weight)
    {
        int n = p.Length;
        var next = new TrackPoint[n];
        for (int i = 0; i < n; i++)
        {
            var a = p[(i - 1 + n) % n];
            var b = p[(i + 1) % n];
            double w = weight(i);
            next[i] = new TrackPoint(p[i].X + w * ((a.X + b.X) / 2 - p[i].X), p[i].Y + w * ((a.Y + b.Y) / 2 - p[i].Y));
        }
        return next;
    }

    /// <summary>Resamples a closed polyline to <paramref name="count"/> points at even arc length, keeping point 0.</summary>
    private static TrackPoint[] Resample(TrackPoint[] p, int count)
    {
        int n = p.Length;
        var cumulative = new double[n + 1];
        for (int i = 0; i < n; i++) cumulative[i + 1] = cumulative[i] + Dist(p[i], p[(i + 1) % n]);
        double total = cumulative[n];
        var result = new TrackPoint[count];
        int seg = 0;
        for (int s = 0; s < count; s++)
        {
            double target = s * total / count;
            while (seg < n - 1 && cumulative[seg + 1] < target) seg++;
            double len = cumulative[seg + 1] - cumulative[seg];
            double t = len > 1e-9 ? (target - cumulative[seg]) / len : 0;
            var a = p[seg];
            var b = p[(seg + 1) % n];
            result[s] = new TrackPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }
        return result;
    }

    /// <summary>Shifts the centre line so its bounding box starts at (margin, margin).</summary>
    public static (List<TrackPoint> Line, double Width, double Height) PadTrackBounds(IReadOnlyList<TrackPoint> line, double margin = SceneryMargin)
    {
        double minX = line.Min(p => p.X), minY = line.Min(p => p.Y);
        double maxX = line.Max(p => p.X), maxY = line.Max(p => p.Y);
        var padded = line.Select(p => new TrackPoint(p.X - minX + margin, p.Y - minY + margin)).ToList();
        return (padded, maxX - minX + margin * 2, maxY - minY + margin * 2);
    }

    /// <summary>Resolves fractional lap progress into a point + heading along the centre line.</summary>
    public static (TrackPoint Point, double Heading) Sample(TrackDefinition track, double progress)
    {
        double p = RaceMath.WrapProgress(progress);
        int count = track.CenterLine.Count;
        double exact = p * count;
        int i0 = (int)Math.Floor(exact) % count;
        int i1 = (i0 + 1) % count;
        double t = exact - Math.Floor(exact);

        var a = track.CenterLine[i0];
        var b = track.CenterLine[i1];
        var point = new TrackPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        double heading = track.Headings[i0] + RaceMath.HeadingDelta(track.Headings[i0], track.Headings[i1]) * t;
        return (point, heading);
    }
}
