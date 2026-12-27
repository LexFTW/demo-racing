using System;
using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Lines parallel to the centre line: the road's edges, its verges, the barriers. Many slow corners are tighter than
/// the road is wide, so on their inside a plain offset folds back over itself. Here the fold is cut out where the line
/// crosses itself and the corner that is left is rounded, so everything beside the road goes round it in one curve.
/// </summary>
public sealed partial class TrackLayout
{
    /// <summary>Stations per centre-line sample: the edges are drawn finer than the samples, along a curve through them.</summary>
    public const int Sub = 4;

    /// <summary>Number of stations round the lap.</summary>
    public int Stations => N * Sub;

    private Vector3[]? _stationCentre, _stationSide;
    private readonly Dictionary<int, Vector3[]> _edges = new();

    private void EnsureStations()
    {
        if (_stationCentre != null) return;
        int m = Stations;
        var c = new Vector3[m];
        var s = new Vector3[m];
        for (int i = 0; i < N; i++)
        {
            var p0 = Center[(i - 1 + N) % N]; var p1 = Center[i]; var p2 = Center[(i + 1) % N]; var p3 = Center[(i + 2) % N];
            for (int k = 0; k < Sub; k++)
            {
                float t = (float)k / Sub;
                var q = p1.CubicInterpolate(p2, p0, p3, t);
                q.Y = Mathf.Lerp(p1.Y, p2.Y, t);
                c[i * Sub + k] = q;
            }
        }
        // The samples of a slow corner are few, with most of the turn at two or three of them: eased into a curve.
        for (int pass = 0; pass < (HalfWidth < 2 ? 0 : 24); pass++)
        {
            var from = (Vector3[])c.Clone();
            for (int k = 0; k < m; k++)
            {
                var q = from[(k - 1 + m) % m] * 0.25f + from[k] * 0.5f + from[(k + 1) % m] * 0.25f;
                c[k] = q with { Y = from[k].Y };
            }
        }
        for (int k = 0; k < m; k++)
        {
            var d = c[(k + 1) % m] - c[(k - 1 + m) % m];
            s[k] = new Vector3(-d.Z, 0, d.X).Normalized();
            if (s[k].Dot(Side[k / Sub]) < 0) s[k] = -s[k];
        }
        _stationCentre = c;
        _stationSide = s;
    }

    /// <summary>The centre line and the direction across it at a station.</summary>
    public (Vector3 Centre, Vector3 Side) StationAt(int station)
    {
        EnsureStations();
        int k = Mathf.PosMod(station, Stations);
        return (_stationCentre![k], _stationSide![k]);
    }

    private float StationLift(int station, float lateral)
    {
        int k = Mathf.PosMod(station, Stations), i = k / Sub;
        return Mathf.Lerp(BankLift(i, lateral), BankLift(i + 1, lateral), (float)(k % Sub) / Sub);
    }

    /// <summary>The line at a distance from the centre line (its sign is the side), station by station.</summary>
    public Vector3[] EdgeLine(float lateral)
    {
        int key = Mathf.RoundToInt(lateral * 1000);
        if (_edges.TryGetValue(key, out var line)) return line;
        var distance = new float[Stations];
        Array.Fill(distance, Mathf.Abs(lateral));
        line = OffsetLine(distance, lateral < 0 ? -1 : 1);
        // Beyond the kerbs it never reaches a neighbouring part of the circuit.
        float kerb = HalfWidth + KerbWidth, a = Mathf.Abs(lateral);
        if (a > kerb)
            for (int k = 0; k < line.Length; k++)
            {
                float room = Mathf.Max(kerb, _clearance[k / Sub]);
                if (a > room) line[k] = _stationCentre![k].Lerp(line[k], room / a);
            }
        return _edges[key] = line;
    }

