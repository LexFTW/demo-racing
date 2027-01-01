using System;
using System.Collections.Generic;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// 3D view of a <see cref="TrackDefinition"/>: maps track space (x, y) onto the ground plane (X, Z)
/// with the circuit's elevation as Y, precomputes per-sample centre points, side vectors and slopes,
/// and provides a smooth terrain height field around the asphalt. Shared by the track builder and
/// the car views so both agree on the geometry.
/// </summary>
public sealed partial class TrackLayout
{
    /// <summary>Metres per track-space unit (a 1000-unit circuit becomes ~100 m across).</summary>
    public const float Scale = 0.1f;

    public const float PitLaneWidth = 3.0f;
    public const float PitLaneGap = 2.2f;
    public const float KerbWidth = 0.55f;
    public const float GravelWidth = 3.5f;
    private const float TerrainCell = 4f;
    /// <summary>Ground extends well past the circuit so the fog, not a hard edge, is what you see in the distance.</summary>
    private const float TerrainMargin = 160f;

    private readonly float[] _heights;
    private readonly float _sampleSpacing;
    private readonly float[] _innerSign;
    private readonly float[] _innerLimit;
    private readonly float[] _clearance;
    private readonly float[] _curvature;
    private readonly float[] _arc;
    private readonly float[] _bank;
    /// <summary>Banking is drawn steeper than real by the same factor as the circuits' heights (real-to-world
    /// heights ~0.22 per metre against ~0.13 horizontally), so it reads as it does at the track.</summary>
    private const float BankExaggeration = 1.7f;
    private readonly float[] _bankOutside;
    private float[,]? _terrain;
    private Vector3 _terrainOrigin;

    private readonly bool[] _aloft;
    /// <summary>Height of the land along the lap: the road's, except under a stretch in the air.</summary>
    private readonly float[] _ground;

    /// <summary>
    /// Whether the road at a sample is in the air, on a deck (Qiddiya's Blade, Suzuka's bridge): the ground doesn't
    /// come up to it, and nothing that stands on the ground goes beside it.
    /// </summary>
    public bool Aloft(int i) => _aloft[((i % N) + N) % N];

    /// <summary>How far (real metres) from the middle of Suzuka's bridge its approaches go on, held by walls instead of banks.</summary>
    private const double FlyoverReach = 130;

    /// <summary>A figure of eight: one stretch goes over another (Suzuka).</summary>
    public bool CrossesItself => Def.Id == "suzuka-circuit";

    /// <summary>Whether two samples are at different levels where the circuit crosses over itself: nothing of one is in the other's way.</summary>
    public bool OtherLevel(int i, int j) => Mathf.Abs(Center[i].Y - Center[j].Y) > 3f;

    /// <summary>The samples in the air, and the land under them: straight from one end of the deck to the other.</summary>
    private static (bool[] Aloft, float[] Ground) LiftedStretch(TrackDefinition def, float[] heights)
    {
        int n = heights.Length;
        var aloft = new bool[n];
        var ground = (float[])heights.Clone();
        if (def.Id == "suzuka-circuit")
        {
            // The bridge and its solid approaches (see TrackBuilder.AddFlyover). Under it the land is the lower road's.
            int over = (int)Math.Round(SuzukaLandmarks.Bridge * n), under = (int)Math.Round(SuzukaLandmarks.Underpass * n);
            int reach = (int)Math.Round(FlyoverReach / SuzukaLandmarks.LapMetres * n);
            for (int d = -reach; d <= reach; d++)
            {
                aloft[over + d] = true;
                float t = Mathf.SmoothStep(0, 1, Mathf.Clamp(((float)Math.Abs(d) / reach - 0.5f) * 2, 0, 1));
                ground[over + d] = Mathf.Lerp(heights[under], heights[over + d], t);
            }
            return (aloft, ground);
        }
        if (def.Id != "qiddiya-circuit") return (aloft, ground);
        int from = (int)Math.Round(QiddiyaLandmarks.BladeStart * n), to = (int)Math.Round(QiddiyaLandmarks.BladeEnd * n);
        // The land under the ramps at both ends too, or it would bulge up to meet the deck.
        int before = (int)Math.Round(QiddiyaLandmarks.RampStart * n), after = (int)Math.Round(QiddiyaLandmarks.RampEnd * n);
        for (int i = from; i <= to; i++)
        {
            aloft[i] = true;
            ground[i] = Mathf.Lerp(heights[before], heights[after], (float)(i - before) / (after - before));
        }
        return (aloft, ground);
    }

