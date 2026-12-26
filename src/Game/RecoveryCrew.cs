using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// The marshals who deal with a car stopped by the track. They climb over the barrier next to it and run up:
/// two push from behind, one from the track side, and the fourth warns the traffic with a yellow flag. They
/// push the car along and in against the barrier, then climb back out. Places are kept along the track
/// (metres from where the car stopped, metres from the centre line), so nobody ends up inside a barrier.
/// </summary>
public sealed partial class RecoveryCrew : Node3D
{
    private const float PersonScale = 0.42f, Run = 2.6f, Walk = 1.2f;
    private const float BarrierTop = 0.40f;    // height of the tyre wall they climb over
    private const float CarHalf = 0.5f;        // half a car's width
    private const float PushSeconds = 5.5f, PushMetres = 4.5f;

    private enum Phase { Coming, Pushing, Leaving, Done }

    private sealed class Marshal
    {
        public Vector2 At;                     // (along, lateral)
        public Vector2 Facing = Vector2.Right;
        public float Delay, Stride, Moving, Look;
        public readonly Queue<Vector2> Path = new();
        public bool Out;                       // over the barrier and gone
    }

    private readonly TrackLayout _layout;
    private readonly CarView _car;
    private readonly double _progress;
    private readonly float _arc, _lateral, _side, _pushAlong, _pushAcross;
    private readonly Marshal[] _marshals = new Marshal[4];
    private readonly Dictionary<string, MultiMesh> _people = new();
    private readonly MultiMesh? _flag;
    private Phase _phase = Phase.Coming;
    private float _clock;

    public bool Done => _phase == Phase.Done;

