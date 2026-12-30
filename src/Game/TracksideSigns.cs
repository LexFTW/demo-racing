using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Trackside signs made in Blender (tools/blender/make_trackside_signs.py): 150 / 100 / 50 braking boards
/// before every big stop, LED flag panels around the lap (<see cref="FlagPanels"/>), and the 2026-style
/// white OT / SM boards where Overtake Mode and Straight Mode start. All face the oncoming cars.
/// </summary>
public static class TracksideSigns
{
    private const string Dir = "res://assets/props/";
    /// <summary>Signs are modelled in metres; this is their size in game units per metre.</summary>
    private const float SignScale = 0.55f;

    public static void Build(Node3D root, TrackLayout layout, Func<Vector3, float> reach, List<(Vector3 Position, float Size)> keepClear)
    {
        float roadEdge = TrackBuilder.RoadUnit(layout) * 0.5f;
        float lap = layout.LapLength;
        // Game units per real metre: the lap is drawn smaller than the real circuit, so work out the real
        // length from the speed profile (a lap of RaceOrderCalculator.BaseLapSeconds at those speeds).
        double invSpeed = layout.Def.SpeedKmh.Length > 0 ? layout.Def.SpeedKmh.Average(k => 3.6 / Math.Max(k, 30)) : 1.0 / 60;
        float realLap = (float)(RaceOrderCalculator.BaseLapSeconds / invSpeed);
        float perMetre = lap / realLap;
        var occupied = new List<Vector3>(keepClear.Select(k => k.Position));

        // The pit lane's way in and out, which the boards must not stand on either.
        var pitLane = Enumerable.Range(0, layout.N).Where(i => layout.PitBlend((double)i / layout.N) > 0)
            .Select(i => layout.Center[i] + layout.Side[i] * layout.PitLateral((double)i / layout.N)).ToList();
        float pitHalf = TrackBuilder.PitPieceWidth(layout) * 0.5f;

        bool Free(Vector3 pos, float radius)
        {
            if (pitLane.Any(o => new Vector2(o.X - pos.X, o.Z - pos.Z).Length() < pitHalf + radius)) return false;
            // Off the asphalt and kerbs (anywhere on the lap), between them and the tyre wall if possible.
            float need = roadEdge + 0.55f;
            if (layout.DistanceSqToLine(pos, 1) < need * need) return false;
            if (keepClear.Any(k => k.Position.DistanceTo(pos) < k.Size * 0.6f + radius)) return false;
            return !occupied.Any(o => o.DistanceTo(pos) < radius * 2);
        }

        // Finds a spot just off the track at arc s on the given side (moving out a little if needed).
        (Vector3 Pos, float Yaw)? Spot(float s, float side, float radius)
        {
            s = (s % lap + lap) % lap;
            var (i, _) = layout.AtArc(s);
            for (float extra = 0.7f; extra < 3.2f; extra += 0.3f)
            {
                var pos = layout.PointAt(s, side * (roadEdge + extra), raw: true);
                if (!Free(pos, radius)) continue;
                occupied.Add(pos);
                // Face the cars coming towards the sign, turned slightly towards the track.
                float yaw = TrackLayout.YawOf(layout.Def.Headings[i]) + Mathf.Pi - side * 0.18f;
                return (pos, yaw);
            }
            return null;
        }

        void Place(string model, (Vector3 Pos, float Yaw) at, Node3D parent)
        {
            var node = ModelLibrary.Instance(Dir + model, SignScale);
            node.Position = at.Pos;
            node.Rotation = new Vector3(0, at.Yaw, 0);
            parent.AddChild(node);
        }

        // Where a barrier runs close to the road (street circuits, walls without run-off), the board is hung on
        // the barrier itself instead of standing on the verge: the bay nearest to that arc, on that side.
        Transform3D? OnWall(float s, float side)
        {
            if (!ResourceLoader.Exists(Dir + "wall_brake_100.glb")) return null;
            s = (s % lap + lap) % lap;
            float best = float.MaxValue;
            Transform3D? frame = null;
            foreach (var bay in TrackBuilder.WallBays)
            {
                if (bay.Side != side || bay.Distance > roadEdge + 1.4f) continue;
                float d = Mathf.Abs(Mathf.PosMod(bay.Arc - s + lap / 2, lap) - lap / 2);
                if (d < best) { best = d; frame = bay.Frame; }
            }
            return best < 2.5f ? frame : null;
        }

        // ---- braking boards: before every corner reached from a fast straight with a big drop in speed.
        if (ResourceLoader.Exists(Dir + "brake_100.glb"))
        {
            var boards = new Node3D { Name = "BrakingBoards" };
            root.AddChild(boards);
            foreach (var (refArc, side) in BrakingPoints(layout))
                foreach (int metres in new[] { 150, 100, 50 })
                {
                    float s = refArc - metres * perMetre;
                    if (OnWall(s, side) is { } frame)
                    {
                        // Raw model (not re-centred): it is modelled in the barrier's own frame.
                        var node = ModelLibrary.Scene(Dir + $"wall_brake_{metres}.glb").Instantiate<Node3D>();
                        node.Transform = new Transform3D(frame.Basis.Scaled(Vector3.One * TrackBuilder.WallScale), frame.Origin);
                        boards.AddChild(node);
                        occupied.Add(frame.Origin);
                    }
                    else if ((Spot(s, side, 0.45f) ?? Spot(s, -side, 0.45f)) is { } at)
                        Place($"brake_{metres}.glb", at, boards);
                }
        }

        // ---- Boards where one can have help to overtake, by regulation: DRS, or 2026's OT (Overtake Mode) with SM at
        // the start of the long straights (Straight Mode). Low white blocks on the grass, on the side away from the pits.
        var aid = Eras.Get(Menu.GameSession.EraId).Race.Overtake;
        string board = aid == OvertakeAid.Drs ? "board_drs.glb" : "board_ot.glb";
        if (aid != OvertakeAid.None && ResourceLoader.Exists(Dir + board))
        {
            var boards = new Node3D { Name = "ModeBoards" };
            root.AddChild(boards);
            var otArcs = new List<float>();
            foreach (var zone in layout.Def.DrsZones)
            {
                float s = layout.ArcAt(layout.IndexOf(zone.Start));
                otArcs.Add(s);
                if ((Spot(s, -layout.PitSign, 0.6f) ?? Spot(s, layout.PitSign, 0.6f)) is { } at) Place(board, at, boards);
            }
            if (aid == OvertakeAid.Boost && ResourceLoader.Exists(Dir + "board_sm.glb"))
                foreach (float s in StraightStarts(layout, perMetre))
                {
                    // Not on top of an OT board.
                    float arc = otArcs.Any(o => Mathf.Abs(Mathf.PosMod(o - s + lap / 2, lap) - lap / 2) < 25 * perMetre) ? s + 30 * perMetre : s;
                    if ((Spot(arc, -layout.PitSign, 0.6f) ?? Spot(arc, layout.PitSign, 0.6f)) is { } at) Place("board_sm.glb", at, boards);
                }
        }

    }