    public TrackLayout(TrackDefinition def)
    {
        Def = def;
        N = def.CenterLine.Count;
        Center = new Vector3[N];
        Side = new Vector3[N];
        _heights = new float[N];
        for (int i = 0; i < N; i++)
        {
            _heights[i] = (float)def.Elevation[i];
            Center[i] = ToWorld(def.CenterLine[i], _heights[i]);
            Side[i] = SideOf(def.Headings[i]);
        }
        (_aloft, _ground) = LiftedStretch(def, _heights);
        _sampleSpacing = (float)def.Length * Scale / N;
        HalfWidth = (float)def.TrackWidth * Scale / 2f;
        PitSign = (float)def.PitSide;
        PitLaneOffset = HalfWidth + PitLaneGap + PitLaneWidth / 2f;

        // Inside of each bend: offsets towards the centre of curvature are capped just short of the
        // turn radius, so ribbons built from the centre line never fold over themselves in hairpins.
        _innerSign = new float[N];
        _innerLimit = new float[N];
        var curvature = new float[N];
        for (int i = 0; i < N; i++)
        {
            double turn = RaceMath.HeadingDelta(def.Headings[(i - 3 + N) % N], def.Headings[(i + 3) % N]);
            curvature[i] = (float)(turn / (6 * _sampleSpacing));
        }
        _curvature = new float[N];
        for (int i = 0; i < N; i++)
        {
            float k = 0;
            for (int d = -4; d <= 4; d++) k += curvature[(i + d + N) % N];
            k /= 9;
            _curvature[i] = k;
            _innerSign[i] = k >= 0 ? 1f : -1f;
            _innerLimit[i] = Mathf.Abs(k) < 1e-4f ? float.MaxValue : 0.92f / Mathf.Abs(k);
        }

        // Clearance: half the distance to the nearest part of the circuit that is not this stretch,
        // so verges and run-offs never spill onto a neighbouring piece of track.
        _clearance = new float[N];
        int skip = Mathf.Max(12, (int)(30f / Mathf.Max(_sampleSpacing, 0.01f)));
        for (int i = 0; i < N; i++)
        {
            float best = float.MaxValue;
            for (int j = 0; j < N; j += 2)
            {
                int d = Math.Abs(i - j);
                if (Math.Min(d, N - d) < skip) continue;
                float dx = Center[i].X - Center[j].X, dz = Center[i].Z - Center[j].Z;
                if (OtherLevel(i, j)) continue; // no clash
                best = Mathf.Min(best, dx * dx + dz * dz);
            }
            _clearance[i] = Mathf.Sqrt(best) * 0.5f;
        }

        // Water beside the track.
        if (def.Id == "monaco-circuit") Waterfront = (MonacoLandmarks.SeaStart, MonacoLandmarks.HarbourEnd, PitSign);
        else if (def.Id == "yasmarina-circuit")
        {
            float turn = 0;
            int t9 = (int)(YasMarinaLandmarks.T9 * N);
            for (int d = -10; d <= 10; d++) turn += _curvature[((t9 + d) % N + N) % N];
            Waterfront = (YasMarinaLandmarks.Straight2End - 0.03, YasMarinaLandmarks.T9 + 0.045, turn >= 0 ? -1f : 1f);
        }

        // Banked corners: slope per sample, eased in and out, tilting up towards the outside of the bend.
        _bank = new float[N];
        _bankOutside = new float[N];
        if (TrackLibrary.BankedTurns.TryGetValue(def.Id, out var banks))
            foreach (var (from, to, slope) in banks)
            {
                double span = RaceMath.ForwardProgressDistance(from, to);
                int i0 = (int)Math.Round(from * N), count = (int)Math.Round(span * N);
                float turn = 0;
                for (int k = 0; k <= count; k++) turn += _curvature[(i0 + k) % N];
                float outside = turn >= 0 ? -1f : 1f;
                for (int k = 0; k <= count; k++)
                {
                    float u = (float)k / Math.Max(1, count);
                    float ease = Mathf.SmoothStep(0, 1, Mathf.Min(u, 1 - u) / 0.2f);
                    int i = (i0 + k) % N;
                    _bank[i] = Mathf.Max(_bank[i], (float)slope * BankExaggeration * ease);
                    _bankOutside[i] = outside;
                }
            }

        // Horizontal arc length along the centre line, for placing kit pieces by distance.
        _arc = new float[N + 1];
        for (int i = 0; i < N; i++)
        {
            var d = Center[(i + 1) % N] - Center[i];
            _arc[i + 1] = _arc[i] + new Vector2(d.X, d.Z).Length();
        }

        Min = new Vector3((float)(TrackGeometry.SceneryMargin * 0.5) * Scale, 0, (float)(TrackGeometry.SceneryMargin * 0.5) * Scale);
        Max = new Vector3((float)(def.Width - TrackGeometry.SceneryMargin * 0.5) * Scale, 0, (float)(def.Height - TrackGeometry.SceneryMargin * 0.5) * Scale);
    }

    public TrackDefinition Def { get; }

    // ---------- Water (Monaco: the harbour and the sea) ----------

    /// <summary>True for circuits beside the sea or round a lake (the ground drops to a bed there and water is drawn).</summary>
    public bool HasWater => Waterfront != null || HasLake;

    /// <summary>Albert Park: the circuit runs round Albert Park Lake, which fills the middle of the infield.</summary>
    public bool HasLake => Def.Id == "melbourne-circuit";

    private Vector2[]? _outline;

    /// <summary>
    /// How far (world units) a point lies into the lake, negative on land: inside the circuit, beyond a band of
    /// parkland along the road (wider along the start straight, where the pits and the paddock are), with a
    /// shore that wanders a little.
    /// </summary>
    private float LakeDistance(float x, float z, int nearest, float distance)
    {
        if (_outline == null)
        {
            _outline = new Vector2[N];
            for (int i = 0; i < N; i++) _outline[i] = new Vector2(Center[i].X, Center[i].Z);
        }
        if (!InsidePolygon(_outline, new Vector2(x, z))) return -1000;
        double p = (double)nearest / N;
        var pit = Def.PitLane;
        bool paddock = RaceMath.ProgressInRange(p, pit.EntryProgress - 0.03, pit.ExitProgress + 0.03);
        // Along Lakeside Drive (from Turn 8 round to Turn 11) the road runs right by the water, a strip of palms
        // between; elsewhere lawns and trees separate them.
        bool lakeside = RaceMath.ProgressInRange(p, MelbourneLandmarks.T8Exit + 0.01, MelbourneLandmarks.T11 - 0.02);
        float park = paddock ? 38f : lakeside ? 6.5f : 16f;
        park += 2.5f * Mathf.Sin(x * 0.045f + 0.7f) * Mathf.Cos(z * 0.038f + 1.9f) + 1.5f * Mathf.Sin((x + z) * 0.09f);
        // The wooded island near the north end of the lake.
        _island ??= LakeIsland();
        float island = new Vector2(x - _island.Value.X, z - _island.Value.Z).Length();
        return Mathf.Min(distance - park, island - 7f);
    }

