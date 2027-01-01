using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Silverstone dressing: the Wing pit building along the Hamilton Straight, the old National pits and the
/// BRDC clubhouse between Woodcote and Copse, spectator footbridges over the Wellington, National and Hangar
/// straights, the wartime hangars beside the Hangar Straight, the old airfield runways in the infield, and
/// the Northamptonshire countryside around it: a patchwork of fields and pasture behind hedgerows, copses
/// of oaks and the fans' campsites. Models: tools/blender/make_silverstone.py (assets/props/silverstone).
/// </summary>
public static partial class TrackBuilder
{
    public const string SilverstoneDir = PropsDir + "silverstone/";

    /// <summary>Real metres to world units for the Silverstone models (like the grandstands, 0.45, a bit smaller).</summary>
    private const float SilverstoneScale = 0.36f;

    public static bool IsSilverstone(TrackDefinition def) => def.Id == "silverstone-circuit";

    private static bool SilverstoneModels => ResourceLoader.Exists(SilverstoneDir + "wing_bay.glb");

    /// <summary>
    /// A circuit's own pit building, made of bays chained along the pit lane with an end piece at each end:
    /// models in metres, garage doors <paramref name="FrontM"/> in front of the model origin, paddock wall
    /// <paramref name="BackM"/> behind it. EndA has its end on its -X side, EndB on +X.
    /// </summary>
    private sealed record PitBuildingSpec(string Dir, float Scale, float BayM, float FrontM, float BackM, string Bay, string EndA, string EndB, float HeightM)
    {
        /// <summary>The front edge of the roof: how far forward it is and how high (the floodlights stand on it).</summary>
        public float EaveM { get; init; } = 13.3f;
        public float EaveHeightM { get; init; } = 10.25f;
        /// <summary>Height of the garage doors.</summary>
        public float DoorM { get; init; } = 4.3f;
        /// <summary>How far the floor above stands out over the doors.</summary>
        public float LedgeM { get; init; } = 1f;
    }

    private static readonly PitBuildingSpec Wing = new(SilverstoneDir, SilverstoneScale, 12f, 13f, 15f, "wing_bay.glb", "wing_end_a.glb", "wing_end_b.glb", 20f) { DoorM = 4.8f, LedgeM = 1.3f, EaveM = 18.7f, EaveHeightM = 18.6f };

    /// <summary>Interlagos's rebuilt pits (tools/blender/make_brasil.py).</summary>
    private static readonly PitBuildingSpec BrasilPits = new("res://assets/props/brasil/", SilverstoneScale, 12f, 9f, 9f,
        "brasil_pits_bay.glb", "brasil_pits_end_a.glb", "brasil_pits_end_b.glb", 11f) { DoorM = 4.4f, LedgeM = 0.0f, EaveM = 14.0f, EaveHeightM = 10.7f };

    private static PitBuildingSpec? PitBuildingFor(TrackDefinition def)
    {
        var spec = def.Id switch { "silverstone-circuit" => Wing, "barcelona-circuit" => BarcelonaPits, "bahrain-circuit" => BahrainPits, "spa-circuit" => SpaPits, "austria-circuit" => AustriaPits, "madring-circuit" => MadringPits, "yasmarina-circuit" => YasPits, "monaco-circuit" => MonacoPits, "melbourne-circuit" => MelbournePits, "austin-circuit" => AustinPits, "brasil-circuit" => BrasilPits, "monza-circuit" => MonzaPits, "qiddiya-circuit" => QiddiyaPits, "suzuka-circuit" => SuzukaPits, _ => null };
        return spec != null && ResourceLoader.Exists(spec.Dir + spec.Bay) ? spec : null;
    }

    /// <summary>Depth of the pit building behind the garage doors (the paddock goes behind it).</summary>
    private static float PitGarageDepth(TrackLayout l) =>
        PitBuildingFor(l.Def) is { } spec ? (spec.FrontM + spec.BackM) * spec.Scale : 3.2f;

    /// <summary>Instanced models waiting to be added, by (model path, scale).</summary>
    private static readonly Dictionary<(string Path, float Scale), List<Transform3D>> _silver = new();

    /// <summary>World units of the models' walls below their base (2 m, for sloping ground).</summary>
    private const float Buried = 2f * SilverstoneScale;

