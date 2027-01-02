using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// A car's four wheels: they roll with the distance covered and the front ones steer into the bend it is taking.
/// Only how they look: nothing here moves the car.
/// </summary>
public sealed class WheelRig
{
    private sealed record Wheel(Node3D Node, Basis Rest, Vector3 Up, bool Front);

    /// <summary>
    /// The most a wheel turns from one frame to the next. At speed the real turn is a good part of a whole one, and the
    /// eye reads that as a wheel standing still or going backwards; held to this, it always looks rolling forwards.
    /// </summary>
    private const float MaxStep = 0.42f;
    /// <summary>A little more lock than the bend asks for, to be seen from the cameras, and the most the car has.</summary>
    private const float Emphasis = 1.25f, FullLock = 0.42f;

    private readonly List<Wheel> _wheels = new();
    private readonly float _radius, _wheelbase;
    private float _rollFront, _rollRear, _steer;

    public WheelRig(float radius, float wheelbase) => (_radius, _wheelbase) = (radius, wheelbase);

    /// <summary>A wheel of the car <paramref name="root"/>, its node on the hub and its axle along x.</summary>
    public void Add(Node3D wheel, Node3D root, bool front)
    {
        var frame = Basis.Identity;
        for (var n = wheel.GetParent(); n != null && n != root; n = n.GetParent())
            if (n is Node3D s) frame = s.Basis * frame;
        _wheels.Add(new Wheel(wheel, wheel.Basis, (frame.Inverse() * Vector3.Up).Normalized(), front));
    }

    /// <summary>How much the car's path turns (rad of yaw per metre) where its front wheels are about to be.</summary>
    public static float Bend(TrackLayout layout, double progress)
    {
        const float behind = 0.5f, ahead = 1.9f;
        float from = TrackLayout.YawOf(layout.Pose(progress - behind / layout.LapLength, 0).Heading);
        float to = TrackLayout.YawOf(layout.Pose(progress + ahead / layout.LapLength, 0).Heading);
        return Mathf.AngleDifference(from, to) / (behind + ahead);
    }

    /// <param name="travelled">Metres covered this frame.</param>
    /// <param name="bend">Yaw per metre of the path (see <see cref="Bend"/>).</param>
    /// <param name="slide">How far round the car has gone from where it is heading (a slide): steered against.</param>
    /// <param name="locked">The front brakes have locked.</param>
    public void Update(float travelled, float bend, float slide, bool locked, float delta)
    {
        if (_wheels.Count == 0 || delta <= 0) return;
        float step = MaxStep * (1 - Mathf.Exp(-travelled / _radius / MaxStep));
        _rollRear = Mathf.PosMod(_rollRear + step, Mathf.Tau);
        if (!locked) _rollFront = Mathf.PosMod(_rollFront + step, Mathf.Tau);
        float target = Mathf.Atan(_wheelbase * bend) * Emphasis - Mathf.Wrap(slide, -Mathf.Pi, Mathf.Pi) * 0.8f;
        _steer = Mathf.Lerp(_steer, Mathf.Clamp(target, -FullLock, FullLock), 1 - Mathf.Exp(-delta * 10));
        foreach (var w in _wheels)
        {
            var rolled = w.Rest * new Basis(Vector3.Right, w.Front ? _rollFront : _rollRear);
            w.Node.Basis = w.Front ? new Basis(w.Up, _steer) * rolled : rolled;
        }
    }
}