    private Vector3? _island;

    /// <summary>Centre of Albert Park Lake's island (radius ~7 world units); null without a lake.</summary>
    public Vector3? Island => HasLake ? (_island ??= LakeIslandAfterOutline()) : null;

    private Vector3 LakeIslandAfterOutline()
    {
        WaterDistance(Center[0].X, Center[0].Z);   // builds the outline
        return _island ?? LakeIsland();
    }

    /// <summary>The island: in the lake off Turn 4, a third of the way across.</summary>
    private Vector3 LakeIsland()
    {
        int c = IndexOf(MelbourneLandmarks.T4);
        var probe = Center[c] + Side[c] * 12f;
        var inward = InsidePolygon(_outline!, new Vector2(probe.X, probe.Z)) ? Side[c] : -Side[c];
        return Center[c] + inward * 34f;
    }

    private static bool InsidePolygon(Vector2[] poly, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    /// <summary>
    /// The stretch of the lap with water beside it, and on which side: Monaco from Portier round the harbour
    /// to La Rascasse (the pits side); Yas Marina along the marina, outside Turn 9.
    /// </summary>
    public (double From, double To, float Side)? Waterfront { get; }

    /// <summary>Where boats moor stern-to along the quay (Monaco: the harbour; elsewhere the whole waterfront).</summary>
    public (double From, double To) Moorings => Def.Id == "monaco-circuit"
        ? (MonacoLandmarks.HarbourStart, MonacoLandmarks.HarbourEnd)
        : (Waterfront!.Value.From, Waterfront!.Value.To);

    /// <summary>Height of the water surface: a little below the lowest quay.</summary>
    public float WaterLevel
    {
        get
        {
            float min = float.MaxValue;
            foreach (float h in _heights) min = Mathf.Min(min, h);
            return min - 0.55f;
        }
    }

    /// <summary>Width (world units) of the quay between the barrier and the water.</summary>
    public const float QuayWidth = 1.6f;

    private float[]? _quayEdge;

    /// <summary>
    /// How far from the centre line the quay ends at a sample. At Yas Marina, with a verge, run-off and tyre barriers
    /// beside the road, it reaches a promenade beyond the barrier; in Monaco the guardrail stands on the quay itself.
    /// </summary>
    public float QuayEdge(int i)
    {
        if (Def.Id != "yasmarina-circuit") return HalfWidth + QuayWidth;
        if (_quayEdge == null)
        {
            var wall = new float[N];
            for (int k = 0; k < N; k++) wall[k] = TrackBuilder.RoadUnit(this) * 0.5f + 0.9f;
            foreach (var zone in Def.EscapeZones)
                for (int k = 0; k < N; k++)
                    if (RaceMath.ProgressInRange((double)k / N, zone.EntryProgress - 0.012, zone.ExitProgress + 0.012)) wall[k] = TrackBuilder.SandOuter(this) + 0.8f;
            _quayEdge = Eased(wall, 0.25f);
            for (int k = 0; k < N; k++) _quayEdge[k] += 2.4f;
        }
        return _quayEdge[Mathf.PosMod(i, N)];
    }

    /// <summary>Distances along the lap (one per sample, or per station) that change no faster than a slope: wide places are approached gradually.</summary>
    public float[] Eased(float[] values, float slope)
    {
        int m = values.Length;
        var eased = (float[])values.Clone();
        float step = LapLength / m * slope;
        for (int lap = 0; lap < 2; lap++)
            for (int k = 0; k < m; k++) eased[(k + 1) % m] = Mathf.Max(eased[(k + 1) % m], eased[k] - step);
        for (int lap = 0; lap < 2; lap++)
            for (int k = m - 1; k >= 0; k--) eased[k] = Mathf.Max(eased[k], eased[(k + 1) % m] - step);
        return eased;
    }

    /// <summary>
    /// Monaco: water lies on the outside of the circuit from Portier (the tunnel runs along the shore)
    /// round the harbour to La Rascasse, beyond a quay; everything else is town.
    /// </summary>
    public bool IsWater(float x, float z) => WaterDistance(x, z) > 0;

    /// <summary>How far (world units) a point lies out over the water, beyond the quay edge; negative on land
    /// (-1000 away from the waterfront).</summary>
    public float WaterDistance(float x, float z)
    {
        if (!HasWater) return -1000;
        int best = 0;
        float bestD = float.MaxValue;
        for (int i = 0; i < N; i += 2)
        {
            float dx = Center[i].X - x, dz = Center[i].Z - z;
            float d = dx * dx + dz * dz;
            if (d < bestD) { bestD = d; best = i; }
        }
        for (int i = best - 2; i <= best + 2; i++)
        {
            int k = ((i % N) + N) % N;
            float dx = Center[k].X - x, dz = Center[k].Z - z;
            float d = dx * dx + dz * dz;
            if (d < bestD) { bestD = d; best = k; }
        }
        if (Waterfront == null) return LakeDistance(x, z, best, Mathf.Sqrt(bestD));
        double p = (double)best / N;
        var (from, to, side) = Waterfront!.Value;
        if (!RaceMath.ProgressInRange(p, from, to)) return -1000;
        var c = Center[best];
        float lateral = (x - c.X) * Side[best].X + (z - c.Z) * Side[best].Z;
        if (Mathf.Sign(lateral) != side) return -1000;
        return Mathf.Abs(lateral) - QuayEdge(best);
    }
    public int N { get; }
    /// <summary>Centre-line points in world space, including elevation.</summary>
    public Vector3[] Center { get; }
    /// <summary>Unit vector perpendicular to the direction of travel (the side heading increases towards).</summary>
    public Vector3[] Side { get; }
    public float HalfWidth { get; }
    public float PitSign { get; }
    public float PitLaneOffset { get; }
    public Vector3 Min { get; }
    public Vector3 Max { get; }
    public Vector3 MidPoint => (Min + Max) / 2f + Vector3.Up * AverageHeight;
    public Vector3 Size => Max - Min;
    public float AverageHeight => _heights.Length == 0 ? 0 : System.Linq.Enumerable.Average(_heights);

    public static Vector3 ToWorld(TrackPoint p, float y = 0) => new((float)p.X * Scale, y, (float)p.Y * Scale);

    public static Vector3 DirectionOf(double heading) => new((float)Math.Cos(heading), 0, (float)Math.Sin(heading));

    public static Vector3 SideOf(double heading) => new(-(float)Math.Sin(heading), 0, (float)Math.Cos(heading));

    /// <summary>Y rotation that points a Kenney model (which faces +Z) along <paramref name="heading"/>.</summary>
    public static float YawOf(double heading) => Mathf.Atan2((float)Math.Cos(heading), (float)Math.Sin(heading));

    public int IndexOf(double progress) => (int)(RaceMath.WrapProgress(progress) * N) % N;

    /// <summary>
    /// How far from the centre line a surface may reach on side <paramref name="side"/> (+1 / -1) at sample
    /// <paramref name="i"/>: on the inside of a tight bend, short of the centre of the bend ; elsewhere unlimited.
    /// </summary>
    /// <summary>Half the distance (world units) from sample <paramref name="i"/> to the nearest other stretch of the circuit.</summary>
    public float ClearanceAt(int i) => _clearance[((i % N) + N) % N];

    public float InnerRoom(int i, float side)
    {
        i = ((i % N) + N) % N;
        return Mathf.Sign(side) == _innerSign[i] ? _innerLimit[i] : float.MaxValue;
    }

    /// <summary>Signed curvature (1/m) at sample <paramref name="i"/>; positive turns towards the +lateral side.</summary>
    public float CurvatureAt(int i) => _curvature[((i % N) + N) % N];

    public float LapLength => _arc[N];

    public float ArcAt(int i) => _arc[((i % N) + N) % N];

    /// <summary>Length (m) of the centre-line segment from sample <paramref name="i"/> to the next.</summary>
    public float SegmentLength(int i)
    {
        int k = ((i % N) + N) % N;
        return _arc[k + 1] - _arc[k];
    }

    /// <summary>Sample index and fraction at arc length <paramref name="s"/> (wraps around the lap).</summary>
    public (int Index, float T) AtArc(float s)
    {
        float L = _arc[N];
        s = ((s % L) + L) % L;
        int lo = 0, hi = N;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (_arc[mid] <= s) lo = mid;
            else hi = mid;
        }
        float seg = _arc[lo + 1] - _arc[lo];
        return (lo, seg > 1e-6f ? (s - _arc[lo]) / seg : 0);
    }