    /// <summary>
    /// LED flag panels at every other marshal post, behind the barrier just past the marshal (along the
    /// lap), facing the oncoming cars.
    /// </summary>
    public static void AddFlagPanels(Node3D root, TrackLayout layout, List<(float Arc, float Side, float Distance)> posts, Func<Vector3, float> gap)
    {
        if (!ResourceLoader.Exists(Dir + "led_panel.glb") || posts.Count == 0) return;
        var panels = new FlagPanels();
        root.AddChild(panels);
        float lap = layout.LapLength;
        for (int k = 0; k < posts.Count; k += 2)
        {
            var (arc, side, dist) = posts[k];
            float s = Mathf.PosMod(arc + 1.1f, lap);
            var (i, _) = layout.AtArc(s);
            var node = ModelLibrary.Instance(Dir + "led_panel.glb", SignScale);
            node.Position = layout.PointAt(s, side * (dist + 0.15f), raw: true);
            node.Position += Vector3.Down * gap(node.Position);
            node.Rotation = new Vector3(0, TrackLayout.YawOf(layout.Def.Headings[i]) + Mathf.Pi - side * 0.25f, 0);
            panels.AddChild(node);
            panels.Register(node);
        }
    }

    /// <summary>
    /// Where the long straights begin (Straight Mode): the speed climbs past 230 km/h and stays above it for
    /// at least 500 m.
    /// </summary>
    private static IEnumerable<float> StraightStarts(TrackLayout layout, float perMetre)
    {
        var v = layout.Def.SpeedKmh;
        int n = v.Length;
        if (n < 8) yield break;
        float lap = layout.LapLength;
        int start = Array.FindIndex(v, x => x < 230);
        if (start < 0) yield break;
        for (int k = 0; k < n; k++)
        {
            int i = (start + k) % n, prev = (i - 1 + n) % n;
            if (!(v[i] >= 230 && v[prev] < 230)) continue;
            int len = 0;
            while (len < n && v[(i + len) % n] >= 230) len++;
            float metres = len * (lap / n) / perMetre;
            if (metres >= 500) yield return layout.ArcAt(layout.IndexOf((double)i / n));
        }
    }