    /// <summary>
    /// Instance transform for a model authored around its own origin (front = +Z towards the track), placed
    /// with that origin at <paramref name="origin"/>: compensates the re-centring done by ExtractMeshes.
    /// </summary>
    private static Transform3D Anchored(string path, Basis basis, Vector3 origin, float scale)
    {
        var anchor = ModelLibrary.ExtractAnchor(path) * scale;
        return new Transform3D(basis, origin + basis * anchor);
    }

    private static void SilverBatch(string file, Transform3D t) => PropBatch(SilverstoneDir + file, SilverstoneScale, t);

    private static void PropBatch(string path, float scale, Transform3D t)
    {
        if (!_silver.TryGetValue((path, scale), out var list)) _silver[(path, scale)] = list = new List<Transform3D>();
        list.Add(t);
    }

    private static void FlushSilverstone(Node3D root)
    {
        foreach (var ((path, scale), list) in _silver)
        {
            string file = System.IO.Path.GetFileName(path);
            bool small = file.StartsWith("tent") || file.StartsWith("hedge");
            AddMultiChunked(root, path, scale, list, small ? 120 : 24, castShadow: !small);
        }
        _silver.Clear();
    }

    /// <summary>A basis whose +Z points along <paramref name="towards"/> (flat), Y up.</summary>
    private static Basis Facing(Vector3 towards)
    {
        var z = towards.FlatY().Normalized();
        return new Basis(Vector3.Up.Cross(z).Normalized(), Vector3.Up, z);
    }

    // ---------- The circuit's own pit building ----------