    /// <summary>Point at arc length <paramref name="s"/>, offset sideways (clamped against folding unless <paramref name="raw"/>).</summary>
    public Vector3 PointAt(float s, float lateral, bool raw = false)
    {
        var (i, t) = AtArc(s);
        if (!raw) return EdgeAt((i + t) * Sub, lateral);
        int j = (i + 1) % N;
        var a = Center[i] + Side[i] * lateral + Vector3.Up * BankLift(i, lateral);
        var b = Center[j] + Side[j] * lateral + Vector3.Up * BankLift(j, lateral);
        return a.Lerp(b, t);
    }

    /// <summary>Lap progress (0..1) at arc length <paramref name="s"/>.</summary>
    public double ProgressAtArc(float s)
    {
        var (i, t) = AtArc(s);
        return (i + t) / N;
    }

    /// <summary>Point beside centre-line sample <paramref name="i"/> (see <see cref="EdgeAt"/>), with elevation and banking.</summary>
    public Vector3 EdgePoint(int i, float lateral) => EdgeAt(i * Sub, lateral);

    /// <summary>How far up the banking the surface is at <paramref name="lateral"/> from sample <paramref name="i"/>:
    /// pivoting on the inside edge (which stays at the road's height), rising across the road and kerb to the
    /// top of the banking just beyond the outside kerb, flat beyond.</summary>
    public float BankLift(int i, float lateral)
    {
        i = ((i % N) + N) % N;
        float slope = _bank[i];
        if (slope <= 0) return 0;
        float across = lateral * _bankOutside[i] + HalfWidth;
        return slope * Mathf.Clamp(across, 0, BankTop);
    }

    /// <summary>Banking lift at fractional lap progress.</summary>
    public float BankLiftAt(double progress, float lateral)
    {
        double exact = RaceMath.WrapProgress(progress) * N;
        int i0 = (int)Math.Floor(exact) % N;
        float t = (float)(exact - Math.Floor(exact));
        return Mathf.Lerp(BankLift(i0, lateral), BankLift(i0 + 1, lateral), t);
    }

    /// <summary>Sideways slope of the surface along +lateral (rise over run) at fractional lap progress.</summary>
    public float BankGradientAt(double progress, float lateral)
        => (BankLiftAt(progress, lateral + 0.1f) - BankLiftAt(progress, lateral - 0.1f)) / 0.2f;

    /// <summary>Lateral width over which a banked road rises: road, outside kerb and a strip for the barrier.</summary>
    private float BankTop => 2 * HalfWidth + KerbWidth + 1.2f;

    /// <summary>True where the road is banked.</summary>
    public bool IsBanked(int i) => _bank[((i % N) + N) % N] > 0;

    /// <summary>Track height (m) at fractional lap progress.</summary>
    public float HeightAt(double progress)
    {
        double exact = RaceMath.WrapProgress(progress) * N;
        int i0 = (int)Math.Floor(exact) % N;
        int i1 = (i0 + 1) % N;
        float t = (float)(exact - Math.Floor(exact));
        return Mathf.Lerp(_heights[i0], _heights[i1], t);
    }

