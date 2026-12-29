using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The cloth over a car waiting to be presented: draped on whatever model it covers (the highest point of the car on a
/// grid, hanging down to the floor), in the team colour. <see cref="Pull"/> takes it off towards the back.
/// </summary>
public partial class CarCover : MeshInstance3D
{
    private const string Code = @"
shader_type spatial;
render_mode cull_disabled;
uniform vec3 tint : source_color;
uniform float pull = 0.0;
uniform float back = -1.0;
uniform float span = 2.0;
void vertex() {
    // u: 0 at the back, 1 at the nose. The cloth gathers behind the edge that is being pulled.
    float u = UV.x, edge = 1.0 - pull * 1.05;
    float over = max(u - edge, 0.0);
    VERTEX.z = back + min(u, max(edge, 0.0)) * span + over * 0.05 * sin(u * 90.0);
    VERTEX.y = VERTEX.y * (1.0 - 0.35 * smoothstep(0.0, 0.3, over)) + 0.12 * smoothstep(0.0, 0.12, over) * (0.6 + 0.4 * sin(u * 60.0 + UV.y * 25.0));
    VERTEX.y *= 1.0 - smoothstep(0.82, 1.0, pull);
}
void fragment() {
    float fold = 0.92 + 0.08 * sin(UV.x * 55.0 + sin(UV.y * 18.0) * 2.0);
    ALBEDO = tint * fold;
    ROUGHNESS = 0.42;
    SPECULAR = 0.6;
    RIM = 0.35;
    RIM_TINT = 0.6;
}";

    private readonly ShaderMaterial _cloth = new() { Shader = new Shader { Code = Code } };

    /// <summary>0 = covered, 1 = off.</summary>
    public float Pull { set { _cloth.SetShaderParameter("pull", value); Visible = value < 1; } }

    /// <summary>The last cloth made: a page built again (a tap, a refresh) doesn't work it out again.</summary>
    private static (string Key, ArrayMesh Mesh, float Back, float Span)? _last;

    /// <param name="key">What car it is (team and parts): the same key, the same cloth.</param>
    public CarCover(Node3D car, string key, Color tint)
    {
        if (_last?.Key != key) _last = Drape(car, key);
        var cloth = _last!.Value;
        Mesh = cloth.Mesh;
        MaterialOverride = _cloth;
        _cloth.SetShaderParameter("tint", tint);
        _cloth.SetShaderParameter("back", cloth.Back);
        _cloth.SetShaderParameter("span", cloth.Span);
        ExtraCullMargin = 1;
        Pull = 0;
    }

    private static (string, ArrayMesh, float, float) Drape(Node3D car, string key)
    {
        const int along = 64, across = 34;
        const float room = 0.16f, cell = 0.05f;
        var pieces = new List<(Vector3[] Faces, Transform3D At)>();
        Vector3 low = Vector3.One * 1e6f, high = -low;
        void Walk(Node n, Transform3D at)
        {
            if (n is Node3D { Visible: false }) return;
            var here = n is Node3D s && n != car ? at * s.Transform : at;
            if (n is MeshInstance3D { Mesh: { } mesh })
            {
                pieces.Add((mesh.GetFaces(), here));
                var box = here * mesh.GetAabb();
                (low, high) = (low.Min(box.Position), high.Max(box.End));
            }
            foreach (var child in n.GetChildren()) Walk(child, here);
        }
        Walk(car, Transform3D.Identity);
        float x0 = low.X - room, x1 = high.X + room, z0 = low.Z - room, z1 = high.Z + room;
        // The car's highest point over each cell of the floor.
        var h = new float[along + 1, across + 1];
        void Touch(Vector3 p)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt((p.Z - z0) / (z1 - z0) * along), 0, along), j = Mathf.Clamp(Mathf.RoundToInt((p.X - x0) / (x1 - x0) * across), 0, across);
            h[i, j] = Mathf.Max(h[i, j], p.Y + 0.02f);
        }
        foreach (var (faces, at) in pieces)
        {
            // Fine meshes have many faces per cell: a few of the small ones are enough.
            int skip = Mathf.Max(1, faces.Length / 3 / 6000), k = 0;
            for (int t = 0; t + 2 < faces.Length; t += 3, k++)
            {
                float edge = Mathf.Max(faces[t].DistanceSquaredTo(faces[t + 1]), Mathf.Max(faces[t + 1].DistanceSquaredTo(faces[t + 2]), faces[t + 2].DistanceSquaredTo(faces[t])));
                bool small = edge < cell * cell;
                if (small && k % skip != 0) continue;
                var a = at * faces[t];
                if (small) { Touch(a); continue; }
                var (b, c) = (at * faces[t + 1], at * faces[t + 2]);
                // All over the large ones (the nose, the floor).
                int cuts = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(edge) / cell), 1, 50);
                for (int u = 0; u <= cuts; u++) for (int v = 0; v <= cuts - u; v++) Touch(a + (b - a) * u / cuts + (c - a) * v / cuts);
            }
        }
        // It hangs from the high points: no steeper than cloth falls.
        float dz = (z1 - z0) / along, dx = (x1 - x0) / across;
        const float steep = 1.5f;
        for (int pass = 0; pass < 3; pass++)
        {
            for (int i = 0; i <= along; i++) for (int j = 0; j <= across; j++)
                {
                    if (i > 0) h[i, j] = Mathf.Max(h[i, j], h[i - 1, j] - steep * dz);
                    if (j > 0) h[i, j] = Mathf.Max(h[i, j], h[i, j - 1] - steep * dx);
                }
            for (int i = along; i >= 0; i--) for (int j = across; j >= 0; j--)
                {
                    if (i < along) h[i, j] = Mathf.Max(h[i, j], h[i + 1, j] - steep * dz);
                    if (j < across) h[i, j] = Mathf.Max(h[i, j], h[i, j + 1] - steep * dx);
                }
        }
        for (int pass = 0; pass < 2; pass++)
        {
            var was = (float[,])h.Clone();
            for (int i = 1; i < along; i++) for (int j = 1; j < across; j++)
                    h[i, j] = Mathf.Max(was[i, j] * 0.5f + (was[i - 1, j] + was[i + 1, j] + was[i, j - 1] + was[i, j + 1]) * 0.125f, was[i, j] - 0.01f);
        }
        // Wide of whatever is under it: the wing's edges and the halo mustn't come through.
        var tight = (float[,])h.Clone();
        for (int i = 0; i <= along; i++) for (int j = 0; j <= across; j++)
                for (int a = Mathf.Max(0, i - 1); a <= Mathf.Min(along, i + 1); a++) for (int b = Mathf.Max(0, j - 1); b <= Mathf.Min(across, j + 1); b++)
                        h[i, j] = Mathf.Max(h[i, j], tight[a, b] + 0.04f);
        var st = new SurfaceTool();
        st.Begin(Godot.Mesh.PrimitiveType.Triangles);
        for (int i = 0; i <= along; i++) for (int j = 0; j <= across; j++)
            {
                bool hem = i == 0 || j == 0 || i == along || j == across;
                st.SetUV(new Vector2(i / (float)along, j / (float)across));
                st.AddVertex(new Vector3(x0 + j * dx, hem ? 0 : h[i, j] + 0.004f * Mathf.Sin(i * 1.7f + j * 0.9f), z0 + i * dz));
            }
        int w = across + 1;
        for (int i = 0; i < along; i++) for (int j = 0; j < across; j++)
            {
                int a = i * w + j;
                foreach (int k in new[] { a, a + w, a + 1, a + 1, a + w, a + w + 1 }) st.AddIndex(k);
            }
        st.GenerateNormals();
        return (key, st.Commit(), z0, z1 - z0);
    }
}
