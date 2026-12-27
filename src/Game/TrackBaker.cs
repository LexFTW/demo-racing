using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Bakes a circuit's generated scenery to a glTF file for retouching in Blender, and checks a retouched one
/// against the layout the race runs on. Command line (desktop, from the project folder):
/// <code>
/// godot --path . -- --bake-track=monaco-circuit                # writes assets/tracks/baked/monaco-circuit.glb (needs a window, not --headless)
/// godot --path . -- --bake-track=monaco-circuit --bake-out=/tmp/monaco.glb   # somewhere else (tools/blender/tracks/regenerar.sh)
/// godot --headless --path . -- --check-baked=monaco-circuit     # lists anything standing on the track or pit lane
/// </code>
/// The game loads the baked file instead of generating that scenery (TrackBuilder.UseBakedScenery) once
/// Godot has imported it. Delete the file to go back to the generated circuit.
/// </summary>
public static class TrackBaker
{
    /// <summary>Runs a bake or check if the command line asks for one; true if it did (the game then quits).</summary>
    public static bool Run(Node host)
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string key) => args.FirstOrDefault(a => a.StartsWith($"--{key}="))?.Split('=', 2)[1];
        if (Arg("bake-track") is { } bake)
        {
            int code = Bake(host, bake, Arg("bake-out"));
            host.GetTree().Quit(code);
            return true;
        }
        if (Arg("dump-guides") is { } guides)
        {
            host.GetTree().Quit(DumpGuides(guides, Arg("out") ?? $"/tmp/{guides}.guides.json"));
            return true;
        }
        if (Arg("check-baked") is { } check)
        {
            int problems = Check(check);
            host.GetTree().Quit(problems == 0 ? 0 : 1);
            return true;
        }
        return false;
    }

    /// <summary>Generates the circuit and writes its static scenery (everything tagged "bake") to the baked path.</summary>
    public static int Bake(Node host, string trackId, string? outPath = null)
    {
        // Multimesh instances live in the rendering server: without one (--headless) they all export at the
        // origin. Bake with a window (it closes by itself).
        if (DisplayServer.GetName() == "headless")
        {
            GD.Print("[bake] run without --headless: the instanced scenery needs the renderer to be exported");
            return 1;
        }
        var layout = new TrackLayout(TrackLibrary.Get(trackId));
        var world = TrackBuilder.Build(layout, useBaked: false);
        // One node per group (they become collections in Blender), and readable names for the instanced pieces.
        var scenery = new Node3D { Name = trackId };
        var groups = new Dictionary<string, Node3D>();
        foreach (var child in world.GetChildren().Where(c => c.HasMeta("bake")).ToList())
        {
            string group = child.HasMeta("bake_group") ? (string)child.GetMeta("bake_group") : "Escenario";
            if (!groups.TryGetValue(group, out var holder))
            {
                holder = new Node3D { Name = group };
                groups[group] = holder;
                scenery.AddChild(holder);
            }
            world.RemoveChild(child);
            holder.AddChild(child);
        }
        NameInstances(scenery);
        // Reference for Blender only (never exported back): the water, whose shader stays generated in the game.
        foreach (var water in world.GetChildren().OfType<MeshInstance3D>().Where(m => m.Name == "Water"))
        {
            var reference = new Node3D { Name = "Referencia" };
            scenery.AddChild(reference);
            reference.AddChild(new MeshInstance3D
            {
                Name = "Agua",
                Mesh = water.Mesh,
                Transform = water.Transform,
                MaterialOverride = new StandardMaterial3D { ResourceName = "Agua", AlbedoColor = new Color(0.2f, 0.45f, 0.75f) },
            });
        }
        // And the ground of the paddock the game builds there (see Paddock), to dress around it.
        if (world.FindChild("PaddockF1", true, false)?.FindChild("Pavement", true, false) is MeshInstance3D paddock)
        {
            var reference = scenery.GetNodeOrNull<Node3D>("Referencia") ?? new Node3D { Name = "Referencia" };
            if (reference.GetParent() == null) scenery.AddChild(reference);
            reference.AddChild(new MeshInstance3D { Name = "SueloPaddock", Mesh = paddock.Mesh, MaterialOverride = paddock.MaterialOverride });
            if (paddock.GetParent().FindChild("Marina", true, false) is MeshInstance3D marina)
                reference.AddChild(new MeshInstance3D { Name = "SueloPaddockPuerto", Mesh = marina.Mesh, Transform = marina.Transform, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("#2a7f95") } });
        }
        host.AddChild(scenery);
        var doc = new GltfDocument();
        var state = new GltfState();
        var err = doc.AppendFromScene(scenery, state);
        string path = outPath ?? ProjectSettings.GlobalizePath(TrackBuilder.BakedPath(trackId));
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        if (err == Error.Ok) err = doc.WriteToFilesystem(state, path);
        GD.Print(err == Error.Ok ? $"[bake] {trackId}: wrote {path}" : $"[bake] {trackId}: failed ({err})");
        world.Free();
        return err == Error.Ok ? 0 : 1;
    }

    /// <summary>
    /// Writes what a circuit built by hand in Blender has to line up with (tools/blender/tracks/bahrain): the
    /// race's own line, road, pit lane, run-offs, grid slots and ground, in world coordinates (x, height, z).
    /// </summary>
    public static int DumpGuides(string trackId, string path)
    {
        var l = new TrackLayout(TrackLibrary.Get(trackId));
        var def = l.Def;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string F(float v) => v.ToString("0.####", inv);
        string V(Vector3 v) => $"[{F(v.X)},{F(v.Y)},{F(v.Z)}]";
        var sb = new System.Text.StringBuilder();
        sb.Append($"{{\"id\":\"{trackId}\",\"halfWidth\":{F(l.HalfWidth)},\"kerbWidth\":{F(TrackLayout.KerbWidth)},");
        sb.Append($"\"pitLaneWidth\":{F(TrackLayout.PitLaneWidth)},\"pitLaneOffset\":{F(l.PitLaneOffset)},\"pitSign\":{F(l.PitSign)},");
        sb.Append($"\"lapLength\":{F(l.LapLength)},\"pit\":[{def.PitLane.EntryProgress.ToString(inv)},{def.PitLane.ExitProgress.ToString(inv)}],");
        sb.Append("\"samples\":[");
        for (int i = 0; i < l.N; i++)
        {
            double p = (double)i / l.N;
            if (i > 0) sb.Append(',');
            sb.Append($"{{\"c\":{V(l.Center[i])},\"s\":{V(l.Side[i])},\"pit\":{F(l.PitLateral(p))},\"k\":{F(l.CurvatureAt(i))},\"clr\":{F(Mathf.Min(l.ClearanceAt(i), 999))}}}");
        }
        sb.Append("],\"escapes\":[");
        sb.Append(string.Join(",", def.EscapeZones.Select(z => $"[{z.EntryProgress.ToString(inv)},{z.ExitProgress.ToString(inv)},{F(l.EscapeSign(z))}]")));
        sb.Append("],\"drs\":[");
        sb.Append(string.Join(",", def.DrsZones.Select(z => $"[{z.Start.ToString(inv)},{z.End.ToString(inv)}]")));
        // Grid slots as RaceGrid lines the cars up (and GridMarkings paints them): staggered, nose at "p".
        double laneUnits = Math.Min(Math.Max(def.TrackWidth * 0.3, DemoRacing.Simulation.TrafficModel.CarWidth + 1), def.TrackWidth / 2 + 1);
        float lane = (float)laneUnits * TrackLayout.Scale;
        float slotArc = (float)(TrackLibrary.GridSlotUnits(def.Id) / def.Length) * l.LapLength;
        sb.Append("],\"grid\":[");
        int slots = DemoRacing.Domain.Teams.All.Count * 2;
        for (int k = 0; k < slots; k++)
        {
            float s = -k * slotArc;
            float x = (k % 2 == 0 ? 1 : -1) * lane;
            var a = l.PointAt(s, x);
            var b = l.PointAt(s + 0.5f, x);
            if (k > 0) sb.Append(',');
            sb.Append($"{{\"p\":{V(a)},\"f\":{V((b - a).Normalized())}}}");
        }
        var grid = l.TerrainGrid;
        int w = grid.GetLength(0), h = grid.GetLength(1);
        sb.Append($"],\"terrain\":{{\"origin\":{V(l.TerrainOrigin)},\"cell\":{F(l.TerrainCellSize)},\"w\":{w},\"h\":{h},\"heights\":[");
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                sb.Append(z == 0 && x == 0 ? "" : ",").Append(F(grid[x, z]));
        sb.Append("]}}");
        System.IO.File.WriteAllText(path, sb.ToString());
        GD.Print($"[guides] {trackId}: {l.N} samples, {slots} grid slots, terrain {w}x{h} -> {path}");
        return 0;
    }

    /// <summary>Multimeshes are named after their mesh (the kit piece they repeat) instead of the node type.</summary>
    private static void NameInstances(Node node)
    {
        foreach (var c in node.GetChildren()) NameInstances(c);
        if (node is MultiMeshInstance3D mmi && mmi.Multimesh?.Mesh is { } mesh)
        {
            string name = !string.IsNullOrEmpty(mesh.ResourceName) ? mesh.ResourceName
                : !string.IsNullOrEmpty(mesh.ResourcePath) ? System.IO.Path.GetFileNameWithoutExtension(mesh.ResourcePath.Split("::")[0])
                : node.GetParent()?.Name + "_piezas";
            if (name.EndsWith("_Mesh")) name = name[..^5];
            node.Name = name.ValidateNodeName();
        }
    }

    /// <summary>
    /// Reads the baked file and reports every object standing where cars drive: on the road between its edges or
    /// on the pit lane, from just above the asphalt up to car height (a building nudged onto the street, a wall
    /// across the pit exit). Big merged surfaces (ground, asphalt, kerbs) are left out. Returns the number found.
    /// </summary>
    public static int Check(string trackId)
    {
        string path = ProjectSettings.GlobalizePath(TrackBuilder.BakedPath(trackId));
        var doc = new GltfDocument();
        var state = new GltfState();
        if (doc.AppendFromFile(path, state) != Error.Ok) { GD.Print($"[check] {trackId}: can't read {path}"); return 1; }
        var scene = doc.GenerateScene(state);
        var layout = new TrackLayout(TrackLibrary.Get(trackId));
        float pitHalf = TrackLayout.PitLaneWidth * 0.5f;
        // Each object as an oriented box: its mesh's bounds in its own space and its transform.
        var boxes = new List<(string Name, Aabb Local, Transform3D Inverse, Aabb World)>();
        void Walk(Node n, Transform3D parent)
        {
            var t = n is Node3D n3 ? parent * n3.Transform : parent;
            if (n is MeshInstance3D mi && mi.Mesh != null)
            {
                var local = mi.Mesh.GetAabb();
                var world = t * local;
                if (world.Size.X < 60 && world.Size.Z < 60 && t.Basis.Determinant() != 0) boxes.Add((mi.Name, local, t.AffineInverse(), world));
            }
            foreach (var c in n.GetChildren()) Walk(c, t);
        }
        Walk(scene, Transform3D.Identity);

        var found = new Dictionary<string, double>();
        for (int i = 0; i < layout.N; i += 2)
        {
            double p = (double)i / layout.N;
            var spots = new List<(Vector3 At, Vector3 Side, float Half)> { (layout.Center[i], layout.Side[i], layout.HalfWidth * 0.8f) };
            float pit = layout.PitLateral(p);
            if (Mathf.Abs(pit) > 0.01f) spots.Add((layout.Center[i] + layout.Side[i] * pit, layout.Side[i], pitHalf * 0.6f));
            foreach (var (at, side, half) in spots)
                foreach (var (name, local, inverse, world) in boxes)
                {
                    // Built over the road on purpose: the hotel above Monaco's tunnel.
                    if (name.StartsWith("hotel_tunnel")) continue;
                    // One merged surface on the ground (the pads under the buildings), not an object.
                    if (name.StartsWith("Foundations")) continue;
                    // Standing on the ground beside the road and reaching car height (overhead structures such as
                    // the hotel over the tunnel start higher up).
                    if (world.Position.Y > at.Y + 0.6f || world.End.Y < at.Y + 0.2f) continue;
                    if (world.Position.X > at.X + half + 1 || world.End.X < at.X - half - 1 || world.Position.Z > at.Z + half + 1 || world.End.Z < at.Z - half - 1) continue;
                    // Points across the drivable width at car height, tested inside the object's own box.
                    for (float u = -1; u <= 1.01f; u += 0.5f)
                    {
                        var q = inverse * (at + side * (u * half) + Vector3.Up * 0.5f);
                        if (local.Grow(-0.02f).HasPoint(q)) { found.TryAdd(name, p); break; }
                    }
                }
        }
        foreach (var (name, p) in found.OrderBy(f => f.Value))
            GD.Print($"[check] {trackId}: '{name}' stands on the track at lap progress {p:F3}");
        GD.Print($"[check] {trackId}: {boxes.Count} objects, {found.Count} on the track or pit lane");
        scene.Free();
        return found.Count;
    }
}