    /// <summary>Uphill slope (rise over run) at fractional lap progress.</summary>
    public float GradeAt(double progress)
    {
        double step = 1.0 / N;
        return (HeightAt(progress + step) - HeightAt(progress - step)) / (2 * _sampleSpacing);
    }

    /// <summary>World position (with elevation), heading and pitch at <paramref name="progress"/>, shifted sideways by <paramref name="lateral"/> metres.</summary>
    public (Vector3 Position, double Heading, float Pitch) Pose(double progress, float lateral, float lift = 0)
    {
        var (point, heading) = TrackGeometry.Sample(Def, progress);
        var pos = ToWorld(point, HeightAt(progress) + lift + BankLiftAt(progress, lateral)) + SideOf(heading) * lateral;
        return (pos, heading, -Mathf.Atan(GradeAt(progress)));
    }

    /// <summary>0 outside the pit zone, easing to 1 along the pit straight (smooth entry/exit tapers).</summary>
    public float PitBlend(double progress)
    {
        var pit = Def.PitLane;
        double span = RaceMath.ForwardProgressDistance(pit.EntryProgress, pit.ExitProgress);
        double u = RaceMath.ForwardProgressDistance(pit.EntryProgress, progress) / Math.Max(span, 1e-6);
        if (u > 1) return 0;
        const double ramp = 0.25;
        return (float)(RaceMath.Smoothstep(RaceMath.Clamp(u / ramp, 0, 1)) * RaceMath.Smoothstep(RaceMath.Clamp((1 - u) / ramp, 0, 1)));
    }

    public float PitLateral(double progress) => PitSign * PitLaneOffset * PitBlend(progress);

    /// <summary>+1/-1: which side the run-off sits on (the outside of the corner), from the curvature over the whole zone.</summary>
    public float EscapeSign(EscapeZoneDefinition zone)
    {
        int from = IndexOf(zone.EntryProgress);
        int count = Math.Max(1, (int)(RaceMath.ForwardProgressDistance(zone.EntryProgress, zone.ExitProgress) * N));
        float sum = 0;
        for (int k = 0; k <= count; k++) sum += CurvatureAt(from + k);
        return sum >= 0 ? -1f : 1f;
    }

    /// <summary>Side (+1 / -1, like <see cref="EscapeSign"/>) of the outside of the bend around <paramref name="progress"/>.</summary>
    public float OutsideSign(double progress)
    {
        int c = IndexOf(progress);
        float sum = 0;
        for (int k = -6; k <= 6; k++) sum += CurvatureAt(c + k);
        return sum >= 0 ? -1f : 1f;
    }

    /// <summary>Squared horizontal distance from a point to the nearest centre-line sample.</summary>
    public float DistanceSqToLine(Vector3 p, int step = 2)
    {
        float best = float.MaxValue;
        for (int i = 0; i < N; i += step)
        {
            float dx = Center[i].X - p.X, dz = Center[i].Z - p.Z;
            float d = dx * dx + dz * dz;
            if (d < best) best = d;
        }
        return best;
    }

    // ---------- Terrain ----------

    public Vector3 TerrainOrigin
    {
        get
        {
            EnsureTerrain();
            return _terrainOrigin;
        }
    }

    public float TerrainCellSize => TerrainCell;

    public float[,] TerrainGrid
    {
        get
        {
            EnsureTerrain();
            return _terrain!;
        }
    }

    /// <summary>Ground height at a horizontal position (bilinear over the cached height field).</summary>
    /// <summary>Lowest point of the generated terrain.</summary>
    public float TerrainMinHeight
    {
        get
        {
            EnsureTerrain();
            float min = float.MaxValue;
            foreach (float h in _terrain!) min = Mathf.Min(min, h);
            return min;
        }
    }

    public float TerrainHeight(float x, float z)
    {
        EnsureTerrain();
        var grid = _terrain!;
        float gx = (x - _terrainOrigin.X) / TerrainCell, gz = (z - _terrainOrigin.Z) / TerrainCell;
        int w = grid.GetLength(0), h = grid.GetLength(1);
        gx = Mathf.Clamp(gx, 0, w - 1.001f);
        gz = Mathf.Clamp(gz, 0, h - 1.001f);
        int x0 = (int)gx, z0 = (int)gz;
        float tx = gx - x0, tz = gz - z0;
        float a = Mathf.Lerp(grid[x0, z0], grid[x0 + 1, z0], tx);
        float b = Mathf.Lerp(grid[x0, z0 + 1], grid[x0 + 1, z0 + 1], tx);
        return Mathf.Lerp(a, b, tz);
    }

    /// <summary>
    /// Builds the ground height field once: inverse-distance weighting of the track heights, so the
    /// land rolls with the circuit (hills the track climbs, the valley at La Caixa...). It sits a
    /// little below the asphalt so it never pokes through.
    /// </summary>
    /// <summary>
    /// Desert circuits sit among low sand hills: smooth ridges that rise only well away from the track
    /// (from ~35 m out) so the circuit itself stays flat. Other biomes: none.
    /// </summary>
    private float Dunes(float x, float z, float distanceToTrack)
    {
        if (Def.Biome != TrackBiome.Desert || Def.Id == "qiddiya-circuit") return 0;
        float fade = Mathf.SmoothStep(0, 1, Mathf.Clamp((distanceToTrack - 35f) / 90f, 0, 1));
        if (fade <= 0) return 0;
        int seed = 0;
        foreach (char c in Def.Id) seed = seed * 31 + c;
        float p1 = (seed & 255) * 0.0245f, p2 = ((seed >> 8) & 255) * 0.0245f, p3 = ((seed >> 16) & 255) * 0.0245f;
        float ridge = Mathf.Sin(x * 0.021f + p1) * Mathf.Cos(z * 0.017f + p2) * 0.6f
            + Mathf.Sin((x + z) * 0.0085f + p3) * 0.4f;
        float hills = Mathf.Max(0, ridge + 0.35f) * 8f;
        return hills * fade;
    }

