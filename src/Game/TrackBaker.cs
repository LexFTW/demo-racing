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
            int code = Bake(host, bake);
            host.GetTree().Quit(code);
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
    public static int Bake(Node host, string trackId)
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
        var scenery = new Node3D { Name = trackId };
        foreach (var child in world.GetChildren().Where(c => c.HasMeta("bake")).ToList())
        {
            world.RemoveChild(child);
            scenery.AddChild(child);
        }
        host.AddChild(scenery);
        var doc = new GltfDocument();
        var state = new GltfState();
        var err = doc.AppendFromScene(scenery, state);
        string path = ProjectSettings.GlobalizePath(TrackBuilder.BakedPath(trackId));
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        if (err == Error.Ok) err = doc.WriteToFilesystem(state, path);
        GD.Print(err == Error.Ok ? $"[bake] {trackId}: wrote {path}" : $"[bake] {trackId}: failed ({err})");
        world.Free();
        return err == Error.Ok ? 0 : 1;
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