    /// <summary>
    /// Corner entries worth braking boards: arc where the speed has come most of the way down to the corner's
    /// minimum, after a straight of 200+ km/h with a drop of at least 80 km/h; and the outside of the corner.
    /// </summary>
    private static IEnumerable<(float Arc, float Side)> BrakingPoints(TrackLayout layout)
    {
        var def = layout.Def;
        var v = def.SpeedKmh;
        int n = v.Length;
        if (n < 8) yield break;
        int window = Math.Max(3, n / 60);
        var used = new List<int>();
        for (int m = 0; m < n; m++)
        {
            // Local minimum of speed (a corner).
            bool min = true;
            for (int d = -window; d <= window && min; d++)
                if (d != 0 && v[((m + d) % n + n) % n] < v[m]) min = false;
            if (!min) continue;
            // The fastest point on the way in.
            int b = m;
            double vmax = v[m];
            for (int d = 1; d < n / 4; d++)
            {
                int j = ((m - d) % n + n) % n;
                if (v[j] < vmax - 3) break;
                if (v[j] > vmax) { vmax = v[j]; b = j; }
            }
            if (vmax < 200 || vmax - v[m] < 80) continue;
            if (used.Any(u => Math.Abs(u - m) < window * 3)) continue;
            used.Add(m);
            // Turn-in: where 85% of the drop has happened.
            int t = b;
            for (int d = 0; d < n; d++)
            {
                int j = (b + d) % n;
                if (v[j] <= vmax - 0.85 * (vmax - v[m])) { t = j; break; }
                if (j == m) { t = m; break; }
            }
            double k = def.Curvature[m];
            float side = k >= 0 ? -1f : 1f; // outside of the corner
            yield return (layout.ArcAt(layout.IndexOf((double)t / n)), side);
        }
    }
}

/// <summary>LED flag panels: dark, or lit in the flag colour where flags are being shown (blinking under the safety car).</summary>
public partial class FlagPanels : Node3D
{
    private readonly List<(Node3D Node, StandardMaterial3D Screen)> _panels = new();
    private readonly List<Color> _want = new();
    private bool _blink;
    private double _time;
    private double _greenUntil;
    private RaceStatus _lastStatus = RaceStatus.Racing;
    private const float YellowRadius = 80f, BlueRadius = 40f;

    private static readonly Color Dark = new(0.02f, 0.02f, 0.025f);
    private static readonly Color Yellow = new("#ffd400"), Red = new("#ff1a10"), Blue = new("#1e6bff"), Green = new("#18e35a");

    public FlagPanels() => Name = "FlagPanels";

    public void Register(Node3D panel)
    {
        var screen = new StandardMaterial3D { AlbedoColor = Dark, EmissionEnabled = true, Emission = Colors.Black, Roughness = 0.3f };
        if (FindScreen(panel) is { } mi) mi.MaterialOverride = screen;
        _panels.Add((panel, screen));
        _want.Add(Dark);
    }

    private static MeshInstance3D? FindScreen(Node n)
    {
        if (n is MeshInstance3D mi && n.Name.ToString().StartsWith("Screen")) return mi;
        foreach (var c in n.GetChildren()) if (FindScreen(c) is { } f) return f;
        return null;
    }

    public void Update(RaceStatus status, IReadOnlyList<(Vector3 Position, bool Blue)> cars, Vector3? incident)
    {
        // Green for a few seconds when the track goes clear again.
        if (_lastStatus != RaceStatus.Racing && status == RaceStatus.Racing) _greenUntil = _time + 4;
        _lastStatus = status;
        _blink = status is RaceStatus.SafetyCar or RaceStatus.Vsc;
        for (int i = 0; i < _panels.Count; i++)
        {
            if (!_panels[i].Node.IsInsideTree()) continue; // the circuit is being rebuilt between sessions
            var pos = _panels[i].Node.GlobalPosition;
            Color c = Dark;
            if (status == RaceStatus.RedFlag) c = Red;
            else if (_blink || (status == RaceStatus.Yellow && incident == null)) c = Yellow;
            else if (status == RaceStatus.Yellow && incident is { } at && pos.DistanceTo(at) < YellowRadius) c = Yellow;
            else if (_time < _greenUntil) c = Green;
            else if (cars.Any(car => car.Blue && car.Position.DistanceTo(pos) < BlueRadius)) c = Blue;
            _want[i] = c;
        }
        Refresh();
    }

    public override void _Process(double delta)
    {
        _time += delta;
        if (_blink) Refresh();
    }

    private void Refresh()
    {
        bool on = !_blink || (int)(_time * 2.5) % 2 == 0;
        for (int i = 0; i < _panels.Count; i++)
        {
            var c = _want[i];
            bool lit = c != Dark && on;
            var m = _panels[i].Screen;
            m.AlbedoColor = lit ? c : Dark;
            m.Emission = lit ? c : Colors.Black;
            m.EmissionEnergyMultiplier = lit ? 2.2f : 0f;
        }
    }
}