    /// <summary>
    /// Qiddiya: the cliffs of the Tuwaiq escarpment round the back of the city, in two steps with a ledge between
    /// them, their edge wandering in and out in gullies. They leave the west open, where the Blade looks out over the plain.
    /// </summary>
    private float Escarpment(float x, float z, float distanceToTrack)
    {
        if (Def.Id != "qiddiya-circuit") return 0;
        float middleX = (Min.X + Max.X) / 2, west = Mathf.SmoothStep(0, 1, Mathf.Clamp((x - middleX + 55f) / 60f, 0, 1));
        if (west <= 0) return 0;
        float edge = 62f + 9f * Mathf.Sin(x * 0.047f + 0.8f) * Mathf.Cos(z * 0.041f + 2.1f) + 5f * Mathf.Sin((x - z) * 0.11f);
        float d = distanceToTrack - edge;
        float Step(float from, float rise) => Mathf.SmoothStep(0, 1, Mathf.Clamp((d - from) / 4.5f, 0, 1)) * rise;
        return (Step(0, 11f) + Step(17f + 5f * Mathf.Sin(x * 0.07f + z * 0.05f), 15f) + Mathf.Clamp(d / 60f, 0, 1) * 3f) * west;
    }

    /// <summary>
    /// Barcelona: the circuit lies in the Vallès, a wide valley between wooded ranges. Beyond the fields
    /// (from ~110 m out) the land rises into rolling hills. Other circuits: none.
    /// </summary>
    private float ValleyHills(float x, float z, float distanceToTrack)
    {
        // Barcelona: the hills of the Vallès behind; Spa: the steep wooded slopes of the Ardennes valley, closer in.
        // Red Bull Ring: the Murtal valley, wooded mountainsides rising steeply behind the meadows.
        bool spa = Def.Id == "spa-circuit", austria = Def.Id == "austria-circuit";
        if (Def.Id != "barcelona-circuit" && !spa && !austria) return 0;
        float start = spa ? 70f : austria ? 85f : 110f, height = spa ? 30f : austria ? 38f : 22f;
        float fade = Mathf.SmoothStep(0, 1, Mathf.Clamp((distanceToTrack - start) / 120f, 0, 1));
        if (fade <= 0) return 0;
        float ridge = 0.55f + 0.3f * Mathf.Sin(x * 0.013f + 1.3f) * Mathf.Cos(z * 0.011f + 0.4f)
            + 0.15f * Mathf.Sin((x - z) * 0.031f + 2.1f);
        return ridge * height * fade;
    }

    private void EnsureTerrain()
    {
        if (_terrain != null) return;
        _terrainOrigin = Min - new Vector3(TerrainMargin, 0, TerrainMargin);
        var size = Size + new Vector3(TerrainMargin * 2, 0, TerrainMargin * 2);
        int w = (int)(size.X / TerrainCell) + 2, h = (int)(size.Z / TerrainCell) + 2;
        _terrain = new float[w, h];
        float avg = AverageHeight;
        for (int gx = 0; gx < w; gx++)
        for (int gz = 0; gz < h; gz++)
        {
            float x = _terrainOrigin.X + gx * TerrainCell, z = _terrainOrigin.Z + gz * TerrainCell;
            double sum = 0, weights = 0, nearest = double.MaxValue;
            for (int i = 0; i < N; i += 3)
            {
                double dx = Center[i].X - x, dz = Center[i].Z - z;
                double d2 = dx * dx + dz * dz + 1;
                nearest = Math.Min(nearest, d2);
                double wgt = 1 / (d2 * d2);
                sum += _ground[i] * wgt;
                weights += wgt;
            }
            float idw = (float)(sum / weights);
            // Far from the circuit the land relaxes towards the average height.
            float far = Mathf.Clamp(((float)Math.Sqrt(nearest) - 25f) / 60f, 0f, 1f);
            _terrain[gx, gz] = Mathf.Lerp(idw, avg, far * 0.6f) - 0.12f + Dunes(x, z, (float)Math.Sqrt(nearest)) + Escarpment(x, z, (float)Math.Sqrt(nearest)) + ValleyHills(x, z, (float)Math.Sqrt(nearest));
            // Harbour and sea: the ground drops away to a seabed under the water.
            if (HasWater)
            {
                // (A little short of the quay edge too: the quay itself is built as a wall, see TrackBuilder.Monaco,
                // so the ground never shows a jagged slope at the water's edge.)
                float wd = WaterDistance(x, z);
                if (HasLake)
                {
                    // A lake in a park: the lawn slopes gently into the water (the shore line then runs smoothly
                    // between grid points instead of in steps), down to a shallow bed.
                    if (wd > -6f) _terrain[gx, gz] = Mathf.Max(WaterLevel - 1.8f, Mathf.Min(_terrain[gx, gz], WaterLevel - 0.1f - wd * 0.25f));
                }
                else if (wd > -TerrainCell * 0.8f) _terrain[gx, gz] = WaterLevel - 1.8f;
                // Behind the town the land climbs steeply to the limestone mountains above Monaco.
                else if (Def.Id == "monaco-circuit") _terrain[gx, gz] += Mathf.SmoothStep(0, 1, Mathf.Clamp(((float)Math.Sqrt(nearest) - 40f) / 170f, 0, 1)) * 30f;
            }
        }
        RaiseGroundToSurfaces();
        KeepGroundUnderSurfaces();
        RaiseGroundUnderBanking();
    }

