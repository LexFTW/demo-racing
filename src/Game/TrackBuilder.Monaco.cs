using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Street circuit dressing, made for the Circuit de Monaco: pavements instead of grass, guardrails at the
/// edge of the road, the harbour and the sea with moored superyachts, the tunnel under the seafront hotel,
/// Casino Square, the swimming pool, palms along the quays and Monegasque buildings packed along every
/// street, climbing the hill with the circuit. Models: tools/blender/make_monaco.py (assets/props/monaco).
/// </summary>
public static partial class TrackBuilder
{
    public const string MonacoDir = PropsDir + "monaco/";

    /// <summary>Real metres to world units for the Monaco models (cars are ~2 m wide = 0.55 units).</summary>
    private const float MonacoScale = 0.34f;

    /// <summary>The permanent pit building on the harbour (tools/blender/make_monaco.py, ONLY=pits): 12 m deep, the strip is narrow.</summary>
    private static readonly PitBuildingSpec MonacoPits = new(MonacoDir, MonacoScale, 12f, 6f, 6f,
        "monaco_pits_bay.glb", "monaco_pits_end_a.glb", "monaco_pits_end_b.glb", 17f) { DoorM = 3.8f, LedgeM = 1.1f, EaveM = 5.6f, EaveHeightM = 10.6f };

    private static bool _street;

    public static bool IsStreet(TrackDefinition def) => def.Id == "monaco-circuit";

    private static StandardMaterial3D? _pavement, _runOff;

    /// <summary>On a street circuit the kit's grass becomes pavement and the gravel becomes asphalt run-off.</summary>
    private static Material? StreetMaterial(Material? material)
    {
        if (material == null) return null;
        string name = material.ResourceName.ToLowerInvariant();
        if (name.Contains("grass"))
            return Pavement();
        if (name.Contains("sand"))
            return _runOff ??= new StandardMaterial3D { AlbedoColor = new Color("#47484b"), Roughness = 0.9f };
        return material;
    }

    /// <summary>
    /// Monaco's pavements: square stone slabs with darker joints, mapped in world space (triplanar) so every
    /// pavement surface (the verges, the quay, the sidewalks on the retaining walls) lines up and tiles the
    /// same, whatever mesh it is on. One small generated texture.
    /// </summary>
    /// <summary>Name of the pavement material, so a baked scene can be given it back (glTF has no triplanar mapping).</summary>
    public const string PavementName = "MonacoPavement";

    /// <summary>The pavement material (also for baked scenes, see TrackBuilder.UseBakedScenery).</summary>
    public static StandardMaterial3D Pavement()
    {
        if (_pavement != null) return _pavement;
        const int n = 64;
        var img = Image.CreateEmpty(n, n, true, Image.Format.Rgb8);
        var rng = new SeededRandom(0x5ab);
        var slabTone = new float[4];
        for (int k = 0; k < 4; k++) slabTone[k] = 0.94f + (float)rng.Next() * 0.08f;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            bool joint = x % 32 < 2 || y % 32 < 2;
            float tone = joint ? 0.72f : slabTone[(x / 32) + 2 * (y / 32)] - 0.03f * (float)rng.Next();
            var c = new Color("#bdb8ae") * tone;
            img.SetPixel(x, y, new Color(c.R, c.G, c.B));
        }
        img.GenerateMipmaps();
        return _pavement = new StandardMaterial3D
        {
            ResourceName = PavementName,
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            Roughness = 0.95f,
            Uv1Triplanar = true,
            Uv1WorldTriplanar = true,
            Uv1Scale = new Vector3(0.55f, 0.55f, 0.55f),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
    }

    private sealed record BuildingModel(string File, float Width, float Depth, float Height);

    // Footprints in real metres (see make_monaco.py).
    private static readonly BuildingModel[] Classic =
    {
        new("building_cream.glb", 16, 12, 22), new("building_salmon.glb", 14, 12, 25), new("building_ochre.glb", 18, 12, 17),
        new("building_white.glb", 15, 13, 26), new("building_pink.glb", 12, 11, 22),
        new("building_yellow.glb", 13, 11, 19), new("building_peach.glb", 17, 13, 23), new("building_narrow.glb", 9, 11, 28),
        new("building_stone.glb", 20, 13, 20),
    };

    /// <summary>
    /// The plain version of a belle-epoque block (walls, roof, windows: about a fifth of the triangles) for
    /// the third row back and the blocks filling the hillside, where balconies and shutters can't be made out.
    /// </summary>
    private static string FarFile(BuildingModel model)
    {
        string far = model.File.Replace(".glb", "_far.glb");
        return ResourceLoader.Exists(MonacoDir + far) ? far : model.File;
    }
    private static readonly BuildingModel[] Towers =
    {
        new("tower_white.glb", 22, 16, 52), new("tower_cream.glb", 26, 15, 36),
    };
    private static readonly BuildingModel HotelParis = new("hotel_paris.glb", 24, 14, 30);

    /// <summary>
    /// Every footprint placed so far, as rotated rectangles on the ground (the circuit's own buildings and
    /// stands included): a new model only goes where its rectangle overlaps none of them, so nothing ends up
    /// inside anything else.
    /// </summary>
    private sealed class Footprints
    {
        private readonly List<(Vector2 C, Vector2 X, Vector2 Z, float Hw, float Hd)> _boxes = new();

        private static (Vector2 C, Vector2 X, Vector2 Z, float Hw, float Hd) Box(Vector3 c, Vector3 axisX, float hw, float hd)
        {
            var x = new Vector2(axisX.X, axisX.Z).Normalized();
            return (new Vector2(c.X, c.Z), x, new Vector2(-x.Y, x.X), hw, hd);
        }

        public void Add(Vector3 c, Vector3 axisX, float hw, float hd) => _boxes.Add(Box(c, axisX, hw, hd));

        public void Add(Structure s) =>
            _boxes.Add(Box(s.Position, new Vector3(Mathf.Cos(s.Yaw), 0, -Mathf.Sin(s.Yaw)), s.Size / 2, s.Size / 2));

