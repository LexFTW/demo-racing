using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Nothing floats: what stands beside the track is placed at the road's height, but the ground there is a little
/// lower, or falls away. Once the scenery is final, the loose pieces (billboards, flags, braking boards, LED
/// panels, marshals) come down to the ground that is really drawn under them.
/// </summary>
public static partial class TrackBuilder
{
    /// <summary>Meshes one can stand on.</summary>
    private static readonly string[] Soils = { "Ground", "Circuit", "Embankments", "Foundations", "Fields", "Pista" };
    private static readonly string[] Loose = { "billboard", "flagGreen", "flagRed", "flagTankco", "bannerTower" };
    /// <summary>More than this below is not a gap but something meant to be up there.</summary>
    private const float MaxDrop = 1.2f;

    /// <summary>The drawn ground around a set of places: only the triangles near them are kept.</summary>
    private sealed class SoilProbe
    {
        private const float Cell = 4f;
        private readonly Dictionary<(int, int), List<(Vector3 A, Vector3 B, Vector3 C)>> _cells = new();
        private static (int, int) Key(float x, float z) => (Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell));

        public SoilProbe(IEnumerable<Vector3> places)
        {
            foreach (var p in places)
            {
                var (x, z) = Key(p.X, p.Z);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++) _cells.TryAdd((x + dx, z + dz), new());
            }
        }

        public void Add(Mesh mesh, Transform3D t)
        {
            var f = mesh.GetFaces();
            for (int i = 0; i + 2 < f.Length; i += 3)
            {
                Vector3 a = t * f[i], b = t * f[i + 1], c = t * f[i + 2];
                var (x0, z0) = Key(Mathf.Min(a.X, Mathf.Min(b.X, c.X)), Mathf.Min(a.Z, Mathf.Min(b.Z, c.Z)));
                var (x1, z1) = Key(Mathf.Max(a.X, Mathf.Max(b.X, c.X)), Mathf.Max(a.Z, Mathf.Max(b.Z, c.Z)));
                if ((x1 - x0) * (z1 - z0) > 4000) continue;                          // the backdrop's huge sheets
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                        if (_cells.TryGetValue((x, z), out var list)) list.Add((a, b, c));
            }
        }

        /// <summary>How far under this point the ground is (0 if it is on it, in it, or there is none within reach).</summary>
        public float Gap(Vector3 p)
        {
            if (!_cells.TryGetValue(Key(p.X, p.Z), out var list)) return 0;
            float gap = float.MaxValue;
            foreach (var (a, b, c) in list)
            {
                float d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
                if (Mathf.Abs(d) < 1e-7f) continue;
                float u = ((b.Z - c.Z) * (p.X - c.X) + (c.X - b.X) * (p.Z - c.Z)) / d;
                float w = ((c.Z - a.Z) * (p.X - c.X) + (a.X - c.X) * (p.Z - c.Z)) / d;
                if (u < -1e-3f || w < -1e-3f || u + w > 1.001f) continue;
                gap = Mathf.Min(gap, Mathf.Max(0, p.Y - (a.Y * u + b.Y * w + c.Y * (1 - u - w))));
            }
            return gap > MaxDrop ? 0 : gap;
        }
    }

    /// <summary>
    /// Brings the loose pieces of <paramref name="scenery"/> and the track signs of <paramref name="root"/> down to the
    /// ground of <paramref name="scenery"/>, and returns that ground for what is still to be placed at <paramref name="later"/>.
    /// </summary>
    private static SoilProbe Settle(Node3D scenery, Node3D root, IEnumerable<Vector3> later)
    {
        var soil = new List<(Mesh Mesh, Transform3D At)>();
        var loose = new List<(MeshInstance3D Node, Transform3D Parent)>();
        void Walk(Node n, Transform3D parent, bool sign)
        {
            var t = n is Node3D n3 ? parent * n3.Transform : parent;
            string name = n.Name;
            sign |= name is "BrakingBoards" or "ModeBoards";
            if (n is MeshInstance3D { Mesh: not null } mi)
            {
                if (Soils.Any(name.StartsWith)) soil.Add((mi.Mesh, t));
                else if (sign || Loose.Any(name.Contains)) loose.Add((mi, parent));
            }
            foreach (var c in n.GetChildren()) Walk(c, t, sign);
        }
        Walk(scenery, Transform3D.Identity, false);
        if (scenery != root)
            foreach (var signs in root.GetChildren().Where(c => c.Name == "BrakingBoards" || c.Name == "ModeBoards")) Walk(signs, Transform3D.Identity, true);

        var probe = new SoilProbe(loose.Select(l => (l.Parent * l.Node.Transform).Origin).Concat(later));
        foreach (var (mesh, at) in soil) probe.Add(mesh, at);
        var feet = new Dictionary<Mesh, Vector3[]>();
        foreach (var (node, parent) in loose)
        {
            if (!feet.TryGetValue(node.Mesh, out var low))
            {
                // The points it stands on.
                var all = node.Mesh.GetFaces();
                float bottom = all.Length > 0 ? all.Min(v => v.Y) : 0, reach = node.Mesh.GetAabb().Size.Y * 0.02f + 1e-4f;
                feet[node.Mesh] = low = all.Where(v => v.Y <= bottom + reach).Distinct().Take(32).ToArray();
            }
            var world = parent * node.Transform;
            // Down until its highest foot touches (the others go into the slope).
            float gap = low.Length > 0 ? low.Max(v => probe.Gap(world * v)) : 0;
            if (gap > 0.01f) node.Position += parent.Basis.Inverse() * (Vector3.Down * gap);
        }
        return probe;
    }
}