    /// <summary>
    /// The ground never falls away under the circuit's own surfaces: the height blend pulls the land towards
    /// lower stretches nearby, so a road climbing a hill beside a lower one (Monaco's Beau Rivage over the start
    /// straight, Mirabeau above Portier) ended up metres above the ground, floating. Around every surface the
    /// ground is raised to just below it and drops away from its edge as an embankment. Harbour and sea cells
    /// keep their seabed (the quay wall is built there). <see cref="KeepGroundUnderSurfaces"/> then trims the
    /// embankments back wherever they would climb over a lower stretch.
    /// </summary>
    /// <summary>
    /// How steeply the ground may climb or fall away from a surface. In the country it is an embankment (0.6);
    /// in a city the streets stand on retaining walls, so Monaco's stretches at different heights only a few
    /// metres apart (Beau Rivage above the start straight) each keep the ground right under them.
    /// </summary>
    private float StreetSlope => TrackBuilder.IsStreet(Def) ? 2.2f : 0.6f;

    private void RaiseGroundToSurfaces()
    {
        var grid = _terrain!;
        int w = grid.GetLength(0), h = grid.GetLength(1);
        const float below = 0.12f, maxDrop = 24f;
        float slope = StreetSlope;
        float road = TrackBuilder.RoadUnit(this) * 0.5f + 0.6f;
        float pitHalf = TrackBuilder.PitPieceWidth(this) * 0.5f + 0.6f;

        void Raise(int i, Vector3 at, float reach)
        {
            if (_aloft[i]) return;
            float extent = reach + TerrainCell * 0.75f + maxDrop / slope;
            foreach (var (gx, gz, d, height) in Slab(i, at, extent))
            {
                float target = height - below - Mathf.Max(0, d - reach - TerrainCell * 0.75f) * slope;
                if (grid[gx, gz] >= target) continue;
                if (HasWater && WaterDistance(_terrainOrigin.X + gx * TerrainCell, _terrainOrigin.Z + gz * TerrainCell) > -TerrainCell * 0.8f) continue;
                grid[gx, gz] = target;
            }
        }

        // The run-off of the gravel-trap corners reaches further out than the road: the ground comes up under it too.
        float sand = TrackBuilder.SandOuter(this) + 0.6f;
        var escape = new bool[N];
        foreach (var zone in Def.EscapeZones)
            for (int i = 0; i < N; i++)
                if (RaceMath.ProgressInRange((double)i / N, zone.EntryProgress - 0.01, zone.ExitProgress + 0.01)) escape[i] = true;
        for (int i = 0; i < N; i++)
        {
            var c = Center[i];
            Raise(i, c, escape[i] ? sand : road);
            float pit = PitLateral((double)i / N);
            if (Mathf.Abs(pit) > 0.01f) Raise(i, c + Side[i] * pit, pitHalf);
        }
    }

    /// <summary>
    /// The ground cells in the cross-section of the road at sample <paramref name="i"/> (around the point
    /// <paramref name="at"/> on it, out to <paramref name="extent"/>), each with its distance across the road and
    /// the road's height level with it. Each cell takes the height of the stretch of road beside it, not of a
    /// sample a few metres up or down the slope: on a climb (the Red Bull Ring up to Remus) a radius around each
    /// sample lifted the ground over the road behind it, then clamped it a metre under the road ahead.
    /// </summary>
    private float[,]? _nearestRoad;