        /// <summary>Separating-axis test against every placed rectangle (with a small gap between them).</summary>
        public bool Overlaps(Vector3 c, Vector3 axisX, float hw, float hd, float gap = 0.15f)
        {
            var a = Box(c, axisX, hw + gap, hd + gap);
            foreach (var b in _boxes)
            {
                var d = b.C - a.C;
                if (d.LengthSquared() > Mathf.Pow(a.Hw + a.Hd + b.Hw + b.Hd, 2)) continue;
                bool separated = false;
                foreach (var axis in new[] { a.X, a.Z, b.X, b.Z })
                {
                    float ra = a.Hw * Mathf.Abs(a.X.Dot(axis)) + a.Hd * Mathf.Abs(a.Z.Dot(axis));
                    float rb = b.Hw * Mathf.Abs(b.X.Dot(axis)) + b.Hd * Mathf.Abs(b.Z.Dot(axis));
                    if (Mathf.Abs(d.Dot(axis)) > ra + rb) { separated = true; break; }
                }
                if (!separated) return true;
            }
            return false;
        }

        public bool Contains(Vector3 p, float radius) => Overlaps(p, Vector3.Right, radius, radius, 0);
    }

    private static Footprints _fp = new();

    /// <summary>Points along the pit lane's centre where it leaves the circuit's line (set in BuildMonaco).</summary>
    private static List<Vector3> _pitLine = new();

    /// <summary>
    /// Whether a rectangle (centre, orientation, half sizes) is clear: off every road by <paramref name="clear"/>
    /// (checked along its outline), on dry land if asked, and not overlapping anything placed.
    /// </summary>
    private static bool FitsAt(TrackLayout l, Vector3 pos, Basis basis, float hw, float hd, float clear, bool land = true)
    {
        if (_fp.Overlaps(pos, basis.X, hw, hd)) return false;
        // The outline every metre or so (long façades on a bend would slip between sparse samples), and the centre.
        int nx = Math.Max(2, Mathf.CeilToInt(hw * 2 / 1.2f)), nz = Math.Max(2, Mathf.CeilToInt(hd * 2 / 1.2f));
        var probes = new List<Vector3> { pos };
        for (int a = 0; a <= nx; a++)
            foreach (float b in new[] { -1f, 1f })
                probes.Add(pos + basis.X * (hw * (2f * a / nx - 1)) + basis.Z * (hd * b));
        for (int c = 1; c < nz; c++)
            foreach (float a in new[] { -1f, 1f })
                probes.Add(pos + basis.X * (hw * a) + basis.Z * (hd * (2f * c / nz - 1)));
        float pitClear = TrackLayout.PitLaneWidth * 0.5f + 0.8f;
        foreach (var q in probes)
        {
            if (clear > 0 && l.DistanceSqToLine(q, 1) < clear * clear) return false;
            // Off the pit lane too, along its entry and exit tapers (a building stood on the pit exit).
            if (clear > 0 && _pitLine.Any(pl => (pl - q).FlatY().LengthSquared() < pitClear * pitClear)) return false;
            if (land && l.HasWater && l.WaterDistance(q.X, q.Z) > -0.4f) return false;
        }
        return true;
    }

    /// <summary>Lowest ground under a footprint (the models go 3 m into the ground for the slopes).</summary>
    private static float GroundUnder(TrackLayout l, Vector3 pos, Basis basis, float hw, float hd)
    {
        float y = float.MaxValue;
        foreach (var (a, b) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1), (0, 0) })
        {
            var q = pos + basis.X * (hw * a) + basis.Z * (hd * b);
            y = Mathf.Min(y, l.TerrainHeight(q.X, q.Z));
        }
        return y;
    }

    private static Basis FacingRoad(Vector3 from, Vector3 roadPoint)
    {
        var z = (roadPoint - from).FlatY().Normalized();
        return new Basis(Vector3.Up.Cross(z).Normalized(), Vector3.Up, z);
    }

    /// <summary>Models whose instances don't cast shadows (back rows, harbour, palms): half the shadow pass.</summary>
    private static readonly Dictionary<string, List<Transform3D>> _noShadow = new();

    private static void BuildMonaco(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!ResourceLoader.Exists(MonacoDir + "casino.glb")) return;
        var rng = new SeededRandom(0x30_4ac0);
        var batches = new Dictionary<string, List<Transform3D>>();
        _noShadow.Clear();
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);
        _pitLine = Enumerable.Range(0, l.N).Select(i => (i, lat: l.PitLateral((double)i / l.N)))
            .Where(x => Mathf.Abs(x.lat) > 0.3f).Select(x => l.Center[x.i] + l.Side[x.i] * x.lat).ToList();
        if (l.HasWater) { AddWater(root, l); AddQuay(root, l); }
        var (tunnelFrom, tunnelTo) = AddTunnel(root, l, structures, batches);
        AddRetainingWalls(root, l, tunnelFrom, tunnelTo);
        AddMonacoLandmarks(root, l, structures, batches);
        AddStreetBuildings(l, structures, batches, rng, tunnelFrom, tunnelTo);
        AddCityFill(l, structures, batches, rng);
        AddYachts(root, l, structures, rng);
        AddPalms(root, l, structures, rng);
        foreach (var (file, list) in batches) AddMultiChunked(root, MonacoDir + file, MonacoScale, list, 24);
        foreach (var (file, list) in _noShadow) AddMultiChunked(root, MonacoDir + file, MonacoScale, list, 24, castShadow: false);
        _noShadow.Clear();
        _fp = new Footprints();
        _pitLine = new();
    }

    // ---------- Water ----------

    private const string WaterShader = @"