    public RecoveryCrew(TrackLayout layout, CarView car, int seed)
    {
        Name = "Marshals_recovery";
        _layout = layout;
        _car = car;
        _progress = car.Progress;
        _lateral = car.Lateral;
        _arc = layout.ArcAt(layout.IndexOf(_progress));
        _side = _lateral < 0 ? -1 : 1;

        // How far it can be pushed: in towards the barrier, and along it while there is room.
        float room = Room(0);
        _pushAcross = Mathf.Clamp(room - CarHalf - 0.45f, 0, 2.5f);
        float keep = Mathf.Min(CarHalf + 0.2f, room - _pushAcross - 0.05f);   // never closer than it already is
        while (_pushAlong < PushMetres && Room(_pushAlong + 1.6f) - _pushAcross > keep) _pushAlong += 0.25f;

        var rng = new Random(seed);
        for (int k = 0; k < _marshals.Length; k++)
        {
            float along = -1.9f - 0.55f * k;
            var m = _marshals[k] = new Marshal { Delay = 0.15f + 0.25f * k, Look = (rng.Next(4) + 4 * rng.Next(4) + 16 * rng.Next(4)) / 64f, At = Behind(along) };
            m.Path.Enqueue(new Vector2(along, Mathf.Min(Mathf.Abs(_lateral), WallAt(along) - 0.45f) * _side));
            // Round the back of the car to the track side.
            if (k == 2) m.Path.Enqueue(new Vector2(-1.75f, _lateral - _side * 0.75f));
            m.Path.Enqueue(Slot(k));
        }

        foreach (var pose in new[] { "marshal_standing", "marshal_work", "marshal_flag" })
        {
            if (CrowdBuilder.PersonMesh(pose) is not { } mesh) continue;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = mesh, InstanceCount = _marshals.Length, VisibleInstanceCount = 0 };
            AddChild(new MultiMeshInstance3D { Name = "Recovery_" + pose, Multimesh = mm, MaterialOverride = CrowdBuilder.RunnerMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _people[pose] = mm;
        }
        if (CrowdBuilder.PersonMesh("flag") is { } cloth)
        {
            _flag = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = cloth, InstanceCount = 1, VisibleInstanceCount = 0 };
            _flag.SetInstanceCustomData(0, new Color("#ffd400"));
            AddChild(new MultiMeshInstance3D { Name = "Recovery_flag", Multimesh = _flag, MaterialOverride = MarshalFlags.FlagMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
    }

    /// <summary>The barrier's distance from the centre line at a point along; far away where there is none.</summary>
    private float WallAt(float along)
    {
        if (_side == _layout.PitSign && _layout.PitBlend(_layout.ProgressAtArc(Mathf.PosMod(_arc + along, _layout.LapLength))) >= 0.98f)
            return TrackBuilder.PitWallLateral(_layout);
        float best = 2.5f, wall = float.PositiveInfinity, lap = _layout.LapLength;
        foreach (var bay in TrackBuilder.WallBays)
        {
            if (bay.Side != _side) continue;
            float d = Mathf.Abs(Mathf.PosMod(bay.Arc - _arc - along + lap / 2, lap) - lap / 2);
            if (d < best) { best = d; wall = bay.Distance; }
        }
        return wall;
    }

    /// <summary>From the middle of the car to the barrier.</summary>
    private float Room(float along)
    {
        float wall = WallAt(along);
        return float.IsInfinity(wall) ? CarHalf : wall - Mathf.Abs(_lateral);
    }

    /// <summary>Where they come from and go back to: just behind the barrier (or off to the side without one).</summary>
    private Vector2 Behind(float along)
    {
        float wall = WallAt(along);
        return new Vector2(along, _side * (float.IsInfinity(wall) ? Mathf.Abs(_lateral) + 5f : wall + 0.5f));
    }

    /// <summary>Each one's place at the car: 0 and 1 push from behind, 2 from the track side, 3 stands with the flag further back.</summary>
    private Vector2 Slot(int k)
    {
        var car = new Vector2(_car.Pushed.X, _lateral + _car.Pushed.Y);
        return k switch
        {
            0 => car + new Vector2(-1.42f, 0.19f),
            1 => car + new Vector2(-1.42f, -0.19f),
            2 => car + new Vector2(-0.12f, -_side * 0.62f),
            _ => new Vector2(-6f, Mathf.Min(Mathf.Abs(_lateral), WallAt(-6f) - 0.45f) * _side),
        };
    }

    public void Update(float delta)
    {
        if (_phase == Phase.Done || delta <= 0) return;
        _clock += delta;
        if (_phase == Phase.Pushing)
        {
            float t = Mathf.Clamp(_clock / PushSeconds, 0, 1), eased = t * t * (3 - 2 * t);
            _car.Pushed = new Vector2(_pushAlong * eased, _side * _pushAcross * eased);
        }
        for (int k = 0; k < _marshals.Length; k++) Step(_marshals[k], k, delta);
        if (_phase == Phase.Coming && _marshals.Take(3).All(m => m.Path.Count == 0)) { _phase = Phase.Pushing; _clock = 0; }
        else if (_phase == Phase.Pushing && _clock > PushSeconds + 0.4f)
        {
            _phase = Phase.Leaving;
            _clock = 0;
            for (int k = 0; k < _marshals.Length; k++)
            {
                var m = _marshals[k];
                m.Delay = 0.2f * k;
                float along = k == 3 ? m.At.X : _car.Pushed.X - 1.9f - 0.5f * k;
                if (k == 2) m.Path.Enqueue(new Vector2(_car.Pushed.X - 1.75f, m.At.Y));
                if (k < 3) m.Path.Enqueue(new Vector2(along, Mathf.Min(Mathf.Abs(_lateral), WallAt(along) - 0.45f) * _side));
                m.Path.Enqueue(Behind(along));
            }
        }
        else if (_phase == Phase.Leaving)
        {
            foreach (var m in _marshals) if (m.Path.Count == 0) m.Out = true;
            if (_marshals.All(m => m.Out)) _phase = Phase.Done;
        }
        Draw();
    }

    private void Step(Marshal m, int k, float delta)
    {
        if (m.Delay > 0 && _phase != Phase.Pushing) { m.Delay -= delta; m.Moving = 0; return; }
        var before = m.At;
        if (_phase == Phase.Pushing)
        {
            if (k < 3) m.At = Slot(k);         // hands on the car: they go with it
            else if (m.Path.Count > 0) Advance(m, Run * delta);
        }
        else Advance(m, Run * Climb(m) * delta);
        var moved = m.At - before;
        float speed = moved.Length() / delta;
        m.Stride += moved.Length() * (speed > Walk ? 6.5f : 9f);
        m.Moving = Mathf.MoveToward(m.Moving, Mathf.Clamp(speed / Walk, 0, 1), delta * 6);
        var look = _phase == Phase.Leaving || m.Path.Count > 0 ? moved
            : k == 3 ? new Vector2(-1, 0)                       // towards the cars that are coming
            : k == 2 ? new Vector2(0.75f, _side * 0.66f)
            : new Vector2(1, 0);
        if (look.LengthSquared() > 1e-8f)
        {
            float yaw = Mathf.LerpAngle(m.Facing.Angle(), look.Angle(), 1 - Mathf.Exp(-delta * 10));
            m.Facing = Vector2.FromAngle(yaw);
        }
    }

    private static void Advance(Marshal m, float step)
    {
        while (m.Path.Count > 0 && step > 0)
        {
            var d = m.Path.Peek() - m.At;
            float len = d.Length();
            if (len > step) { m.At += d / len * step; return; }
            m.At = m.Path.Dequeue();
            step -= len;
        }
    }

    /// <summary>Slower while going over the barrier.</summary>
    private float Climb(Marshal m) => Mathf.Abs(Mathf.Abs(m.At.Y) - WallAt(m.At.X)) < 0.55f ? 0.45f : 1;

    private void Draw()
    {
        var used = _people.Keys.ToDictionary(k => k, _ => 0);
        if (_flag != null) _flag.VisibleInstanceCount = 0;
        for (int k = 0; k < _marshals.Length; k++)
        {
            var m = _marshals[k];
            if (m.Out || _phase == Phase.Coming && m.Delay > 0) continue;
            bool atWork = m.Path.Count == 0 && _phase != Phase.Leaving;
            string pose = k == 3 ? "marshal_flag" : atWork ? "marshal_work" : "marshal_standing";
            if (!_people.TryGetValue(pose, out var mm)) continue;

            var (pos, heading, _) = _layout.Pose(_progress + m.At.X / _layout.LapLength, m.At.Y);
            pos.Y = Mathf.Max(pos.Y, _layout.TerrainHeight(pos.X, pos.Z)) + 0.02f;
            // Over the barrier: up from behind it, across the top and down.
            float wall = WallAt(m.At.X), beyond = Mathf.Abs(m.At.Y) - wall;
            if (!float.IsInfinity(wall))
                pos.Y += BarrierTop * Mathf.SmoothStep(0.45f, 0.12f, Mathf.Abs(beyond)) - 0.8f * Mathf.SmoothStep(0.2f, 0.5f, beyond);
            pos.Y += 0.05f * m.Moving * Mathf.Abs(Mathf.Sin(m.Stride));

            var dir = TrackLayout.DirectionOf(heading) * m.Facing.X + TrackLayout.SideOf(heading) * m.Facing.Y;
            float lean = atWork && k < 3 ? 0.30f : 0.16f * m.Moving;
            var basis = new Basis(Vector3.Up, Mathf.Atan2(dir.X, dir.Z)) * new Basis(Vector3.Right, lean);
            var transform = new Transform3D(basis.Scaled(Vector3.One * PersonScale), pos);
            int i = used[pose]++;
            mm.SetInstanceTransform(i, transform);
            mm.SetInstanceCustomData(i, MarshalFlags.Overalls(m.Look));
            mm.SetInstanceColor(i, CrowdBuilder.Stride(m.Stride, m.Moving, swingArms: pose == "marshal_standing"));
            if (k == 3 && _flag != null)
            {
                _flag.SetInstanceTransform(0, transform * new Transform3D(Basis.Identity, MarshalFlags.Hand));
                _flag.VisibleInstanceCount = 1;
            }
        }
        foreach (var (pose, mm) in _people) mm.VisibleInstanceCount = used[pose];
    }
}
