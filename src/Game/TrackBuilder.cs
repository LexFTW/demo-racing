using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Builds the whole circuit out of Kenney kit pieces, bent onto the real layout:
/// <list type="bullet">
/// <item><c>roadStraight</c> for the asphalt (one piece per centre-line segment, so bends stay smooth),</item>
/// <item><c>roadCornerLargeBorder</c> / <c>...BorderInner</c> kerbs and <c>roadCornerLargeSand</c> run-offs: their 90° arcs are
/// re-mapped in polar coordinates onto each real bend,</item>
/// <item><c>roadStart</c> + <c>roadStartPositions</c> for the start/finish and grid, <c>roadPitStraight</c> / <c>roadPitGarage</c>
/// for the pit lane, <c>barrierWall</c> pit wall, tyre barriers, garages, grandstands,</item>
/// <item>and the kit's <c>grass</c> tile laid over the terrain height field.</item>
/// </list>
/// Nothing is drawn procedurally: geometry and materials all come from the kits.
/// </summary>
public static partial class TrackBuilder
{
    /// <summary>Kit pieces are 0.02 units thick; scaled so the verge sits at 0, asphalt at 0.05 and raised edges at 0.10 m.</summary>
    private const float Thickness = 5f;
    /// <summary>Where the asphalt starts/ends across a straight road piece (its X goes 0..1).</summary>
    private const float RoadFrom = 0.155f, RoadTo = 0.845f;
    /// <summary>
    /// Width (kit units) of the green verge between the road's white edge line and the piece edge. The kerbs and
    /// run-off sand are pulled in by this much so they start right at the white line, with no grass strip between.
    /// </summary>
    private const float Verge = 0.082f;
    /// <summary>Corners tighter than this radius (world metres) get kerbs.</summary>
    private const float KerbRadius = 14f;

    /// <summary>Metres per kit unit across the track: the piece's asphalt matches the circuit width.</summary>
    public static float RoadUnit(TrackLayout l) => l.HalfWidth * 2 / (RoadTo - RoadFrom);

    /// <summary>Width (m) of a pit-lane piece, sized so its asphalt is <see cref="TrackLayout.PitLaneWidth"/>.</summary>
    public static float PitPieceWidth(TrackLayout l) => TrackLayout.PitLaneWidth / (RoadTo - RoadFrom);

    /// <summary>Outer edge (m from the centre line) of the run-off sand.</summary>
    public static float SandOuter(TrackLayout l) => (2.53f - 1.5f - Verge) * RoadUnit(l);

    public static Node3D Build(TrackLayout layout) => Build(layout, useBaked: true);

    /// <param name="useBaked">Load the circuit's baked scenery (<see cref="BakedPath"/>) instead of generating it,
    /// if there is one. The baker passes false to export the generated version.</param>
    public static Node3D Build(TrackLayout layout, bool useBaked)
    {
        ulong started = Time.GetTicksMsec();
        _street = IsStreet(layout.Def);
        var root = new Node3D { Name = "Track" };
        // A circuit built by hand in Blender (tools/blender/tracks/bahrain) replaces every generator: its file
        // has an "EscenaManual" node, and gives the crowd, the garages and the buildings (see UseManualScene).
        var manual = useBaked ? LoadManualScene(layout) : null;
        _manual = manual != null;
        // Static scenery is tagged "bake" (see Bakeable): it is what TrackBaker exports for Blender and what a
        // baked scene replaces. Everything that moves, lights up or is driven by the race stays generated.
        Bakeable(root, "Suelo", () => root.AddChild(BuildGround(layout)));
        Bakeable(root, "Pista", () => root.AddChild(BuildCircuit(layout)));
        if (!_street) Bakeable(root, "Terraplenes", () => { if (BuildEmbankments(layout) is { } bank) root.AddChild(bank); });
        Bakeable(root, "Muro de boxes", () => AddPitWall(root, layout));
        AddPitMarkers(root, layout);
        var structures = new List<Structure>();
        StandModules.Clear();
        var crowd = new CrowdBuilder(layout.Def.Id);
        if (manual != null) UseManualScene(root, manual, structures, crowd);
        Bakeable(root, "Edificios de boxes", () => AddPitBuildings(root, layout, structures, crowd));
        Bakeable(root, "Gradas", () => AddGrandstands(root, layout, structures, crowd));
        if (!Paddock.Has(layout.Def)) Bakeable(root, "Paddock", () => AddPaddock(root, layout, structures));
        _paddockSites.Clear();
        // The full paddock (trucks, motorhomes, press...) is built at runtime: it knows the teams (see Paddock).
        if (Paddock.Create(layout) is { } paddock)
        {
            root.AddChild(paddock);
            foreach (var (pos, size, height) in paddock.Occupied) _paddockSites.Add(new Structure(pos, 0, size, height, false));
            structures.AddRange(_paddockSites);
        }
        Bakeable(root, "Monumentos", () => AddLandmarks(root, layout, structures));
        Bakeable(root, "Cimientos", () => root.AddChild(BuildFoundations(layout, structures.Where(o => !_paddockSites.Contains(o)).ToList())));
        AddStartGantry(root, layout);
        Bakeable(root, "Vallas publicitarias", () => AddBillboards(root, layout, structures));
        // Every circuit has floodlights: on for night races, and switched on by the weather when it clouds over or rains.
        AddFloodlights(root, layout, structures);
        // Tyre barriers made in Blender line the whole circuit (the kit's barrier blocks are the fallback).
        Bakeable(root, "Barreras", () => { if (!AddTrackWalls(root, layout, structures)) AddBarriers(root, layout); });
        // Braking boards, LED flag panels and Overtake Mode boards.
        TracksideSigns.Build(root, layout, SurfaceReach(layout), structures.Select(st => (st.Position, st.Size)).ToList());
        Bakeable(root, "Paisaje", () =>
        {
            if (_street) BuildMonaco(root, layout, structures);
            else if (IsSilverstone(layout.Def)) BuildSilverstone(root, layout, structures);
            else if (IsBarcelona(layout.Def)) BuildBarcelona(root, layout, structures);
            else if (IsBahrain(layout.Def)) BuildBahrain(root, layout, structures);
            else if (IsSpa(layout.Def)) BuildSpa(root, layout, structures);
            else if (IsAustria(layout.Def)) BuildAustria(root, layout, structures);
            else if (IsMelbourne(layout.Def)) BuildMelbourne(root, layout, structures);
            else if (IsMadring(layout.Def)) BuildMadring(root, layout, structures);
            else if (IsYasMarina(layout.Def)) BuildYasMarina(root, layout, structures);
            else if (IsAustin(layout.Def)) BuildAustin(root, layout, structures);
            else if (IsMonza(layout.Def)) BuildMonza(root, layout, structures);
            else if (IsQiddiya(layout.Def)) BuildQiddiya(root, layout, structures);
            else if (IsSuzuka(layout.Def)) BuildSuzuka(root, layout, structures);
            else AddScenery(root, layout, structures);
        });
        if (IsQiddiya(layout.Def)) AddQiddiyaLights(root, layout);
        if (IsSuzuka(layout.Def) && WheelSite(layout) is { } site) root.AddChild(new FerrisWheel(site));
        // Tall buildings the cameras must stay out of (the Wing over the pit garages, hangars, stands).
        CameraBlockers.Clear();
        foreach (var st in structures)
            if (st.Height > 2.5f) CameraBlockers.Add((st.Position, st.Size * 0.5f, st.Position.Y + st.Height));
        var posts = AddMarshals(layout, structures, crowd);
        var marshals = posts.Select(o => layout.PointAt(o.Arc, o.Side * o.Distance, raw: true)).ToList();
        var soil = useBaked && manual == null ? UseBakedScenery(root, layout, structures, marshals) : null;
        soil ??= Settle(root, root, marshals);
        // LED flag panels beside the marshal posts, behind the barriers.
        TracksideSigns.AddFlagPanels(root, layout, posts, soil.Gap);
        crowd.GroundMarshals(soil.Gap);
        crowd.Build(root);
        _manual = false;
        GD.Print($"[track] {layout.Def.Id} built in {Time.GetTicksMsec() - started} ms");
        return root;
    }

    /// <summary>True while building a circuit made by hand: the generators (everything Bakeable) don't run.</summary>
    private static bool _manual;

    private static Node3D? LoadManualScene(TrackLayout layout)
    {
        string path = BakedPath(layout.Def.Id);
        if (!ResourceLoader.Exists(path)) return null;
        var scene = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        if (scene.FindChild("EscenaManual", true, false) != null) return scene;
        scene.Free();
        return null;
    }

    /// <summary>Meshes of a hand-built circuit that are ground or road, not buildings to keep clear of.</summary>
    private static readonly string[] ManualSurfaces = { "Ground", "Pista", "Pianos", "Escapatorias", "PitLane" };

    /// <summary>Pieces laid end to end along the track (barriers, fences): not buildings to keep clear of.</summary>
    private static readonly string[] ManualLines = { "barrier", "fence", "rail" };