    /// <summary>
    /// The pit building along the pit straight: bays chained shoulder to shoulder over the whole pit lane,
    /// with the end pieces at both ends. Returns false (kit garages instead) if the circuit has none.
    /// </summary>
    private static bool AddPitChain(Node3D root, TrackLayout l, List<Structure> structures, CrowdBuilder crowd)
    {
        if (PitBuildingFor(l.Def) is not { } spec) return false;
        var pit = l.Def.PitLane;
        int n = l.N, start = l.IndexOf(pit.EntryProgress);
        int count = (int)(RaceMath.ForwardProgressDistance(pit.EntryProgress, pit.ExitProgress) * n);
        int first = -1, last = -1;
        for (int k = 0; k < count; k++)
        {
            int i = (start + k) % n;
            if (l.PitBlend((double)i / n) < 0.99f) continue;
            if (first < 0) first = k;
            last = k;
        }
        if (first < 0) return false;
        float lap = l.LapLength;
        float sA = l.ArcAt(start + first), sB = l.ArcAt(start + last);
        if (sB < sA) sB += lap;
        float bay = spec.BayM * spec.Scale;
        int bays = (int)((sB - sA) / bay);
        if (bays < 3) return false;
        float s0 = sA + ((sB - sA) - bays * bay) / 2;
        float frontLine = l.PitLaneOffset + PitPieceWidth(l) / 2f + 0.2f;
        float fullDepth = (spec.FrontM + spec.BackM) * spec.Scale;
        // Other stretches of the circuit behind the pit building (the infield can be narrower than the
        // building is deep): bays there are made shallower so they never reach that road.
        var others = Enumerable.Range(0, n).Where(i => !RaceMath.ProgressInRange((double)i / n, pit.EntryProgress - 0.04, pit.ExitProgress + 0.04)).ToList();
        float keepOff = SandOuter(l) + 1.0f;
        float Room(Vector3 from, Vector3 away)
        {
            for (float d = 0; d <= fullDepth; d += 0.25f)
            {
                var q = from + away * d;
                foreach (int i in others)
                {
                    var c = l.Center[i];
                    float dx = c.X - q.X, dz = c.Z - q.Z;
                    if (dx * dx + dz * dz < keepOff * keepOff) return d;
                }
            }
            return fullDepth;
        }
        // Room behind each bay slot; the building takes the longest run of slots with enough of it.
        var slots = new List<(float S, int I, Vector3 Centre, Vector3 Away, Vector3 Ahead, float Room)>();
        for (int k = 0; k < bays; k++)
        {
            float s = s0 + (k + 0.5f) * bay;
            var (i, _) = l.AtArc((s % lap + lap) % lap);
            var centre = l.PointAt((s % lap + lap) % lap, 0, raw: true);
            var ahead = l.PointAt(((s + 2) % lap + lap) % lap, 0, raw: true) - l.PointAt(((s - 2) % lap + lap) % lap, 0, raw: true);
            var away = l.Side[i] * l.PitSign;                          // from the track towards the paddock
            var along = ahead.FlatY().Normalized();
            float room = fullDepth;
            foreach (float u in new[] { -0.55f, 0f, 0.55f })
                room = Mathf.Min(room, Room(centre + away * frontLine + along * (u * bay), away));
            slots.Add((s, i, centre, away, ahead, room));
        }
        int runStart = 0, runLength = 0;
        for (int a = 0; a < slots.Count;)
        {
            if (slots[a].Room < fullDepth * 0.45f) { a++; continue; }
            int b = a;
            while (b < slots.Count && slots[b].Room >= fullDepth * 0.45f) b++;
            if (b - a > runLength) { runStart = a; runLength = b - a; }
            a = b;
        }
        if (runLength < 3) return false;
        PitDepth = 0;
        for (int k = runStart; k < runStart + runLength; k++)
        {
            var (s, i, centre, away, ahead, room) = slots[k];
            float depthScale = Mathf.Clamp(room / fullDepth, 0.45f, 1f);
            var basis = Facing(-away);
            basis.Z *= depthScale;
            PitDepth = Mathf.Max(PitDepth, fullDepth * depthScale);
            var origin = centre + away * (frontLine + spec.FrontM * spec.Scale * depthScale);
            origin.Y = centre.Y - 0.03f;
            bool xForward = basis.X.Dot(ahead) > 0;
            string file = k == runStart ? (xForward ? spec.EndA : spec.EndB)
                : k == runStart + runLength - 1 ? (xForward ? spec.EndB : spec.EndA)
                : spec.Bay;
            PropBatch(spec.Dir + file, spec.Scale, Anchored(spec.Dir + file, basis, origin, spec.Scale));
            var core = origin + away * ((spec.BackM - spec.FrontM) / 2 * spec.Scale * depthScale);
            structures.Add(new Structure(core, TrackLayout.YawOf(l.Def.Headings[i]), fullDepth * depthScale, spec.HeightM * spec.Scale, false));
            // Floodlights on the roof edge over the garages, one bank per garage (see AddPitLights).
            foreach (float dx in new[] { -3f, 3f })
                PitFronts.Add((origin + basis.X * (dx * spec.Scale) + basis.Z * (spec.EaveM * spec.Scale), -away, spec.EaveHeightM * spec.Scale));
            // Its two doors, with room for a sign over each (hung from the edge of the floor above).
            foreach (float dx in new[] { -3f, 3f })
            {
                Vector3 At(float y, float z) => origin + basis.X * (dx * spec.Scale) + Vector3.Up * (y * spec.Scale) + basis.Z * (z * spec.Scale);
                PitDoors.Add(new PitDoor(At(0, spec.FrontM - 0.12f), -away, 4.8f * spec.Scale, spec.DoorM * spec.Scale,
                    At(spec.DoorM + 0.45f, spec.FrontM + spec.LedgeM + 0.12f), 0.85f * spec.Scale));
            }
        }
        FlushSilverstone(root);
        return true;
    }

    // ---------- Landmarks ----------