    /// <summary>Distance from each ground cell to the nearest centre-line sample (within 70 units; beyond, far).</summary>
    private float[,] NearestRoad()
    {
        if (_nearestRoad != null) return _nearestRoad;
        var grid = _terrain!;
        int w = grid.GetLength(0), h = grid.GetLength(1);
        var near = new float[w, h];
        for (int gx = 0; gx < w; gx++) for (int gz = 0; gz < h; gz++) near[gx, gz] = float.MaxValue;
        const float range = 70f;
        for (int i = 0; i < N; i++)
        {
            var c = Center[i];
            int x0 = Math.Max(0, (int)((c.X - range - _terrainOrigin.X) / TerrainCell)), x1 = Math.Min(w - 1, (int)((c.X + range - _terrainOrigin.X) / TerrainCell) + 1);
            int z0 = Math.Max(0, (int)((c.Z - range - _terrainOrigin.Z) / TerrainCell)), z1 = Math.Min(h - 1, (int)((c.Z + range - _terrainOrigin.Z) / TerrainCell) + 1);
            for (int gx = x0; gx <= x1; gx++)
            for (int gz = z0; gz <= z1; gz++)
            {
                float dx = _terrainOrigin.X + gx * TerrainCell - c.X, dz = _terrainOrigin.Z + gz * TerrainCell - c.Z;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d < near[gx, gz]) near[gx, gz] = d;
            }
        }
        return _nearestRoad = near;
    }

    private IEnumerable<(int Gx, int Gz, float Across, float Height)> Slab(int i, Vector3 at, float extent)
    {
        var grid = _terrain!;
        int w = grid.GetLength(0), h = grid.GetLength(1);
        var prev = Center[(i - 1 + N) % N];
        var next = Center[(i + 1) % N];
        var along = new Vector3(next.X - prev.X, 0, next.Z - prev.Z);
        float run = along.Length();
        if (run < 1e-5f) yield break;
        along /= run;
        float grade = (next.Y - prev.Y) / run;
        float k = Mathf.Abs(_curvature[i]);
        int x0 = Math.Max(0, (int)((at.X - extent - _terrainOrigin.X) / TerrainCell)), x1 = Math.Min(w - 1, (int)((at.X + extent - _terrainOrigin.X) / TerrainCell) + 1);
        int z0 = Math.Max(0, (int)((at.Z - extent - _terrainOrigin.Z) / TerrainCell)), z1 = Math.Min(h - 1, (int)((at.Z + extent - _terrainOrigin.Z) / TerrainCell) + 1);
        var nearest = NearestRoad();
        for (int gx = x0; gx <= x1; gx++)
        for (int gz = z0; gz <= z1; gz++)
        {
            float dx = _terrainOrigin.X + gx * TerrainCell - at.X, dz = _terrainOrigin.Z + gz * TerrainCell - at.Z;
            float a = dx * along.X + dz * along.Z;
            float across = Mathf.Abs(dx * along.Z - dz * along.X);
            if (across > extent) continue;
            // Only the stretch of road the cell belongs to (the nearest, or about as near): inside a bend a cell
            // beside the road ahead was also within reach of the road a few metres down the hill behind it.
            if (across > nearest[gx, gz] + TerrainCell * 0.75f) continue;
            // Slabs overlap a little, and fan out on the outside of bends (so no cell between them is missed).
            float half = _sampleSpacing * (0.75f + across * k);
            if (Mathf.Abs(a) > half) continue;
            yield return (gx, gz, across, at.Y + a * grade);
        }
    }

    /// <summary>
    /// The ground never rises over the circuit's own surfaces: where two stretches at different heights run
    /// close together (Barcelona's main straight and pit lane beside T6-T7, T2 under Repsol), the height
    /// blend between them lifted the grass over the lower road's verge, kerbs and pit lane (cars seemed to
    /// drive on grass, kerbs sank into it). Around every surface the ground is kept just below it and may
    /// only climb away from it at an embankment slope.
    /// </summary>
    private void KeepGroundUnderSurfaces()
    {
        var grid = _terrain!;
        int w = grid.GetLength(0), h = grid.GetLength(1);
        const float below = 0.12f;
        float slope = StreetSlope;
        float road = TrackBuilder.RoadUnit(this) * 0.5f + 0.6f;
        float sand = TrackBuilder.SandOuter(this) + 0.6f;
        float pitHalf = TrackBuilder.PitPieceWidth(this) * 0.5f + 0.6f;
        var escape = new bool[N];
        foreach (var zone in Def.EscapeZones)
            for (int i = 0; i < N; i++)
                if (RaceMath.ProgressInRange((double)i / N, zone.EntryProgress - 0.01, zone.ExitProgress + 0.01)) escape[i] = true;

        void Clamp(int i, Vector3 at, float reach)
        {
            if (_aloft[i]) return;
            float limitReach = reach + TerrainCell * 0.75f;
            float extent = limitReach + 30f / slope;
            foreach (var (gx, gz, d, height) in Slab(i, at, extent))
            {
                float limit = height - below + Mathf.Max(0, d - limitReach) * slope;
                if (grid[gx, gz] > limit) grid[gx, gz] = limit;
            }
        }

        for (int i = 0; i < N; i++)
        {
            var c = Center[i];
            Clamp(i, c, escape[i] ? sand : road);
            float pit = PitLateral((double)i / N);
            if (Mathf.Abs(pit) > 0.01f) Clamp(i, c + Side[i] * pit, pitHalf);
        }
    }

    /// <summary>
    /// Builds the embankment under banked corners: the ground rises to just under the tilted road and its
    /// barrier strip, and falls away beyond the top of the banking at an embankment slope.
    /// </summary>
    private void RaiseGroundUnderBanking()
    {
        var grid = _terrain!;
        int w = grid.GetLength(0), h = grid.GetLength(1);
        const float slope = 0.6f, below = 0.25f;
        // Each ground cell takes its height from the nearest banked sample along the road only, so the
        // climbing, easing-in banking never lifts a cell above the road where the next samples are higher.
        var nearest = new float[w, h];
        var target = new float[w, h];
        for (int gx = 0; gx < w; gx++) for (int gz = 0; gz < h; gz++) nearest[gx, gz] = float.MaxValue;
        for (int i = 0; i < N; i++)
        {
            if (_bank[i] <= 0) continue;
            var c = Center[i];
            var fwd = new Vector3(-Side[i].Z, 0, Side[i].X);
            float top = c.Y + _bank[i] * BankTop;
            float extent = BankTop + (top - c.Y) / slope + TerrainCell;
            int x0 = Math.Max(0, (int)((c.X - extent - _terrainOrigin.X) / TerrainCell)), x1 = Math.Min(w - 1, (int)((c.X + extent - _terrainOrigin.X) / TerrainCell) + 1);
            int z0 = Math.Max(0, (int)((c.Z - extent - _terrainOrigin.Z) / TerrainCell)), z1 = Math.Min(h - 1, (int)((c.Z + extent - _terrainOrigin.Z) / TerrainCell) + 1);
            for (int gx = x0; gx <= x1; gx++)
            for (int gz = z0; gz <= z1; gz++)
            {
                var d = new Vector3(_terrainOrigin.X + gx * TerrainCell - c.X, 0, _terrainOrigin.Z + gz * TerrainCell - c.Z);
                float along = Mathf.Abs(d.Dot(fwd));
                if (along >= nearest[gx, gz] || along > _sampleSpacing * 0.75f + TerrainCell * 0.75f || d.Length() > extent) continue;
                float across = d.Dot(Side[i]) * _bankOutside[i] + HalfWidth;
                // Only a full ground cell or more in from the inside edge: the ground mesh is coarser than the road,
                // and a raised cell nearer the inside would show through the low inside edge between cells.
                if (across < TerrainCell) continue;
                nearest[gx, gz] = along;
                target[gx, gz] = across <= BankTop
                    ? c.Y + _bank[i] * across - below
                    : top - below - (across - BankTop) * slope;
            }
        }
        for (int gx = 0; gx < w; gx++)
        for (int gz = 0; gz < h; gz++)
            if (nearest[gx, gz] < float.MaxValue && target[gx, gz] > grid[gx, gz]) grid[gx, gz] = target[gx, gz];
    }
}