    /// <summary>
    /// A circuit built by hand: its scene goes in as it is (instanced again, like a baked one), and what the race
    /// places at runtime follows it. Kenney grandstands get their crowd, Kenney garages their mechanics and the pit
    /// floodlights, and every other object is a building the marshals, signs, floodlights and cameras keep clear of.
    /// </summary>
    private static void UseManualScene(Node3D root, Node3D scene, List<Structure> structures, CrowdBuilder crowd)
    {
        PitFronts.Clear();
        PitDoors.Clear();
        var garages = new List<Transform3D>();
        void Walk(Node n, Transform3D parent)
        {
            var t = n is Node3D n3 ? parent * n3.Transform : parent;
            if (n is MeshInstance3D mi && mi.Mesh != null)
            {
                string name = mi.Name;
                float size = t.Basis.Scale.X;
                if (name.StartsWith("grandStand")) crowd.AddStand(t, size);
                else if (name.StartsWith("pitsGarage")) garages.Add(t);
                if (!ManualSurfaces.Any(name.StartsWith) && !ManualLines.Any(name.StartsWith))
                {
                    var box = t * mi.Mesh.GetAabb();
                    float footprint = Mathf.Max(box.Size.X, box.Size.Z);
                    // Buildings, stands, tents, boards, cars: not the small dressing (flowers, rocks, flags).
                    if (footprint is > 1.5f and < 60f && box.Size.Y > 0.9f)
                    {
                        var fwd = t.Basis.Z with { Y = 0 };
                        structures.Add(new Structure(new Vector3(box.GetCenter().X, box.Position.Y, box.GetCenter().Z),
                            Mathf.Atan2(fwd.X, fwd.Z), footprint, box.Size.Y, false));
                    }
                }
            }
            foreach (var c in n.GetChildren()) Walk(c, t);
        }
        Walk(scene, Transform3D.Identity);
        // Garages in pit-lane order, so mechanics and pit lights go team by team as in a generated pit row.
        var center = garages.Count > 0 ? garages.Aggregate(Vector3.Zero, (a, g) => a + g.Origin) / garages.Count : Vector3.Zero;
        var along = garages.Count > 1 ? (garages[^1].Origin - garages[0].Origin).Normalized() : Vector3.Right;
        foreach (var g in garages.OrderBy(g => (g.Origin - center).Dot(along)))
        {
            float size = g.Basis.Scale.X;
            AddKitDoor(g);
            var toPits = (g.Basis.Z with { Y = 0 }).Normalized();
            PitFronts.Add((g.Origin + toPits * (size / 2), toPits, 0.7f * size));
        }
        foreach (var mi in scene.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
            for (int k = 0; mi.Mesh != null && k < mi.Mesh.GetSurfaceCount(); k++)
                if (mi.Mesh.SurfaceGetMaterial(k)?.ResourceName.StartsWith(PavementName) == true) mi.Mesh.SurfaceSetMaterial(k, Pavement());
        scene.Name = "ManualScenery";
        root.AddChild(Reinstance(scene));
    }

    /// <summary>
    /// Tags what <paramref name="add"/> puts under the root as static scenery, unless it marked itself "runtime".
    /// <paramref name="group"/> is the collection it goes in when baked for Blender.
    /// </summary>
    private static void Bakeable(Node3D root, string group, Action add)
    {
        if (_manual) return;
        int before = root.GetChildCount();
        add();
        for (int k = before; k < root.GetChildCount(); k++)
        {
            var child = root.GetChild(k);
            if (child.HasMeta("runtime")) continue;
            child.SetMeta("bake", true);
            child.SetMeta("bake_group", group);
        }
    }

    // ---------- Baked scenery ----------

    /// <summary>Where a circuit's baked scenery lives: exported by TrackBaker, retouched in Blender, loaded here.</summary>
    public static string BakedPath(string trackId) => $"res://assets/tracks/baked/{trackId}.glb";

    /// <summary>
    /// If the circuit has a baked scene, the generated static scenery is swapped for it. The generators still
    /// run first, so everything the race reads from them (camera blockers, sign and marshal places, the pit
    /// markers) stays as it was. Meshes the baked scene repeats are drawn as multimeshes again, as when generated.
    /// </summary>
    private static SoilProbe? UseBakedScenery(Node3D root, TrackLayout layout, List<Structure> structures, List<Vector3> marshals)
    {
        string path = BakedPath(layout.Def.Id);
        if (!ResourceLoader.Exists(path)) return null;
        var baked = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        // The grandstands are always the ones just built: the crowd and the lamps are placed on them, and they follow
        // the current models.
        if (root.GetNodeOrNull<Node3D>("Grandstands") is { } stands && StandModules.Count > 0)
        {
            foreach (var old in baked.FindChildren("Grandstands*", nameof(MeshInstance3D), true, false).ToList()) { old.GetParent().RemoveChild(old); old.Free(); }
            stands.RemoveMeta("bake");
        }
        foreach (var child in root.GetChildren().Where(c => c.HasMeta("bake")).ToList())
        {
            root.RemoveChild(child);
            child.Free();
        }
        baked.Name = "BakedScenery";
        // Materials glTF can't carry come back by name (Monaco's pavement is mapped in world space).
        foreach (var mi in baked.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
            for (int k = 0; mi.Mesh != null && k < mi.Mesh.GetSurfaceCount(); k++)
                if (mi.Mesh.SurfaceGetMaterial(k)?.ResourceName.StartsWith(PavementName) == true) mi.Mesh.SurfaceSetMaterial(k, Pavement());
        RefreshPitWallStands(baked);
        AddTvCrews(root, layout, baked, structures, marshals);
        WeldPitBuilding(baked, layout);
        var soil = Settle(baked, root, marshals);
        var wilds = Wilds.Build(root, layout, baked, structures.Select(o => (o.Position, o.Size)).ToList());
        root.AddChild(Reinstance(baked, layout.Def.Biome == TrackBiome.Desert, Enumerable.Range(0, layout.N).Any(layout.Aloft)));
        root.AddChild(wilds);
        return soil;
    }

    /// <summary>
    /// The pit wall's stands (with their engineers) are baked into every circuit: they show the current model
    /// (assets/props/pitwall_stand.glb, same frame) in the team colour they were baked with.
    /// </summary>
    private static void RefreshPitWallStands(Node3D baked)
    {
        const string path = PropsDir + "pitwall_stand.glb";
        if (!ResourceLoader.Exists(path)) return;
        var source = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        var model = source.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault()?.Mesh as ArrayMesh;
        source.Free();
        if (model == null) return;
        static List<string> Names(Mesh mesh) => Enumerable.Range(0, mesh.GetSurfaceCount()).Select(k => mesh.SurfaceGetMaterial(k)?.ResourceName ?? "").ToList();
        var parts = Names(model);
        int team = parts.IndexOf("TeamColor");
        var made = new Dictionary<Mesh, Mesh>();
        foreach (var mi in baked.FindChildren("PitWallStand*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
        {
            if (mi.Mesh is not { } old) continue;
            if (!made.TryGetValue(old, out var mesh))
            {
                var names = Names(old);
                if (!names.Contains("Skin")) continue;
                mesh = (Mesh)model.Duplicate();
                int painted = names.FindIndex(n => !parts.Contains(n));
                if (team >= 0 && painted >= 0) mesh.SurfaceSetMaterial(team, old.SurfaceGetMaterial(painted));
                made[old] = mesh;
            }
            mi.Mesh = mesh;
        }
    }

    /// <summary>Circuits whose pit building has been modelled again since they were baked: the current model goes in.</summary>
    private static readonly HashSet<string> NewPitBuildings = new() { "melbourne-circuit" };

    /// <summary>
    /// The pit building is a chain of straight bays along a pit lane that isn't quite straight, so the baked ones leave
    /// cracks between them (or overlap). Each bay is bent a touch until its ends meet its neighbours' half-way, all of
    /// it becomes one mesh, and a kerb of concrete covers the strip of grass at the foot of the doors.
    /// </summary>
    private static void WeldPitBuilding(Node3D baked, TrackLayout l)
    {
        if (PitBuildingFor(l.Def) is not { } spec) return;
        var files = new[] { spec.Bay, spec.EndA, spec.EndB };
        string Base(string file) => file[..^4];
        var bays = new List<(MeshInstance3D Node, Transform3D At, string File)>();
        void Walk(Node n, Transform3D parent)
        {
            var t = n is Node3D n3 ? parent * n3.Transform : parent;
            if (n is MeshInstance3D { Mesh: not null } mi && files.FirstOrDefault(f => ((string)mi.Name).StartsWith(Base(f))) is { } file) bays.Add((mi, t, file));
            foreach (var c in n.GetChildren()) Walk(c, t);
        }
        Walk(baked, Transform3D.Identity);
        if (bays.Count < 2) return;
        var ahead = bays.Select(b => b.At.Origin - bays[0].At.Origin).MaxBy(v => v.LengthSquared()).Normalized();
        bays = bays.OrderBy(b => b.At.Origin.Dot(ahead)).ToList();
        float half = spec.BayM * spec.Scale / 2;
        // Each bay's axes in the world: along the chain, and out towards the track.
        var along = bays.Select(b => b.At.Basis.X.Normalized() * (b.At.Basis.X.Dot(ahead) < 0 ? -1 : 1)).ToArray();
        var outward = bays.Select(b => b.At.Basis.Z.Normalized()).ToArray();
        // How the two ends of each bay move: by so much, and by so much more per unit out.
        var ends = new (Vector3 Move, Vector3 Turn)[bays.Count, 2];
        for (int k = 0; k + 1 < bays.Count; k++)
        {
            Vector3 a = bays[k].At.Origin + along[k] * half, b = bays[k + 1].At.Origin - along[k + 1] * half;
            if (a.DistanceTo(b) > 1.2f) continue;
            Vector3 meet = (a + b) / 2, way = (outward[k] + outward[k + 1]) / 2;
            ends[k, 1] = (meet - a, way - outward[k]);
            ends[k + 1, 0] = (meet - b, way - outward[k + 1]);
        }
        Vector3 Bend(int k, Vector3 p)
        {
            var from = p - bays[k].At.Origin;
            float t = Mathf.Clamp((from.Dot(along[k]) + half) / (2 * half), 0, 1), z = from.Dot(outward[k]);
            return p + (ends[k, 0].Move + ends[k, 0].Turn * z) * (1 - t) + (ends[k, 1].Move + ends[k, 1].Turn * z) * t;
        }
        var tools = new Dictionary<string, (SurfaceTool Tool, Material? Material)>();
        SurfaceTool Tool(string key, Material? material)
        {
            if (tools.TryGetValue(key, out var found)) return found.Tool;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            tools[key] = (st, material);
            return st;
        }
        var kerb = new StandardMaterial3D { AlbedoColor = new Color("#a9a8a1"), Roughness = 0.9f };
        for (int k = 0; k < bays.Count; k++)
        {
            var (node, at, file) = bays[k];
            var mesh = node.Mesh;
            var t = at;
            if (NewPitBuildings.Contains(l.Def.Id))
            {
                var source = GD.Load<PackedScene>(spec.Dir + file).Instantiate<Node3D>();
                if ((source as MeshInstance3D ?? source.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault())?.Mesh is { } current)
                {
                    mesh = current;
                    t = at * new Transform3D(Basis.Identity.Scaled(Vector3.One * spec.Scale / at.Basis.X.Length()), Vector3.Zero);
                }
                source.Free();
            }
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                var material = node.GetSurfaceOverrideMaterialCount() > s && mesh == node.Mesh ? node.GetActiveMaterial(s) : mesh.SurfaceGetMaterial(s);
                var st = Tool((material?.ResourceName ?? "").TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'), material);
                var arrays = mesh.SurfaceGetArrays(s);
                var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var uv = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
                var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                foreach (int i in indices.Length > 0 ? indices : Enumerable.Range(0, points.Length).ToArray())
                {
                    st.SetNormal((t.Basis * normals[i]).Normalized());
                    st.SetUV(uv.Length > i ? uv[i] : Vector2.Zero);
                    st.AddVertex(Bend(k, t * points[i]));
                }
            }
            // The kerb: from the doors to the edge of the pit lane's paint.
            float front = spec.FrontM * spec.Scale * at.Basis.Z.Length() / at.Basis.X.Length(), edge = front + Verge * PitPieceWidth(l) + 0.2f;
            Vector3 Foot(float u, float z, float y) => Bend(k, at.Origin + along[k] * u + outward[k] * z + Vector3.Up * y);
            Vector3 p0 = Foot(-half, front - 0.02f, 0.06f), p1 = Foot(half, front - 0.02f, 0.06f), p2 = Foot(half, edge, 0.05f), p3 = Foot(-half, edge, 0.05f);
            AddTri(Tool("PitKerb", kerb), p0, p1, p2);
            AddTri(Tool("PitKerb", kerb), p0, p2, p3);
        }
        var welded = new ArrayMesh();
        foreach (var (tool, material) in tools.Values)
        {
            tool.Index();
            tool.Commit(welded);
            welded.SurfaceSetMaterial(welded.GetSurfaceCount() - 1, material);
        }
        foreach (var (node, _, _) in bays) { node.GetParent().RemoveChild(node); node.Free(); }
        baked.AddChild(new MeshInstance3D { Name = "PitBuilding", Mesh = welded });
    }

    /// <summary>
    /// The kit's cameras placed in Blender give way to camera crews in the same places, looking the same way. One
    /// that would stand inside something, on the barrier or with a building in front moves along the track to the
    /// nearest free place behind the barrier.
    /// </summary>
    private static void AddTvCrews(Node3D root, TrackLayout layout, Node3D baked, List<Structure> structures, List<Vector3> marshals)
    {
        if (!TvCrews.Available) return;
        var wanted = new List<(Vector3 Ground, float Yaw)>();
        var kit = new List<MeshInstance3D>();
        var things = new List<(Transform3D Inverse, Aabb Box, Vector3 At, float Reach, bool Barrier)>();
        void Walk(Node n, Transform3D parent)
        {
            var t = n is Node3D n3 ? parent * n3.Transform : parent;
            if (n is MeshInstance3D { Mesh: not null } mi)
            {
                string name = mi.Name;
                var box = mi.Mesh.GetAabb();
                if (name.StartsWith(TvCrews.KitName))
                {
                    // The model is off its origin and its lens looks along -Z.
                    var ahead = -t.Basis.Z;
                    wanted.Add((t * new Vector3(box.GetCenter().X, box.Position.Y, box.GetCenter().Z), Mathf.Atan2(ahead.X, ahead.Z)));
                    kit.Add(mi);
                }
                else
                {
                    // Single objects; the ground, the road and the stands are meshes of the whole circuit.
                    var world = t * box;
                    if (world.Size.Y > 0.5f && Mathf.Max(world.Size.X, world.Size.Z) < 30f)
                        things.Add((t.AffineInverse(), box, world.GetCenter(), new Vector2(world.Size.X, world.Size.Z).Length() / 2, name.Contains("tyre_wall") || name.Contains("Fence")
                            // Monaco's guardrails, fences and lamps: thin, the lens sees past them.
                            || _street && Mathf.Min(box.Size.X * t.Basis.X.Length(), box.Size.Z * t.Basis.Z.Length()) < 1.2f));
                }
            }
            foreach (var c in n.GetChildren()) Walk(c, t);
        }
        Walk(baked, Transform3D.Identity);
        foreach (var mi in kit) { mi.GetParent().RemoveChild(mi); mi.Free(); }
        if (wanted.Count == 0) return;

        const float foot = 0.75f;                                              // half the platform's diagonal
        var spots = new List<(Vector3 Ground, float Yaw)>();
        int Nearest(Vector3 at)
        {
            int best = 0;
            for (int i = 1; i < layout.N; i++)
                if (Flat(layout.Center[i], at) < Flat(layout.Center[best], at)) best = i;
            return best;
        }
        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
        // Where the barrier runs on that side, at the bay nearest along the lap (NaN: none near).
        float Barrier(float arc, float side)
        {
            float best = 2.5f, at = float.NaN;
            foreach (var bay in WallBays)
            {
                float d = Mathf.Abs(Mathf.PosMod(bay.Arc - arc + layout.LapLength / 2, layout.LapLength) - layout.LapLength / 2);
                if (bay.Side == side && d < best) { best = d; at = bay.Distance; }
            }
            return at;
        }
        bool Inside(Vector3 at, float margin, bool barriers)
        {
            foreach (var o in things)
            {
                if (o.Barrier && !barriers || Flat(o.At, at) > o.Reach + margin) continue;
                var local = o.Inverse * at;
                float scale = o.Inverse.Basis.X.Length();
                if (o.Box.Grow(margin * scale).HasPoint(local)) return true;
            }
            return false;
        }
        bool Good(Vector3 at)
        {
            if (layout.Aloft(Nearest(at))) return false;                          // under a deck: nothing to film
            if (spots.Any(o => Flat(o.Ground, at) < 6f) || marshals.Any(o => Flat(o, at) < foot + 0.7f)) return false;
            int i = Nearest(at);
            float lateral = (at - layout.Center[i]).Dot(layout.Side[i]), side = lateral < 0 ? -1 : 1;
            float wall = Barrier(layout.ArcAt(i), side);
            if (Mathf.Abs(lateral) < (float.IsNaN(wall) ? RoadUnit(layout) * 0.5f + 1.2f : wall + 0.75f)) return false;
            if (WallBays.Any(b => Flat(b.Frame.Origin, at) < foot + 0.25f)) return false;
            if (structures.Any(o => Flat(o.Position, at) < o.Size * 0.55f + foot)) return false;
            var middle = at with { Y = layout.TerrainHeight(at.X, at.Z) + 0.6f };
            if (Inside(middle, foot * 0.8f, true)) return false;
            // Nothing solid between the lens and the nearest bit of track.
            var eye = middle + Vector3.Up * 0.5f;
            var road = layout.Center[i] + Vector3.Up * 0.3f;
            float length = Flat(eye, road);
            for (float d = 0.8f; d < length - layout.HalfWidth; d += 0.5f)
            {
                var p = eye.Lerp(road, d / length);
                if (layout.TerrainHeight(p.X, p.Z) > p.Y - 0.05f) return false;
                if (structures.Any(o => Flat(o.Position, p) < o.Size * 0.5f && p.Y < o.Position.Y + o.Height + 1f) || Inside(p, 0.1f, false)) return false;
            }
            return true;
        }
        foreach (var (ground, yaw) in wanted)
        {
            // Monaco: the pavement is above the terrain, so only Blender's own height is right.
            if (_street)
            {
                var eye = ground + Vector3.Up;
                var road = layout.Center[Nearest(ground)] + Vector3.Up * 0.3f;
                int steps = Mathf.CeilToInt(Flat(eye, road) / 0.4f);
                if (!Enumerable.Range(2, Math.Max(0, steps - 2)).Any(k => Inside(eye.Lerp(road, (float)k / steps), 0.05f, false))) spots.Add((ground, yaw));
                continue;
            }
            if (Good(ground)) { spots.Add((ground, yaw)); continue; }
            int from = Nearest(ground);
            float own = (ground - layout.Center[from]).Dot(layout.Side[from]) < 0 ? -1 : 1;
            bool found = false;
            foreach (float side in new[] { own, -own })
            {
                for (float along = 0; along < 34f && !found; along = along > 0 ? -along : 1.5f - along)
                {
                    float arc = Mathf.PosMod(layout.ArcAt(from) + along, layout.LapLength), wall = Barrier(arc, side);
                    if (float.IsNaN(wall)) continue;
                    for (float back = 1.1f; back < 3.6f && !found; back += 0.6f)
                    {
                        var at = layout.PointAt(arc, side * (wall + back), raw: true);
                        at.Y = layout.TerrainHeight(at.X, at.Z);
                        if (!Good(at)) continue;
                        var ahead = layout.PointAt(arc, 0, raw: true) - at;
                        spots.Add((at, Mathf.Atan2(ahead.X, ahead.Z)));
                        found = true;
                    }
                }
                if (found) break;
            }
        }
        if (spots.Count > 0) root.AddChild(new TvCrews(layout, spots));
    }

    /// <summary>
    /// A baked scene comes back from glTF as one node per object. Objects sharing a mesh (the buildings, palms,
    /// guardrail bays) are gathered into multimeshes in chunks of nearby instances, so the draw calls stay those
    /// of the generated circuit.
    /// </summary>
    private static Node3D Reinstance(Node3D baked, bool desert = false, bool aloft = false)
    {
        var meshes = new List<MeshInstance3D>();
        void Walk(Node n, Transform3D parent)
        {
            var t = n is Node3D n3 ? parent * n3.Transform : parent;
            if (n is MeshInstance3D mi && mi.Mesh != null) { mi.SetMeta("world", t); meshes.Add(mi); }
            foreach (var c in n.GetChildren()) Walk(c, t);
        }
        Walk(baked, Transform3D.Identity);
        var result = new Node3D();
        var singles = new Node3D { Name = "Static" };
        result.AddChild(singles);
        foreach (var group in meshes.GroupBy(m => m.Mesh))
        {
            var list = group.ToList();
            var plant = Greenery.For(group.Key);
            var mesh = group.Key;
            string name = list[0].Name;
            // The ground and the circuit itself: nothing is under them to be shaded (but under a deck in the air there is).
            bool floor = name.StartsWith("Ground") || name.StartsWith("Embankments") || name.StartsWith("Fields") || name.StartsWith("Circuit") && !aloft;
            // (Nor is the shadow of a neighbourhood far from the track seen: ciudad.py names those meshes.)
            bool shadeless = floor || group.Key.ResourceName.Contains("_lejos");
            if (plant == null)
            {
                Greenery.Recolour(group.Key, desert);
                foreach (var mi in list)
                    if (((string)mi.Name).StartsWith("Ground") || ((string)mi.Name).StartsWith("Embankments")) Greenery.PaintGround(mi);
            }
            if (plant == null && !name.StartsWith("Circuit") && list.All(m => m.MaterialOverride == null && Enumerable.Range(0, m.GetSurfaceOverrideMaterialCount()).All(k => m.GetSurfaceOverrideMaterial(k) == null)))
                mesh = MeshFlattener.Flatten(mesh);
            var extent = mesh.GetAabb().Size;
            if (plant == null && list.Count < 4)
            {
                foreach (var mi in list)
                {
                    mi.GetParent()?.RemoveChild(mi);
                    foreach (var c in mi.GetChildren()) mi.RemoveChild(c);
                    mi.Transform = (Transform3D)mi.GetMeta("world");
                    if (mesh != group.Key) mi.Mesh = mesh;
                    if (shadeless) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    Thin(mi, extent * mi.Transform.Basis.Scale.Abs().X, 0);
                    singles.AddChild(mi);
                }
                continue;
            }
            // Chunks of nearby instances (sorted along X then Z) so off-screen ones are culled.
            // (Plants in smaller ones: how far they are decides how they are drawn.)
            // (And what is only a handful of faces, in larger ones.)
            int size = plant != null ? 28 : extent.X * extent.Z < 1.5f && extent.Y < 1.5f ? 160 : 40; float strip = plant != null ? 30f : 60f;
            var ordered = list.OrderBy(m => Mathf.Round(((Transform3D)m.GetMeta("world")).Origin.X / strip)).ThenBy(m => ((Transform3D)m.GetMeta("world")).Origin.Z).ToList();
            for (int start = 0; start < ordered.Count; start += size)
            {
                var chunk = ordered.GetRange(start, Math.Min(size, ordered.Count - start));
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = chunk.Count };
                for (int k = 0; k < chunk.Count; k++) mm.SetInstanceTransform(k, (Transform3D)chunk[k].GetMeta("world"));
                if (plant != null)
                {
                    mm.Mesh = plant.Near;
                    var low = (MultiMesh)mm.Duplicate();
                    low.Mesh = plant.Far;
                    result.AddChild(new MultiMeshInstance3D { Multimesh = mm, CastShadow = shadeless ? GeometryInstance3D.ShadowCastingSetting.Off : chunk[0].CastShadow, MaterialOverride = plant.Material, VisibilityRangeEnd = plant.NearEnd });
                    result.AddChild(new MultiMeshInstance3D { Multimesh = low, CastShadow = shadeless ? GeometryInstance3D.ShadowCastingSetting.Off : chunk[0].CastShadow, MaterialOverride = plant.Material, VisibilityRangeBegin = plant.NearEnd, VisibilityRangeEnd = plant.End });
                    continue;
                }
                var many = new MultiMeshInstance3D { Multimesh = mm, CastShadow = shadeless ? GeometryInstance3D.ShadowCastingSetting.Off : chunk[0].CastShadow, MaterialOverride = chunk[0].MaterialOverride };
                float scale = chunk.Max(m => ((Transform3D)m.GetMeta("world")).Basis.Scale.Abs().X);
                Thin(many, extent * scale, mm.GetAabb().Size.Length() / 2);
                result.AddChild(many);
            }
        }
        baked.QueueFree();
        MeshFlattener.Forget();
        return result;

        // Small things aren't drawn once they are a few pixels, nor cast a shadow nobody would see.
        static void Thin(GeometryInstance3D g, Vector3 size, float spread)
        {
            float length = size.Length();
            if (length < 2.2f) g.VisibilityRangeEnd = Mathf.Max(60, length * 75) + spread;
            if (size.Y < 0.35f || length < 0.8f) g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
    }

    // ---------- Kit piece bending ----------

    private sealed record Surface(Vector3[] Vertices, int[] Indices, Material? Material);

    private static readonly Dictionary<string, List<Surface>> PieceCache = new();

    private static List<Surface> Piece(string file) => PieceAt(ModelLibrary.RacingKit + file);

    private static List<Surface> PieceAt(string path)
    {
        string key = _street ? path + "#street" : path;
        if (PieceCache.TryGetValue(key, out var cached)) return cached;
        var list = new List<Surface>();
        foreach (var (arrays, rawMaterial) in ModelLibrary.RawSurfaces(path))
        {
            var material = _street ? StreetMaterial(rawMaterial) : rawMaterial;
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var idxVariant = arrays[(int)Mesh.ArrayType.Index];
            int[] indices = idxVariant.VariantType == Variant.Type.Nil ? Array.Empty<int>() : idxVariant.AsInt32Array();
            if (indices.Length == 0) indices = Enumerable.Range(0, verts.Length).ToArray();
            list.Add(new Surface(verts, indices, material));
        }
        PieceCache[key] = list;
        return list;
    }

    /// <summary>The flat part of a kit piece (road surface and paint): drops anything standing up from it.</summary>
    private static List<Surface> FlatOnly(List<Surface> piece)
    {
        var list = new List<Surface>();
        foreach (var s in piece)
        {
            var keep = new List<int>();
            for (int t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                var a = s.Vertices[s.Indices[t]];
                var b = s.Vertices[s.Indices[t + 1]];
                var c = s.Vertices[s.Indices[t + 2]];
                if (Mathf.Max(a.Y, Mathf.Max(b.Y, c.Y)) > 0.025f || Mathf.Max(a.X, Mathf.Max(b.X, c.X)) > 1.001f) continue;
                keep.Add(s.Indices[t]); keep.Add(s.Indices[t + 1]); keep.Add(s.Indices[t + 2]);
            }
            list.Add(s with { Indices = keep.ToArray() });
        }
        return list;
    }

    /// <summary>Collects bent kit geometry, one surface per kit material, into a single mesh.</summary>
    private sealed class MeshBatch
    {
        private readonly Dictionary<string, (SurfaceTool Tool, Material? Material)> _byMaterial = new();

        public void Add(List<Surface> piece, Func<Vector3, Vector3> map)
        {
            foreach (var surface in piece)
            {
                string key = surface.Material?.ResourceName ?? "default";
                if (!_byMaterial.TryGetValue(key, out var entry))
                {
                    var tool = new SurfaceTool();
                    tool.Begin(Mesh.PrimitiveType.Triangles);
                    entry = (tool, surface.Material);
                    _byMaterial[key] = entry;
                }

                var v = surface.Vertices;
                var idx = surface.Indices;
                // Does this mapping mirror the piece? (Then the winding must flip to stay front-facing.)
                bool mirrored = false;
                for (int t = 0; t + 2 < idx.Length; t += 3)
                {
                    var a = v[idx[t]];
                    var b = v[idx[t + 1]];
                    var c = v[idx[t + 2]];
                    float before = (b - a).Cross(c - a).Y;
                    if (Mathf.Abs(before) < 1e-5f) continue;
                    float after = (map(b) - map(a)).Cross(map(c) - map(a)).Y;
                    if (Mathf.Abs(after) < 1e-7f) continue;
                    mirrored = Mathf.Sign(before) != Mathf.Sign(after);
                    break;
                }

                for (int t = 0; t + 2 < idx.Length; t += 3)
                {
                    var pa = map(v[idx[t]]);
                    var pb = map(v[idx[t + 1]]);
                    var pc = map(v[idx[t + 2]]);
                    if (mirrored) (pb, pc) = (pc, pb);
                    var normal = (pc - pa).Cross(pb - pa);
                    normal = normal.LengthSquared() > 1e-12f ? normal.Normalized() : Vector3.Up;
                    // Kit tops are flat: snap near-horizontal faces to straight up so slivers squeezed into
                    // tight hairpins don't pick up noisy shading.
                    if (normal.Y > 0.6f) normal = Vector3.Up;
                    entry.Tool.SetNormal(normal);
                    entry.Tool.AddVertex(pa);
                    entry.Tool.AddVertex(pb);
                    entry.Tool.AddVertex(pc);
                }
            }
        }

        public MeshInstance3D Commit(string name)
        {
            var mesh = new ArrayMesh();
            foreach (var (tool, material) in _byMaterial.Values)
            {
                tool.SetMaterial(material);
                tool.Commit(mesh);
            }
            return new MeshInstance3D { Name = name, Mesh = mesh };
        }
    }

    /// <summary>Maps a straight kit piece (X across 0..1, Z along -length..0) onto the circuit by arc length.</summary>
    private static Func<Vector3, Vector3> StraightByArc(TrackLayout l, float s0, float unit, float xOffset = 0, float lift = 0) =>
        v => l.PointAt(s0 + -v.Z * unit, (v.X - xOffset - 0.5f) * unit) + Vector3.Up * (v.Y * Thickness + lift);

    /// <summary>
    /// Maps a 90° kit corner piece onto a real bend between arc lengths <paramref name="s0"/> and <paramref name="s1"/>:
    /// the piece's angle becomes distance along the bend, its radius becomes the sideways offset.
    /// </summary>
    private static Func<Vector3, Vector3> CornerByArc(TrackLayout l, float s0, float s1, float outsideSign, Vector2 center, float midRadius, float unit, float lift = 0) =>
        v =>
        {
            float dx = v.X - center.X, dz = v.Z - center.Y;
            float r = Mathf.Sqrt(dx * dx + dz * dz);
            float angle = Mathf.RadToDeg(Mathf.Atan2(-dz, dx));
            if (angle < 0) angle += 360f;
            float f = (angle - 90f) / 90f;
            return l.PointAt(Mathf.Lerp(s0, s1, f), outsideSign * (r - midRadius) * unit) + Vector3.Up * (v.Y * Thickness + lift);
        };

    // ---------- Kerbs ----------

    private static void AddKitKerbs(MeshBatch batch, TrackLayout l, float unit)
    {
        var outer = Piece("roadCornerLargeBorder.glb");
        var inner = Piece("roadCornerLargeBorderInner.glb");
        float pieceArc = Mathf.Pi / 2 * 2.1f * unit;
        foreach (var (from, to, sign) in MergedBends(l, KerbRadius))
        {
            float s0 = l.ArcAt(from), s1 = l.ArcAt(to);
            if (s1 < s0) s1 += l.LapLength;
            int pieces = Mathf.Max(1, Mathf.RoundToInt((s1 - s0) / pieceArc));
            float step = (s1 - s0) / pieces;
            for (int p = 0; p < pieces; p++)
            {
                float a = s0 + p * step, b = a + step;
                batch.Add(outer, CornerByArc(l, a, b, -sign, new Vector2(2, 0), 1.5f + Verge, unit, lift: 0.02f));
                batch.Add(inner, CornerByArc(l, a, b, -sign, new Vector2(2, 0), 1.5f - Verge, unit, lift: 0.02f));
            }
        }
    }

    /// <summary>F1 kerb segment (one red + one white stripe), made by tools/blender/make_kerb.py.</summary>
    private const string F1Kerb = PropsDir + "kerb_f1.glb";
    /// <summary>Monaco's flat painted kerbs (tools/blender/make_monaco.py), same strip layout as the F1 one.</summary>
    private const string MonacoKerb = MonacoDir + "kerb_monaco.glb";
    /// <summary>Kerb width and stripe-pair length in game units (the GLB is 0.9 wide and 1 long).</summary>
    private const float F1KerbWidth = 0.8f, F1KerbSegment = 1.0f, F1KerbModelWidth = 0.9f;
    /// <summary>Top of the road's white edge line: the kerb starts flush with it.</summary>
    private const float KerbBase = 0.10f;

    /// <summary>
    /// Short red/white stripes on the inside and outside of each bend, starting at the white edge line.
    /// They taper in width and height at both ends of a run so they blend into the verge.
    /// <para>Each kerb follows its own path, not an offset of the centre line. On the inside of a hairpin the
    /// road's edge comes to a point (the offset of the centre line folds there and is clamped), so the edge is
    /// traced, its backward steps dropped and the result smoothed into a curve that rounds the apex. The
    /// stripes are spaced along that curve, and the kerb's width is held below the curve's own radius, so it
    /// bends round however tight the corner is instead of being cut short. It only stops where there is no room
    /// (another stretch of road right behind) or where the pit lane runs alongside.</para>
    /// </summary>
    private static void AddF1Kerbs(MeshBatch batch, TrackLayout l, float unit)
    {
        bool monaco = _street && ResourceLoader.Exists(MonacoKerb);
        var piece = PieceAt(monaco ? MonacoKerb : F1Kerb);
        float edge = (0.5f - Verge) * unit;
        const float taper = 2.8f, fine = 0.12f, minWidth = 0.02f;
        float lap = l.LapLength;
        foreach (var (from, to, sign) in MergedBends(l, KerbRadius))
        {
            float s0 = l.ArcAt(from), s1 = l.ArcAt(to);
            if (s1 < s0) s1 += lap;
            foreach (float side in new[] { -sign, sign })
            {
                if (KerbPath(l, s0, s1, side, edge, fine) is not { } path) continue;
                var (pts, norms, room, arc) = path;
                int m = pts.Length - 1;
                float length = arc[m];
                if (length < F1KerbSegment * 0.5f) continue;
                (Vector3 P, Vector3 N, float W) At(float d)
                {
                    int k = Array.BinarySearch(arc, d);
                    if (k < 0) k = ~k;
                    k = Mathf.Clamp(k, 1, m);
                    float span = arc[k] - arc[k - 1];
                    float t = span > 1e-6f ? Mathf.Clamp((d - arc[k - 1]) / span, 0, 1) : 0;
                    return (pts[k - 1].Lerp(pts[k], t), norms[k - 1].Lerp(norms[k], t).Normalized(), Mathf.Lerp(room[k - 1], room[k], t));
                }
                {
                    int pieces = Mathf.Max(1, Mathf.RoundToInt(length / F1KerbSegment));
                    float step = length / pieces;
                    for (int p = 0; p < pieces; p++)
                    {
                        float a = p * step;
                        if (Mathf.Min(At(a).W, Mathf.Min(At(a + step * 0.5f).W, At(a + step).W)) < minWidth) continue;   // no room: no kerb
                        batch.Add(piece, v =>
                        {
                            float d = a + v.Z * step;
                            var (at, n, w) = At(d);
                            float t = Mathf.SmoothStep(0, 1, Mathf.Clamp(Mathf.Min(d, length - d) / taper + 0.12f, 0, 1));
                            float across = v.X / F1KerbModelWidth * w * t;
                            float y = v.Y > KerbBase ? KerbBase + (v.Y - KerbBase) * t * Mathf.Clamp(w / F1KerbWidth, 0.5f, 1f) : v.Y;
                            return at + n * across + Vector3.Up * y;
                        });
                    }
                }
            }
        }
    }

    /// <summary>
    /// The path of one kerb along a bend: the road's edge (where the kerb starts) traced every
    /// <paramref name="fine"/> of centre line, without the steps where it runs backwards (the inside of a bend
    /// tighter than the road is wide), smoothed and resampled by its own length. For each point: the direction
    /// away from the road, and the kerb width that fits (the room before another stretch of road, the curve's
    /// own radius on the inside so the outer edge never folds, none beside the pit lane). Null if nothing is left.
    /// </summary>
    private static (Vector3[] P, Vector3[] N, float[] W, float[] Arc)? KerbPath(TrackLayout l, float s0, float s1, float side, float edge, float fine)
    {
        float lap = l.LapLength;
        float Wrap(float s) => ((s % lap) + lap) % lap;
        int steps = Mathf.Max(2, Mathf.CeilToInt((s1 - s0) / fine));
        // The road's own edge, rounded where the bend is tighter than the road is wide (see TrackLayout.OffsetLine).
        var pts = new Vector3[steps + 1];
        var ss = new float[steps + 1];
        for (int k = 0; k <= steps; k++)
        {
            ss[k] = s0 + (s1 - s0) * k / steps;
            pts[k] = l.PointAt(Wrap(ss[k]), side * edge);
        }
        for (int pass = 0; pass < 6; pass++)
        {
            var next = (Vector3[])pts.Clone();
            for (int k = 1; k < pts.Length - 1; k++) next[k] = pts[k - 1] * 0.25f + pts[k] * 0.5f + pts[k + 1] * 0.25f;
            pts = next;
        }
        // Resample by the path's own length.
        var arc0 = new float[pts.Length];
        for (int k = 1; k < pts.Length; k++) arc0[k] = arc0[k - 1] + (pts[k] - pts[k - 1]).FlatY().Length();
        float length = arc0[^1];
        if (length < 0.2f) return null;
        int count = Mathf.Max(3, Mathf.CeilToInt(length / 0.08f));
        var P = new Vector3[count + 1];
        var S = new float[count + 1];
        var A = new float[count + 1];
        for (int q = 0, k = 1; q <= count; q++)
        {
            float d = length * q / count;
            while (k < pts.Length - 1 && arc0[k] < d) k++;
            float span = arc0[k] - arc0[k - 1];
            float t = span > 1e-6f ? Mathf.Clamp((d - arc0[k - 1]) / span, 0, 1) : 0;
            P[q] = pts[k - 1].Lerp(pts[k], t);
            S[q] = Mathf.Lerp(ss[k - 1], ss[k], t);
            A[q] = d;
        }
        // Away from the road, the width that fits.
        var N = new Vector3[count + 1];
        var W = new float[count + 1];
        for (int q = 0; q <= count; q++)
        {
            var tan = (P[Math.Min(q + 1, count)] - P[Math.Max(q - 1, 0)]).FlatY().Normalized();
            // The lateral direction of the path itself (as Side is of the centre line), on the kerb's side:
            // consistent all along, even round the corner where the centre line is far away.
            N[q] = new Vector3(-tan.Z, 0, tan.X) * side;
            var (i, _) = l.AtArc(Wrap(S[q]));
            // Room before another stretch of the circuit (the fold on the inside is handled by the path itself).
            float room = Mathf.Min(l.ClearanceAt(i), l.ClearanceAt(i + 1)) - edge - 0.05f;
            float w = Mathf.Clamp(room, 0, F1KerbWidth);
            if (side == l.PitSign)
            {
                double pr = (double)i / l.N;
                if (l.PitBlend(pr) > 0.001f || l.PitBlend(pr + 0.008) > 0.001f || l.PitBlend(pr - 0.008) > 0.001f) w = 0;
            }
            W[q] = w;
        }
        // On the inside of the curve (it bends towards N) the outer edge must not fold: width below its radius.
        int span2 = 3;
        for (int q = 0; q <= count; q++)
        {
            int a = Math.Max(0, q - span2), b = Math.Min(count, q + span2);
            if (b - a < 2) continue;
            var ta = (P[a + 1] - P[a]).FlatY().Normalized();
            var tb = (P[b] - P[b - 1]).FlatY().Normalized();
            float turn = Mathf.Atan2(ta.Cross(tb).Y, ta.Dot(tb));
            float dist = A[b] - A[a];
            if (dist < 1e-4f) continue;
            float kappa = turn / dist;
            // Turning towards N (the side the kerb grows on)?
            var bend = (tb - ta);
            if (bend.Dot(N[q]) > 0 && Mathf.Abs(kappa) > 1e-4f)
                W[q] = Mathf.Min(W[q], 0.62f / Mathf.Abs(kappa));
        }
        // Narrowing gradually to wherever it has to stop.
        for (int q = 1; q <= count; q++) W[q] = Mathf.Min(W[q], W[q - 1] + 0.45f * (A[q] - A[q - 1]));
        for (int q = count - 1; q >= 0; q--) W[q] = Mathf.Min(W[q], W[q + 1] + 0.45f * (A[q + 1] - A[q]));
        return (P, N, W, A);
    }

    // ---------- The circuit ----------

    private static MeshInstance3D BuildCircuit(TrackLayout l)
    {
        var batch = new MeshBatch();
        float unit = RoadUnit(l);
        int n = l.N;
        float lap = l.LapLength;

        // Start/finish piece (with its gantry) straddling the line. The grid behind it is painted onto the
        // ordinary asphalt (GridMarkings), slot by slot where the cars actually line up, so it follows the
        // road where the grid reaches back into the last corner (the kit's straight grid pieces could not).
        float startFrom = -unit;
        float gridFrom = startFrom;
        // With the F1 gantry, only the road of the kit's start piece (its arch is replaced).
        var start = StartLightsGantry.FullGantry ? FlatOnly(Piece("roadStart.glb")) : Piece("roadStart.glb");
        // If the pit lane is coming in or out there, the road is laid like the rest and only the line is painted:
        // the kit's piece brings its own verge, which would lie across the pit lane.
        var (pitBoxFrom, pitBoxTo) = PitBoxArcs(l);
        bool[] taper = PitTapers(l, pitBoxFrom, pitBoxTo);
        bool plainStart = StartLightsGantry.FullGantry && Enumerable.Range(0, n).Any(i => taper[i] && Mathf.Min(l.ArcAt(i), lap - l.ArcAt(i)) < 1.1f * unit);
        if (!plainStart) batch.Add(start, StraightByArc(l, startFrom, unit, xOffset: 0.13f));
        else if (Piece("roadStraight.glb").FirstOrDefault(r => r.Material?.ResourceName == "grey")?.Material is { } paint)
        {
            float half = l.HalfWidth, y = 0.012f * Thickness;
            var a = l.PointAt(0.05f * unit, -half, raw: true) + Vector3.Up * y;
            var b = l.PointAt(0.05f * unit, half, raw: true) + Vector3.Up * y;
            var c = l.PointAt(0.10f * unit, half, raw: true) + Vector3.Up * y;
            var d = l.PointAt(0.10f * unit, -half, raw: true) + Vector3.Up * y;
            var quad = (c - a).Cross(b - a).Y > 0 ? new[] { a, b, c, a, c, d } : new[] { a, c, b, a, d, c };
            batch.Add(new List<Surface> { new(quad, new[] { 0, 1, 2, 3, 4, 5 }, paint) }, v => v);
        }
        if (GridMarkings(l, Piece("roadStraight.glb")) is { } marks) batch.Add(marks, v => v);

        bool CoveredByStart(int i)
        {
            if (plainStart) return false;
            float s = l.ArcAt(i);
            float rel = s > lap / 2 ? s - lap : s;
            // Measured from this sample (not re-wrapped), so the segment at half a lap isn't mistaken for one at the line.
            float relNext = rel + l.SegmentLength(i);
            return rel >= gridFrom - 0.01f && relNext <= startFrom + 2 * unit + 0.01f;
        }

        // Where the pit lane peels away from the track (see PitTapers) the verge on its side becomes the wedge
        // of grass between the two, up to the pit lane's own line: it used to run right across the pit lane.
        float VergeOnPitSide(int i, float lateral)
        {
            float line = (0.5f - Verge) * unit;
            if (!taper[i] || lateral * l.PitSign < line + 0.01f) return lateral;
            return l.PitSign * Mathf.Max(line, Mathf.Abs(l.PitLateral((double)i / n)) - PitLineOuter(l));
        }

        // Asphalt: one roadStraight per centre-line segment.
        var road = Piece("roadStraight.glb");
        // Up on a deck there is no verge: the kit's strip of grass or sand is concrete.
        var onDeck = Enumerable.Range(0, n).Any(l.Aloft) ? road.Select(r => IsVerge(r) ? r with { Material = DeckMaterial() } : r).ToList() : road;
        for (int i = 0; i < n; i++)
        {
            if (CoveredByStart(i)) continue;
            int j = (i + 1) % n;
            // In corners the road is laid in shorter pieces, so its edges are curves and not a chain of straights.
            int pieces = Mathf.Max(Mathf.Abs(l.CurvatureAt(i)), Mathf.Abs(l.CurvatureAt(j))) > 1f / 45f ? TrackLayout.Sub : 1;
            for (int piece = 0; piece < pieces; piece++)
            {
                float from = i * TrackLayout.Sub + (float)piece * TrackLayout.Sub / pieces, span = (float)TrackLayout.Sub / pieces;
                Vector3 At(float station, float lateral)
                {
                    float t = (station - i * TrackLayout.Sub) / TrackLayout.Sub;
                    float moved = Mathf.Lerp(VergeOnPitSide(i, lateral), VergeOnPitSide(j, lateral), t);
                    return moved == lateral ? l.EdgeAt(station, lateral) : l.PointAt(l.ArcAt(i) + l.SegmentLength(i) * t, moved, raw: true);
                }
                batch.Add(l.Aloft(i) ? onDeck : road, v =>
                {
                    float lateral = (v.X - 0.5f) * unit;
                    float t = Mathf.Clamp(-v.Z, 0f, 1f);
                    return At(from, lateral).Lerp(At(from + span, lateral), t) + Vector3.Up * (v.Y * Thickness);
                });
            }
        }

        // Kerbs on both sides of every real bend: F1-style kerbs made in Blender (kit corner borders as fallback).
        if (ResourceLoader.Exists(F1Kerb)) AddF1Kerbs(batch, l, unit);
        else AddKitKerbs(batch, l, unit);
        float pieceArc = Mathf.Pi / 2 * 2.1f * unit;

        // Run-off sand behind the kerbs at the gravel-trap corners.
        var sand = Piece("roadCornerLargeSand.glb");
        foreach (var zone in l.Def.EscapeZones)
        {
            float outside = l.EscapeSign(zone);
            // Only where the bend keeps turning the same way: in an S the sand would otherwise land on the inside.
            int apex = l.IndexOf(zone.ApexProgress);
            int lo = apex, hi = apex;
            int limit = (int)(RaceMath.ForwardProgressDistance(zone.EntryProgress, zone.ExitProgress) * n / 2) + 4;
            while (apex - lo < limit && Mathf.Sign(l.CurvatureAt(lo - 1)) == -outside) lo--;
            while (hi - apex < limit && Mathf.Sign(l.CurvatureAt(hi + 1)) == -outside) hi++;
            if (hi - lo < 3) continue;
            float s0 = l.ArcAt(lo), s1 = l.ArcAt(hi);
            if (s1 < s0) s1 += lap;
            int pieces = Mathf.Max(1, Mathf.RoundToInt((s1 - s0) / pieceArc * 3));      // short, to follow the crests
            float step = (s1 - s0) / pieces;
            // Its far edge comes in towards the road at both ends instead of being cut square.
            float inside = (0.5f - Verge) * unit, ease = Mathf.Min(5f, (s1 - s0) * 0.35f);
            for (int p = 0; p < pieces; p++)
            {
                float a = s0 + p * step, b = a + step;
                batch.Add(sand, v =>
                {
                    float dx = v.X - 2, r = Mathf.Sqrt(dx * dx + v.Z * v.Z);
                    float angle = Mathf.RadToDeg(Mathf.Atan2(-v.Z, dx));
                    if (angle < 0) angle += 360f;
                    float s = Mathf.Lerp(a, b, (angle - 90f) / 90f), off = (r - 1.5f - Verge) * unit;
                    float t = Mathf.SmoothStep(0, 1, Mathf.Clamp(Mathf.Min(s - s0, s1 - s) / ease, 0, 1));
                    if (off > inside) off = Mathf.Lerp(inside + (off - inside) * 0.12f, off, t);
                    return l.PointAt(s, outside * off) + Vector3.Up * (v.Y * Thickness - 0.04f);
                });
            }
        }

        // Pit lane: kit pit pieces along the (tapered) pit path, garage boxes on the pit straight.
        var pitStraight = Piece("roadPitStraight.glb");
        var pitGarage = Piece("roadPitGarage.glb");
        float pitUnit = PitPieceWidth(l);
        var pit = l.Def.PitLane;
        float pitFrom = l.ArcAt(l.IndexOf(pit.EntryProgress));
        float pitTo = l.ArcAt(l.IndexOf(pit.ExitProgress));
        if (pitTo < pitFrom) pitTo += lap;
        if (!_street) AddPitTapers(batch, l, Piece("roadStraight.glb"), taper, pitBoxFrom, pitBoxTo);
        var ribbon = PitRibbon(Piece("roadStraight.glb"));
        for (float s = pitFrom; s < pitTo; s += pitUnit)
        {
            float sStart = s;
            bool boxes = l.PitBlend(l.ProgressAtArc(s)) > 0.99f && l.PitBlend(l.ProgressAtArc(s + pitUnit)) > 0.99f;
            if (!boxes && !_street) continue;                                  // AddPitTapers
            if (!boxes && ribbon != null)
            {
                // Entry / exit taper: a smooth asphalt ribbon with white edge lines, laid just under the
                // circuit's road surface. Where it overlaps the track the track hides it, so the pit lane
                // peels away cleanly from the edge line instead of showing the kit pieces' grass and seams.
                batch.Add(ribbon, v =>
                {
                    float along = sStart + -v.Z * pitUnit;
                    float lateral = l.PitLateral(l.ProgressAtArc(along)) + l.PitSign * (0.5f - v.X) * pitUnit;
                    return l.PointAt(along, lateral, raw: true) + Vector3.Up * v.Y;
                });
                continue;
            }
            batch.Add(boxes ? pitGarage : pitStraight, v =>
            {
                float along = sStart + -v.Z * pitUnit;
                // Grass side of the piece faces away from the circuit.
                float lateral = l.PitLateral(l.ProgressAtArc(along)) + l.PitSign * (0.5f - v.X) * pitUnit;
                // Where the pit lane merges, the part that lies on the circuit's asphalt (lines included)
                // drops under it, so only the pit lane beyond the track edge shows.
                float sink = Mathf.Abs(lateral) < l.HalfWidth + 0.2f ? 0.2f : 0.03f;
                return l.PointAt(along, lateral, raw: true) + Vector3.Up * (v.Y * Thickness - sink);
            });
        }

        var circuit = batch.Commit("Circuit");
        circuit.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off; // flat: it only receives shadows
        MakeGlowable(circuit);
        return circuit;
    }

    /// <summary>
    /// The circuit's own materials (asphalt, lines, kerbs, grid, pit lane), each able to glow in its own colour:
    /// at night the track shines under the floodlights (see <see cref="SetTrackGlow"/>).
    /// </summary>
    private static readonly List<(BaseMaterial3D Material, float Weight)> _glowMaterials = new();

    private static void MakeGlowable(MeshInstance3D circuit)
    {
        _glowMaterials.Clear();
        if (circuit.Mesh is not ArrayMesh mesh) return;
        for (int k = 0; k < mesh.GetSurfaceCount(); k++)
        {
            if (mesh.SurfaceGetMaterial(k) is not BaseMaterial3D m) continue;
            var copy = (BaseMaterial3D)m.Duplicate();
            copy.EmissionEnabled = true;
            copy.Emission = copy.AlbedoColor;
            if (copy.AlbedoTexture != null)
            {
                copy.EmissionTexture = copy.AlbedoTexture;
                copy.EmissionOperator = BaseMaterial3D.EmissionOperatorEnum.Multiply;
            }
            copy.EmissionEnergyMultiplier = 0;
            mesh.SurfaceSetMaterial(k, copy);
            // The asphalt, lines and kerbs shine; the grass verges beside them stay dark.
            var c = copy.AlbedoColor;
            bool grass = c.G > c.R * 1.08f && c.G > c.B * 1.04f;
            _glowMaterials.Add((copy, grass ? 0.1f : 1f));
        }
    }

    /// <summary>How much the track shines on its own (0 by day, up to 1 at night).</summary>
    public static void SetTrackGlow(float glow)
    {
        foreach (var (m, weight) in _glowMaterials) m.EmissionEnergyMultiplier = 0.16f * weight * glow;
    }

    /// <summary>
    /// The starting grid painted on the road: for every slot (staggered left / right, one every
    /// <see cref="RaceEngine.GridSlotTrackUnits"/> behind the line, where RaceGrid and TrafficModel put the
    /// cars) a white box open at the back, its front bar just ahead of the car's nose. Laid along the road's own centre line, so on a bend the
    /// boxes follow it. In world coordinates; uses the kit road's line material.
    /// </summary>
    private static List<Surface>? GridMarkings(TrackLayout l, List<Surface> road)
    {
        var paint = road.FirstOrDefault(r => r.Material?.ResourceName == "grey")?.Material;
        if (paint == null) return null;
        // Just above the kit road's own painted lines (its pieces are scaled up by Thickness).
        float top = road.Where(r => r.Material?.ResourceName is "road" or "grey").SelectMany(r => r.Vertices).Max(v => v.Y) * Thickness;
        var def = l.Def;
        double laneUnits = Math.Min(Math.Max(def.TrackWidth * 0.3, Simulation.TrafficModel.CarWidth + 1), def.TrackWidth / 2 + 1);
        float lane = (float)laneUnits * TrackLayout.Scale;
        float slotArc = (float)(TrackLibrary.GridSlotUnits(def.Id) / def.Length) * l.LapLength;
        const float width = 1.25f, length = 1.9f, bar = 0.09f;
        float lift = top + 0.01f;
        var verts = new List<Vector3>();
        var idx = new List<int>();
        // A strip along the road from arc a to arc b at lateral x0..x1, in steps so it bends with the road.
        void Strip(float a, float b, float x0, float x1)
        {
            int steps = Math.Max(1, (int)Mathf.Ceil(Mathf.Abs(b - a) / 0.4f));
            int first = verts.Count;
            for (int k = 0; k <= steps; k++)
            {
                float s = Mathf.Lerp(a, b, (float)k / steps);
                verts.Add(l.PointAt(s, x0) + Vector3.Up * lift);
                verts.Add(l.PointAt(s, x1) + Vector3.Up * lift);
                if (k == 0) continue;
                int q = first + 2 * (k - 1);
                // Both windings: MeshBatch keeps whichever faces up.
                idx.AddRange(new[] { q, q + 1, q + 3, q, q + 3, q + 2, q, q + 3, q + 1, q, q + 2, q + 3 });
            }
        }
        int slots = Teams.All.Count * 2;
        for (int k = 0; k < slots; k++)
        {
            float s = -k * slotArc;
            float x = (k % 2 == 0 ? 1 : -1) * lane;
            float front = s + length * 0.5f;
            Strip(front - bar, front, x - width / 2, x + width / 2);                   // front bar
            Strip(front - length, front - bar, x - width / 2, x - width / 2 + bar);    // sides, open at the back
            Strip(front - length, front - bar, x + width / 2 - bar, x + width / 2);
        }
        return new List<Surface> { new(verts.ToArray(), idx.ToArray(), paint) };
    }

    /// <summary>
    /// One pit-lane length of flat ribbon in kit-piece space (x across 0..1, z along 0..-1): asphalt across
    /// the lane (the kit's road width, <see cref="RoadFrom"/>..<see cref="RoadTo"/>) and a white line on each
    /// edge, in four steps along so it bends smoothly. Heights are absolute: just below the circuit's road
    /// (0) so the track covers it where they overlap, above the track's grass margins (-0.05).
    /// Uses the kit road's own materials; null if they can't be found.
    /// </summary>
    private static List<Surface>? PitRibbon(List<Surface> road)
    {
        var asphalt = road.FirstOrDefault(r => r.Material?.ResourceName == "road")?.Material;
        var lines = road.FirstOrDefault(r => r.Material?.ResourceName == "grey")?.Material;
        if (asphalt == null || lines == null) return null;
        const int steps = 4;
        const float line = 0.025f, asphaltY = -0.012f, lineY = -0.006f;
        Surface Strip(float x0, float x1, float y, Material m)
        {
            var verts = new List<Vector3>();
            var idx = new List<int>();
            for (int k = 0; k <= steps; k++)
            {
                float z = -(float)k / steps;
                verts.Add(new Vector3(x0, y, z));
                verts.Add(new Vector3(x1, y, z));
                if (k == 0) continue;
                int a = verts.Count - 4;
                // Both windings: MeshBatch keeps whichever faces up after the bend mapping (the other is culled).
                idx.AddRange(new[] { a, a + 1, a + 3, a, a + 3, a + 2, a, a + 3, a + 1, a, a + 2, a + 3 });
            }
            return new Surface(verts.ToArray(), idx.ToArray(), m);
        }
        return new List<Surface>
        {
            Strip(RoadFrom, RoadTo, asphaltY, asphalt),
            Strip(RoadFrom, RoadFrom + line, lineY, lines),
            Strip(RoadTo - line, RoadTo, lineY, lines),
        };
    }

    /// <summary>Arc length where the kit pieces of the garage straight start and end (the end may be past the lap's).</summary>
    private static (float From, float To) PitBoxArcs(TrackLayout l)
    {
        var pit = l.Def.PitLane;
        float unit = PitPieceWidth(l), from = float.NaN, to = float.NaN;
        float s0 = l.ArcAt(l.IndexOf(pit.EntryProgress)), s1 = l.ArcAt(l.IndexOf(pit.ExitProgress));
        if (s1 < s0) s1 += l.LapLength;
        for (float s = s0; s < s1; s += unit)
        {
            if (l.PitBlend(l.ProgressAtArc(s)) <= 0.99f || l.PitBlend(l.ProgressAtArc(s + unit)) <= 0.99f) continue;
            if (float.IsNaN(from)) from = s;
            to = s + unit;
        }
        return float.IsNaN(from) ? (s1, s1) : (from, to);
    }

    /// <summary>Which samples are on the pit lane's way in or out: off the track's line but not yet at the garages.</summary>
    private static bool[] PitTapers(TrackLayout l, float boxFrom, float boxTo)
    {
        var taper = new bool[l.N];
        if (_street) return taper;
        for (int i = 0; i < l.N; i++)
        {
            float s = l.ArcAt(i);
            bool boxes = s > boxFrom && s < boxTo || s + l.LapLength > boxFrom && s + l.LapLength < boxTo;
            taper[i] = !boxes && l.PitBlend((double)i / l.N) > 0.0005f;
        }
        return taper;
    }

    /// <summary>From the middle of the pit lane to the outside of its white lines (as wide as the track's).</summary>
    private static float PitLineOuter(TrackLayout l) => (0.5f - Verge) * PitPieceWidth(l);

    /// <summary>
    /// The pit lane's way in and out: asphalt with a white line on each side, level with the road and as wide as
    /// at the garages all along. The track's own line runs on unbroken; where the two meet the pit lane is cut off
    /// at it, and the asphalt between them is continuous. The grass beside it starts at its line.
    /// </summary>
    private static void AddPitTapers(MeshBatch batch, TrackLayout l, List<Surface> road, bool[] taper, float boxFrom, float boxTo)
    {
        Material? Mat(string name) => road.FirstOrDefault(r => r.Material?.ResourceName?.StartsWith(name) == true)?.Material;
        if (Mat("road") is not { } asphalt || Mat("grey") is not { } white || Mat("grass") is not { } grass) return;
        float trackLine = (0.5f - Verge) * RoadUnit(l), verge = 0.5f * RoadUnit(l);
        float lane = TrackLayout.PitLaneWidth * 0.5f, line = PitLineOuter(l), edge = 0.5f * PitPieceWidth(l);
        const float low = 0.01f * Thickness, high = 0.02f * Thickness;
        var verts = new Dictionary<Material, List<Vector3>> { [asphalt] = new(), [white] = new(), [grass] = new() };

        // Across the lane at an arc length: from the track's side outwards, and what lies between each point and the next.
        var between = new[] { white, white, white, asphalt, white, white, white, grass };
        Vector3[] Across(float s)
        {
            float mid = Mathf.Abs(l.PitLateral(l.ProgressAtArc(Mathf.PosMod(s, l.LapLength))));
            var points = new (float Lateral, float Y)[]
            {
                (mid - line, 0), (mid - line, high), (mid - lane, high), (mid - lane, low),
                (mid + lane, low), (mid + lane, high), (mid + line, high), (mid + line, 0), (Mathf.Max(mid + edge, verge), 0),
            };
            return points.Select(q => l.PointAt(Mathf.PosMod(s, l.LapLength), l.PitSign * Mathf.Max(trackLine, q.Lateral), raw: true) + Vector3.Up * q.Y).ToArray();
        }
        void Tri(List<Vector3> to, Vector3 a, Vector3 b, Vector3 c)
        {
            var up = (c - a).Cross(b - a);                                          // MeshBatch's way round
            if (up.LengthSquared() < 1e-10f) return;
            if (up.Y < 0) (b, c) = (c, b);
            to.Add(a); to.Add(b); to.Add(c);
            if (Mathf.Abs(up.Normalized().Y) < 0.5f) { to.Add(a); to.Add(c); to.Add(b); }  // the lines' sides
        }
        void Piece(float from, float to)
        {
            var a = Across(from);
            var b = Across(to);
            for (int k = 0; k < between.Length; k++)
            {
                Tri(verts[between[k]], a[k], a[k + 1], b[k + 1]);
                Tri(verts[between[k]], a[k], b[k + 1], b[k]);
            }
        }
        // Sample by sample, like the road, so the two share their edge; up to the first and last garage piece.
        for (int i = 0; i < l.N; i++)
        {
            int j = (i + 1) % l.N;
            float s = l.ArcAt(i), e = s + l.SegmentLength(i);
            if (!taper[i] && !taper[j]) continue;
            foreach (float box in new[] { boxFrom, boxTo, boxFrom - l.LapLength, boxTo - l.LapLength })
            {
                if (box <= s || box >= e) continue;
                // Lapping a little over the kit piece, which lies slightly lower: end to end the ground showed between.
                if (taper[i]) e = box + 0.12f; else s = box - 0.12f;
            }
            if (e - s > 1e-3f) Piece(s, e);
        }
        batch.Add(verts.Where(v => v.Value.Count > 0)
            .Select(v => new Surface(v.Value.ToArray(), Enumerable.Range(0, v.Value.Count).ToArray(), v.Key)).ToList(), v => v);
    }

    /// <summary>
    /// <see cref="Bends"/> with bends of the same direction separated by a short gap joined into one run, so
    /// the kerb pieces don't end and restart (which left a seam across the road between them).
    /// </summary>
    private static List<(int From, int To, float Sign)> MergedBends(TrackLayout l, float radius)
    {
        int n = l.N;
        var list = Bends(l, radius).ToList();
        int maxGap = Math.Max(4, n / 60);
        bool merged = true;
        while (merged && list.Count > 1)
        {
            merged = false;
            for (int k = 0; k < list.Count; k++)
            {
                var a = list[k];
                var b = list[(k + 1) % list.Count];
                int gap = ((b.From - a.To) % n + n) % n;
                if (a.Sign != b.Sign || gap > maxGap) continue;
                list[k] = (a.From, b.To, a.Sign);
                list.RemoveAt((k + 1) % list.Count);
                merged = true;
                break;
            }
        }
        return list;
    }

    /// <summary>Contiguous stretches tighter than <paramref name="radius"/>: (first sample, last sample, turn sign).</summary>
    private static IEnumerable<(int From, int To, float Sign)> Bends(TrackLayout l, float radius)
    {
        int n = l.N;
        float kMin = 1f / radius;
        // Start scanning on a straight so no bend is split across the wrap.
        int start = 0;
        while (start < n && Mathf.Abs(l.CurvatureAt(start)) >= kMin) start++;
        int i = 0;
        while (i < n)
        {
            int idx = (start + i) % n;
            if (Mathf.Abs(l.CurvatureAt(idx)) < kMin)
            {
                i++;
                continue;
            }
            float sign = Mathf.Sign(l.CurvatureAt(idx));
            int from = start + i;
            while (i < n && Mathf.Abs(l.CurvatureAt((start + i) % n)) >= kMin * 0.8f && Mathf.Sign(l.CurvatureAt((start + i) % n)) == sign) i++;
            int to = start + i;
            if (to - from >= 3) yield return (from % n, to % n, sign);
        }
    }

    // ---------- Ground ----------

    /// <summary>
    /// A grass embankment along both edges of the circuit's surfaces (verge, run-off, pit lane), from the
    /// surface's edge down into the ground: on hills the ground grid (4 m cells) can't always follow the road
    /// exactly, and wherever it dips under the edge the side of the road showed a gap with the sky behind
    /// it. Only built where the ground is lower than the edge; under the ground everywhere else.
    /// </summary>
    private static MeshInstance3D? BuildEmbankments(TrackLayout l)
    {
        var grassMat = Piece("grass.glb").FirstOrDefault()?.Material;
        if (l.Def.Biome == TrackBiome.Desert) grassMat = Piece("roadCornerLargeSand.glb").FirstOrDefault()?.Material ?? grassMat;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int n = l.N, quads = 0;
        _shelf[0] = new bool[l.Stations];
        _shelf[1] = new bool[l.Stations];
        float roadEdge = RoadUnit(l) * 0.5f, pitHalf = PitPieceWidth(l) * 0.5f;
        const float run = 1.8f, minGap = 0.05f;
        // The bank of another stretch of the circuit stops short of the pit lane (it lay across Barcelona's exit).
        var pitLine = Enumerable.Range(0, n).Where(i => l.PitBlend((double)i / n) > 0).Select(i => (Index: i, At: l.Center[i] + l.Side[i] * l.PitLateral((double)i / n))).ToList();
        bool OnPitLane(int i, Vector3 q) => pitLine.Any(o => Math.Min(((o.Index - i) % n + n) % n, ((i - o.Index) % n + n) % n) > 25
            && new Vector2(o.At.X - q.X, o.At.Z - q.Z).Length() < pitHalf + 0.15f);
        // Level with the road out to just beyond the barrier (it stands on it), then the slope down to the ground.
        int m = l.Stations;
        foreach (float side in new[] { -1f, 1f })
        {
            var walls = WallDistances(l, side);
            float[] Beyond(float d) => walls.Select(w => w + d).ToArray();
            var shelf = l.OffsetLine(Beyond(0.6f), side, 1.7f);
            var foot = l.OffsetLine(Beyond(0.6f + run), side, 1.7f);
            var level = new Vector3[m];
            var slope = new Vector3[m];
            for (int k = 0; k < m; k++)
            {
                int i = k / TrackLayout.Sub;
                float keep = roadEdge + 0.3f;
                bool Taken(Vector3 q) => OnPitLane(i, q) || OnOtherStretch(l, i, q, keep);
                var inner = l.EdgeAt(k, side * roadEdge);
                // Another stretch of the circuit close by: as far as there is room for both.
                Vector3 Room(Vector3 from, Vector3 to)
                {
                    if (!Taken(to)) return to;
                    for (float t = 0.9f; t > 0.01f; t -= 0.1f)
                        if (!Taken(from.Lerp(to, t))) return from.Lerp(to, t);
                    return from;
                }
                level[k] = Room(inner, shelf[k] with { Y = inner.Y }) - Vector3.Up * 0.12f;
                slope[k] = Room(level[k], foot[k]);
                slope[k].Y = Mathf.Min(l.TerrainHeight(slope[k].X, slope[k].Z) - 0.1f, level[k].Y - 0.05f);
            }
            for (int k = 0; k < m; k += 2)
            {
                int j = (k + 2) % m;
                if (l.Aloft(k / TrackLayout.Sub) && l.Aloft(j / TrackLayout.Sub))
                {
                    // On a deck (AddBlade): the barrier stands on it, there is no bank.
                    for (int q = k; q <= k + 2; q++) _shelf[side < 0 ? 0 : 1][q % m] = true;
                    continue;
                }
                var ti = l.EdgeAt(k, side * roadEdge) - Vector3.Up * 0.12f;
                var tj = l.EdgeAt(j, side * roadEdge) - Vector3.Up * 0.12f;
                var (si, sj, bi, bj) = (level[k], level[j], slope[k], slope[j]);
                float gi = Mathf.Max(ti.Y - l.TerrainHeight(ti.X, ti.Z), si.Y - l.TerrainHeight(si.X, si.Z));
                float gj = Mathf.Max(tj.Y - l.TerrainHeight(tj.X, tj.Z), sj.Y - l.TerrainHeight(sj.X, sj.Z));
                if (gi < minGap && gj < minGap) continue;
                void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
                {
                    var nrm = (b - a).Cross(c - a).Normalized();
                    if (nrm.Y < 0) nrm = -nrm;
                    // Both windings (the shared grass material culls back faces).
                    foreach (var v in new[] { a, c, b, b, c, d, a, b, c, b, d, c })
                    {
                        st.SetNormal(nrm);
                        st.AddVertex(v);
                    }
                }
                Quad(ti, tj, si, sj);
                Quad(si, sj, bi, bj);
                for (int q = k; q <= k + 2; q++) _shelf[side < 0 ? 0 : 1][q % m] = true;
                quads++;
            }
        }
        if (quads == 0) return null;
        var mesh = st.Commit();
        if (grassMat != null) mesh.SurfaceSetMaterial(0, grassMat);
        return new MeshInstance3D { Name = "Embankments", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>The kit's grass tile (sand in the desert) laid over every terrain cell, following its heights.</summary>
    private static MeshInstance3D BuildGround(TrackLayout layout)
    {
        var tileSurfaces = Piece("grass.glb");
        if (layout.Def.Biome == TrackBiome.Desert)
        {
            var sandMat = Piece("roadCornerLargeSand.glb").FirstOrDefault()?.Material;
            tileSurfaces = tileSurfaces.Select(s => s with { Material = sandMat }).ToList();
        }

        // Normalise the tile's own footprint to 0..1 so any pivot works.
        var all = tileSurfaces.SelectMany(s => s.Vertices).ToArray();
        float minX = all.Min(v => v.X), maxX = all.Max(v => v.X), minZ = all.Min(v => v.Z), maxZ = all.Max(v => v.Z);

        var grid = layout.TerrainGrid;
        var origin = layout.TerrainOrigin;
        float cell = layout.TerrainCellSize;
        int w = grid.GetLength(0), h = grid.GetLength(1);

        // Street circuit: pavement in town, then scrub-covered limestone on the hills behind it.
        var hillSurfaces = tileSurfaces;
        if (_street)
        {
            var scrub = new StandardMaterial3D { AlbedoColor = new Color("#8a8a6a"), Roughness = 1f };
            hillSurfaces = tileSurfaces.Select(s => s with { Material = scrub }).ToList();
        }
        // Qiddiya: the steep faces of the escarpment are bare rock.
        bool cliffs = IsQiddiya(layout.Def);
        if (cliffs)
        {
            var rock = new StandardMaterial3D { ResourceName = "Cliff", AlbedoColor = new Color("#a5764c"), Roughness = 1f };
            hillSurfaces = tileSurfaces.Select(s => s with { Material = rock }).ToList();
        }
        var batch = new MeshBatch();
        for (int x = 0; x < w - 1; x++)
        for (int z = 0; z < h - 1; z++)
        {
            int cx = x, cz = z;
            var surfaces = tileSurfaces;
            if (_street)
            {
                var centre = new Vector3(origin.X + (cx + 0.5f) * cell, 0, origin.Z + (cz + 0.5f) * cell);
                if (layout.DistanceSqToLine(centre, 3) > 62f * 62f) surfaces = hillSurfaces;
            }
            else if (cliffs)
            {
                float low = Mathf.Min(Mathf.Min(grid[cx, cz], grid[cx + 1, cz]), Mathf.Min(grid[cx, cz + 1], grid[cx + 1, cz + 1]));
                float high = Mathf.Max(Mathf.Max(grid[cx, cz], grid[cx + 1, cz]), Mathf.Max(grid[cx, cz + 1], grid[cx + 1, cz + 1]));
                if (high - low > 2.6f) surfaces = hillSurfaces;
            }
            batch.Add(surfaces, v =>
            {
                float u = (v.X - minX) / Mathf.Max(maxX - minX, 1e-6f);
                float t = (v.Z - minZ) / Mathf.Max(maxZ - minZ, 1e-6f);
                float hgt = Mathf.Lerp(Mathf.Lerp(grid[cx, cz], grid[cx + 1, cz], u), Mathf.Lerp(grid[cx, cz + 1], grid[cx + 1, cz + 1], u), t);
                return new Vector3(origin.X + (cx + u) * cell, hgt, origin.Z + (cz + t) * cell);
            });
        }
        var ground = batch.Commit("Ground");
        ground.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        return ground;
    }

    // ---------- Props ----------

    private static void Place(Node3D parent, Node3D node, Vector3 position, double heading, float extraYaw = 0)
    {
        node.Position = position;
        node.Rotation = new Vector3(0, TrackLayout.YawOf(heading) + extraYaw, 0);
        parent.AddChild(node);
    }

    /// <summary>Empty nodes where the pit lane leaves and rejoins the circuit (for cameras / debugging).</summary>
    private static void AddPitMarkers(Node3D root, TrackLayout l)
    {
        var pit = l.Def.PitLane;
        double span = RaceMath.ForwardProgressDistance(pit.EntryProgress, pit.ExitProgress);
        foreach (var (name, u) in new[] { ("PitEntryMarker", 0.12), ("PitExitMarker", 0.88) })
        {
            double p = RaceMath.WrapProgress(pit.EntryProgress + span * u);
            var (i, _) = l.AtArc(l.ArcAt(l.IndexOf(p)));
            root.AddChild(new Node3D { Name = name, Position = l.Center[i] + l.Side[i] * l.PitLateral(p) });
        }
    }

    /// <summary>Real metres to world units for the pit wall models (like the grandstands).</summary>
    private const float PitWallScale = 0.45f;

    /// <summary>How far from the centre line the pit wall stands (where the pit lane runs beside the track).</summary>
    public static float PitWallLateral(TrackLayout l) => RoadUnit(l) * 0.5f + 0.25f;

    /// <summary>
    /// The pit wall between the circuit and the pit lane along the pit straight: concrete wall and debris
    /// fence in 4 m segments, and behind it one stand per team with its engineers, in the team colour
    /// (models: tools/blender/make_pitwall.py). The kit's <c>barrierWall</c> if the models are missing.
    /// </summary>
    private static void AddPitWall(Node3D root, TrackLayout l)
    {
        var pit = l.Def.PitLane;
        float s0 = l.ArcAt(l.IndexOf(pit.EntryProgress)), s1 = l.ArcAt(l.IndexOf(pit.ExitProgress));
        if (s1 < s0) s1 += l.LapLength;
        float lap = l.LapLength;
        float wallLateral = PitWallLateral(l);
        bool OnStraight(float s) => l.PitBlend(l.ProgressAtArc(((s % lap) + lap) % lap)) >= 0.98f;
        bool Room(float s) => OnStraight(s) || !_street
            && Mathf.Abs(l.PitLateral(l.ProgressAtArc(((s % lap) + lap) % lap))) - PitLineOuter(l) > wallLateral + 0.15f;
        Vector3 At(float s, float lateral) => l.PointAt(((s % lap) + lap) % lap, lateral, raw: true);

        string segment = PropsDir + "pitwall_segment.glb", stand = PropsDir + "pitwall_stand.glb";
        if (!ResourceLoader.Exists(segment))
        {
            const float wallScale = 4f;
            var kit = new List<Transform3D>();
            for (float s = s0; s + wallScale <= s1; s += wallScale)
            {
                if (!OnStraight(s) || !OnStraight(s + wallScale)) continue;
                var a = At(s, l.PitSign * wallLateral);
                var b = At(s + wallScale, l.PitSign * wallLateral);
                var dir = (b - a).Normalized();
                kit.Add(new Transform3D(new Basis(dir, Vector3.Up, dir.Cross(Vector3.Up)), (a + b) / 2));
            }
            AddMulti(root, ModelLibrary.RacingKit + "barrierWall.glb", wallScale, kit);
            return;
        }

        // Basis along the wall at arc s: +Z towards the track, X along the wall.
        Basis WallBasis(float s, float length)
        {
            var dir = (At(s + length / 2, 0) - At(s - length / 2, 0)).FlatY().Normalized();
            var (i, _) = l.AtArc(((s % lap) + lap) % lap);
            var towardsTrack = (l.Side[i] * -l.PitSign).FlatY().Normalized();
            towardsTrack = (towardsTrack - dir * towardsTrack.Dot(dir)).Normalized();
            return new Basis(Vector3.Up.Cross(towardsTrack), Vector3.Up, towardsTrack);
        }
        var segAnchor = ModelLibrary.ExtractAnchor(segment) * PitWallScale;
        float segLength = 4f * PitWallScale;
        var walls = new List<Transform3D>();
        float first = float.NaN, last = float.NaN;
        for (float s = s0; s + segLength <= s1; s += segLength)
        {
            // The wall goes on beyond the garages for as long as there is room for it beside the pit lane's line.
            if (!Room(s) || !Room(s + segLength)) continue;
            if (OnStraight(s) && OnStraight(s + segLength))
            {
                if (float.IsNaN(first)) first = s;
                last = s + segLength;
            }
            float mid = s + segLength / 2;
            var basis = WallBasis(mid, segLength);
            var origin = At(mid, l.PitSign * wallLateral);
            walls.Add(new Transform3D(basis, origin + basis * segAnchor));
        }
        AddMulti(root, segment, PitWallScale, walls);
        if (float.IsNaN(first) || !ResourceLoader.Exists(stand)) return;

        // One stand per team, spread evenly along the wall (opposite the garages), leaving the ends free.
        var teams = Teams.All;
        float standLength = 6f * PitWallScale;
        float usable = (last - first) - standLength * 2;
        int count = Math.Min(teams.Count, (int)(usable / (standLength + 0.4f)));
        if (count <= 0) return;
        float step = usable / count;
        var standAnchor = ModelLibrary.ExtractAnchor(stand) * PitWallScale;
        for (int k = 0; k < count; k++)
        {
            float s = first + standLength + step * (k + 0.5f);
            var basis = WallBasis(s, standLength);
            var origin = At(s, l.PitSign * wallLateral);
            var model = ModelLibrary.Instance(stand, PitWallScale);
            model.Name = "PitWallStand_" + teams[k].Id;
            model.Transform = new Transform3D(basis.Scaled(Vector3.One * PitWallScale), origin + basis * standAnchor);
            Paint(model, "TeamColor", new StandardMaterial3D { AlbedoColor = new Color(teams[k].Color), Roughness = 0.5f });
            root.AddChild(model);
        }
    }

    /// <summary>Overrides every surface of <paramref name="node"/> that uses the material named <paramref name="materialName"/>.</summary>
    private static void Paint(Node node, string materialName, Material material)
    {
        foreach (var mi in node.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            if (mi.Mesh == null) continue;
            for (int sIdx = 0; sIdx < mi.Mesh.GetSurfaceCount(); sIdx++)
                if (mi.Mesh.SurfaceGetMaterial(sIdx)?.ResourceName == materialName)
                    mi.SetSurfaceOverrideMaterial(sIdx, material);
        }
    }

    /// <summary>Kenney red/white tyre barriers along the outer edge of every run-off.</summary>
    private static void AddBarriers(Node3D root, TrackLayout layout)
    {
        const float barrierScale = 5f, barrierLength = 0.25f * barrierScale;
        var red = new List<Transform3D>();
        var white = new List<Transform3D>();
        int n = layout.N;
        foreach (var zone in layout.Def.EscapeZones)
        {
            float sign = layout.EscapeSign(zone);
            int a = layout.IndexOf(zone.EntryProgress);
            int count = (int)(RaceMath.ForwardProgressDistance(zone.EntryProgress, zone.ExitProgress) * n);
            Vector3? last = null;
            int index = 0;
            for (int k = 0; k <= count; k++)
            {
                int i = (a + k) % n;
                var p = layout.EdgePoint(i, sign * (SandOuter(layout) + 0.5f));
                if (last is { } prev && prev.DistanceTo(p) < barrierLength) continue;
                last = p;
                var dir = TrackLayout.DirectionOf(layout.Def.Headings[i]);
                var basis = new Basis(dir, Vector3.Up, dir.Cross(Vector3.Up));
                p.Y = Mathf.Max(p.Y, layout.TerrainHeight(p.X, p.Z));
                (index++ % 2 == 0 ? red : white).Add(new Transform3D(basis, p));
            }
        }
        AddMulti(root, ModelLibrary.RacingKit + "barrierRed.glb", barrierScale, red);
        AddMulti(root, ModelLibrary.RacingKit + "barrierWhite.glb", barrierScale, white);
    }

    /// <summary>
    /// Tyre barrier (stacks of three tyres strapped with a red or white belt) with the debris fence behind
    /// it, along both sides of the circuit, made in Blender (assets/props/tyre_wall_red|white.glb): just
    /// beyond the kerbs and grass, and at the far edge of the gravel in the run-off areas. Left out along the
    /// pit lane (the pit wall is there) and wherever another part of the circuit or a building is too close.
    /// Bays are chained point to point so the barrier follows the bends; the colours alternate.
    /// </summary>
    /// <returns>False if the models aren't installed.</returns>
    /// <summary>The barrier bays laid by <see cref="AddTrackWalls"/>: arc where each ends, side, distance from
    /// the centre line and the bay's frame (+X along the lap, +Z towards the track, at the foot of the barrier),
    /// for the signs hung on the barriers.</summary>
    public static readonly List<(float Arc, float Side, float Distance, Transform3D Frame)> WallBays = new();

    /// <summary>Scale of the barrier models (modelled in metres).</summary>
    public const float WallScale = 0.42f;

    /// <summary>What the paddock occupies: it stands on its own ground, without foundations.</summary>
    private static readonly HashSet<Structure> _paddockSites = new();

    /// <summary>Where <see cref="BuildEmbankments"/> laid a shelf for the barrier, level with the road (left, right side; by station).</summary>
    private static readonly bool[][] _shelf = { Array.Empty<bool>(), Array.Empty<bool>() };

    private static bool AddTrackWalls(Node3D root, TrackLayout layout, List<Structure> structures)
    {
        string red = PropsDir + "tyre_wall_red.glb", white = PropsDir + "tyre_wall_white.glb";
        // Street circuit: steel guardrail with advertising bands right at the edge of the road (no verge).
        if (_street) { red = MonacoDir + "armco_green.glb"; white = MonacoDir + "armco_white.glb"; }
        if (!ResourceLoader.Exists(red) || !ResourceLoader.Exists(white)) return false;
        const float scale = WallScale, bay = 4f * scale;
        var def = layout.Def;
        var pit = def.PitLane;
        var reach = SurfaceReach(layout);
        float roadEdge = RoadUnit(layout) * 0.5f;
        int n = layout.N;
        var bays = new List<Transform3D>();
        var baysWhite = new List<Transform3D>();
        WallBays.Clear();
        int count = 0;
        if (!_street) LayTyreWalls(); else LayGuardrail();
        if (!_street) ClosePitTaper();
        AddMultiChunked(root, red, scale, bays);
        AddMultiChunked(root, white, scale, baysWhite);
        return true;

        // Tyre barriers: one line along each side of the lap, rounded in the corners, cut into runs where a building,
        // the pit wall or another stretch of the circuit is in the way, and each run divided into whole bays.
        void LayTyreWalls()
        {
            int m = layout.Stations;
            float step = layout.LapLength / m;
            var banks = structures.Where(o => o.Height > 0 && !o.OwnBase && !_paddockSites.Contains(o)).ToList();
            var solid = structures.Where(o => o.Height > 0).ToList();                 // (height 0: open ground, the paddock)
            foreach (float side in new[] { -1f, 1f })
            {
                var distances = WallDistances(layout, side);
                var line = layout.OffsetLine(distances, side, 1.7f);
                var shelf = _shelf[side < 0 ? 0 : 1];
                var blocked = new bool[m];
                for (int k = 0; k < m; k++)
                {
                    int i = k / TrackLayout.Sub;
                    double p = (double)k / m;
                    var at = line[k];
                    // Where the pit wall stands the track is open to the pit lane; along the entry and exit tapers the
                    // barrier runs on the far side of the pit lane (WallDistance includes it).
                    blocked[k] = side == layout.PitSign && RaceMath.ProgressInRange(p, pit.EntryProgress - 0.012, pit.ExitProgress + 0.025) && layout.PitBlend(p) >= 0.98f
                        || OnOtherStretch(layout, i, at, distances[k] - 0.4f)
                        || solid.Any(o => o.Position.DistanceTo(at) < o.Size * 0.5f);
                    // On the embankment's shelf if there is one, or on the ground.
                    float y = layout.TerrainHeight(at.X, at.Z);
                    if (shelf.Length > 0 && shelf[k]) y = Mathf.Max(y, at.Y - 0.12f);
                    foreach (var o in banks)
                        if (new Vector2(o.Position.X - at.X, o.Position.Z - at.Z).Length() < o.Size * 2.2f) y = Mathf.Max(y, FoundationHeight(layout, reach, o, at));
                    line[k].Y = y;
                }
                // It climbs and falls gently: where the ground jumps it leaves it, a little sunk on the high side.
                var top = layout.Eased(line.Select(q => q.Y).ToArray(), 0.35f);
                int reachOf = Mathf.CeilToInt(1.2f / step);
                for (int k = 0; k < m; k++)
                {
                    float sum = 0;
                    for (int d = -reachOf; d <= reachOf; d++) sum += top[Mathf.PosMod(k + d, m)];
                    line[k].Y = Mathf.Max(sum / (2 * reachOf + 1), top[k] - 0.12f);
                }
                int start = Array.IndexOf(blocked, true);
                if (start < 0) start = 0;
                for (int q = 0; q < m;)
                {
                    if (blocked[(start + q) % m]) { q++; continue; }
                    int e = q;
                    var pts = new List<Vector3>();
                    var stations = new List<int>();
                    while (e < m && !blocked[(start + e) % m]) { pts.Add(line[(start + e) % m]); stations.Add((start + e) % m); e++; }
                    if (e == m && !blocked[start]) { pts.Add(line[start]); stations.Add(start); }           // all the way round
                    q = e;
                    var along = new float[pts.Count];
                    for (int k = 1; k < pts.Count; k++) along[k] = along[k - 1] + (pts[k] - pts[k - 1]).FlatY().Length();
                    int pieces = Mathf.RoundToInt(along[^1] / bay);
                    if (pieces < 2) continue;
                    var last = pts[0];
                    for (int k = 1, h = 1; k <= pieces; k++)
                    {
                        float d = along[^1] * k / pieces;
                        while (h < pts.Count - 1 && along[h] < d) h++;
                        float span = along[h] - along[h - 1];
                        var to = pts[h - 1].Lerp(pts[h], span > 1e-6f ? Mathf.Clamp((d - along[h - 1]) / span, 0, 1) : 1);
                        var (centre, _) = layout.StationAt(stations[h]);
                        var x = (to - last).Normalized();
                        var inwards = (centre - to) with { Y = 0 };
                        var z = x.Cross(Vector3.Up).Normalized();
                        if (z.Dot(inwards) < 0) z = -z;                              // the model's track side is +Z
                        var flat = Vector3.Up.Cross(z).Normalized();
                        // Leaning along the slope, its posts upright.
                        var run = (to - last) * Mathf.Sign((to - last).Dot(flat)) / bay;
                        var mid = (last + to) / 2;
                        // Up a steep deck its posts lean with it: Blender can't keep a slanted bay with upright posts, and
                        // there the bays would come out in steps.
                        var upright = layout.Aloft(stations[h] / TrackLayout.Sub) ? z.Cross(run).Normalized() : Vector3.Up;
                        if (upright.Y < 0) upright = -upright;
                        (count++ % 2 == 0 ? bays : baysWhite).Add(new Transform3D(new Basis(run, upright, z), mid));
                        WallBays.Add((layout.LapLength * stations[h] / m, side, distances[stations[h]], new Transform3D(new Basis(flat, Vector3.Up, z), mid)));
                        last = to;
                    }
                }
            }
        }

        // A street circuit's steel guardrail, right at the edge of the road.
        void LayGuardrail()
        {
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3? last = null;
                Vector3? lastDir = null;
                void Lay(Vector3 from, Vector3 to, int i, float s, float dist)
                {
                    var mid = (from + to) / 2;
                    var along = (to - from).Normalized();
                    // Track side of the model is +Z: point it back towards the circuit.
                    var toward = (layout.Center[i] - to) with { Y = 0 };
                    var z = (toward - along * toward.Dot(along)).Normalized();
                    var x = Vector3.Up.Cross(z).Normalized();
                    var basis = new Basis(x * (from.DistanceTo(to) / bay), Vector3.Up, z);
                    // The guardrail's advertising runs in blocks of three.
                    bool first = (count++ / 3) % 2 == 0;
                    (first ? bays : baysWhite).Add(new Transform3D(basis, mid));
                    WallBays.Add((s % layout.LapLength, side, dist, new Transform3D(new Basis(x, Vector3.Up, z), mid)));
                }
                for (float s = 0; s <= layout.LapLength + bay; s += bay * 0.25f)
                {
                    var (i, _) = layout.AtArc(s % layout.LapLength);
                    double p = (double)i / n;
                    // Where the pit wall stands the track is open to the pit lane; along the entry and exit tapers the
                    // barrier runs on the far side of the pit lane (SurfaceReach includes it).
                    if (side == layout.PitSign && RaceMath.ProgressInRange(p, pit.EntryProgress - 0.012, pit.ExitProgress + 0.025) && layout.PitBlend(p) >= 0.98f) { last = null; lastDir = null; continue; }
                    float dist = WallDistance(layout, reach, i, side);
                    // Street circuits: along the pit entry and exit tapers the guardrail runs on the far side of the
                    // pit lane, not across it (it stood at the road edge and walled the lane off).
                    if (side == layout.PitSign && layout.PitBlend(p) > 0)
                        dist = Mathf.Max(dist, Mathf.Abs(layout.PitLateral(p)) + PitPieceWidth(layout) * 0.5f + 0.32f);
                    var pos = layout.Center[i] + layout.Side[i] * (side * dist) + Vector3.Up * layout.BankLift(i, side * dist);
                    bool blocked = layout.DistanceSqToLine(pos, 1) < (dist - 0.4f) * (dist - 0.4f)
                        || structures.Any(o => o.Height > 0 && o.Position.DistanceTo(pos) < o.Size * 0.5f);   // (height 0: open ground, the paddock)
                    if (blocked) { last = null; lastDir = null; continue; }
                    pos.Y = Mathf.Max(pos.Y, layout.TerrainHeight(pos.X, pos.Z));
                    if (last is not { } from) { last = pos; continue; }
                    float length = from.DistanceTo(pos);
                    if (length < bay) continue;
                    if (length > bay * 2.5f) { last = pos; continue; } // a jump (wrapped or cut): start a new run
                    // A step up or down the ground steeper than the barrier can follow, or a sharp change of direction
                    // (around a building, the end of the pit wall): start a new run rather than a bay across the gap.
                    float rise = Mathf.Abs(pos.Y - from.Y);
                    var flat = new Vector3(pos.X - from.X, 0, pos.Z - from.Z).Normalized();
                    if (rise > length * 0.35f || (lastDir is { } ld && flat.Dot(ld) < 0.64f)) { last = pos; lastDir = null; continue; }
                    lastDir = flat;
                    Lay(from, pos, i, s, dist);
                    last = pos;
                }
            }
        }

        // Along the way out of the pits the barrier stops where the one of the next stretch of the circuit comes too
        // close for both: a last piece joins them, instead of leaving its end standing in the grass.
        void ClosePitTaper()
        {
            var own = WallBays.Where(b => b.Side == layout.PitSign && layout.PitBlend(layout.ProgressAtArc(b.Arc)) > 0
                && RaceMath.ProgressInRange(layout.ProgressAtArc(b.Arc), pit.CenterProgress, pit.ExitProgress)).OrderBy(b => b.Arc).ToList();
            if (own.Count < 2) return;
            var back = (own[0].Frame.Origin - own[1].Frame.Origin).Normalized();
            var start = own[0].Frame.Origin + back * (bay / 2);
            float ArcGap(float a, float b) => Mathf.Min(Mathf.PosMod(a - b, layout.LapLength), Mathf.PosMod(b - a, layout.LapLength));
            var other = WallBays.Where(b => ArcGap(b.Arc, own[0].Arc) > 40f).OrderBy(b => b.Frame.Origin.DistanceTo(start + back * bay)).FirstOrDefault();
            float gap = other.Frame.Origin.DistanceTo(start);
            if (other.Frame == default || gap < 0.5f || gap > 5f) return;
            var x = (start - other.Frame.Origin).Normalized();
            var z = x.Cross(Vector3.Up).Normalized();
            if (z.Dot(own[0].Frame.Basis.Z) < 0) z = -z;
            int pieces = Mathf.Max(1, Mathf.RoundToInt(gap / bay));
            for (int k = 0; k < pieces; k++)
            {
                var at = other.Frame.Origin.Lerp(start, (k + 0.5f) / pieces);
                (count++ % 2 == 0 ? bays : baysWhite).Add(new Transform3D(new Basis(Vector3.Up.Cross(z).Normalized() * (gap / pieces / bay), Vector3.Up, z), at));
            }
        }
    }

    /// <summary>How far out the tyre barrier stands, station by station: it moves out to a run-off and back in gradually.</summary>
    private static float[] WallDistances(TrackLayout l, float side)
    {
        var reach = SurfaceReach(l);
        var own = Enumerable.Range(0, l.N).Select(i => WallDistance(l, reach, i, side)).ToArray();
        var eased = l.Eased(own, 0.3f);
        // Moving out early only where there is room for it.
        for (int i = 0; i < l.N; i++) eased[i] = Mathf.Min(eased[i], Mathf.Max(own[i], l.ClearanceAt(i) - 0.3f));
        return Enumerable.Range(0, l.Stations).Select(k => Mathf.Lerp(eased[k / TrackLayout.Sub], eased[(k / TrackLayout.Sub + 1) % l.N], (float)(k % TrackLayout.Sub) / TrackLayout.Sub)).ToArray();
    }

    /// <summary>Whether a point beside sample <paramref name="i"/> is within a distance of another stretch of the circuit (or on this one's road).</summary>
    private static bool OnOtherStretch(TrackLayout l, int i, Vector3 q, float distance)
    {
        int n = l.N, own = Mathf.CeilToInt(26f / (l.LapLength / n));
        float road = RoadUnit(l) * 0.5f + 0.1f;
        for (int j = 0; j < n; j++)
        {
            if (l.CrossesItself && l.OtherLevel(i, j)) continue;                  // over or under this one
            float dx = l.Center[j].X - q.X, dz = l.Center[j].Z - q.Z, d = dx * dx + dz * dz;
            if (d < road * road) return true;
            int gap = Math.Abs(i - j);
            if (d < distance * distance && Math.Min(gap, n - gap) > own) return true;
        }
        return false;
    }

    /// <summary>How far out from the centre line the barrier stands at sample <paramref name="i"/> on a side.</summary>
    private static float WallDistance(TrackLayout layout, Func<Vector3, float> reach, int i, float side)
    {
        double p = (double)i / layout.N;
        float roadEdge = RoadUnit(layout) * 0.5f;
        bool escape = layout.Def.EscapeZones.Any(z => RaceMath.ProgressInRange(p, z.EntryProgress - 0.005, z.ExitProgress + 0.005) && layout.EscapeSign(z) == side);
        var probe = layout.Center[i] + layout.Side[i] * (side * roadEdge);
        return _street
            ? (escape ? SandOuter(layout) + 0.3f : roadEdge + 0.32f)
            : Mathf.Max(escape ? SandOuter(layout) + 0.6f : roadEdge + 0.9f, reach(probe + layout.Side[i] * side * 0.5f) + 0.4f);
    }

    /// <summary>Like <see cref="AddMulti"/> but in chunks of consecutive instances, so the parts of the
    /// circuit behind the camera are culled instead of drawing the whole lap every frame.</summary>
    private static void AddMultiChunked(Node3D root, string path, float scale, List<Transform3D> transforms, int chunk = 40, bool castShadow = true)
    {
        for (int start = 0; start < transforms.Count; start += chunk)
            AddMulti(root, path, scale, transforms.GetRange(start, Math.Min(chunk, transforms.Count - start)), castShadow);
    }

    private static void AddMulti(Node3D root, string path, float scale, List<Transform3D> transforms, bool castShadow = true)
    {
        if (transforms.Count == 0) return;
        foreach (var (mesh, local) in ModelLibrary.ExtractMeshes(path, scale))
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh };
            mm.InstanceCount = transforms.Count;
            for (int t = 0; t < transforms.Count; t++) mm.SetInstanceTransform(t, transforms[t] * local);
            root.AddChild(new MultiMeshInstance3D
            {
                Multimesh = mm,
                Name = System.IO.Path.GetFileNameWithoutExtension(path),
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }

    /// <summary>Buildings as (centre, half size, top height), for the cameras to keep out of (see <see cref="RaceCamera"/>).</summary>
    public static readonly List<(Vector3 Centre, float Half, float Top)> CameraBlockers = new();

    /// <summary>A placed building: footprint is <c>Size x Size</c> centred on <c>Position</c>, its back (tallest side) at local -Z.</summary>
    /// <param name="Berm">A grandstand (<see cref="AddStandLights"/>); a kit one gets a grass bank up its back.</param>
    /// <param name="OwnBase">Stands on its own concrete base down to the ground: no grass under or around it.</param>
    private sealed record Structure(Vector3 Position, float Yaw, float Size, float Height, bool Berm, bool OwnBase = false);

    private static void AddPitBuildings(Node3D root, TrackLayout layout, List<Structure> structures, CrowdBuilder crowd)
    {
        PitFronts.Clear();
        PitDoors.Clear();
        // Silverstone's Wing, Barcelona's pit building... instead of a row of kit garages.
        if (AddPitChain(root, layout, structures, crowd)) return;
        var pit = layout.Def.PitLane;
        int n = layout.N;
        int start = layout.IndexOf(pit.EntryProgress);
        int count = (int)(RaceMath.ForwardProgressDistance(pit.EntryProgress, pit.ExitProgress) * n);
        const float garageSize = 3.2f;
        float offset = layout.PitSign * (layout.PitLaneOffset + PitPieceWidth(layout) / 2f + garageSize / 2f + 0.2f);
        var last = new Vector3(float.MaxValue, 0, 0);
        for (int k = 0; k < count; k++)
        {
            int i = (start + k) % n;
            if (layout.PitBlend((double)i / n) < 0.99f) continue;
            var pos = layout.Center[i] + layout.Side[i] * offset;
            if (pos.DistanceTo(last) < garageSize) continue;
            last = pos;
            // Kenney models face +Z; turn the garage doors towards the pit lane.
            float faceTrack = layout.PitSign > 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2;
            var garage = ModelLibrary.Instance(ModelLibrary.RacingKit + "pitsGarage.glb", garageSize);
            Place(root, garage, pos, layout.Def.Headings[i], faceTrack);
            AddKitDoor(garage.Transform);
            structures.Add(new Structure(pos, TrackLayout.YawOf(layout.Def.Headings[i]) + faceTrack, garageSize, 0.7f * garageSize, false));
            var toPits = -layout.Side[i] * layout.PitSign;
            PitFronts.Add((pos + toPits * (garageSize / 2), toPits, 0.7f * garageSize));
        }
    }

    /// <summary>A garage door of the pit building, for the drivers' signs over it and the crew coming out of it.</summary>
    /// <param name="Foot">The middle of the doorway, on the ground.</param>
    /// <param name="Facing">Out of the garage, towards the pit lane.</param>
    /// <param name="Sign">The middle of the space for a sign over the door.</param>
    public sealed record PitDoor(Vector3 Foot, Vector3 Facing, float Width, float Height, Vector3 Sign, float SignHeight);

    /// <summary>The garage doors of the circuit just built, in the order they were placed.</summary>
    public static readonly List<PitDoor> PitDoors = new();

    /// <summary>From the garage doors to the back wall of the circuit's own pit building.</summary>
    public static float PitDepth { get; private set; }

    /// <summary>The doorway of the kit's garage (its sponsor board is where the sign goes).</summary>
    private static void AddKitDoor(Transform3D garage)
    {
        float size = garage.Basis.Scale.X;
        var facing = (garage.Basis.Z with { Y = 0 }).Normalized();
        PitDoors.Add(new PitDoor(garage * new Vector3(0, 0, 0.46f), facing, 0.84f * size, 0.44f * size, garage * new Vector3(0, 0.62f, 0.565f), 0.15f * size));
    }

    /// <summary>The pit building's front edge, garage by garage: a point at the foot of the front wall, the
    /// direction it faces (towards the pit lane) and the roof height, for the floodlights on its roof.</summary>
    private static readonly List<(Vector3 Front, Vector3 Facing, float Height)> PitFronts = new();

    /// <summary>
    /// Floodlights on the pit building: a bank of lamps on the roof edge over every garage, tilted down at the
    /// pit lane and the pit wall, lit with the circuit's floodlights; their pools light the pit lane.
    /// </summary>
    private static void AddPitLights(Node3D holder)
    {
        if (FloodlightMaterial == null || PitFronts.Count == 0) return;
        var head = new BoxMesh { Size = new Vector3(0.55f, 0.32f, 0.12f), Material = FloodlightMaterial };
        var frame = new BoxMesh { Size = new Vector3(1.5f, 0.08f, 0.08f), Material = new StandardMaterial3D { AlbedoColor = new Color("#3a3d42"), Metallic = 0.6f, Roughness = 0.4f } };
        var post = new BoxMesh { Size = new Vector3(0.06f, 0.16f, 0.06f), Material = frame.Material };
        foreach (var (front, facing, height) in PitFronts)
        {
            var dir = (facing with { Y = 0 }).Normalized();
            float yaw = Mathf.Atan2(dir.X, dir.Z);
            var top = front + Vector3.Up * (height + 0.12f) - dir * 0.05f;
            // A bar on two posts, with three lamp heads tilted down towards the pit lane.
            var bar = new Node3D { Position = top, Rotation = new Vector3(0, yaw, 0) };
            holder.AddChild(bar);
            bar.AddChild(new MeshInstance3D { Mesh = frame, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            foreach (float x in new[] { -0.6f, 0.6f })
                bar.AddChild(new MeshInstance3D { Mesh = post, Position = new Vector3(x, -0.08f, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            foreach (float x in new[] { -0.55f, 0f, 0.55f })
                bar.AddChild(new MeshInstance3D
                {
                    Mesh = head,
                    Position = new Vector3(x, 0.14f, 0.06f),
                    Rotation = new Vector3(Mathf.DegToRad(35), 0, 0),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            // Its pool: on the pit lane in front of the garage.
            var pool = front + dir * 2.2f;
            LightSources.Add(new Vector4(pool.X, front.Y, pool.Z, 6.5f));
        }
    }

    private enum StandSide { OppositePits, PitSide, Outside, Inside }

    /// <param name="From">Lap fraction where the stand block starts.</param>
    /// <param name="To">Lap fraction where it ends (blocks are filled with consecutive stands).</param>
    /// <param name="Side">Which side of the track; Outside/Inside are relative to the bend at <paramref name="Turn"/>.</param>
    /// <param name="Kind">grandStand / grandStandCovered / grandStandAwning.</param>
    private sealed record StandBlock(double From, double To, StandSide Side, double Turn, string Kind, float Size);

    private const string Open = "grandStand.glb", Covered = "grandStandCovered.glb", Awning = "grandStandAwning.glb";
    /// <summary>Open grandstand under Bedouin-tent sails (Bahrain's main grandstand), made in Blender.</summary>
    private const string Sails = "sails";

    /// <summary>
    /// Real grandstand layout per circuit, by lap fraction on our (smoothed) layout. Barcelona follows the
    /// circuit's seating plan: Main + J opposite the pits, K/E/F and A around T1-T2, L and M in the infield
    /// (T3-T5), S/N at the exit of T8-T9, the B/G/C "stadium" around T10-T13 and H at the final corner.
    /// </summary>
    private static readonly Dictionary<string, StandBlock[]> RealStands = new()
    {
        // Qiddiya: few stands (the plans want the crowd up in the hotels, terraces and parks round the track).
        ["qiddiya-circuit"] = new StandBlock[]
        {
            new(QiddiyaLandmarks.LastCornerExit + 0.012, QiddiyaLandmarks.PitExit - 0.012, StandSide.OppositePits, 0, Covered, 6.5f),     // the main straight
            new(QiddiyaLandmarks.T3 - 0.010, QiddiyaLandmarks.T3 + 0.006, StandSide.Outside, QiddiyaLandmarks.T3, Open, 5.5f),
            new(QiddiyaLandmarks.T9 - 0.012, QiddiyaLandmarks.T9 + 0.004, StandSide.Outside, QiddiyaLandmarks.T9, Covered, 5.5f),
            new(QiddiyaLandmarks.T14 - 0.008, QiddiyaLandmarks.T14 + 0.006, StandSide.Outside, QiddiyaLandmarks.T14, Open, 5.0f),
        },
        // Suzuka: the letters of the real seating plan.
        ["suzuka-circuit"] = new StandBlock[]
        {
            new(SuzukaLandmarks.LastCornerExit + 0.008, SuzukaLandmarks.T1 - 0.018, StandSide.OppositePits, 0, Covered, 6.5f),     // V, A: the start straight
            new(SuzukaLandmarks.T1 - 0.010, SuzukaLandmarks.T2 + 0.004, StandSide.Outside, SuzukaLandmarks.T1, Open, 6.0f),        // B: the first corners
            new(SuzukaLandmarks.T2Exit + 0.004, SuzukaLandmarks.T3 - 0.006, StandSide.Inside, SuzukaLandmarks.T2, Open, 5.0f),     // C
            new(SuzukaLandmarks.T4 - 0.006, SuzukaLandmarks.T4 + 0.006, StandSide.Outside, SuzukaLandmarks.T4, Open, 5.0f),        // D: the Esses
            new(SuzukaLandmarks.T7 + 0.014, SuzukaLandmarks.T7Exit - 0.006, StandSide.Outside, SuzukaLandmarks.T7, Open, 5.0f),    // E: Dunlop
            new(SuzukaLandmarks.T11 - 0.016, SuzukaLandmarks.T11 + 0.002, StandSide.Outside, SuzukaLandmarks.T11, Open, 5.5f),     // I: the hairpin
            new(SuzukaLandmarks.T13 - 0.008, SuzukaLandmarks.T14 + 0.004, StandSide.Outside, SuzukaLandmarks.T13, Open, 5.0f),     // M, L: Spoon
            new(SuzukaLandmarks.T15 + 0.026, SuzukaLandmarks.T15 + 0.042, StandSide.Inside, SuzukaLandmarks.T15, Open, 5.0f),      // G: 130R
            new(SuzukaLandmarks.T16 - 0.012, SuzukaLandmarks.T17 + 0.004, StandSide.Outside, SuzukaLandmarks.T17, Covered, 5.5f),  // Q: the chicane
        },
        ["monza-circuit"] = new StandBlock[]
        {
            new(MonzaLandmarks.LastCornerExit + 0.030, MonzaLandmarks.T1 - 0.024, StandSide.OppositePits, 0, Covered, 6.5f),     // Centrale and the start straight
            new(MonzaLandmarks.T1 - 0.016, MonzaLandmarks.T1 + 0.002, StandSide.Outside, MonzaLandmarks.T1, Open, 5.5f),        // Prima Variante
            new(MonzaLandmarks.T4 - 0.014, MonzaLandmarks.T4 + 0.001, StandSide.Outside, MonzaLandmarks.T4, Open, 5.0f),        // Variante della Roggia
            new(MonzaLandmarks.T6 - 0.004, MonzaLandmarks.T6 + 0.012, StandSide.Outside, MonzaLandmarks.T6, Open, 5.0f),        // Lesmo 1
            new(MonzaLandmarks.T7 - 0.006, MonzaLandmarks.T7 + 0.006, StandSide.Outside, MonzaLandmarks.T7, Open, 5.0f),        // Lesmo 2
            new(MonzaLandmarks.T8 - 0.014, MonzaLandmarks.T8 + 0.002, StandSide.Outside, MonzaLandmarks.T8, Covered, 5.5f),     // Variante Ascari
            new(MonzaLandmarks.T11 - 0.012, MonzaLandmarks.T11Apex + 0.010, StandSide.Outside, MonzaLandmarks.T11, Covered, 6.0f), // Parabolica
        },
        ["yasmarina-circuit"] = new StandBlock[]
        {
            new(YasMarinaLandmarks.LastCornerExit + 0.010, YasMarinaLandmarks.T1 - 0.012, StandSide.OppositePits, 0, Covered, 6.5f),     // Main grandstand
            new(YasMarinaLandmarks.T5 - 0.014, YasMarinaLandmarks.T5 + 0.008, StandSide.Outside, YasMarinaLandmarks.T5, Covered, 6.0f),   // North grandstand, the hairpin
            new(YasMarinaLandmarks.T6 - 0.016, YasMarinaLandmarks.T7 + 0.004, StandSide.Outside, YasMarinaLandmarks.T6, Covered, 6.0f),   // West grandstand, the chicane
            new(YasMarinaLandmarks.T9 - 0.010, YasMarinaLandmarks.T9 + 0.010, StandSide.Inside, YasMarinaLandmarks.T9, Open, 5.5f),       // South grandstand, inside Turn 9
            new(YasMarinaLandmarks.T11 - 0.004, YasMarinaLandmarks.T12 + 0.006, StandSide.Outside, YasMarinaLandmarks.T12, Open, 5.5f),   // Marina grandstand
        },
        ["madring-circuit"] = new StandBlock[]
        {
            new(MadringLandmarks.LastCornerExit + 0.010, MadringLandmarks.T1 - 0.010, StandSide.OppositePits, 0, Covered, 6.5f),       // main grandstand
            new(MadringLandmarks.T1 - 0.008, MadringLandmarks.T2 + 0.004, StandSide.Outside, MadringLandmarks.T1, Open, 5.5f),       // T1-T2
            new(MadringLandmarks.T5 - 0.012, MadringLandmarks.T6 + 0.004, StandSide.Outside, MadringLandmarks.T5, Open, 5.0f),       // end of Hortaleza, T5-T6
            new(MadringLandmarks.T8 - 0.010, MadringLandmarks.T8 + 0.004, StandSide.Outside, MadringLandmarks.T8, Open, 5.0f),       // the T8 crest
            new(MadringLandmarks.MonumentalEntry, MadringLandmarks.MonumentalExit, StandSide.Outside, MadringLandmarks.T12, Covered, 6.5f), // La Monumental, the bullring
            new(MadringLandmarks.T13 - 0.010, MadringLandmarks.T13 + 0.004, StandSide.Outside, MadringLandmarks.T13, Open, 5.0f),    // T13
            new(MadringLandmarks.T17 - 0.008, MadringLandmarks.T17 + 0.006, StandSide.Outside, MadringLandmarks.T17, Open, 5.0f),    // park section
            new(MadringLandmarks.T20 - 0.010, MadringLandmarks.T20 + 0.006, StandSide.Outside, MadringLandmarks.T20, Open, 5.0f),    // T20
        },
        ["austria-circuit"] = new StandBlock[]
        {
            new(AustriaLandmarks.T10Exit + 0.010, AustriaLandmarks.T1 - 0.014, StandSide.OppositePits, 0, Covered, 6.5f),            // Start-Ziel, the main straight
            new(AustriaLandmarks.T1 - 0.012, AustriaLandmarks.T1 + 0.008, StandSide.Outside, AustriaLandmarks.T1, Open, 5.5f),       // Steiermark, Niki Lauda (T1)
            new(AustriaLandmarks.T3 - 0.014, AustriaLandmarks.T3 + 0.006, StandSide.Outside, AustriaLandmarks.T3, Open, 5.5f),       // Remus (T3)
            new(AustriaLandmarks.T4 - 0.014, AustriaLandmarks.T4 + 0.006, StandSide.Outside, AustriaLandmarks.T4, Open, 5.0f),       // Schönberg, Schlossgold (T4)
            new(AustriaLandmarks.T6 - 0.012, AustriaLandmarks.T6 + 0.008, StandSide.Outside, AustriaLandmarks.T6, Open, 5.0f),       // Rauch (T6)
            new(AustriaLandmarks.T9 - 0.010, AustriaLandmarks.T10 + 0.004, StandSide.Outside, AustriaLandmarks.T9, Covered, 5.5f),   // T9-T10, down to the main straight
        },
        ["austin-circuit"] = new StandBlock[]
        {
            new(AustinLandmarks.LastCornerExit + 0.012, AustinLandmarks.T1 - 0.018, StandSide.OppositePits, 0, Covered, 6.5f),     // Main grandstand
            new(AustinLandmarks.T1 - 0.014, AustinLandmarks.T1Exit + 0.004, StandSide.Outside, AustinLandmarks.T1, Open, 6.0f),    // Turn 1, on the hill
            new(AustinLandmarks.T3 - 0.010, AustinLandmarks.T5 + 0.004, StandSide.Outside, AustinLandmarks.T4, Open, 5.0f),        // the esses
            new(AustinLandmarks.T12 - 0.016, AustinLandmarks.T12Exit + 0.004, StandSide.Outside, AustinLandmarks.T12, Covered, 6.0f), // Turn 12, end of the back straight
            new(AustinLandmarks.T13 - 0.006, AustinLandmarks.T15 + 0.004, StandSide.Outside, AustinLandmarks.T15, Open, 5.5f),     // the stadium section
            new(AustinLandmarks.T19 - 0.010, AustinLandmarks.T20 + 0.002, StandSide.Outside, AustinLandmarks.T20, Open, 5.0f),     // Turns 19 and 20
        },
        ["melbourne-circuit"] = new StandBlock[]
        {
            new(MelbourneLandmarks.T15Exit + 0.010, MelbourneLandmarks.T1 - 0.014, StandSide.OppositePits, 0, Covered, 6.5f),   // Fangio and Moss, the start straight
            new(MelbourneLandmarks.T1 - 0.012, MelbourneLandmarks.T2 + 0.004, StandSide.Outside, MelbourneLandmarks.T1, Covered, 5.5f), // Brabham and Jones, Turns 1-2
            new(MelbourneLandmarks.T3 - 0.012, MelbourneLandmarks.T3 + 0.006, StandSide.Outside, MelbourneLandmarks.T3, Open, 5.5f),   // Turn 3
            new(MelbourneLandmarks.T6 - 0.010, MelbourneLandmarks.T6 + 0.006, StandSide.Outside, MelbourneLandmarks.T6, Open, 5.0f),   // Whiteford, Turn 6
            new(MelbourneLandmarks.T9 - 0.012, MelbourneLandmarks.T10 + 0.004, StandSide.Outside, MelbourneLandmarks.T9, Open, 5.0f),  // the lakeside
            new(MelbourneLandmarks.T11 - 0.012, MelbourneLandmarks.T11 + 0.006, StandSide.Outside, MelbourneLandmarks.T11, Covered, 5.5f), // Waite, Turn 11
            new(MelbourneLandmarks.T13 - 0.010, MelbourneLandmarks.T14 + 0.004, StandSide.Outside, MelbourneLandmarks.T13, Open, 5.0f), // Stewart, the last corners
        },
        ["spa-circuit"] = new StandBlock[]
        {
            new(SpaLandmarks.BusStopExit + 0.008, SpaLandmarks.LaSource - 0.014, StandSide.OppositePits, 0, Covered, 6.5f),     // Gold 1-2, the start straight
            new(SpaLandmarks.LaSource - 0.012, SpaLandmarks.LaSource + 0.006, StandSide.Outside, SpaLandmarks.LaSource, Open, 5.5f), // La Source
            new(SpaLandmarks.EauRouge - 0.022, SpaLandmarks.EauRouge + 0.002, StandSide.Outside, SpaLandmarks.Raidillon, Covered, 5.5f), // Gold 4, Eau Rouge
            new(SpaLandmarks.LesCombes - 0.014, SpaLandmarks.LesCombes + 0.004, StandSide.Outside, SpaLandmarks.LesCombes, Open, 5.0f), // Les Combes
            new(SpaLandmarks.Pouhon - 0.012, SpaLandmarks.PouhonExit, StandSide.Outside, SpaLandmarks.Pouhon, Open, 5.5f),         // Silver, Pouhon
            new(SpaLandmarks.Stavelot - 0.010, SpaLandmarks.Stavelot + 0.006, StandSide.Outside, SpaLandmarks.Stavelot, Open, 5.0f), // Stavelot
            new(SpaLandmarks.Blanchimont - 0.010, SpaLandmarks.Blanchimont + 0.008, StandSide.Outside, SpaLandmarks.Blanchimont, Open, 5.0f), // Blanchimont
            new(SpaLandmarks.BusStop - 0.014, SpaLandmarks.BusStop + 0.004, StandSide.Outside, SpaLandmarks.BusStop, Covered, 5.5f), // Gold 3, the Bus Stop
        },
        ["barcelona-circuit"] = new StandBlock[]
        {
            new(BarcelonaLandmarks.LastCornerExit + 0.012, 0.072, StandSide.OppositePits, 0, Covered, 6.5f),          // Tribuna Principal
            new(0.074, BarcelonaLandmarks.T1 - 0.018, StandSide.OppositePits, 0, Open, 6.0f),                         // J (opposite the pit exit)
            new(BarcelonaLandmarks.T1 - 0.016, BarcelonaLandmarks.T1 - 0.002, StandSide.Outside, BarcelonaLandmarks.T1, Open, 5.5f),   // K, E, F (T1 braking)
            new(BarcelonaLandmarks.T2 - 0.004, BarcelonaLandmarks.T2 + 0.014, StandSide.Outside, BarcelonaLandmarks.T1, Covered, 5.5f), // A (outside T2-T3)
            new(BarcelonaLandmarks.T3 - 0.010, BarcelonaLandmarks.T3 + 0.020, StandSide.Inside, BarcelonaLandmarks.T3, Covered, 5.5f),  // L (infield, T3)
            new(BarcelonaLandmarks.T4 + 0.012, BarcelonaLandmarks.T5 - 0.022, StandSide.Inside, BarcelonaLandmarks.T4, Covered, 5.5f),  // M (Repsol exit to Seat)
            new(BarcelonaLandmarks.T8 - 0.004, BarcelonaLandmarks.T8 + 0.016, StandSide.Outside, BarcelonaLandmarks.T9, Covered, 5.0f), // S (T8 / climb to Campsa)
            new(BarcelonaLandmarks.T9 - 0.012, BarcelonaLandmarks.T9 + 0.010, StandSide.Outside, BarcelonaLandmarks.T9, Open, 5.0f),    // N (Campsa)
            new(BarcelonaLandmarks.T10 - 0.020, BarcelonaLandmarks.T10 - 0.004, StandSide.Outside, BarcelonaLandmarks.T10, Open, 5.5f), // B (La Caixa braking)
            new(BarcelonaLandmarks.T11 - 0.008, BarcelonaLandmarks.T12 + 0.010, StandSide.Outside, BarcelonaLandmarks.T12, Open, 6.5f), // G, the biggest (T11-T12)
            new(BarcelonaLandmarks.T13 - 0.012, BarcelonaLandmarks.T13 + 0.012, StandSide.Outside, BarcelonaLandmarks.T13, Open, 5.5f), // C (T13)
            new(BarcelonaLandmarks.T14 - 0.012, BarcelonaLandmarks.T14 + 0.010, StandSide.Outside, BarcelonaLandmarks.T14, Awning, 5.5f), // H (final corner)
        },
    };

    private static readonly StandBlock[] BahrainStands =
    {
        new(BahrainLandmarks.LastCornerExit + 0.012, BahrainLandmarks.T1 - 0.026, StandSide.OppositePits, 0, Sails, 6.5f), // Main (incl. Batelco), tent roofs
        new(BahrainLandmarks.T1 - 0.020, BahrainLandmarks.T1 + 0.004, StandSide.Outside, BahrainLandmarks.T1, Sails, 6.0f),  // Turn 1, end of the main straight
        new(BahrainLandmarks.Straight2Start + 0.004, BahrainLandmarks.Straight2Start + 0.020, StandSide.Outside, BahrainLandmarks.T4, Open, 5.0f), // University 1 (T3 exit)
        new(BahrainLandmarks.Straight2Start + 0.024, BahrainLandmarks.Straight2End - 0.008, StandSide.Outside, BahrainLandmarks.T4, Open, 5.0f),   // University 2 (towards T4)
        new(BahrainLandmarks.T8 - 0.018, BahrainLandmarks.T8 + 0.006, StandSide.Outside, BahrainLandmarks.T8, Open, 5.0f),   // T8 hairpin
        new(BahrainLandmarks.T13 - 0.016, BahrainLandmarks.T13 + 0.010, StandSide.Outside, BahrainLandmarks.T13, Awning, 5.5f), // Victory 1 (T13)
        new(BahrainLandmarks.T14 - 0.024, BahrainLandmarks.T14 + 0.004, StandSide.Outside, BahrainLandmarks.T14, Awning, 5.5f), // Victory 2 (braking for T14)
    };

    /// <summary>Generic layout for circuits without a seating plan: the main straight plus the slow corners.</summary>
    private static StandBlock[] GenericStands(TrackLayout layout)
    {
        var def = layout.Def;
        var list = new List<StandBlock>
        {
            new(def.PitLane.EntryProgress + 0.01, def.PitLane.ExitProgress - 0.01, StandSide.OppositePits, 0, Covered, 6.5f),
        };
        foreach (var zone in def.EscapeZones)
            list.Add(new(zone.ApexProgress - 0.025, zone.ApexProgress + 0.025, StandSide.Outside, zone.ApexProgress, Open, 5.5f));
        return list.ToArray();
    }

    private static void AddGrandstands(Node3D root, TrackLayout layout, List<Structure> structures, CrowdBuilder crowd)
    {
        int n = layout.N;
        var def = layout.Def;
        var blocks = def.Id == "bahrain-circuit" ? BahrainStands
            : IsSilverstone(def) ? SilverstoneStands
            : RealStands.TryGetValue(def.Id, out var real) ? real : GenericStands(layout);
        float roadEdge = RoadUnit(layout) * 0.5f;

        float SideOf(StandBlock b) => b.Side switch
        {
            StandSide.OppositePits => -layout.PitSign,
            StandSide.PitSide => layout.PitSign,
            StandSide.Outside => -Math.Sign(TurnCurvature(b.Turn)) is var o && o != 0 ? o : -layout.PitSign,
            _ => Math.Sign(TurnCurvature(b.Turn)) is var i && i != 0 ? i : -layout.PitSign,
        };
        double TurnCurvature(double turn)
        {
            double sum = 0;
            int c = layout.IndexOf(turn);
            for (int d = -8; d <= 8; d++) sum += def.Curvature[((c + d) % n + n) % n];
            return sum;
        }
        bool InEscape(int i, float side)
        {
            double p = (double)i / n;
            return def.EscapeZones.Any(z => RaceMath.ProgressInRange(p, z.EntryProgress - 0.01, z.ExitProgress + 0.01) && layout.EscapeSign(z) == side);
        }
        bool InPitLane(int i, float side)
        {
            if (side != layout.PitSign) return false;
            return RaceMath.ProgressInRange((double)i / n, def.PitLane.EntryProgress - 0.015, def.PitLane.ExitProgress + 0.03);
        }

        var reach = SurfaceReach(layout);
        bool modular = ResourceLoader.Exists(PropsDir + "stand_open.glb");
        var standBatch = new MeshBatch();
        bool anyModule = false;
        foreach (var block in blocks)
        {
            float side = SideOf(block);
            if (modular)
            {
                anyModule |= AddModularStand(standBatch, layout, structures, crowd, block, side, reach, InPitLane, InEscape);
                continue;
            }
            float size = block.Size;
            float s0 = layout.ArcAt(layout.IndexOf(block.From));
            float s1 = layout.ArcAt(layout.IndexOf(block.To));
            if (s1 < s0) s1 += layout.LapLength;
            for (float s = s0 + size * 0.5f; s <= s1 - size * 0.4f; s += size)
            {
                var (i, _) = layout.AtArc(s % layout.LapLength);
                if (InPitLane(i, side)) continue;
                float gap = InEscape(i, side) ? SandOuter(layout) + 1.2f : roadEdge + 1.6f;
                float dist = gap + size * 0.5f;
                var pos = layout.Center[i] + layout.Side[i] * (side * dist);
                float yaw = TrackLayout.YawOf(def.Headings[i]) + (side > 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2);

                // Keep clear of every part of the circuit (footprint corners) and of other buildings.
                var basis = Basis.Identity.Rotated(Vector3.Up, yaw);
                bool blocked = false;
                foreach (var (cx, cz) in new[] { (-0.5f, -0.5f), (0.5f, -0.5f), (-0.5f, 0.5f), (0.5f, 0.5f), (0f, 0f) })
                {
                    var corner = pos + basis * new Vector3(cx * size, 0, cz * size);
                    float need = reach(corner) + 0.3f;
                    if (layout.DistanceSqToLine(corner, 1) < need * need) { blocked = true; break; }
                }
                if (blocked || structures.Any(o => o.Position.DistanceTo(pos) < (o.Size + size) * 0.45f)) continue;

                // Seats rise towards -Z, so spectators face +Z: turn that towards the track.
                bool sails = block.Kind == Sails;
                var stand = ModelLibrary.Instance(ModelLibrary.RacingKit + (sails ? Open : block.Kind), size);
                if (sails && ResourceLoader.Exists(PropsDir + "stand_canopy.glb"))
                {
                    // Authored in the stand's own 1 x 1 units: same scale, same centre.
                    var canopy = ModelLibrary.Instance(PropsDir + "stand_canopy.glb", 1f);
                    stand.AddChild(canopy);
                }
                stand.Position = pos;
                stand.Rotation = new Vector3(0, yaw, 0);
                root.AddChild(stand);
                crowd.AddStand(stand, size);
                float height = block.Kind == Open ? 0.9f : block.Kind == Covered ? 1.19f : sails ? 1.35f : 1.39f;
                structures.Add(new Structure(pos, yaw, size, height * size, true));
            }
        }
        if (anyModule) root.AddChild(standBatch.Commit("Grandstands"));
    }

    /// <summary>Scale of the Blender grandstand modules (metres -> world units) and their footprint.</summary>
    private const float StandScale = 0.45f, StandModuleWidth = 8f * StandScale, StandModuleDepth = 12f * StandScale;

    /// <summary>The grandstand modules of the circuit just built: model metres to world (bent along the track) and
    /// their kind, for what goes on them (<see cref="AddStandLights"/>).</summary>
    private static readonly List<(Func<Vector3, Vector3> Map, string Model)> StandModules = new();

    /// <summary>
    /// A grandstand of any length, F1 style: 8 m modules made in Blender (stand_open / stand_roof /
    /// stand_sails) chained side by side along the block's stretch of track. Each module is bent onto the
    /// track (like the road pieces), so in a corner the front of the stand follows the bend as one continuous
    /// curved stand instead of a fan of straight boxes. Modules that would touch the circuit or another
    /// building are left out. Every module stands on its own concrete base, which goes down to wherever the ground
    /// is (<see cref="AddStandBase"/>), and every third one has stairs up to a door at the back. Returns whether
    /// any module was added to <paramref name="batch"/>.
    /// </summary>
    private static bool AddModularStand(MeshBatch batch, TrackLayout layout, List<Structure> structures, CrowdBuilder crowd,
        StandBlock block, float side, Func<Vector3, float> reach, Func<int, float, bool> inPitLane, Func<int, float, bool> inEscape)
    {
        var def = layout.Def;
        float lap = layout.LapLength;
        float roadEdge = RoadUnit(layout) * 0.5f;
        string model = block.Kind switch { Open => "stand_open.glb", Sails => "stand_sails.glb", _ => "stand_roof.glb" };
        var piece = PieceAt(PropsDir + model);
        float height = (block.Kind == Open ? 8.4f : 11.6f) * StandScale;
        int before = structures.Count;
        var placed = new List<(float A, float B, float Front, Vector3 Pos, float Yaw, float BaseY)>();
        float s0 = layout.ArcAt(layout.IndexOf(block.From));
        float s1 = layout.ArcAt(layout.IndexOf(block.To));
        if (s1 < s0) s1 += lap;
        Vector3 At(float s, float lateral) => layout.PointAt((s % lap + lap) % lap, lateral, raw: true);

        float sa = s0;
        while (true)
        {
            var (i0, _) = layout.AtArc((sa % lap + lap) % lap);
            float gap = inEscape(i0, side) ? SandOuter(layout) + 1.2f : roadEdge + 1.6f;
            // Module end: where the stand's front edge has covered one module width (longer than the
            // centre line on the outside of a bend, shorter on the inside).
            float sb = sa + StandModuleWidth;
            for (int it = 0; it < 3; it++)
            {
                float chord = At(sa, side * gap).DistanceTo(At(sb, side * gap));
                if (chord < 1e-3f) break;
                sb = sa + (sb - sa) * StandModuleWidth / chord;
            }
            if (sb > s1 + StandModuleWidth * 0.1f) break;
            float mid = (sa + sb) * 0.5f;
            float a = sa, b = sb, front = gap;
            sa = sb;

            var (i, _) = layout.AtArc((mid % lap + lap) % lap);
            if (inPitLane(i, side)) continue;
            float dist = gap + StandModuleDepth * 0.5f;
            var pos = At(mid, side * dist);
            var chordDir = At(b, side * gap) - At(a, side * gap);
            float yaw = Mathf.Atan2(chordDir.X, chordDir.Z) + (side > 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2);
            var basis = Basis.Identity.Rotated(Vector3.Up, yaw);
            bool blocked = false;
            foreach (var (cx, cz) in new[] { (-0.5f, -0.5f), (0.5f, -0.5f), (-0.5f, 0.5f), (0.5f, 0.5f), (0f, 0.5f), (0f, 0f) })
            {
                var corner = pos + basis * new Vector3(cx * StandModuleWidth, 0, cz * StandModuleDepth);
                float need = reach(corner) + 0.3f;
                if (layout.DistanceSqToLine(corner, 1) < need * need) { blocked = true; break; }
            }
            // Other buildings (but not this stand's own modules, which sit side by side on purpose).
            for (int k = 0; k < before && !blocked; k++)
                blocked = structures[k].Position.DistanceTo(pos) < (structures[k].Size + StandModuleDepth) * 0.45f;
            if (blocked) continue;

            placed.Add((a, b, front, pos, yaw, StandBaseHeight(layout, a, b, side, front, pos.Y)));
        }

        for (int m = 0; m < placed.Count; m++)
        {
            var (a, b, front, pos, yaw, baseY) = placed[m];
            // Model space (metres): X across the module -4..4, seats rising from the front (+Z 6) to the back
            // (-Z 6). Mapped onto the track: X along the bend between a and b, depth away from the circuit.
            // Straight from one end of the module to the other, like its walls and steps (their corners are at the
            // ends): along the arc instead, whatever sits mid-module (people, windows, lamps) comes off them in a tight bend.
            Vector3 Map(Vector3 v)
            {
                float depth = side * (front + (6f - v.Z) * StandScale);
                var p = At(a, depth).Lerp(At(b, depth), (v.X + 4f) / 8f);
                return new Vector3(p.X, baseY + v.Y * StandScale, p.Z);
            }
            batch.Add(piece, Map);
            crowd.AddBentModuleStand(Map);
            StandModules.Add((Map, model));
            // The base's side walls: at the ends of the stand and wherever the next module is higher or lower.
            bool Joined(int k) => k >= 0 && k < placed.Count && placed[k].Pos.DistanceTo(pos) < StandModuleWidth * 1.4f
                && Mathf.Abs(placed[k].BaseY - baseY) < 0.01f;
            AddStandBase(batch, layout, Map, !Joined(m - 1), !Joined(m + 1));
            if (m % 3 == 1) AddStandStairs(batch, layout, Map, baseY, reach);
            structures.Add(new Structure(pos with { Y = baseY }, yaw, StandModuleDepth, height, true, OwnBase: true));
        }
        return placed.Count > 0;
    }

    /// <summary>
    /// Height a stand module sits at: the track's beside it, or higher where the ground would otherwise bury the
    /// front wall or come up through the seats. A hill may still cover the back wall, like a stand dug into it.
    /// </summary>
    private static float StandBaseHeight(TrackLayout layout, float a, float b, float side, float front, float trackY)
    {
        float lap = layout.LapLength, y = trackY;
        for (int iz = 0; iz <= 6; iz++)
            for (int ix = 0; ix <= 4; ix++)
            {
                float depthM = iz / 6f * 10.6f;                                    // from the front wall to the back one
                var p = layout.PointAt((Mathf.Lerp(a, b, ix / 4f) % lap + lap) % lap, side * (front + depthM * StandScale), raw: true);
                // The rows climb 0.42 m every 0.8 m, from 1.0 m behind the front wall (make_circuit_props.py).
                float roomM = depthM < 1f ? 1.1f : 1.6f + (depthM - 1f) / 0.8f * 0.42f;
                y = Mathf.Max(y, layout.TerrainHeight(p.X, p.Z) - roomM * StandScale);
            }
        return y;
    }

    private static StandardMaterial3D? _standBase;

    /// <summary>
    /// The concrete base of a stand module: walls from just above its floor down into the ground, which they follow
    /// point by point, so the stand never floats on a slope and needs no grass piled up around it. Pilasters under
    /// the steel columns at the back. <paramref name="map"/> takes the module's metres to the world.
    /// </summary>
    private static void AddStandBase(MeshBatch batch, TrackLayout layout, Func<Vector3, Vector3> map, bool startWall, bool endWall)
    {
        const float lip = 0.35f, frontZ = 6.08f, backZ = -5.4f, half = 4f, sink = 0.9f;
        // Both sides, like the stairs that share it (stand_stairs.glb): their faces don't all look outwards.
        _standBase ??= new StandardMaterial3D
        {
            ResourceName = "StandBase", AlbedoColor = new Color(0.50f, 0.50f, 0.48f).LinearToSrgb(), Roughness = 0.9f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var verts = new List<Vector3>();
        var middle = map(Vector3.Zero);
        Vector3 Ground(Vector3 top) => top with { Y = Mathf.Min(top.Y - 0.1f, layout.TerrainHeight(top.X, top.Z) - sink) };
        void Tri(Vector3 p, Vector3 q, Vector3 r, Vector3 outward)
        {
            // MeshBatch takes faces clockwise seen from outside.
            if ((r - p).Cross(q - p).Dot(outward) < 0) (q, r) = (r, q);
            verts.Add(p); verts.Add(q); verts.Add(r);
        }
        void Quad(Vector3 p, Vector3 q, Vector3 r, Vector3 s, Vector3 outward) { Tri(p, q, r, outward); Tri(p, r, s, outward); }
        void Wall(Vector3 from, Vector3 to, int pieces, Vector3 outwardM)
        {
            var outward = map(outwardM) - middle;
            outward.Y = 0;
            for (int k = 0; k < pieces; k++)
            {
                var p = map(from.Lerp(to, (float)k / pieces));
                var q = map(from.Lerp(to, (k + 1f) / pieces));
                Quad(p, q, Ground(q), Ground(p), outward);
            }
        }
        var fl = new Vector3(-half, lip, frontZ);
        var fr = new Vector3(half, lip, frontZ);
        var bl = new Vector3(-half, lip, backZ);
        var br = new Vector3(half, lip, backZ);
        Wall(fl, fr, 4, Vector3.Back * 6);
        Wall(bl, br, 4, Vector3.Forward * 6);
        if (startWall) Wall(fl + Vector3.Left * 0.06f, bl + Vector3.Left * 0.06f, 5, Vector3.Left * 4);
        if (endWall) Wall(fr + Vector3.Right * 0.06f, br + Vector3.Right * 0.06f, 5, Vector3.Right * 4);
        // The ledge the columns stand on, and a pilaster under each of them.
        Quad(map(bl), map(br), map(new Vector3(half, lip, -4.85f)), map(new Vector3(-half, lip, -4.85f)), Vector3.Up);
        foreach (float x in new[] { -half + 0.2f, half - 0.2f })
        {
            const float w = 0.2f, o = 0.22f;
            var a = new Vector3(x - w, lip, backZ);
            var b = new Vector3(x + w, lip, backZ);
            var c = b + Vector3.Forward * o;
            var d = a + Vector3.Forward * o;
            Wall(d, c, 1, Vector3.Forward * 6);
            Wall(a, d, 1, Vector3.Left * 4);
            Wall(b, c, 1, Vector3.Right * 4);
            Quad(map(a), map(b), map(c), map(d), Vector3.Up);
        }
        batch.Add(new List<Surface> { new(verts.ToArray(), Enumerable.Range(0, verts.Count).ToArray(), _standBase) }, v => v);
    }

    /// <summary>
    /// Stairs up to a door at the back of a module (stand_stairs.glb), stretched under the landing so the first
    /// step is on the ground. Not where the ground is too far below or already covers the wall, nor by the track.
    /// </summary>
    private static void AddStandStairs(MeshBatch batch, TrackLayout layout, Func<Vector3, Vector3> map, float baseY, Func<Vector3, float> reach)
    {
        if (!ResourceLoader.Exists(PropsDir + "stand_stairs.glb")) return;
        const float landing = 2.3f;                                                // metres: ROW0_Z
        float low = float.MaxValue, high = float.MinValue;
        foreach (float x in new[] { -3.1f, 0f, 2.7f })
        {
            var p = map(new Vector3(x, 0, -6.2f));
            float need = reach(p) + 0.3f;
            if (layout.DistanceSqToLine(p, 1) < need * need) return;
            float ground = layout.TerrainHeight(p.X, p.Z);
            low = Mathf.Min(low, ground);
            high = Mathf.Max(high, ground);
        }
        if (low < baseY - 1.3f || high > baseY + 0.5f) return;
        batch.Add(PieceAt(PropsDir + "stand_stairs.glb"), v =>
        {
            var p = map(v);
            if (v.Y >= landing) return p;
            float y = Mathf.Lerp(low, baseY + landing * StandScale, v.Y / landing);
            return p with { Y = v.Y <= 0.001f ? low - 0.4f : y };
        });
    }

    /// <summary>The height of the ground a building stands on (its platform and the bank down to the terrain) at a point.</summary>
    private static float FoundationHeight(TrackLayout layout, Func<Vector3, float> surfaces, Structure b, Vector3 world)
    {
        float half = b.Size * 0.5f + 0.1f;
        float margin = b.Berm ? b.Size * 0.9f : b.Size * 0.6f;
        float baseY = b.Position.Y - 0.03f;
        var local = Basis.Identity.Rotated(Vector3.Up, b.Yaw).Transposed() * (world - b.Position);
        float terrain = layout.TerrainHeight(world.X, world.Z) - 0.05f;
        // Distance outside the footprint and how far back the nearest footprint point is.
        float cx = Mathf.Clamp(local.X, -half, half), cz = Mathf.Clamp(local.Z, -half, half);
        float outside = new Vector2(local.X - cx, local.Z - cz).Length();
        float rear = Mathf.Clamp((-cz + half) / (2 * half), 0, 1);
        float top = baseY + (b.Berm ? 0.55f * b.Height * rear * rear : 0);
        float y = outside <= 0 ? baseY : Mathf.Lerp(top, terrain, Mathf.SmoothStep(0, 1, outside / margin));
        // Never over the circuit: near the road, kerbs, run-off or pit lane, sink under the ground.
        float clearance = surfaces(world) - Mathf.Sqrt(DistanceSq(layout, world));
        if (clearance > -1.5f) y = Mathf.Lerp(y, Mathf.Min(y, terrain - 0.1f), Mathf.Clamp((clearance + 1.5f) / 1.5f, 0, 1));
        return y;
    }

    /// <summary>
    /// Ground under and around every building, so nothing floats where the land falls away: a flat pad at
    /// the building's base and a slope that blends into the terrain. Kit grandstands (the fallback) also get an
    /// embankment up the back of the seating, which is open underneath; the modular ones have a concrete base of
    /// their own (<see cref="AddStandBase"/>) and are left out. Uses the kit's grass material (sand in the desert).
    /// </summary>
    private static MeshInstance3D BuildFoundations(TrackLayout layout, List<Structure> structures)
    {
        var grass = Piece("grass.glb").FirstOrDefault()?.Material;
        if (layout.Def.Biome == TrackBiome.Desert)
            grass = Piece("roadCornerLargeSand.glb").FirstOrDefault()?.Material ?? grass;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int grid = 14;
        var surfaces = SurfaceReach(layout);
        foreach (var b in structures.Where(o => !o.OwnBase))
        {
            float half = b.Size * 0.5f + 0.1f;
            float margin = b.Berm ? b.Size * 0.9f : b.Size * 0.6f;
            var basis = Basis.Identity.Rotated(Vector3.Up, b.Yaw);
            var verts = new Vector3[grid + 1, grid + 1];
            for (int gx = 0; gx <= grid; gx++)
            for (int gz = 0; gz <= grid; gz++)
            {
                float lx = Mathf.Lerp(-half - margin, half + margin, (float)gx / grid);
                float lz = Mathf.Lerp(-half - margin, half + margin, (float)gz / grid);
                var world = b.Position + basis * new Vector3(lx, 0, lz);
                float y = FoundationHeight(layout, surfaces, b, world);
                verts[gx, gz] = new Vector3(world.X, y, world.Z);
            }
            for (int gx = 0; gx < grid; gx++)
            for (int gz = 0; gz < grid; gz++)
            {
                var a = verts[gx, gz];
                var c = verts[gx + 1, gz];
                var d = verts[gx + 1, gz + 1];
                var e = verts[gx, gz + 1];
                AddTri(st, a, d, c);
                AddTri(st, a, e, d);
            }
        }
        st.SetMaterial(grass);
        var mesh = st.Commit();
        return new MeshInstance3D { Mesh = mesh, Name = "Foundations", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>Squared distance from a point to the circuit's centre line (every sample).</summary>
    private static float DistanceSq(TrackLayout l, Vector3 p) => l.DistanceSqToLine(p, 1);

    /// <summary>
    /// How far from the centre line the circuit's own surfaces reach at the nearest point: road and kerbs,
    /// run-off sand at the gravel traps, and the pit lane along the pit straight.
    /// </summary>
    private static Func<Vector3, float> SurfaceReach(TrackLayout l)
    {
        int n = l.N;
        var reachPlus = new float[n];
        var reachMinus = new float[n];
        float road = RoadUnit(l) * 0.5f + TrackLayout.KerbWidth + 0.4f;
        for (int i = 0; i < n; i++) reachPlus[i] = reachMinus[i] = road;
        foreach (var zone in l.Def.EscapeZones)
        {
            float side = l.EscapeSign(zone);
            for (int i = 0; i < n; i++)
                if (RaceMath.ProgressInRange((double)i / n, zone.EntryProgress - 0.01, zone.ExitProgress + 0.01))
                    (side > 0 ? reachPlus : reachMinus)[i] = SandOuter(l) + 0.4f;
        }
        for (int i = 0; i < n; i++)
        {
            float pit = Mathf.Abs(l.PitLateral((double)i / n));
            if (pit > 0.01f)
            {
                ref float r = ref (l.PitSign > 0 ? ref reachPlus[i] : ref reachMinus[i]);
                r = Mathf.Max(r, pit + PitPieceWidth(l) * 0.5f + 0.4f);
            }
        }
        return p =>
        {
            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                float d = (l.Center[i] - p) with { Y = 0 } is var v ? v.LengthSquared() : 0;
                if (d < bestD) { bestD = d; best = i; }
            }
            float lateral = (p - l.Center[best]).Dot(l.Side[best]);
            return lateral >= 0 ? reachPlus[best] : reachMinus[best];
        };
    }

    /// <summary>Upward-facing triangle (winding fixed so it faces up).</summary>
    private static void AddTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = (b - a).Cross(c - a);
        if (normal.Y < 0)
        {
            (b, c) = (c, b);
            normal = -normal;
        }
        normal = normal.Normalized();
        // Godot treats clockwise (seen from the front) as front-facing.
        foreach (var v in new[] { a, c, b })
        {
            st.SetNormal(normal);
            st.AddVertex(v);
        }
    }

    /// <summary>
    /// Paddock behind the garages: a row of team offices (some with an upper floor) and, behind them,
    /// hospitality tents with radar / timing equipment dotted between.
    /// </summary>
    private static void AddPaddock(Node3D root, TrackLayout layout, List<Structure> structures)
    {
        var pit = layout.Def.PitLane;
        int n = layout.N;
        int start = layout.IndexOf(pit.EntryProgress);
        int count = (int)(RaceMath.ForwardProgressDistance(pit.EntryProgress, pit.ExitProgress) * n);
        const float officeSize = 3.4f, tentSize = 4.2f;
        float garageSize = PitGarageDepth(layout);
        float garageOut = layout.PitLaneOffset + PitPieceWidth(layout) / 2f + garageSize + 0.2f;
        float officeOffset = garageOut + 2.4f + officeSize / 2f;
        float tentOffset = officeOffset + officeSize / 2f + 3.0f + tentSize * 0.35f;
        float faceTrack = layout.PitSign > 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2;
        var lastOffice = new Vector3(float.MaxValue, 0, 0);
        var lastTent = lastOffice;
        int k2 = 0;
        for (int k = 0; k < count; k++)
        {
            int i = (start + k) % n;
            if (layout.PitBlend((double)i / n) < 0.99f) continue;
            float yaw = TrackLayout.YawOf(layout.Def.Headings[i]) + faceTrack;
            var office = layout.Center[i] + layout.Side[i] * (layout.PitSign * officeOffset);
            if (office.DistanceTo(lastOffice) >= officeSize && Clear(layout, structures, office, officeSize))
            {
                lastOffice = office;
                string model = (k2++ % 3) switch { 0 => "pitsOfficeRoof.glb", _ => "pitsOffice.glb" };
                Place(root, ModelLibrary.Instance(ModelLibrary.RacingKit + model, officeSize), office, layout.Def.Headings[i], faceTrack);
                structures.Add(new Structure(office, yaw, officeSize, 0.9f * officeSize, false));
            }
            var tent = layout.Center[i] + layout.Side[i] * (layout.PitSign * tentOffset);
            if (tent.DistanceTo(lastTent) >= tentSize * 1.25f && Clear(layout, structures, tent, tentSize * 0.7f))
            {
                lastTent = tent;
                bool radar = k2 % 4 == 3;
                string model = radar ? "radarEquipment.glb" : (k2 % 2 == 0 ? "tentLong.glb" : "tentRoofDouble.glb");
                float size = radar ? 1.6f : tentSize * (model == "tentLong.glb" ? 0.8f : 1.4f);
                Place(root, ModelLibrary.Instance(ModelLibrary.RacingKit + model, size), tent, layout.Def.Headings[i], faceTrack);
                structures.Add(new Structure(tent, yaw, tentSize * 0.7f, 0.3f, false));
            }
        }
    }

    /// <summary>Marshals in orange every so often along the track, on alternate sides, clear of everything.</summary>
    /// <returns>The posts placed: arc along the lap, side and distance from the centre line.</returns>
    private static List<(float Arc, float Side, float Distance)> AddMarshals(TrackLayout layout, List<Structure> structures, CrowdBuilder crowd)
    {
        var placed = new List<(float, float, float)>();
        var def = layout.Def;
        var reach = SurfaceReach(layout);
        float roadEdge = RoadUnit(layout) * 0.5f;
        int post = 0;
        for (float s = 20; s < layout.LapLength; s += 48, post++)
        {
            var (i, _) = layout.AtArc(s);
            if (layout.Aloft(i)) continue;
            float side = post % 2 == 0 ? -layout.PitSign : layout.PitSign;
            double p = (double)i / layout.N;
            if (side == layout.PitSign && RaceMath.ProgressInRange(p, def.PitLane.EntryProgress - 0.03, def.PitLane.ExitProgress + 0.04)) side = -side;
            bool escape = def.EscapeZones.Any(z => RaceMath.ProgressInRange(p, z.EntryProgress - 0.01, z.ExitProgress + 0.01) && layout.EscapeSign(z) == side);
            float dist = (escape ? SandOuter(layout) : roadEdge) + 1.9f;
            var pos = layout.Center[i] + layout.Side[i] * (side * dist);
            float need = reach(pos) + 0.6f;
            if (layout.DistanceSqToLine(pos, 1) < need * need) continue;
            if (structures.Any(o => o.Position.DistanceTo(pos) < o.Size * 0.6f + 0.8f)) continue;
            float yaw = TrackLayout.YawOf(def.Headings[i]) + (side > 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2);
            crowd.AddMarshal(pos, yaw);
            placed.Add((s, side, dist));
        }
        return placed;
    }

    /// <summary>True if a building of <paramref name="size"/> at <paramref name="pos"/> stays off the circuit and other buildings.</summary>
    private static bool Clear(TrackLayout layout, List<Structure> structures, Vector3 pos, float size)
    {
        float need = RoadUnit(layout) * 0.5f + size * 0.6f + 0.6f;
        if (layout.DistanceSqToLine(pos, 1) < need * need) return false;
        return !structures.Any(o => o.Position.DistanceTo(pos) < (o.Size + size) * 0.5f);
    }

    /// <summary>
    /// Bahrain's Sakhir tower: the round VIP tower behind the paddock. Built from two city-kit towers
    /// turned 45 degrees to each other (an almost round 16-sided shaft), with a wider crown on top.
    /// </summary>
    private static void AddLandmarks(Node3D root, TrackLayout layout, List<Structure> structures)
    {
        if (IsSilverstone(layout.Def)) { AddSilverstoneLandmarks(root, layout, structures); return; }
        if (IsBarcelona(layout.Def)) { AddBarcelonaLandmarks(root, layout, structures); return; }
        if (layout.Def.Id != "bahrain-circuit") return;
        if (AddSakhirTower(root, layout, structures)) return;
        var pit = layout.Def.PitLane;
        int i = layout.IndexOf(pit.CenterProgress);
        float garageOut = layout.PitLaneOffset + PitPieceWidth(layout) / 2f + 3.2f + 0.2f;
        // Behind the paddock rows, a little before the middle of the pit straight.
        for (float extra = 22f; extra < 60f; extra += 4f)
        {
            var pos = layout.Center[i] + layout.Side[i] * (layout.PitSign * (garageOut + extra));
            if (!Clear(layout, structures, pos, 9f)) continue;
            pos.Y = layout.TerrainHeight(pos.X, pos.Z) + 0.05f;
            if (ResourceLoader.Exists(PropsDir + "sakhir_tower.glb"))
            {
                // Made in Blender (tools/blender/make_circuit_props.py): 55 m -> ~25 units, like the rest of the scenery.
                var model = ModelLibrary.Instance(PropsDir + "sakhir_tower.glb", 0.45f);
                model.Name = "SakhirTower";
                model.Position = pos;
                root.AddChild(model);
                structures.Add(new Structure(pos, 0, 10.5f, 4f, false));
                return;
            }
            var tower = new Node3D { Name = "SakhirTower", Position = pos };
            for (int r = 0; r < 2; r++)
            {
                var shaft = ModelLibrary.Instance(CityKit + "building-skyscraper-a.glb", 5.5f);
                shaft.Scale = new Vector3(5.5f, 7.5f, 5.5f);
                shaft.RotationDegrees = new Vector3(0, r * 45, 0);
                tower.AddChild(shaft);
            }
            for (int r = 0; r < 2; r++)
            {
                var crown = ModelLibrary.Instance(CityKit + "building-skyscraper-a.glb", 8.5f);
                crown.Scale = new Vector3(8.5f, 1.6f, 8.5f);
                crown.Position = new Vector3(0, 2.86f * 7.5f - 1.0f, 0);
                crown.RotationDegrees = new Vector3(0, 22.5f + r * 45, 0);
                tower.AddChild(crown);
            }
            root.AddChild(tower);
            structures.Add(new Structure(pos, 0, 9f, 4f, false));
            return;
        }
    }

    /// <summary>
    /// Chequered flag beside the start line. (The start gantry itself is part of the kit's
    /// <c>roadStart</c> piece, so no second arch is added.)
    /// </summary>
    private static void AddStartGantry(Node3D root, TrackLayout layout)
    {
        // Red-light pods under the beam of the kit's start arch (beam centre 0.655 road units past the
        // line, underside 0.562 x Thickness high), centred under its banner and facing the grid.
        if (StartLightsGantry.FullGantry)
        {
            // F1 gantry across the track on the start line: one pylon on the pit wall, the other just past
            // the verge on the far side; the lights hang over the middle of the track facing the grid.
            float span = 2 * (RoadUnit(layout) * 0.5f + 0.3f);
            var gantry = new StartLightsGantry();
            gantry.Scale = Vector3.One * (span / StartLightsGantry.GantrySpan);
            const float s = 0.15f;
            gantry.Position = layout.PointAt(s, 0) + Vector3.Up * 0.02f;
            var (gi, _) = layout.AtArc(s);
            gantry.Rotation = new Vector3(0, TrackLayout.YawOf(layout.Def.Headings[gi]), 0);
            // Where the pit lane runs in or out beside the line, its pylon goes between the two if it fits there, or
            // to the far side of the pit lane: it stood in the middle of it.
            if (!_street && layout.PitBlend(0) > 0)
            {
                float mid = Mathf.Abs(layout.PitLateral(0)), inner = mid - PitLineOuter(layout), outer = mid + PitLineOuter(layout);
                float track = (0.5f - Verge) * RoadUnit(layout), at = span / 2;
                const float foot = 0.33f;
                if (inner < at + foot && outer > at - foot)
                {
                    float to = inner - track > foot * 1.5f ? (inner + track) / 2 : outer + foot + 0.1f;
                    float pylon = Mathf.Sign(gantry.Basis.X.Dot(layout.Side[gi] * layout.PitSign));
                    gantry.MovePylon(pylon, (to - at) / gantry.Scale.X);
                }
            }
            root.AddChild(gantry);
        }
        else if (StartLightsGantry.Available)
        {
            float unit = RoadUnit(layout);
            var lights = new StartLightsGantry();
            float width = 0.32f * unit;
            lights.Scale = Vector3.One * (width / 5.4f);
            var at = layout.PointAt(0.655f * unit, (0.28f - 0.13f - 0.5f) * unit); // under the middle of the arch banner
            lights.Position = at + Vector3.Up * (0.562f * Thickness - 0.25f * width / 5.4f);
            var (si, _) = layout.AtArc(0.655f * unit);
            lights.Rotation = new Vector3(0, TrackLayout.YawOf(layout.Def.Headings[si]) + Mathf.Pi, 0);
            root.AddChild(lights);
        }
        int i = 0;
        float side = -layout.PitSign * (RoadUnit(layout) * 0.5f + 1.2f);
        var flag = ModelLibrary.Instance(ModelLibrary.RacingKit + "flagCheckers.glb", 3f);
        Place(root, flag, layout.Center[i] + layout.Side[i] * side, layout.Def.Headings[i]);
    }

    /// <summary>Sponsor billboards along the DRS straights, on whichever side is free.</summary>
    private static void AddBillboards(Node3D root, TrackLayout layout, List<Structure> structures)
    {
        var walls = new[] { -1f, 1f }.ToDictionary(side => side, side => WallDistances(layout, side));
        foreach (var zone in layout.Def.DrsZones)
        {
            float s0 = layout.ArcAt(layout.IndexOf(zone.Start)), s1 = layout.ArcAt(layout.IndexOf(zone.End));
            if (s1 < s0) s1 += layout.LapLength;
            int k = 0;
            for (float s = s0 + 6; s < s1 - 6; s += 14f, k++)
            {
                var (i, _) = layout.AtArc(s % layout.LapLength);
                if (layout.Aloft(i)) continue;
                foreach (float side in new[] { -layout.PitSign, layout.PitSign })
                {
                    // Well behind the barrier, all along the board: it moves out before a run-off.
                    float dist = 0;
                    for (int d = -3; d <= 3; d++) dist = Mathf.Max(dist, walls[side][Mathf.PosMod(i + d, layout.N) * TrackLayout.Sub] + 1.5f);
                    var pos = layout.Center[i] + layout.Side[i] * (side * dist);
                    if (!Clear(layout, structures, pos, 2.2f) || layout.DistanceSqToLine(pos, 1) < (dist - 0.5f) * (dist - 0.5f)) continue;
                    string model = k % 2 == 0 ? "billboardLow.glb" : "billboard.glb";
                    Place(root, ModelLibrary.Instance(ModelLibrary.RacingKit + model, 3.2f), pos, layout.Def.Headings[i], side > 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2);
                    structures.Add(new Structure(pos, 0, 2.2f, 1f, false));
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Floodlight masts all round the lap (alternating sides, beyond the run-off), each turned so its lamp
    /// bank faces the nearest point of the track. Night circuits get them close together; the rest, fewer
    /// (they light up only in bad weather). The lamps share one material, <see cref="FloodlightMaterial"/>,
    /// which <see cref="WeatherEffects"/> switches on and off.
    /// </summary>
    private static void AddFloodlights(Node3D root, TrackLayout layout, List<Structure> structures)
    {
        var walls = new[] { -1f, 1f }.ToDictionary(side => side, side => WallDistances(layout, side));
        bool night = layout.Def.TimeOfDay is TimeOfDay.Night or TimeOfDay.Twilight;
        float spacing = night ? 26f : 42f, height = night ? 9f : 10f;
        bool own = ResourceLoader.Exists(PropsDir + "floodlight_mast.glb");
        LightSources.Clear();
        var holder = new Node3D { Name = "Floodlights" };
        root.AddChild(holder);
        int k = 0;
        for (float s = 0; s < layout.LapLength; s += spacing, k++)
        {
            var (i, _) = layout.AtArc(s);
            // The light the floodlights throw is aimed at the track: one pool on the road every mast spacing
            // (whether or not a mast fits there), so the circuit is lit end to end (see FloodlightPools).
            LightSources.Add(new Vector4(layout.Center[i].X, layout.Center[i].Y, layout.Center[i].Z, spacing * 0.9f));
            if (layout.Aloft(i)) continue;                                        // the deck has its own lights
            float side = k % 2 == 0 ? 1 : -1;
            float dist = walls[side][i * TrackLayout.Sub] + (_street ? 0.6f : 0.95f);
            var pos = layout.Center[i] + layout.Side[i] * (side * dist);
            if (layout.DistanceSqToLine(pos, 1) < (dist - 0.5f) * (dist - 0.5f)) continue; // another part of the track is closer
            var target = layout.Center[i];
            var towards = new Vector3(target.X - pos.X, 0, target.Z - pos.Z).Normalized();
            if (structures.FirstOrDefault(o => o.Position.DistanceTo(pos) < o.Size * 0.75f) is { } building)
            {
                // A building (pits, a grandstand) where the mast would go: its roof carries the lamps instead.
                continue;
            }
            if (layout.WaterDistance(pos.X, pos.Z) is > -2f and < 4f) continue; // not on the harbour edge
            pos.Y = Mathf.Min(pos.Y, layout.TerrainHeight(pos.X, pos.Z) + 0.05f);
            var mast = own ? ModelLibrary.Instance(PropsDir + "floodlight_mast.glb", height / 22.4f)
                : ModelLibrary.Instance(ModelLibrary.RacingKit + "lightPostLarge.glb", height);
            // The model's lamp bank faces local -X: yaw it so -X points at the track (y-rotation maps -X to (-cos, 0, sin)).
            float yaw = Mathf.Atan2(target.Z - pos.Z, -(target.X - pos.X));
            mast.Position = pos;
            mast.Rotation = new Vector3(0, yaw, 0);
            // (A post's shadow is a hair on the ground, and each mast is several draws of it.)
            foreach (var part in mast.FindChildren("*", nameof(GeometryInstance3D), true, false).OfType<GeometryInstance3D>()) part.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            holder.AddChild(mast);
            ModelLibrary.MakeEmissive(mast, "pylon", new Color("#fff4d6"), 4f);
            structures.Add(new Structure(pos, 0, 1.0f, 1.2f, false));
        }
        FloodlightMaterial = ModelLibrary.EmissiveMaterial("pylon", new Color("#fff4d6"), 4f);
        AddStandLights(holder, layout, structures);
        AddPitLights(holder);
        MeshFlattener.Batch(holder);
    }

    /// <summary>
    /// Grandstand lighting: every module carries a bank of three lamps on a frame bolted to it, bent along the track
    /// with it: on the front edge of the roof (or of the sails), or on tall posts on the back wall where there is no
    /// roof. They share the floodlights' material, so they switch with them; every other bank also gets a light
    /// source above it that lights the seats and the crowd.
    /// </summary>
    private static void AddStandLights(Node3D holder, TrackLayout layout, List<Structure> structures)
    {
        if (FloodlightMaterial == null) return;
        var steel = new StandardMaterial3D { AlbedoColor = new Color("#8a8f96"), Metallic = 0.5f, Roughness = 0.5f };
        // Metres, like the modules.
        var bar = new BoxMesh { Size = new Vector3(3.5f, 0.12f, 0.12f), Material = steel };
        var head = new BoxMesh { Size = new Vector3(0.95f, 0.55f, 0.18f), Material = FloodlightMaterial };
        var posts = new Dictionary<float, BoxMesh>();
        void Bank(Vector3 foot, Vector3 facing, float post, float scale)
        {
            var bank = new Node3D { Transform = new Transform3D(Basis.LookingAt(facing, Vector3.Up, true).Scaled(Vector3.One * scale), foot) };
            holder.AddChild(bank);
            void Part(Mesh mesh, Vector3 at, float tilt = 0) => bank.AddChild(new MeshInstance3D
            {
                Mesh = mesh, Position = at, Rotation = new Vector3(Mathf.DegToRad(tilt), 0, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            if (!posts.TryGetValue(post, out var leg)) posts[post] = leg = new BoxMesh { Size = new Vector3(0.14f, post + 0.12f, 0.14f), Material = steel };
            foreach (float x in new[] { -1.3f, 1.3f }) Part(leg, new Vector3(x, post / 2 - 0.06f, 0));
            Part(bar, new Vector3(0, post, 0));
            foreach (float x in new[] { -1.2f, 0f, 1.2f }) Part(head, new Vector3(x, post + 0.12f, 0.16f), 25);
        }

        var lit = new List<Vector3>();
        void Light(Vector3 at, Vector3 facing, float height)
        {
            if (lit.Any(p => p.DistanceTo(at) < 7f)) return;
            lit.Add(at);
            var light = at + facing * 2.5f + Vector3.Up * 1.5f;
            LightSources.Add(new Vector4(light.X, light.Y, light.Z, Mathf.Max(11f, height * 2.2f)));
        }

        foreach (var (map, model) in StandModules)
        {
            // Where the frame's feet go, in the module's metres (the top of what is there: see make_circuit_props.py).
            var (foot, post) = model switch
            {
                "stand_open.glb" => (new Vector3(0, 8.34f, -4.75f), 2.0f),
                "stand_sails.glb" => (new Vector3(0, 9.60f, 5.9f), 0.5f),
                _ => (new Vector3(0, 11.20f, 5.45f), 0.35f),
            };
            var at = map(foot);
            var along = map(foot + Vector3.Right) - map(foot + Vector3.Left);
            var facing = (map(foot + Vector3.Back) - at) with { Y = 0 };
            // Square to the module's own front (across the bend, not along it).
            facing = new Vector3(-along.Z, 0, along.X) is var n && n.Dot(facing) < 0 ? -n : n;
            Bank(at, facing.Normalized(), post, StandScale);
            Light(at, facing.Normalized(), foot.Y * StandScale);
        }
        // Stands of the kit (a circuit made by hand).
        foreach (var st in structures.Where(o => o.Berm && !o.OwnBase))
        {
            bool open = st.Height < 0.95f * st.Size;
            var facing = Basis.Identity.Rotated(Vector3.Up, st.Yaw) * Vector3.Back;
            var at = st.Position + facing * (st.Size * (open ? -0.40f : 0.47f)) + Vector3.Up * st.Height;
            Bank(at, facing, open ? 2.0f : 0.35f, StandScale);
            Light(at, facing, st.Height);
        }
    }

    /// <summary>Floodlit spots (xyz) and their reach (w): masts and grandstand lamps, see <see cref="FloodlightPools"/>.</summary>
    public static readonly List<Vector4> LightSources = new();

    /// <summary>The lamp heads' shared glowing material (null if the circuit has none).</summary>
    public static StandardMaterial3D? FloodlightMaterial { get; private set; }

    private const string NatureKit = "res://assets/kenney/nature/Models/GLTF format/";
    /// <summary>Props made in Blender for this game (tools/blender/make_circuit_props.py).</summary>
    public const string PropsDir = "res://assets/props/";
    private const string CityKit = "res://assets/kenney/city/Models/GLB format/";

    /// <summary>A scattered prop: model path, scale, relative weight, and how far from the track it may sit.</summary>
    /// <summary>Size of the scenery grid cells (world units), see <see cref="AddScenery"/>.</summary>
    private const float SceneryCell = 110f;

    private static bool IsSmallProp(string name) =>
        name.Contains("grass") || name.Contains("flower") || name.Contains("plant") || name.Contains("mushroom")
        || name.Contains("stump") || name.Contains("log") || name.Contains("cactus_short") || name.Contains("crop");

    private sealed record Prop(string Path, float Scale, float Weight, float MinDistance = 0, float MaxDistance = float.MaxValue);

    /// <summary>(prop list, how many to scatter, whether to cluster them into woods) for one layer of scenery.</summary>
    private static IEnumerable<(Prop[] Props, int Count, bool Clustered)> SceneryFor(TrackDefinition def)
    {
        if (IsMadring(def))
        {
            // Valdebebas park and the IFEMA avenues: pines, plane trees and oaks, lawns; Madrid's towers far off.
            yield return (new[]
            {
                new Prop(NatureKit + "tree_pineRoundA.glb", 4.6f, 3),
                new Prop(NatureKit + "tree_pineRoundC.glb", 4.8f, 2),
                new Prop(NatureKit + "tree_default.glb", 3.8f, 3),
                new Prop(NatureKit + "tree_oak.glb", 4.6f, 2),
                new Prop(NatureKit + "tree_detailed.glb", 4.2f, 1),
            }, 420, true);
            yield return (new[]
            {
                new Prop(NatureKit + "plant_bushDetailed.glb", 3.4f, 3),
                new Prop(NatureKit + "plant_bushLarge.glb", 4.0f, 2),
            }, 160, true);
            yield return (new[]
            {
                new Prop(CityKit + "building-skyscraper-a.glb", 7f, 1, 150),
                new Prop(CityKit + "building-skyscraper-b.glb", 7f, 1, 150),
                new Prop(CityKit + "low-detail-building-wide-a.glb", 7f, 2, 120),
                new Prop(CityKit + "low-detail-building-e.glb", 7f, 2, 120),
            }, 40, false);
            yield return (new[] { new Prop(NatureKit + "grass_large.glb", 3.0f, 1, 0, 45) }, 400, false);
            yield break;
        }
        if (IsAustin(def))
        {
            // Texas prairie: tall grass and low scrub (the oaks and elms are placed in BuildAustin).
            yield return (new[]
            {
                new Prop(NatureKit + "plant_bushLarge.glb", 3.4f, 2),
                new Prop(NatureKit + "plant_bushDetailed.glb", 3.0f, 3),
            }, 160, true);
            yield return (new[] { new Prop(NatureKit + "grass_large.glb", 3.0f, 1, 0, 45) }, 500, false);
            yield break;
        }
        if (IsMonza(def))
        {
            // Under the trees of the royal park (they are placed in BuildMonza): shrubs, ferns and long grass.
            yield return (new[]
            {
                new Prop(NatureKit + "plant_bushLarge.glb", 3.4f, 2),
                new Prop(NatureKit + "plant_bushDetailed.glb", 3.0f, 3),
            }, 260, true);
            yield return (new[] { new Prop(NatureKit + "grass_large.glb", 3.0f, 1, 0, 45) }, 500, false);
            yield break;
        }
        if (IsMelbourne(def))
        {
            // Albert Park: lawns with shrubs under the gums (the gums and palms are placed in BuildMelbourne).
            yield return (new[]
            {
                new Prop(NatureKit + "plant_bushLarge.glb", 3.6f, 2),
                new Prop(NatureKit + "plant_bushDetailed.glb", 3.2f, 3),
                new Prop(NatureKit + "tree_default.glb", 3.8f, 1),
            }, 220, true);
            yield return (new[] { new Prop(NatureKit + "grass_large.glb", 3.0f, 1, 0, 45) }, 400, false);
            yield break;
        }
        if (IsAustria(def))
        {
            // The Murtal slopes: spruce and larch forest with beech at the edges, bushes along the meadows.
            yield return (new[]
            {
                new Prop(NatureKit + "tree_pineTallA.glb", 5.2f, 4),
                new Prop(NatureKit + "tree_pineTallB.glb", 5.0f, 3),
                new Prop(NatureKit + "tree_pineDefaultA.glb", 4.8f, 3),
                new Prop(NatureKit + "tree_pineDefaultB.glb", 4.8f, 3),
                new Prop(NatureKit + "tree_default_dark.glb", 4.4f, 1),
                new Prop(NatureKit + "tree_tall_dark.glb", 4.4f, 1),
            }, 850, true);
            yield return (new[]
            {
                new Prop(NatureKit + "plant_bushLarge.glb", 4.0f, 2),
                new Prop(NatureKit + "plant_bushDetailed.glb", 3.4f, 2),
                new Prop(NatureKit + "tree_pineSmallA.glb", 4.0f, 2),
            }, 200, true);
            yield return (new[] { new Prop(NatureKit + "grass_large.glb", 3.0f, 1, 0, 45) }, 500, false);
            yield break;
        }
        if (IsSpa(def))
        {
            // The Ardennes: dark spruce forest with some beech and birch, ferns and bushes at the edges.
            yield return (new[]
            {
                new Prop(NatureKit + "tree_pineTallA.glb", 5.2f, 4),
                new Prop(NatureKit + "tree_pineTallB.glb", 5.2f, 3),
                new Prop(NatureKit + "tree_pineTallC.glb", 5.0f, 3),
                new Prop(NatureKit + "tree_pineDefaultA.glb", 4.8f, 3),
                new Prop(NatureKit + "tree_pineDefaultB.glb", 4.8f, 2),
                new Prop(NatureKit + "tree_oak_dark.glb", 4.8f, 1),
                new Prop(NatureKit + "tree_tall_dark.glb", 4.4f, 1),
            }, 900, true);
            yield return (new[]
            {
                new Prop(NatureKit + "plant_bushLarge.glb", 4.0f, 2),
                new Prop(NatureKit + "plant_bushDetailed.glb", 3.4f, 2),
                new Prop(NatureKit + "tree_pineSmallA.glb", 4.0f, 2),
            }, 220, true);
            yield return (new[] { new Prop(NatureKit + "grass_large.glb", 3.0f, 1, 0, 45) }, 500, false);
            yield break;
        }
        if (IsSilverstone(def))
        {
            // English countryside: oaks, ash and beech in copses (the fields and hedgerows are built separately).
            yield return (new[]
            {
                new Prop(NatureKit + "tree_oak.glb", 5.0f, 3),
                new Prop(NatureKit + "tree_oak_dark.glb", 5.0f, 2),
                new Prop(NatureKit + "tree_default_dark.glb", 4.2f, 2),
                new Prop(NatureKit + "tree_fat.glb", 4.6f, 1),
                new Prop(NatureKit + "tree_detailed_dark.glb", 4.6f, 2),
                new Prop(NatureKit + "tree_tall_dark.glb", 4.4f, 1),
            }, 520, true);
            yield return (new[]
            {
                new Prop(NatureKit + "plant_bushLarge.glb", 4.0f, 2),
                new Prop(NatureKit + "plant_bushDetailed.glb", 3.4f, 2),
            }, 160, true);
            yield return (new[] { new Prop(NatureKit + "grass_large.glb", 3.0f, 1, 0, 45) }, 500, false);
            yield break;
        }
        switch (def.Biome)
        {
            case TrackBiome.Desert:
                // Sparse: a few palms near the circuit, cacti and scrub between, rock outcrops out on the dunes.
                yield return (new[]
                {
                    new Prop(NatureKit + "tree_palmDetailedTall.glb", 5.5f, 3, 0, 70),
                    new Prop(NatureKit + "tree_palmDetailedShort.glb", 5.0f, 2, 0, 70),
                    new Prop(NatureKit + "tree_palmTall.glb", 5.0f, 1, 0, 70),
                }, 45, true);
                yield return (new[]
                {
                    new Prop(NatureKit + "cactus_tall.glb", 3.0f, 2),
                    new Prop(NatureKit + "cactus_short.glb", 3.0f, 2),
                    new Prop(NatureKit + "plant_bush.glb", 3.0f, 1),
                }, 60, false);
                yield return (new[]
                {
                    new Prop(NatureKit + "rock_tallA.glb", 6.0f, 2, 45),
                    new Prop(NatureKit + "rock_tallE.glb", 6.0f, 2, 45),
                    new Prop(NatureKit + "rock_largeB.glb", 5.0f, 2, 30),
                    new Prop(NatureKit + "rock_largeE.glb", 6.0f, 2, 30),
                }, 70, false);
                break;

            case TrackBiome.Urban:
                yield return (new[]
                {
                    new Prop(CityKit + "low-detail-building-a.glb", 7f, 3, 38),
                    new Prop(CityKit + "low-detail-building-e.glb", 7f, 3, 38),
                    new Prop(CityKit + "low-detail-building-wide-a.glb", 7f, 3, 38),
                    new Prop(CityKit + "building-skyscraper-b.glb", 6f, 1, 60),
                }, 110, false);
                yield return (new[]
                {
                    new Prop(NatureKit + "tree_default.glb", 3.2f, 2),
                    new Prop(NatureKit + "tree_fat.glb", 3.4f, 1),
                    new Prop(NatureKit + "plant_bushDetailed.glb", 3.0f, 2),
                }, 120, false);
                break;

            default:
                // Mediterranean / temperate parkland: stone pines and oaks in woods, scrub and rocks between.
                yield return (new[]
                {
                    new Prop(NatureKit + "tree_pineRoundA.glb", 4.6f, 3),
                    new Prop(NatureKit + "tree_pineRoundC.glb", 4.8f, 2),
                    new Prop(NatureKit + "tree_pineTallA.glb", 4.2f, 2),
                    new Prop(NatureKit + "tree_oak.glb", 4.8f, 2),
                    new Prop(NatureKit + "tree_default.glb", 3.6f, 2),
                    new Prop(NatureKit + "tree_detailed.glb", 4.4f, 1),
                    new Prop(NatureKit + "tree_fat.glb", 4.6f, 1),
                }, 420, true);
                yield return (new[]
                {
                    new Prop(NatureKit + "plant_bushDetailed.glb", 3.4f, 3),
                    new Prop(NatureKit + "plant_bushLarge.glb", 4.0f, 2),
                    new Prop(NatureKit + "rock_largeA.glb", 3.5f, 1),
                    new Prop(NatureKit + "rock_largeC.glb", 3.0f, 1),
                }, 220, true);
                yield return (new[]
                {
                    new Prop(NatureKit + "grass_large.glb", 3.0f, 5, 0, 45),
                    new Prop(NatureKit + "flower_redA.glb", 3.0f, 1, 0, 45),
                    new Prop(NatureKit + "flower_yellowB.glb", 3.0f, 1, 0, 45),
                }, 700, false);
                break;
        }
    }

    /// <summary>
    /// Scatters the biome's vegetation (or city blocks) with a fixed seed: clear of the asphalt, run-offs
    /// and pits, clustered into woods where it suits, sitting on the terrain. One MultiMesh per mesh keeps
    /// it to a handful of draw calls on mobile.
    /// </summary>
    private static void AddScenery(Node3D root, TrackLayout layout, List<Structure> structures, Func<Vector3, bool>? blocked = null)
    {
        uint seed = 0x5eed;
        foreach (char ch in layout.Def.Id) seed = seed * 31 + ch; // stable across runs (string.GetHashCode is not)
        var rng = new SeededRandom(seed);
        float woodsPhaseX = (float)rng.Next() * 10f, woodsPhaseZ = (float)rng.Next() * 10f;

        float clear = layout.HalfWidth + TrackLayout.GravelWidth * 1.6f + 2.5f;
        var pitCenter = layout.Center[layout.IndexOf(layout.Def.PitLane.CenterProgress)];
        float pitClear = layout.PitLaneOffset + 9f;
        var min = layout.Min - new Vector3(90, 0, 90);
        var size = layout.Size + new Vector3(180, 0, 180);

        // Keep roughly the same density however big the (scaled) circuit is.
        float density = Mathf.Clamp(size.X * size.Z / 40000f, 1f, 4f);
        foreach (var (props, baseCount, clustered) in SceneryFor(layout.Def))
        {
            int count = (int)(baseCount * density);
            float totalWeight = props.Sum(p => p.Weight);
            var transforms = props.Select(_ => new List<Transform3D>()).ToArray();
            int placed = 0;
            for (int attempt = 0; attempt < count * 8 && placed < count; attempt++)
            {
                var p = new Vector3(min.X + (float)rng.Next() * size.X, 0, min.Z + (float)rng.Next() * size.Z);
                if (clustered)
                {
                    float woods = 0.5f + 0.5f * Mathf.Sin(p.X * 0.06f + woodsPhaseX) * Mathf.Cos(p.Z * 0.05f + woodsPhaseZ);
                    if (rng.Next() > woods * woods * 1.3f) continue;
                }

                // Pick a prop by weight.
                double roll = rng.Next() * totalWeight;
                int m = 0;
                while (m < props.Length - 1 && (roll -= props[m].Weight) > 0) m++;
                var prop = props[m];

                float distSq = layout.DistanceSqToLine(p);
                float minDist = Mathf.Max(clear, prop.MinDistance);
                if (distSq < minDist * minDist || distSq > prop.MaxDistance * prop.MaxDistance) continue;
                if (p.DistanceTo(pitCenter) < pitClear) continue;
                if (blocked != null && blocked(p)) continue;
                if (layout.HasWater && layout.WaterDistance(p.X, p.Z) > -1.5f) continue;   // nothing growing in the sea
                if (structures.Any(o => new Vector2(o.Position.X - p.X, o.Position.Z - p.Z).Length() < o.Size * 1.3f)) continue;

                p.Y = layout.TerrainHeight(p.X, p.Z) - 0.05f;
                float s = 0.8f + (float)rng.Next() * 0.45f;
                var basis = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * s);
                transforms[m].Add(new Transform3D(basis, p));
                placed++;
            }

            for (int m = 0; m < props.Length; m++)
            {
                if (transforms[m].Count == 0) continue;
                // One multimesh per prop and grid cell (not per prop for the whole map): cells off screen are
                // culled, out of the shadow range they skip the shadow pass, and far ones use the mesh LODs.
                var cells = new Dictionary<(int, int), List<Transform3D>>();
                foreach (var t in transforms[m])
                {
                    var key = ((int)Mathf.Floor(t.Origin.X / SceneryCell), (int)Mathf.Floor(t.Origin.Z / SceneryCell));
                    if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Transform3D>();
                    list.Add(t);
                }
                string name = System.IO.Path.GetFileNameWithoutExtension(props[m].Path);
                bool small = IsSmallProp(name);
                foreach (var (mesh, local) in ModelLibrary.ExtractMeshes(props[m].Path, props[m].Scale))
                    foreach (var list in cells.Values)
                    {
                        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh };
                        mm.InstanceCount = list.Count;
                        for (int t = 0; t < list.Count; t++) mm.SetInstanceTransform(t, list[t] * local);
                        root.AddChild(new MultiMeshInstance3D
                        {
                            Multimesh = mm,
                            Name = name,
                            // Grass, flowers and bushes: no shadows, and gone in the distance (they are a few pixels there).
                            CastShadow = small ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
                            VisibilityRangeEnd = small ? 150 : 0,
                            VisibilityRangeEndMargin = small ? 20 : 0,
                        });
                    }
            }
        }
    }
}