    /// <summary>Real seating plan, by landmark: the stands Silverstone sells for the Grand Prix.</summary>
    private static StandBlock[] SilverstoneStands => new StandBlock[]
    {
        new(SilverstoneLandmarks.ClubExit + 0.006, 0.996, StandSide.OppositePits, 0, Covered, 6.5f),                                     // International Pits Straight
        new(SilverstoneLandmarks.Abbey + 0.004, SilverstoneLandmarks.Farm - 0.004, StandSide.Outside, SilverstoneLandmarks.Abbey, Open, 5.5f),   // Abbey
        new(SilverstoneLandmarks.Farm + 0.004, SilverstoneLandmarks.Farm + 0.026, StandSide.Outside, SilverstoneLandmarks.Farm, Open, 5.5f),     // Farm
        new(SilverstoneLandmarks.Village - 0.02, SilverstoneLandmarks.Village + 0.012, StandSide.Outside, SilverstoneLandmarks.Village, Covered, 5.5f), // Village
        new(SilverstoneLandmarks.Aintree - 0.006, SilverstoneLandmarks.Aintree + 0.012, StandSide.Outside, SilverstoneLandmarks.Aintree, Open, 5.0f),  // Aintree / the Loop
        new(SilverstoneLandmarks.Brooklands - 0.02, SilverstoneLandmarks.Brooklands + 0.008, StandSide.Outside, SilverstoneLandmarks.Brooklands, Open, 5.5f), // Brooklands
        new(SilverstoneLandmarks.Luffield - 0.012, SilverstoneLandmarks.Luffield + 0.022, StandSide.Outside, SilverstoneLandmarks.Luffield, Covered, 6.0f), // Luffield
        new(SilverstoneLandmarks.Woodcote - 0.008, SilverstoneLandmarks.Woodcote + 0.01, StandSide.Outside, SilverstoneLandmarks.Woodcote, Open, 5.5f),   // Woodcote
        new(SilverstoneLandmarks.NationalPitsStart + 0.004, SilverstoneLandmarks.NationalPitsEnd + 0.02, StandSide.Outside, SilverstoneLandmarks.Copse, Covered, 6.0f), // National Pit Straight
        new(SilverstoneLandmarks.Copse - 0.022, SilverstoneLandmarks.Copse + 0.012, StandSide.Outside, SilverstoneLandmarks.Copse, Covered, 6.0f), // Copse
        new(SilverstoneLandmarks.Maggotts - 0.006, SilverstoneLandmarks.Maggotts + 0.01, StandSide.Outside, SilverstoneLandmarks.Maggotts, Open, 5.0f), // Maggotts
        new(SilverstoneLandmarks.Becketts - 0.002, SilverstoneLandmarks.Becketts + 0.016, StandSide.Outside, SilverstoneLandmarks.Becketts, Open, 5.5f), // Becketts
        new(SilverstoneLandmarks.Chapel - 0.004, SilverstoneLandmarks.Chapel + 0.012, StandSide.Outside, SilverstoneLandmarks.Chapel, Open, 5.0f),     // Chapel
        new(SilverstoneLandmarks.Stowe - 0.022, SilverstoneLandmarks.Stowe + 0.006, StandSide.Outside, SilverstoneLandmarks.Stowe, Covered, 6.0f),     // Stowe
        new(SilverstoneLandmarks.Vale - 0.01, SilverstoneLandmarks.Vale + 0.004, StandSide.Outside, SilverstoneLandmarks.Vale, Open, 5.0f),            // Vale
        new(SilverstoneLandmarks.Club - 0.008, SilverstoneLandmarks.Club + 0.016, StandSide.Outside, SilverstoneLandmarks.Club, Covered, 6.5f),        // Club
    };