    /// <summary>A line at a distance that varies along the lap (one per station), its corners rounded over about the given length.</summary>
    public Vector3[] OffsetLine(float[] distance, float side, float round = 0.8f)
    {
        EnsureStations();
        int m = Stations;
        // Starting on a straight, so no corner is split across the ends.
        int origin = 0;
        float calmest = float.MaxValue;
        for (int i = 0; i < N; i += 4)
        {
            float worst = 0;
            for (int d = -14; d <= 14; d++) worst = Mathf.Max(worst, Mathf.Abs(_curvature[Mathf.PosMod(i + d, N)]));
            if (worst < calmest) { calmest = worst; origin = i * Sub; }
        }
        var raw = new Vector2[m];
        for (int k = 0; k < m; k++)
        {
            int q = (origin + k) % m;
            var p = _stationCentre![q] + _stationSide![q] * (side * distance[q]);
            raw[k] = new Vector2(p.X, p.Z);
        }
        // Where it runs backwards, or turns more tightly than anything beside a road should.
        var folds = new int[m + 1];
        var bad = new bool[m];
        for (int k = 0; k < m - 1; k++)
        {
            int q = (origin + k) % m, r = (q + 1) % m;
            var road = new Vector2(_stationCentre![r].X - _stationCentre[q].X, _stationCentre[r].Z - _stationCentre[q].Z);
            bad[k] = (raw[k + 1] - raw[k]).Dot(road) < 0.3f * road.LengthSquared();
        }
        for (int k = 0; k < m; k++) folds[k + 1] = folds[k] + (bad[k] ? 1 : 0);

        // The loops: from where the line first crosses itself to where it comes back.
        int window = Mathf.CeilToInt(34f / Mathf.Max(0.05f, _sampleSpacing / Sub));
        var zones = new List<(int From, int To, Vector2? Corner)>();
        for (int a = 0; a < m - 2; a++)
        {
            if (folds[Math.Min(m, a + window)] == folds[a]) continue;
            for (int b = Math.Min(m - 2, a + window); b > a + 1; b--)
            {
                if (folds[b + 1] == folds[a]) break;
                if (!Crossing(raw[a], raw[a + 1], raw[b], raw[b + 1], out var x)) continue;
                zones.Add((a, b + 1, x));
                a = b;
                break;
            }
        }
        for (int k = 0; k < m; k++)
        {
            if (!bad[k] || zones.Exists(z => k >= z.From && k <= z.To)) continue;
            int e = k;
            while (e < m - 1 && bad[e]) e++;
            zones.Add((Math.Max(0, k - 1), Math.Min(m - 1, e + 1), null));
            k = e;
        }
        zones.Sort((p, q) => p.From.CompareTo(q.From));

        // Each with a couple of units of line before and after it, its points spread evenly and rounded.
        float lead = 3f * round;
        var result = (Vector2[])raw.Clone();
        for (int z = 0; z < zones.Count;)
        {
            int from = zones[z].From, to = zones[z].To;
            for (float run = 0; from > 0 && run < lead; from--) run += raw[from].DistanceTo(raw[from - 1]);
            float after = 0;
            var path = new List<Vector2>();
            int next = from;
            while (true)
            {
                for (; next <= zones[z].From; next++) path.Add(raw[next]);
                if (zones[z].Corner is { } corner) path.Add(corner);
                next = to = zones[z].To;
                z++;
                for (after = 0; to < m - 1 && after < lead; to++) after += raw[to].DistanceTo(raw[to + 1]);
                if (z >= zones.Count || zones[z].From > to) break;
            }
            for (; next <= to; next++) path.Add(raw[next]);

            var along = new float[path.Count];
            for (int k = 1; k < path.Count; k++) along[k] = along[k - 1] + path[k].DistanceTo(path[k - 1]);
            int count = to - from;
            float step = along[^1] / Math.Max(1, count);
            var pts = new Vector2[count + 1];
            for (int k = 0, h = 1; k <= count; k++)
            {
                float d = along[^1] * k / Math.Max(1, count);
                while (h < path.Count - 1 && along[h] < d) h++;
                float span = along[h] - along[h - 1];
                pts[k] = path[h - 1].Lerp(path[h], span > 1e-6f ? Mathf.Clamp((d - along[h - 1]) / span, 0, 1) : 0);
            }
            int passes = Mathf.Clamp(Mathf.CeilToInt(2 * round * round / Mathf.Max(1e-4f, step * step)), 4, 400);
            var other = (Vector2[])pts.Clone();
            for (int pass = 0; pass < passes; pass++)
            {
                for (int k = 1; k < count; k++) other[k] = pts[k - 1] * 0.25f + pts[k] * 0.5f + pts[k + 1] * 0.25f;
                (pts, other) = (other, pts);
            }
            for (int k = 0; k <= count; k++) result[from + k] = pts[k];
        }
        var line = new Vector3[m];
        for (int k = 0; k < m; k++)
        {
            int q = (origin + k) % m;
            line[q] = new Vector3(result[k].X, _stationCentre![q].Y + StationLift(q, side * distance[q]), result[k].Y);
        }
        return line;
    }

    private static bool Crossing(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 at)
    {
        var p = b - a;
        var q = d - c;
        float den = p.Cross(q);
        at = a;
        if (Mathf.Abs(den) < 1e-9f) return false;
        float u = (c - a).Cross(q) / den, v = (c - a).Cross(p) / den;
        at = a + p * u;
        return u is >= 0 and <= 1 && v is >= 0 and <= 1;
    }

    /// <summary>The point beside the road at a (fractional) station.</summary>
    public Vector3 EdgeAt(float station, float lateral)
    {
        int k = Mathf.FloorToInt(station);
        float t = station - k;
        int a = Mathf.PosMod(k, Stations), b = (a + 1) % Stations;
        if (Mathf.Abs(lateral) < HalfWidth * 0.55f)
        {
            EnsureStations();
            var p = _stationCentre![a] + _stationSide![a] * lateral + Vector3.Up * StationLift(a, lateral);
            return t < 1e-4f ? p : p.Lerp(_stationCentre[b] + _stationSide[b] * lateral + Vector3.Up * StationLift(b, lateral), t);
        }
        var line = EdgeLine(lateral);
        return t < 1e-4f ? line[a] : line[a].Lerp(line[b], t);
    }
}
