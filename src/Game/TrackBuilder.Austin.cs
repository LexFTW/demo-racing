using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Circuit of the Americas dressing: the pit building on the infield of the start straight, the red-veiled
/// observation tower inside the T16-T18 sweep with the amphitheatre beside it, and the Texas prairie round
/// the circuit: live oaks and cedar elms in loose clumps on the grass, and a few red ranch barns out on
/// the farmland. Models: tools/blender/make_austin.py (assets/props/austin).
/// </summary>
public static partial class TrackBuilder
{
    public const string AustinDir = PropsDir + "austin/";

    /// <summary>Real metres to world units for the COTA models.</summary>
    private const float AustinScale = 0.38f;

    private static readonly PitBuildingSpec AustinPits = new(AustinDir, AustinScale, 12f, 9f, 9f,
        "austin_pits_bay.glb", "austin_pits_end_a.glb", "austin_pits_end_b.glb", 17f) { LedgeM = 0.2f, EaveM = 15.8f, EaveHeightM = 14.65f };

    public static bool IsAustin(TrackDefinition def) => def.Id == "austin-circuit";

    private static bool AustinModels => ResourceLoader.Exists(AustinDir + "cota_tower.glb");

    private static void BuildAustin(Node3D root, TrackLayout l, List<Structure> structures)
    {
        if (!AustinModels) { AddScenery(root, l, structures); return; }
        var rng = new SeededRandom(0xc07a_2012);
        var reach = SurfaceReach(l);
        float Clearance(Vector3 p) => Mathf.Sqrt(l.DistanceSqToLine(p, 2)) - reach(p);
        _fp = new Footprints();
        foreach (var st in structures) _fp.Add(st);

        var tower = AddCotaTower(root, l, structures, Clearance);
        if (tower is { } t) AddAmphitheater(l, structures, t, Clearance);
        AddBarns(l, structures, rng, Clearance);

        // Texas prairie: live oaks spread wide and alone or in twos, cedar elms in small clumps along the edges.
        var oaks = new List<Transform3D>();
        var elms = new List<Transform3D>();
        for (int k = 0; k < 2400 && oaks.Count + elms.Count < 520; k++)
        {
            var p = l.Min + new Vector3((float)rng.Next() * l.Size.X, 0, (float)rng.Next() * l.Size.Z) * 1.3f - new Vector3(l.Size.X, 0, l.Size.Z) * 0.15f;
            float clear = Clearance(p);
            if (clear < 6f || NearAny(structures, p, 2.5f) || _fp.Overlaps(p, Vector3.Right, 1.6f, 1.6f)) continue;
            // Open grass by the track, more trees further out.
            if (clear < 30f && rng.Next() < 0.6) continue;
            bool oak = rng.Next() < 0.55;
            int group = oak ? 1 + (int)(rng.Next() * 2) : 3 + (int)(rng.Next() * 3);
            for (int g = 0; g < group; g++)
            {
                var q = g == 0 ? p : p + new Vector3((float)(rng.Next() - 0.5) * (oak ? 16f : 8f), 0, (float)(rng.Next() - 0.5) * (oak ? 16f : 8f));
                if (Clearance(q) < 6f || NearAny(structures, q, 2.5f) || _fp.Overlaps(q, Vector3.Right, 1.4f, 1.4f)) continue;
                var b = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau).Scaled(Vector3.One * (0.75f + (float)rng.Next() * 0.45f));
                (oak ? oaks : elms).Add(new Transform3D(b, q with { Y = l.TerrainHeight(q.X, q.Z) - 0.1f }));
            }
        }
        AddMultiChunked(root, AustinDir + "live_oak.glb", AustinScale, oaks, 200);
        AddMultiChunked(root, AustinDir + "cedar_elm.glb", AustinScale, elms, 300);
        FlushSilverstone(root);
        AddScenery(root, l, structures);
    }

    /// <summary>
    /// The observation tower inside the triple-apex right (T16-T18), as on the real circuit: the spot with the
    /// most room inside the sweep (it is tall but slim, so the veil's foot is what has to fit).
    /// </summary>
    private static Vector3? AddCotaTower(Node3D root, TrackLayout l, List<Structure> structures, Func<Vector3, float> clearance)
    {
        float radius = 16f * AustinScale;
        Vector3? best = null;
        float bestClear = radius + 1.5f;
        foreach (double at in new[] { AustinLandmarks.T16, AustinLandmarks.T17, (AustinLandmarks.T17 + AustinLandmarks.T18) / 2, AustinLandmarks.T18 })
            for (float d = 6f; d < 45f; d += 1f)
            {
                var pos = InsideOf(l, at, d);
                float c = clearance(pos);
                if (c > bestClear && !NearAny(structures, pos, radius)) { bestClear = c; best = pos; }
            }
        if (best is not { } spot) return null;
        spot.Y = l.TerrainHeight(spot.X, spot.Z) - 0.1f;
        var tower = ModelLibrary.Instance(AustinDir + "cota_tower.glb", AustinScale);
        tower.Name = "CotaTower";
        tower.Position = spot with { Y = spot.Y - 2f * AustinScale };
        root.AddChild(tower);
        _fp.Add(spot, Vector3.Right, radius, radius);
        structures.Add(new Structure(spot, 0, radius * 2, 78f * AustinScale, false));
        return spot;
    }

    /// <summary>The amphitheatre next to the tower, its lawn sloping up towards it.</summary>
    private static void AddAmphitheater(TrackLayout l, List<Structure> structures, Vector3 tower, Func<Vector3, float> clearance)
    {
        float hw = 25f * AustinScale, hd = 24f * AustinScale;
        for (int k = 0; k < 128; k++)
        {
            float ang = k * Mathf.Tau / 16;
            var dir = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang));
            var pos = tower + dir * (hd + (18f + 16f * (k / 16)) * AustinScale);
            // The lawn (+Z of the model) towards the tower: the stage turns its back on it.
            var basis = new Basis(Vector3.Up.Cross(-dir).Normalized(), Vector3.Up, -dir);
            if (clearance(pos) < 4f || !FitsAt(l, pos, basis, hw, hd, 6f)) continue;
            float y = GroundUnder(l, pos, basis, hw, hd) - 0.05f - 2f * AustinScale;
            PropBatch(AustinDir + "amphitheater.glb", AustinScale, new Transform3D(basis, pos with { Y = y }));
            _fp.Add(pos, basis.X, hw, hd);
            structures.Add(new Structure(pos, 0, hw * 2, 15f * AustinScale, false));
            return;
        }
    }

    /// <summary>A few ranch barns out on the farmland beyond the circuit.</summary>
    private static void AddBarns(TrackLayout l, List<Structure> structures, SeededRandom rng, Func<Vector3, float> clearance)
    {
        float hw = 7.5f * AustinScale, hd = 11.5f * AustinScale;
        int placed = 0;
        for (int k = 0; k < 400 && placed < 7; k++)
        {
            var p = l.Min + new Vector3((float)rng.Next() * l.Size.X, 0, (float)rng.Next() * l.Size.Z) * 1.4f - new Vector3(l.Size.X, 0, l.Size.Z) * 0.2f;
            float c = clearance(p);
            if (c < 55f || c > 140f) continue;
            var basis = Basis.Identity.Rotated(Vector3.Up, (float)rng.Next() * Mathf.Tau);
            if (!FitsAt(l, p, basis, hw, hd, 30f)) continue;
            float y = GroundUnder(l, p, basis, hw, hd) - 0.05f - 2f * AustinScale;
            PropBatch(AustinDir + "barn.glb", AustinScale, new Transform3D(basis, p with { Y = y }));
            _fp.Add(p, basis.X, hw, hd);
            structures.Add(new Structure(p, 0, hd * 2, 9f * AustinScale, false));
            placed++;
        }
    }
}