    private static void AddSilverstoneLandmarks(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!SilverstoneModels) return;
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);
        float roadEdge = RoadUnit(l) * 0.5f;
        float infield = l.PitSign;              // the Wing is in the infield
        float Inside(double turn) => TurnSign(l, turn);

        // BRDC clubhouse in the infield at Woodcote, then the old pit garages along the National pit straight
        // (inside, before Copse), shoulder to shoulder.
        PlaceSilver(l, structures, "brdc_clubhouse.glb", SilverstoneLandmarks.Woodcote + 0.008, Inside(SilverstoneLandmarks.Woodcote), roadEdge + 3f, 27f, 43f, 13f);
        ChainAlong(l, structures, "national_pits_bay.glb", SilverstoneLandmarks.NationalPitsStart + 0.003, SilverstoneLandmarks.NationalPitsEnd,
            Inside(SilverstoneLandmarks.Copse), roadEdge + 2.6f, 10f, 13f);
        // Two wartime hangars on the outside of the Hangar Straight.
        foreach (double at in new[] { SilverstoneLandmarks.HangarStart + 0.03, SilverstoneLandmarks.HangarStart + 0.075 })
            PlaceSilver(l, structures, "hangar.glb", at, -infield, roadEdge + 6f, 38f, 72f, 14f);
        // Spectator footbridges across the Wellington, National and Hangar straights.
        foreach (double at in new[] { (SilverstoneLandmarks.WellingtonStart + SilverstoneLandmarks.WellingtonEnd) / 2,
                     SilverstoneLandmarks.NationalPitsEnd + 0.012, SilverstoneLandmarks.HangarEnd - 0.03 })
            AddFootbridge(l, structures, at);
        FlushSilverstone(root);
    }

    /// <summary>+1/-1: the inside of the bend at <paramref name="turn"/> (sign of the curvature around it).</summary>
    private static float TurnSign(TrackLayout l, double turn)
    {
        float sum = 0;
        int c = l.IndexOf(turn);
        for (int d = -8; d <= 8; d++) sum += l.CurvatureAt(c + d);
        return sum >= 0 ? 1f : -1f;
    }

    /// <summary>
    /// Places a model beside the track, front to the road, moved back until its footprint is clear of every
    /// road and building (trying a little before and after the spot too).
    /// </summary>
    private static bool PlaceSilver(TrackLayout l, List<Structure> structures, string file, double progress, float side, float gap,
        float depthM, float widthM, float heightM)
    {
        float depth = depthM * SilverstoneScale, width = widthM * SilverstoneScale;
        var reach = SurfaceReach(l);
        foreach (double shift in new[] { 0, 0.004, -0.004, 0.008, -0.008, 0.012, -0.012, 0.018, -0.018 })
        {
            int i = l.IndexOf(progress + shift);
            for (float extra = 0; extra < 40f; extra += 0.75f)
            {
                var pos = l.Center[i] + l.Side[i] * (side * (gap + extra + depth / 2));
                var basis = FacingRoad(pos, l.Center[i]);
                if (!FitsAt(l, pos, basis, width / 2, depth / 2, reach(pos) + 1.2f, land: false)) continue;
                // Centred on their footprint; their walls reach 2 m below ground (ExtractMeshes stands that on 0).
                pos.Y = GroundUnder(l, pos, basis, width / 2, depth / 2) - 0.05f - Buried;
                SilverBatch(file, new Transform3D(basis, pos));
                _fp.Add(pos, basis.X, width / 2, depth / 2);
                structures.Add(new Structure(pos, 0, Mathf.Max(depth, width) * 0.85f, heightM * SilverstoneScale, false));
                return true;
            }
        }
        return false;
    }

    /// <summary>Bays of one model side by side along a stretch, each facing the track (skipped where they don't fit).</summary>
    private static void ChainAlong(TrackLayout l, List<Structure> structures, string file, double from, double to, float side, float gap,
        float bayM, float depthM)
    {
        float bay = bayM * SilverstoneScale, depth = depthM * SilverstoneScale, lap = l.LapLength;
        float s0 = l.ArcAt(l.IndexOf(from)), s1 = l.ArcAt(l.IndexOf(to));
        if (s1 < s0) s1 += lap;
        var reach = SurfaceReach(l);
        for (float s = s0 + bay / 2; s <= s1 - bay / 2; s += bay)
        {
            var (i, _) = l.AtArc(s % lap);
            var centre = l.PointAt(s % lap, 0, raw: true);
            var pos = centre + l.Side[i] * (side * (gap + depth / 2));
            var basis = FacingRoad(pos, centre);
            if (!FitsAt(l, pos, basis, bay / 2 - 0.05f, depth / 2, reach(pos) + 0.6f, land: false)) continue;
            pos.Y = Mathf.Min(centre.Y, GroundUnder(l, pos, basis, bay / 2, depth / 2)) - 0.05f - Buried;
            SilverBatch(file, new Transform3D(basis, pos));
            _fp.Add(pos, basis.X, bay / 2 - 0.05f, depth / 2);
            structures.Add(new Structure(pos, 0, depth, 3f, false));
        }
    }

    /// <summary>A footbridge square across the track, its stair towers clear of the circuit on both sides.</summary>
    private static void AddFootbridge(TrackLayout l, List<Structure> structures, double progress)
    {
        const float spanM = 30f, towerM = 4.5f;   // make_silverstone.py footbridge()
        float towerOut = (spanM / 2 + towerM / 2) * SilverstoneScale, tower = towerM * SilverstoneScale;
        var reach = SurfaceReach(l);
        foreach (double shift in new[] { 0, 0.006, -0.006, 0.012, -0.012 })
        {
            int i = l.IndexOf(progress + shift);
            var c = l.Center[i];
            var across = l.Side[i];
            var a = c + across * towerOut; var b = c - across * towerOut;
            bool ok = true;
            foreach (var t in new[] { a, b })
            {
                float need = reach(t) + tower * 0.6f;
                if (l.DistanceSqToLine(t, 1) < need * need || _fp.Contains(t, tower * 0.7f)) { ok = false; break; }
            }
            if (!ok) continue;
            // Model: span along X, deck across the road; +Z along the track.
            var basis = new Basis(across.FlatY().Normalized(), Vector3.Up, Vector3.Up.Cross(across.FlatY().Normalized()) * -1);
            var pos = c with { Y = Mathf.Min(l.TerrainHeight(a.X, a.Z), l.TerrainHeight(b.X, b.Z)) - 0.05f - Buried };
            SilverBatch("footbridge.glb", new Transform3D(basis, pos));
            foreach (var t in new[] { a, b })
            {
                _fp.Add(t, across, tower / 2, tower / 2);
                structures.Add(new Structure(t, 0, tower, 4f, false));
            }
            return;
        }
    }

    // ---------- Airfield and countryside ----------

    private static void BuildSilverstone(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!SilverstoneModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0x51_1e57);
        var reach = SurfaceReach(l);
        var outline = l.Center.Select(c => new Vector2(c.X, c.Z)).ToArray();
        bool Inside(Vector3 p) => PointInPolygon(outline, new Vector2(p.X, p.Z));
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        bool NearStructure(Vector3 p, float r) => structures.Any(o => new Vector2(o.Position.X - p.X, o.Position.Z - p.Z).Length() < o.Size * 0.75f + r);

        AddRunways(root, l, Inside, Clearance, NearStructure);
        var blocked = AddFields(root, l, rng, Inside, Clearance, NearStructure);
        FlushSilverstone(root);
        AddScenery(root, l, structures, blocked);
    }

    private static bool PointInPolygon(Vector2[] poly, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y)
                && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>
    /// What is left of RAF Silverstone's three runways in the infield: weathered concrete strips in an
    /// "A", cut back wherever they would reach the circuit, the pits or a building.
    /// </summary>
    private static void AddRunways(Node3D root, TrackLayout l, Func<Vector3, bool> inside, Func<Vector3, float> clearance, Func<Vector3, float, bool> nearStructure)
    {
        Vector3 InfieldPoint(double progress)
        {
            int i = l.IndexOf(progress);
            return l.Center[i] + l.Side[i] * (TurnSign(l, progress) * 22f);
        }
        var runways = new[]
        {
            (InfieldPoint(SilverstoneLandmarks.Vale), InfieldPoint(SilverstoneLandmarks.Maggotts)),
            (InfieldPoint(SilverstoneLandmarks.Stowe), InfieldPoint(SilverstoneLandmarks.Luffield)),
            (InfieldPoint(SilverstoneLandmarks.Farm + 0.02), InfieldPoint(SilverstoneLandmarks.Copse)),
        };
        var concrete = new StandardMaterial3D { AlbedoColor = new Color("#c9c5ba"), Roughness = 0.95f };
        var joints = new StandardMaterial3D { AlbedoColor = new Color("#a9a59a"), Roughness = 0.95f };
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        var sj = new SurfaceTool(); sj.Begin(Mesh.PrimitiveType.Triangles);
        const float width = 6.5f, cell = 2.2f;
        foreach (var (a, b) in runways)
        {
            var dir = (b - a).FlatY();
            float len = dir.Length();
            if (len < 20) continue;
            dir /= len;
            var across = Vector3.Up.Cross(dir);
            int along = (int)(len / cell), wide = (int)(width / cell);
            for (int u = 0; u < along; u++)
            for (int v = 0; v < wide; v++)
            {
                Vector3 P(float du, float dv)
                {
                    var p = a + dir * ((u + du) * cell) + across * ((v + dv) * cell - width / 2);
                    p.Y = l.TerrainHeight(p.X, p.Z) + 0.035f;
                    return p;
                }
                var mid = P(0.5f, 0.5f);
                if (!inside(mid) || clearance(mid) < 2.5f || nearStructure(mid, 1.5f)) continue;
                var tool = (u % 7 == 0) ? sj : st;      // darker expansion joints across the slabs
                AddTri(tool, P(0, 0), P(1, 0), P(1, 1));
                AddTri(tool, P(0, 0), P(1, 1), P(0, 1));
            }
        }
        var mesh = new ArrayMesh();
        st.SetMaterial(concrete); st.GenerateNormals(); st.Commit(mesh);
        sj.SetMaterial(joints); sj.GenerateNormals(); sj.Commit(mesh);
        root.AddChild(new MeshInstance3D { Name = "Runways", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    private enum Plot { None, Field, Camp, Wood }

    /// <param name="Palette">Colours of the sown / mown plots.</param>
    /// <param name="CampChance">Share of plots near the track that are campsites.</param>
    /// <param name="WoodChance">Share of plots left to the generic trees.</param>
    /// <param name="Hedges">Hedgerows (with oaks) around the plots.</param>
    /// <param name="Plot">Called for every crop plot (corners: centre, axes, size) to dress it (farmhouses, tree rows).</param>
    private sealed record FieldStyle(Color[] Palette, double CampChance, double WoodChance, bool Hedges,
        Action<Vector3, Vector3, Vector3, float, SeededRandom>? Plot = null);

    // July in Northamptonshire: pasture, wheat and barley ripening, a cut hay field, bare earth.
    private static readonly FieldStyle EnglishFields = new(new[]
    {
        new Color("#6f9a48"), new Color("#7da653"), new Color("#5f8a3f"),
        new Color("#c8b467"), new Color("#d6c47d"), new Color("#b8b066"),
        new Color("#a6a25b"), new Color("#8a7350"),
    }, 0.22, 0.16, true);

    /// <summary>
    /// The countryside outside the circuit, on a slightly turned grid of plots: crop fields and pasture
    /// (mown in stripes) behind hedgerows with the odd oak, copses of trees, and the campsites close to the
    /// track full of fans' tents. Returns a test for where the generic tree scatter must not go.
    /// </summary>
    private static Func<Vector3, bool> AddFields(Node3D root, TrackLayout l, SeededRandom rng, Func<Vector3, bool> inside,
        Func<Vector3, float> clearance, Func<Vector3, float, bool> nearStructure, FieldStyle? style = null)
    {
        style ??= EnglishFields;
        const float cell = 46f;
        float angle = 0.21f;
        var ax = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        var az = new Vector3(-ax.Z, 0, ax.X);
        var min = l.Min - new Vector3(140, 0, 140);
        var max = l.Max + new Vector3(140, 0, 140);
        var centre = (min + max) / 2;
        int range = (int)((max - min).Length() / cell / 2) + 1;
        var plots = new Dictionary<(int, int), Plot>();

        Vector3 Corner(int gx, int gz, float fx, float fz) => centre + ax * ((gx + fx) * cell) + az * ((gz + fz) * cell);

        var palette = style.Palette;
        var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
        var hedges = new HashSet<(int, int, int)>();

        for (int gx = -range; gx <= range; gx++)
        for (int gz = -range; gz <= range; gz++)
        {
            var c = Corner(gx, gz, 0.5f, 0.5f);
            if (c.X < min.X || c.X > max.X || c.Z < min.Z || c.Z > max.Z) continue;
            bool clear = true;
            foreach (var (fx, fz) in new[] { (0f, 0f), (1f, 0f), (0f, 1f), (1f, 1f), (0.5f, 0.5f), (0.5f, 0f), (0f, 0.5f), (1f, 0.5f), (0.5f, 1f) })
            {
                var q = Corner(gx, gz, fx, fz);
                if (inside(q) || clearance(q) < 14f || nearStructure(q, 6f)) { clear = false; break; }
            }
            if (!clear) continue;
            float distance = Mathf.Sqrt(l.DistanceSqToLine(c, 4));
            double roll = rng.Next();
            Plot kind = distance < 110 && roll < style.CampChance ? Plot.Camp : roll < style.CampChance + style.WoodChance ? Plot.Wood : Plot.Field;
            plots[(gx, gz)] = kind;
            if (kind == Plot.Wood) continue;

            // The plot: a mown / sown surface in stripes (vertex colours: one draw call for all of them).
            var colour = kind == Plot.Camp ? palette[(int)(rng.Next() * 3)] : palette[(int)(rng.Next() * palette.Length)];
            const int rows = 8, cols = 4;
            const float inset = 0.035f;
            for (int r = 0; r < rows; r++)
            for (int k = 0; k < cols; k++)
            {
                float f0 = inset + (1 - 2 * inset) * k / cols, f1 = inset + (1 - 2 * inset) * (k + 1) / cols;
                float g0 = inset + (1 - 2 * inset) * r / rows, g1 = inset + (1 - 2 * inset) * (r + 1) / rows;
                Vector3 P(float fx, float fz)
                {
                    var p = Corner(gx, gz, fx, fz);
                    p.Y = l.TerrainHeight(p.X, p.Z) + 0.045f;
                    return p;
                }
                var tint = r % 2 == 0 ? colour : colour.Darkened(0.07f);
                var p00 = P(f0, g0); var p10 = P(f1, g0); var p11 = P(f1, g1); var p01 = P(f0, g1);
                foreach (var p in new[] { p00, p11, p10, p00, p01, p11 })
                {
                    st.SetColor(tint);
                    st.SetNormal(Vector3.Up);
                    st.AddVertex(p);
                }
            }
            // Hedgerows on the four sides (shared sides only once).
            if (style.Hedges)
            {
                hedges.Add((gx, gz, 0)); hedges.Add((gx, gz + 1, 0));
                hedges.Add((gx, gz, 1)); hedges.Add((gx + 1, gz, 1));
            }
            if (kind == Plot.Field) style.Plot?.Invoke(Corner(gx, gz, 0, 0), ax, az, cell, rng);

            if (kind == Plot.Camp)
            {
                string[] tents = { "tent_orange.glb", "tent_green.glb", "tent_blue.glb", "tent_red.glb" };
                for (float fx = 0.12f; fx < 0.9f; fx += 0.085f)
                for (float fz = 0.12f; fz < 0.9f; fz += 0.11f)
                {
                    if (rng.Next() < 0.25) continue;
                    var p = Corner(gx, gz, fx + (float)(rng.Next() - 0.5) * 0.04f, fz + (float)(rng.Next() - 0.5) * 0.05f);
                    p.Y = l.TerrainHeight(p.X, p.Z) + 0.03f;
                    var basis = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau);
                    string file = tents[(int)(rng.Next() * tents.Length)];
                    SilverBatch(file, new Transform3D(basis, p));
                }
            }
        }
        var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.95f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        st.SetMaterial(mat);
        var fields = new ArrayMesh();
        st.Commit(fields);
        root.AddChild(new MeshInstance3D { Name = "Fields", Mesh = fields, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        // Hedges: 10 m pieces stretched to fill each side, an oak now and then along them.
        float hedgeLength = 10f * SilverstoneScale * 2.2f;
        var oaks = new List<Transform3D>();
        foreach (var (gx, gz, dirAxis) in hedges)
        {
            var a = Corner(gx, gz, 0, 0);
            var b = dirAxis == 0 ? Corner(gx, gz, 1, 0) : Corner(gx, gz, 0, 1);
            var d = (b - a).Normalized();
            int pieces = Mathf.CeilToInt(cell / hedgeLength);
            float each = cell / pieces;
            for (int k = 0; k < pieces; k++)
            {
                var p = a + d * (each * (k + 0.5f));
                if (inside(p) || clearance(p) < 10f) continue;
                p.Y = l.TerrainHeight(p.X, p.Z) - 0.05f;
                var basis = Facing(Vector3.Up.Cross(d)).Scaled(new Vector3(each / (10f * SilverstoneScale), 1, 1));
                SilverBatch("hedge.glb", new Transform3D(basis, p));
                if (rng.Next() < 0.12)
                {
                    var t = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.9f + (float)rng.Next() * 0.4f));
                    oaks.Add(new Transform3D(t, p + d * (each * 0.5f)));
                }
            }
        }
        AddMulti(root, NatureKit + "tree_oak.glb", 5.0f, oaks.Where((_, k) => k % 2 == 0).ToList());
        AddMulti(root, NatureKit + "tree_oak_dark.glb", 5.0f, oaks.Where((_, k) => k % 2 == 1).ToList());

        return p =>
        {
            var local = p - centre;
            int gx = Mathf.FloorToInt(local.Dot(ax) / cell), gz = Mathf.FloorToInt(local.Dot(az) / cell);
            return plots.TryGetValue((gx, gz), out var kind) && kind is Plot.Field or Plot.Camp;
        };
    }
}