shader_type spatial;
render_mode specular_schlick_ggx, cull_disabled;
uniform vec3 deep : source_color = vec3(0.04, 0.27, 0.38);
uniform vec3 shallow : source_color = vec3(0.10, 0.45, 0.55);
varying vec2 world_xz;
void vertex() { world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz; }
void fragment() {
    float t = TIME * 0.7;
    vec2 p = world_xz;
    float a = sin(p.x * 1.10 + t) + sin(p.y * 1.45 - t * 1.2);
    float b = sin((p.x + p.y) * 0.65 + t * 0.6) + sin((p.x - p.y) * 2.3 - t * 1.7) * 0.4;
    vec3 n = normalize(vec3(cos(p.x * 1.10 + t) * 0.18 + cos((p.x - p.y) * 2.3 - t * 1.7) * 0.08,
                            cos(p.y * 1.45 - t * 1.2) * 0.18 + cos((p.x + p.y) * 0.65 + t * 0.6) * 0.10, 1.0));
    NORMAL_MAP = n * 0.5 + 0.5;
    ALBEDO = mix(deep, shallow, 0.5 + 0.12 * (a + b));
    ROUGHNESS = 0.06;
    METALLIC = 0.15;
    SPECULAR = 0.7;
}";

    /// <summary>One plane at sea level under the whole map: the ground hides it everywhere but the harbour and the sea.</summary>
    private static void AddWater(Node3D root, TrackLayout l, Color? deep = null, Color? shallow = null)
    {
        var origin = l.TerrainOrigin;
        var grid = l.TerrainGrid;
        float w = grid.GetLength(0) * l.TerrainCellSize, h = grid.GetLength(1) * l.TerrainCellSize;
        var mesh = new PlaneMesh { Size = new Vector2(w, h) };
        var water = new MeshInstance3D
        {
            Name = "Water",
            Mesh = mesh,
            MaterialOverride = WaterMaterial(deep, shallow),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(origin.X + w / 2, l.WaterLevel, origin.Z + h / 2),
        };
        // The water's shader doesn't survive glTF: it stays generated when the scenery is baked.
        water.SetMeta("runtime", true);
        root.AddChild(water);
    }

    internal static ShaderMaterial WaterMaterial(Color? deep, Color? shallow)
    {
        var m = new ShaderMaterial { Shader = new Shader { Code = WaterShader } };
        if (deep is { } d) m.SetShaderParameter("deep", d);
        if (shallow is { } s) m.SetShaderParameter("shallow", s);
        return m;
    }

    /// <summary>
    /// The quay between the barrier and the water, from Portier round the harbour to La Rascasse: a paved
    /// strip at road level and a dressed-stone wall dropping into the water with a cap stone, built along
    /// the circuit (the ground is lowered under it, so its edge is clean instead of following the terrain grid).
    /// </summary>
    private static void AddQuay(Node3D root, TrackLayout l)
    {
        var (from, to, side) = l.Waterfront!.Value;
        int a = l.IndexOf(from), count = (int)(RaceMath.ForwardProgressDistance(from, to) * l.N);
        float inner = l.HalfWidth - 0.15f;
        float bottom = l.WaterLevel - 1.6f;
        var pave = Pavement();
        var stone = new StandardMaterial3D { AlbedoColor = new Color("#c4b9a2"), Roughness = 0.95f };
        var cap = new StandardMaterial3D { AlbedoColor = new Color("#e2dccd"), Roughness = 0.9f };
        var top = new SurfaceTool(); top.Begin(Mesh.PrimitiveType.Triangles);
        var wall = new SurfaceTool(); wall.Begin(Mesh.PrimitiveType.Triangles);
        var caps = new SurfaceTool(); caps.Begin(Mesh.PrimitiveType.Triangles);
        void Quad(SurfaceTool st, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n)
        {
            st.SetNormal(n); st.AddVertex(p0); st.SetNormal(n); st.AddVertex(p1); st.SetNormal(n); st.AddVertex(p2);
            st.SetNormal(n); st.AddVertex(p0); st.SetNormal(n); st.AddVertex(p2); st.SetNormal(n); st.AddVertex(p3);
        }
        void Both(SurfaceTool st, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            var n = (p1 - p0).Cross(p3 - p0).Normalized();
            Quad(st, p0, p1, p2, p3, n);
            Quad(st, p3, p2, p1, p0, -n);
        }
        for (int k = 0; k < count; k++)
        {
            int i = (a + k) % l.N, j = (a + k + 1) % l.N;
            var ci = l.Center[i]; var cj = l.Center[j];
            var si = l.Side[i] * side; var sj = l.Side[j] * side;
            float yi = ci.Y - 0.035f, yj = cj.Y - 0.035f;
            Vector3 P(Vector3 c, Vector3 s, float lat, float y) => new(c.X + s.X * lat, y, c.Z + s.Z * lat);
            float ei = l.QuayEdge(i), ej = l.QuayEdge(j);
            Both(top, P(ci, si, inner, yi), P(cj, sj, inner, yj), P(cj, sj, ej, yj), P(ci, si, ei, yi));
            Both(wall, P(ci, si, ei, yi), P(cj, sj, ej, yj), P(cj, sj, ej, bottom), P(ci, si, ei, bottom));
            Both(caps, P(ci, si, ei - 0.18f, yi + 0.06f), P(cj, sj, ej - 0.18f, yj + 0.06f), P(cj, sj, ej + 0.02f, yj + 0.06f), P(ci, si, ei + 0.02f, yi + 0.06f));
            Both(caps, P(ci, si, ei + 0.02f, yi + 0.06f), P(cj, sj, ej + 0.02f, yj + 0.06f), P(cj, sj, ej + 0.02f, yj - 0.1f), P(ci, si, ei + 0.02f, yi - 0.1f));
        }
        var mesh = new ArrayMesh();
        foreach (var (st, mat) in new[] { (top, (Material)pave), (wall, stone), (caps, cap) })
        {
            st.SetMaterial(mat);
            st.Commit(mesh);
        }
        root.AddChild(new MeshInstance3D { Name = "Quay", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    // ---------- Street edges: curbs, sidewalks and retaining walls ----------

    /// <summary>
    /// The edge of Monaco's streets: a granite curb at the foot of the barrier, a slab sidewalk running behind
    /// it, and, wherever the ground beyond lies lower than the street (the ground grid is coarse, and stretches
    /// at different heights run a few metres apart), a dressed-stone retaining wall dropping from the sidewalk
    /// to below the ground, so no part of the circuit is seen floating. Not along the quay (it has its own
    /// wall), in the tunnel, or across the pit lane (on that side the wall runs behind the lane).
    /// </summary>
    private static void AddRetainingWalls(Node3D root, TrackLayout l, double tunnelFrom, double tunnelTo)
    {
        var stone = new StandardMaterial3D { AlbedoColor = new Color("#bfb39b"), Roughness = 0.95f };
        var pave = Pavement();
        var granite = new StandardMaterial3D { AlbedoColor = new Color("#9a9893"), Roughness = 0.8f };
        var curbs = new SurfaceTool(); curbs.Begin(Mesh.PrimitiveType.Triangles);
        var wall = new SurfaceTool(); wall.Begin(Mesh.PrimitiveType.Triangles);
        var top = new SurfaceTool(); top.Begin(Mesh.PrimitiveType.Triangles);
        float roadEdge = RoadUnit(l) * 0.5f;
        var def = l.Def;
        int n = l.N;
        void Quad(SurfaceTool st, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            var nrm = (p1 - p0).Cross(p3 - p0).Normalized();
            foreach (var (a, b, c) in new[] { (p0, p1, p2), (p0, p2, p3) }) { st.SetNormal(nrm); st.AddVertex(a); st.SetNormal(nrm); st.AddVertex(b); st.SetNormal(nrm); st.AddVertex(c); }
            foreach (var (a, b, c) in new[] { (p2, p1, p0), (p3, p2, p0) }) { st.SetNormal(-nrm); st.AddVertex(a); st.SetNormal(-nrm); st.AddVertex(b); st.SetNormal(-nrm); st.AddVertex(c); }
        }
        const float sidewalk = 1.3f;
        // Lateral of the wall at sample i on a side (the outer edge of the sidewalk behind the barrier), or NaN
        // where there is none; and whether this stretch has the plain street edge (curb and sidewalk).
        (float Lat, bool Street) Lateral(int i, float side)
        {
            double p = (double)i / n;
            if (RaceMath.ProgressInRange(p, tunnelFrom - 0.004, tunnelTo + 0.004)) return (float.NaN, false);
            if (l.Waterfront is { } wf && side == wf.Side && RaceMath.ProgressInRange(p, wf.From, wf.To)) return (float.NaN, false);
            bool escape = def.EscapeZones.Any(z => RaceMath.ProgressInRange(p, z.EntryProgress - 0.005, z.ExitProgress + 0.005) && l.EscapeSign(z) == side);
            if (side == l.PitSign && l.PitBlend(p) > 0)
                return (Mathf.Max(roadEdge + 0.42f, Mathf.Abs(l.PitLateral(p)) + PitPieceWidth(l) * 0.5f + 0.42f), false);
            return escape ? (SandOuter(l) + 0.4f + sidewalk, false) : (roadEdge + 0.42f + sidewalk, true);
        }
        foreach (float side in new[] { -1f, 1f })
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                var (li, si) = Lateral(i, side);
                var (lj, sj) = Lateral(j, side);
                if (float.IsNaN(li) || float.IsNaN(lj)) continue;
                var ci = l.Center[i]; var cj = l.Center[j];
                var ai = ci + l.Side[i] * (side * li); var aj = cj + l.Side[j] * (side * lj);
                float yi = ci.Y + l.BankLift(i, side * li) - 0.03f, yj = cj.Y + l.BankLift(j, side * lj) - 0.03f;
                // Granite curb at the foot of the barrier.
                if (si && sj)
                {
                    float c0 = roadEdge - 0.06f, c1 = roadEdge + 0.1f, ch = 0.07f;
                    var p0i = ci + l.Side[i] * (side * c0); var p0j = cj + l.Side[j] * (side * c0);
                    var p1i = ci + l.Side[i] * (side * c1); var p1j = cj + l.Side[j] * (side * c1);
                    float ti = ci.Y + ch, tj = cj.Y + ch;
                    Quad(curbs, new Vector3(p0i.X, ti, p0i.Z), new Vector3(p0j.X, tj, p0j.Z), new Vector3(p1j.X, tj, p1j.Z), new Vector3(p1i.X, ti, p1i.Z));
                    Quad(curbs, new Vector3(p0i.X, ci.Y - 0.02f, p0i.Z), new Vector3(p0j.X, cj.Y - 0.02f, p0j.Z), new Vector3(p0j.X, tj, p0j.Z), new Vector3(p0i.X, ti, p0i.Z));
                }
                // Pavement from the road's edge, under the barrier, to the outer edge of the sidewalk.
                bool pitTaper = side == l.PitSign && (l.PitBlend((double)i / n) > 0 || l.PitBlend((double)j / n) > 0);
                if (!pitTaper)
                {
                    var ei = ci + l.Side[i] * (side * (roadEdge - 0.1f)); var ej = cj + l.Side[j] * (side * (roadEdge - 0.1f));
                    Quad(top, new Vector3(ei.X, yi, ei.Z), new Vector3(ej.X, yj, ej.Z), new Vector3(aj.X, yj, aj.Z), new Vector3(ai.X, yi, ai.Z));
                }
                // The wall, where the ground beyond lies lower than the street.
                var oi = ai + l.Side[i] * side * 0.6f; var oj = aj + l.Side[j] * side * 0.6f;
                float gi = l.TerrainHeight(oi.X, oi.Z), gj = l.TerrainHeight(oj.X, oj.Z);
                if (yi - gi < 0.15f && yj - gj < 0.15f) continue;
                float bi = Mathf.Min(gi, yi) - 0.5f, bj = Mathf.Min(gj, yj) - 0.5f;
                Quad(wall, new Vector3(ai.X, yi, ai.Z), new Vector3(aj.X, yj, aj.Z), new Vector3(aj.X, bj, aj.Z), new Vector3(ai.X, bi, ai.Z));
            }
        var mesh = new ArrayMesh();
        foreach (var (st, mat) in new[] { (wall, (Material)stone), (top, pave), (curbs, granite) })
        {
            st.SetMaterial(mat);
            st.Commit(mesh);
        }
        if (mesh.GetSurfaceCount() > 0)
            root.AddChild(new MeshInstance3D { Name = "RetainingWalls", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    // ---------- Tunnel ----------

    /// <summary>
    /// The tunnel under the seafront hotel: walls on both sides, a ceiling with rows of warm lights, and a
    /// solid outer shell (so overhead cameras don't look into it), built along the racing line.
    /// The hotel sits on top of its first half, apartment towers on the rest.
    /// </summary>
    private static (double From, double To) AddTunnel(Node3D root, TrackLayout l, List<Structure> structures, Dictionary<string, List<Transform3D>> batches)
    {
        double from = MonacoLandmarks.TunnelStart, to = MonacoLandmarks.TunnelEnd;
        int a = l.IndexOf(from), count = (int)(RaceMath.ForwardProgressDistance(from, to) * l.N);
        float half = l.HalfWidth + 0.55f, height = 2.3f, roof = 0.5f;

        var wallMat = new StandardMaterial3D { AlbedoColor = new Color("#bdb6a8"), Roughness = 0.9f };
        var ceilingMat = new StandardMaterial3D { AlbedoColor = new Color("#3d3c3e"), Roughness = 0.9f };
        var shellMat = new StandardMaterial3D { AlbedoColor = new Color("#8f8a80"), Roughness = 0.95f };
        var lightMat = new StandardMaterial3D
        {
            AlbedoColor = new Color("#ffd9a0"), EmissionEnabled = true, Emission = new Color("#ffc878"), EmissionEnergyMultiplier = 3.5f,
        };
        var stWall = new SurfaceTool(); stWall.Begin(Mesh.PrimitiveType.Triangles);
        var stCeil = new SurfaceTool(); stCeil.Begin(Mesh.PrimitiveType.Triangles);
        var stShell = new SurfaceTool(); stShell.Begin(Mesh.PrimitiveType.Triangles);
        var stLight = new SurfaceTool(); stLight.Begin(Mesh.PrimitiveType.Triangles);

        void Quad(SurfaceTool st, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            var n = (p1 - p0).Cross(p3 - p0).Normalized();
            st.SetNormal(n); st.AddVertex(p0); st.SetNormal(n); st.AddVertex(p1); st.SetNormal(n); st.AddVertex(p2);
            st.SetNormal(n); st.AddVertex(p0); st.SetNormal(n); st.AddVertex(p2); st.SetNormal(n); st.AddVertex(p3);
        }

        for (int k = 0; k < count; k++)
        {
            int i = (a + k) % l.N, j = (a + k + 1) % l.N;
            var ci = l.Center[i]; var cj = l.Center[j];
            var si = l.Side[i]; var sj = l.Side[j];
            Vector3 L(Vector3 c, Vector3 s, float lat, float y) => c + s * lat + Vector3.Up * y;
            // inner faces (seen from the road)
            Quad(stWall, L(ci, si, -half, -0.1f), L(cj, sj, -half, -0.1f), L(cj, sj, -half, height), L(ci, si, -half, height));
            Quad(stWall, L(cj, sj, half, -0.1f), L(ci, si, half, -0.1f), L(ci, si, half, height), L(cj, sj, half, height));
            Quad(stCeil, L(ci, si, -half, height), L(cj, sj, -half, height), L(cj, sj, half, height), L(ci, si, half, height));
            // outer shell (walls outside and the roof on top)
            Quad(stShell, L(cj, sj, -half - roof, -0.6f), L(ci, si, -half - roof, -0.6f), L(ci, si, -half - roof, height + roof), L(cj, sj, -half - roof, height + roof));
            Quad(stShell, L(ci, si, half + roof, -0.6f), L(cj, sj, half + roof, -0.6f), L(cj, sj, half + roof, height + roof), L(ci, si, half + roof, height + roof));
            Quad(stShell, L(ci, si, half + roof, height + roof), L(ci, si, -half - roof, height + roof), L(cj, sj, -half - roof, height + roof), L(cj, sj, half + roof, height + roof));
            // two rows of lights under the ceiling
            if (k % 2 == 0)
                foreach (float lat in new[] { -half * 0.55f, half * 0.55f })
                    Quad(stLight, L(ci, si, lat - 0.08f, height - 0.02f), L(ci, si, lat + 0.08f, height - 0.02f), L(cj, sj, lat + 0.08f, height - 0.02f), L(cj, sj, lat - 0.08f, height - 0.02f));
        }
        // portal faces (the strip of wall above the opening at each end)
        foreach (int i in new[] { a, (a + count) % l.N })
        {
            var c = l.Center[i]; var s = l.Side[i];
            Vector3 P(float lat, float y) => c + s * lat + Vector3.Up * y;
            bool entry = i == a;
            var q = new[] { P(-half - roof, height), P(half + roof, height), P(half + roof, height + roof + 0.4f), P(-half - roof, height + roof + 0.4f) };
            if (entry) Quad(stShell, q[1], q[0], q[3], q[2]); else Quad(stShell, q[0], q[1], q[2], q[3]);
        }

        var tunnel = new MeshInstance3D { Name = "Tunnel" };
        var mesh = new ArrayMesh();
        foreach (var (st, mat) in new[] { (stWall, (Material)wallMat), (stCeil, ceilingMat), (stShell, shellMat), (stLight, lightMat) })
        {
            st.SetMaterial(mat);
            st.Commit(mesh);
        }
        tunnel.Mesh = mesh;
        root.AddChild(tunnel);

        // The hotel over the first half, along the bend in 80 m segments; towers over the rest.
        float segment = 80f * MonacoScale;
        float s0 = l.ArcAt(a), s1 = l.ArcAt((a + count) % l.N);
        if (s1 < s0) s1 += l.LapLength;
        float mid = (s0 + s1) / 2;
        float hotelDepth = 28f * MonacoScale;
        for (float s = s0 + segment / 2; s + segment / 2 <= mid + segment * 0.4f; s += 1.5f)
        {
            var (i, _) = l.AtArc(s % l.LapLength);
            var pos = l.Center[i] + l.Side[i] * (-l.PitSign * 1.2f);
            var dir = TrackLayout.DirectionOf(l.Def.Headings[i]);
            // Model: long side along X, road side -Y in Blender (+Z): face it towards the land (inside).
            var z = l.Side[i] * -l.PitSign;
            var basis = new Basis(dir.Cross(Vector3.Up).Dot(z) > 0 ? dir : -dir, Vector3.Up, z).Orthonormalized();
            // Over the tunnel on purpose: only checked against the other segments and buildings.
            if (!FitsAt(l, pos, basis, segment / 2, hotelDepth / 2, 0, land: false)) continue;
            pos.Y = l.Center[i].Y - 0.1f;
            Batch(batches, "hotel_tunnel.glb", new Transform3D(basis, pos));
            _fp.Add(pos, basis.X, segment / 2, hotelDepth / 2);
            structures.Add(new Structure(pos, 0, segment, 4f, false));
            s += segment * 0.9f;
        }
        float towerW = 26f * MonacoScale, towerD = 15f * MonacoScale;
        for (float s = mid + 4f; s < s1 - 4f; s += 1.5f)
        {
            var (i, _) = l.AtArc(s % l.LapLength);
            var z = l.Side[i] * -l.PitSign;
            var pos = l.Center[i] + l.Side[i] * (-l.PitSign * 3.2f);
            var basis = new Basis(Vector3.Up.Cross(z).Normalized(), Vector3.Up, z);
            if (!FitsAt(l, pos, basis, towerW / 2, towerD / 2, 0, land: false)) continue;
            pos.Y = l.Center[i].Y + height + roof - 0.2f;
            Batch(batches, "tower_cream.glb", new Transform3D(basis, pos));
            _fp.Add(pos, basis.X, towerW / 2, towerD / 2);
            structures.Add(new Structure(pos, 0, 9f, 4f, false));
            s += towerW * 0.8f;
        }
        return (from, to);
    }

    // ---------- Landmarks ----------

    private static void AddMonacoLandmarks(Node3D root, TrackLayout l, List<Structure> structures, Dictionary<string, List<Transform3D>> batches)
    {
        float inside = -l.PitSign;
        float kerbside = l.HalfWidth + 0.4f;

        // Monte-Carlo Casino on the inside of Casino Square (towards the sea), its gardens in front.
        PlaceFacing(l, structures, batches, "casino.glb", MonacoLandmarks.Casino, inside, kerbside + 2.2f, 30f, 60f);
        // Hotel de Paris across the square.
        PlaceFacing(l, structures, batches, "hotel_paris.glb", MonacoLandmarks.Casino - 0.012, -inside, kerbside + 1.2f, 14f, 24f);
        PlaceFacing(l, structures, batches, "hotel_paris.glb", MonacoLandmarks.Massenet, -inside, kerbside + 1.2f, 14f, 24f);

        // Swimming pool out on the harbour, between the two pool chicanes.
        if (l.HasWater)
            PlaceFacing(l, structures, batches, "pool_deck.glb", (MonacoLandmarks.PoolEntry + MonacoLandmarks.PoolExit) / 2, l.PitSign, kerbside + TrackLayout.QuayWidth + 0.2f, 30f, 70f, sink: 0.35f);
    }

    /// <summary>
    /// Places a model beside the track at a progress, its front (+Z) facing the road, as close as its whole
    /// footprint allows (moved back step by step until no corner or edge reaches a road, also around bends).
    /// </summary>
    private static void PlaceFacing(TrackLayout l, List<Structure> structures, Dictionary<string, List<Transform3D>> batches,
        string file, double progress, float side, float gap, float depthM, float widthM, float sink = 0)
    {
        float depth = depthM * MonacoScale, width = widthM * MonacoScale;
        float clear = RoadUnit(l) * 0.5f + 0.9f;   // behind the guardrail (road edge + 0.32) with a pavement
        // Try the given spot first, then a little before / after it along the street.
        foreach (double shift in new[] { 0, 0.004, -0.004, 0.008, -0.008, 0.012, -0.012 })
        {
            int i = l.IndexOf(progress + shift);
            for (float extra = 0; extra < 20f; extra += 0.5f)
            {
                var pos = l.Center[i] + l.Side[i] * (side * (gap + extra + depth / 2));
                var basis = FacingRoad(pos, l.Center[i]);
                if (!FitsAt(l, pos, basis, width / 2, depth / 2, clear, land: sink <= 0)) continue;
                pos.Y = sink > 0 ? l.WaterLevel + sink : Mathf.Min(l.Center[i].Y, GroundUnder(l, pos, basis, width / 2, depth / 2)) - 0.05f;
                Batch(batches, file, new Transform3D(basis, pos));
                _fp.Add(pos, basis.X, width / 2, depth / 2);
                structures.Add(new Structure(pos, 0, Mathf.Max(depth, width) * 0.85f, 4f, false));
                return;
            }
        }
    }

    /// <summary>Is this side of the track at this progress inside a run-off area?</summary>
    private static bool InEscape(TrackLayout l, double p, float side) =>
        l.Def.EscapeZones.Any(z => RaceMath.ProgressInRange(p, z.EntryProgress - 0.01, z.ExitProgress + 0.01) && l.EscapeSign(z) == side);

    private static Vector3 FlatY(this Vector3 v) => new(v.X, 0, v.Z);

    private static void Batch(Dictionary<string, List<Transform3D>> batches, string file, Transform3D t)
    {
        if (!batches.TryGetValue(file, out var list)) batches[file] = list = new List<Transform3D>();
        list.Add(t);
    }

    // ---------- Buildings ----------

    /// <summary>
    /// Fills both sides of every street with buildings, front to the road and shoulder to shoulder, with
    /// a second row of taller blocks behind (Monaco climbs the hill in tiers). Kept off the water, the pit
    /// lane, the tunnel stretch (the hotel is there), other parts of the circuit and placed landmarks.
    /// Belle-epoque blocks in La Condamine and around the Casino, towers towards Portier and the sea.
    /// </summary>
    private static void AddStreetBuildings(TrackLayout l, List<Structure> structures, Dictionary<string, List<Transform3D>> batches,
        SeededRandom rng, double tunnelFrom, double tunnelTo)
    {
        var pit = l.Def.PitLane;
        float kerbside = l.HalfWidth + 0.35f + 1.5f;   // barrier and pavement (room for the chase camera)

        BuildingModel Pick(double progress, int row)
        {
            bool towersZone = RaceMath.ProgressInRange(progress, MonacoLandmarks.MirabeauBas - 0.02, MonacoLandmarks.Chicane + 0.03);
            if (row > 0 && rng.Next() < (towersZone ? 0.75 : 0.35)) return Towers[(int)(rng.Next() * Towers.Length) % Towers.Length];
            if (towersZone && rng.Next() < 0.4) return Towers[(int)(rng.Next() * Towers.Length) % Towers.Length];
            return Classic[(int)(rng.Next() * Classic.Length) % Classic.Length];
        }

        for (int row = 0; row < 3; row++)
        foreach (float side in new[] { -1f, 1f })
        {
            float s = (float)rng.Next() * 4f;
            while (s < l.LapLength)
            {
                var (i, _) = l.AtArc(s);
                double p = (double)i / l.N;
                if (RaceMath.ProgressInRange(p, tunnelFrom - 0.005, tunnelTo + 0.003)) { s += 3f; continue; }
                bool pitSide = side == l.PitSign && RaceMath.ProgressInRange(p, pit.EntryProgress - 0.01, pit.ExitProgress + 0.01);
                var model = Pick(p, row);
                float w = model.Width * MonacoScale, d = model.Depth * MonacoScale;
                float runoff = InEscape(l, p, side) ? SandOuter(l) + 1.2f - kerbside : 0;
                float gap = Mathf.Max(0, runoff) + kerbside + (pitSide ? l.PitLaneOffset + 3.4f - l.HalfWidth : 0) + row * (5.5f + (float)rng.Next() * 3f) + d / 2;
                var pos = l.Center[i] + l.Side[i] * (side * gap);
                var basis = FacingRoad(pos, l.Center[i]);
                if (!FitsAt(l, pos, basis, w / 2, d / 2, kerbside - 0.2f)) { s += 2f; continue; }
                pos.Y = Mathf.Min(GroundUnder(l, pos, basis, w / 2, d / 2), l.Center[i].Y) - 0.05f;
                // The front row frames the track and casts shadows on it; the rows behind don't need to.
                Batch(row == 0 ? batches : _noShadow, row >= 2 ? FarFile(model) : model.File, new Transform3D(basis, pos));
                _fp.Add(pos, basis.X, w / 2, d / 2);
                structures.Add(new Structure(pos, 0, Mathf.Max(w, d), 4f, false));
                s += w + 0.25f + (float)rng.Next() * 0.6f;
            }
        }
    }

    /// <summary>
    /// The blocks between the streets: a jittered grid over the land up to ~50 units from the circuit,
    /// each building turned to the nearest street, taller towards the hill and the sea front.
    /// </summary>
    private static void AddCityFill(TrackLayout l, List<Structure> structures, Dictionary<string, List<Transform3D>> batches, SeededRandom rng)
    {
        var origin = l.TerrainOrigin;
        var grid = l.TerrainGrid;
        float w = grid.GetLength(0) * l.TerrainCellSize, h = grid.GetLength(1) * l.TerrainCellSize;
        const float cell = 6f;
        for (float gx = 0; gx < w; gx += cell)
        for (float gz = 0; gz < h; gz += cell)
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var pos = new Vector3(origin.X + gx + (float)rng.Next() * cell, 0, origin.Z + gz + (float)rng.Next() * cell);
            int best = 0; float bestD = float.MaxValue;
            for (int i = 0; i < l.N; i += 3)
            {
                float d = (l.Center[i] - pos).FlatY().LengthSquared();
                if (d < bestD) { bestD = d; best = i; }
            }
            float dist = Mathf.Sqrt(bestD);
            if (dist < l.HalfWidth + 4f || dist > 50f) break;
            var model = dist > 30f && rng.Next() < 0.45 ? Towers[(int)(rng.Next() * Towers.Length) % Towers.Length]
                : Classic[(int)(rng.Next() * Classic.Length) % Classic.Length];
            float bw = model.Width * MonacoScale, bd = model.Depth * MonacoScale;
            var basis = FacingRoad(pos, l.Center[best]);
            if (!FitsAt(l, pos, basis, bw / 2, bd / 2, l.HalfWidth + 2.2f)) continue;
            pos.Y = GroundUnder(l, pos, basis, bw / 2, bd / 2) - 0.05f;
            Batch(_noShadow, FarFile(model), new Transform3D(basis, pos));
            _fp.Add(pos, basis.X, bw / 2, bd / 2);
            break;
        }
    }

    // ---------- Harbour ----------

    /// <summary>Superyachts moored stern-to along the harbour quays (Tabac to La Rascasse), more anchored
    /// out in the harbour and small motor boats between.</summary>
    /// <summary>Boats are a little smaller than the buildings' scale so the harbour isn't all hull.</summary>
    /// <summary>Yachts moored elsewhere than at Monaco: one model at the given places.</summary>
    internal static void AddFleet(Node3D root, string model, float scale, List<Transform3D> places) =>
        AddMultiChunked(root, model, scale, places, 60, castShadow: false);

    private const float YachtScale = 0.27f;

    private static void AddYachts(Node3D yachtRoot, TrackLayout l, List<Structure> structures, SeededRandom rng)
    {
        if (!l.HasWater) return;
        // A marina's yachts at Yas, not Monaco's superyachts: those stood over the track like buildings.
        float size = IsYasMarina(l.Def) ? YachtScale * 0.62f : YachtScale;
        var models = new[] { ("yacht_large.glb", 70f, 12.6f), ("yacht_medium.glb", 48f, 8.6f), ("yacht_dark.glb", 56f, 10f), ("boat_white.glb", 14f, 4f), ("boat_navy.glb", 14f, 4f) };
        var placed = new List<(Vector3 P, float R)>();
        foreach (var st in structures) placed.Add((st.Position, st.Size * 0.5f));
        // The run-off at the chicane reaches past the quay: its barrier line is off limits too.
        foreach (var z in l.Def.EscapeZones)
        {
            float zside = l.EscapeSign(z);
            int zi = l.IndexOf(z.EntryProgress - 0.01), zn = (int)(RaceMath.ForwardProgressDistance(z.EntryProgress - 0.01, z.ExitProgress + 0.01) * l.N);
            for (int k = 0; k <= zn; k++)
            {
                int i = (zi + k) % l.N;
                placed.Add((l.Center[i] + l.Side[i] * (zside * (SandOuter(l) + 0.3f)), 1.0f));
            }
        }
                var yachts = new Dictionary<string, List<Transform3D>>();

        // Each boat is a row of circles along its hull; boats may not overlap or touch the quay.
        var hulls = new List<(Vector3 P, float R)>();
        bool Try(Vector3 pos, Vector3 bow, (string File, float Len, float Beam) m)
        {
            float len = m.Len * size, beam = m.Beam * size;
            var circles = new List<(Vector3 P, float R)>();
            // Bow and stern tips must be in open water too (the circles stop short of them).
            foreach (float end in new[] { -0.5f, 0.5f })
            {
                var tip = pos + bow * (end * len);
                if (l.WaterDistance(tip.X, tip.Z) < 0.4f) return false;
            }
            int parts = Mathf.Max(2, Mathf.CeilToInt(len / beam));
            for (int k = 0; k < parts; k++)
            {
                var q = pos + bow * ((k + 0.5f) / parts - 0.5f) * len;
                if (l.WaterDistance(q.X, q.Z) < beam * 0.5f + 0.3f) return false;
                circles.Add((q, beam * 0.62f));
            }
            foreach (var c in circles)
            {
                foreach (var (p, r) in hulls)
                    if (p.DistanceSquaredTo(c.P) < (r + c.R) * (r + c.R)) return false;
                foreach (var (p, r) in placed)
                    if (p.DistanceSquaredTo(c.P) < (r + c.R) * (r + c.R)) return false;
            }
            var basis = new Basis(bow, Vector3.Up, bow.Cross(Vector3.Up)).Orthonormalized();
            pos.Y = l.WaterLevel;
            Batch(yachts, m.File, new Transform3D(basis, pos));
            hulls.AddRange(circles);
            return true;
        }

        // Stern-to the quay, every few metres along the harbour stretch.
        var moorings = l.Moorings;
        float waterSide = l.Waterfront!.Value.Side;
        int from = l.IndexOf(moorings.From), count = (int)(RaceMath.ForwardProgressDistance(moorings.From, moorings.To) * l.N);
        for (int k = 0; k < count; k += 1)
        {
            int i = (from + k) % l.N;
            var m = models[(int)(rng.Next() * 3) % 3];
            var outward = l.Side[i] * waterSide;
            float len = m.Item2 * size;
            var pos = l.Center[i] + outward * (l.QuayEdge(i) + 0.5f + len / 2);
            Try(pos, outward, m);
        }
        // Anchored out in the harbour and the bay.
        var origin = l.TerrainOrigin;
        var grid = l.TerrainGrid;
        float w = grid.GetLength(0) * l.TerrainCellSize, h = grid.GetLength(1) * l.TerrainCellSize;
        for (int attempt = 0, anchored = 0; attempt < 700 && anchored < 45; attempt++)
        {
            var pos = new Vector3(origin.X + (float)rng.Next() * w, 0, origin.Z + (float)rng.Next() * h);
            float out_ = l.WaterDistance(pos.X, pos.Z);
            if (out_ < 5f || out_ > 32f) continue;
            float yaw = (float)rng.Next() * Mathf.Tau;
            var bow = new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));
            if (Try(pos, bow, models[(int)(rng.Next() * models.Length) % models.Length])) anchored++;
        }
        foreach (var (file, list) in yachts) AddMultiChunked(yachtRoot, MonacoDir + file, size, list, 24, castShadow: false);
    }

    /// <summary>Palms along the quays and the boulevards.</summary>
    private static void AddPalms(Node3D root, TrackLayout l, List<Structure> structures, SeededRandom rng)
    {
        string tall = NatureKit + "tree_palmDetailedTall.glb", shortPalm = NatureKit + "tree_palmDetailedShort.glb";
        var tallList = new List<Transform3D>();
        var shortList = new List<Transform3D>();
        foreach (float side in new[] { -1f, 1f })
        for (float s = 0; s < l.LapLength; s += 6f)
        {
            var (i, _) = l.AtArc(s);
            double p = (double)i / l.N;
            if (RaceMath.ProgressInRange(p, MonacoLandmarks.TunnelStart - 0.005, MonacoLandmarks.TunnelEnd + 0.005)) continue;
            bool quay = side == l.PitSign && l.HasWater && RaceMath.ProgressInRange(p, MonacoLandmarks.HarbourStart, MonacoLandmarks.HarbourEnd);
            // Beyond the guardrail with the fronds clear of the road (the canopy is ~1.2 wide); none in the run-off.
            if (InEscape(l, p, side)) continue;
            float lateral = l.HalfWidth + 0.35f + (quay ? TrackLayout.QuayWidth * 0.7f : 2.0f);
            var pos = l.Center[i] + l.Side[i] * (side * lateral);
            // Clear of every part of the circuit (hairpin infields are narrow), not only the street it lines.
            if (l.DistanceSqToLine(pos, 1) < (lateral - 0.05f) * (lateral - 0.05f)) continue;
            if (_fp.Contains(pos, 0.8f)) continue;
            if (!quay && rng.Next() < 0.55) continue;      // boulevards: here and there
            if (!quay && l.HasWater && l.WaterDistance(pos.X, pos.Z) > -0.3f) continue;
            pos.Y = quay ? l.Center[i].Y - 0.04f : l.TerrainHeight(pos.X, pos.Z);
            float yaw = (float)rng.Next() * Mathf.Tau;
            // On the narrow quay a smaller palm, so its fronds stay over the quay and not the road.
            var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * (quay ? 0.62f : 1f));
            var t = new Transform3D(basis, pos);
            (rng.Next() < 0.6 ? tallList : shortList).Add(t);
        }
        AddMultiChunked(root, tall, 2.5f, tallList, castShadow: false);
        AddMultiChunked(root, shortPalm, 2.3f, shortList, castShadow: false);
    }
}
