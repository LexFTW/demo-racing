using System;
using System.Collections.Generic;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The car screen's 3D view (F1 Manager / Motorsport Manager style): the team's car in the studio with a
/// tappable marker on each of its places (its six parts, its sponsors). Each marker follows its place as the
/// car is turned by dragging.
/// </summary>
public partial class CarGarage : Control
{
    /// <summary>Where each part sits on the car, as fractions of its bounding box (x across, 0 = the side facing the camera; y up; z nose = 1).</summary>
    public static readonly IReadOnlyDictionary<CarPartType, Vector3> Parts = new Dictionary<CarPartType, Vector3>
    {
        [CarPartType.FrontWing] = new(0.5f, 0.1f, 0.97f),
        [CarPartType.Suspension] = new(0.1f, 0.42f, 0.74f),
        [CarPartType.Brakes] = new(0.06f, 0.28f, 0.2f),
        [CarPartType.Engine] = new(0.5f, 0.8f, 0.36f),
        [CarPartType.Gearbox] = new(0.5f, 0.35f, 0.1f),
        [CarPartType.RearWing] = new(0.5f, 0.98f, 0.02f),
    };

    /// <summary>Next to where each sponsor's logo goes (not over it).</summary>
    public static readonly IReadOnlyDictionary<SponsorSlot, Vector3> SponsorPlaces = new Dictionary<SponsorSlot, Vector3>
    {
        [SponsorSlot.Main] = new(0.1f, 0.12f, 0.42f),
        [SponsorSlot.FrontWing] = new(0.5f, 0.1f, 0.97f),
        [SponsorSlot.RearWing] = new(0.5f, 0.98f, 0.02f),
        [SponsorSlot.Nose] = new(0.5f, 0.78f, 0.82f),
    };

    /// <summary>A place on the car: where it is (fractions of the car's box), what its label says, its colour and whether it's the chosen one.</summary>
    public sealed record Marker(int Id, Vector3 At, string Text, Color Tone, bool Selected);

    private readonly Showroom _room;
    private readonly Dictionary<int, (Control Marker, Vector3 Local)> _markers = new();
    private Aabb _box;
    private bool _dragging;
    private float _dragged;

    public event Action<int>? Tapped;

    /// <summary>How much of the right side a sheet covers: the markers stay out of it.</summary>
    public float Covered { get; init; }

    public override void _Notification(int what)
    {
        if (what != NotificationResized || Size.Y < 1 || _room == null) return;
        // The car sits in the middle of what the sheet leaves free, whatever the screen's shape.
        var cam = _room.Camera;
        float halfWidth = Mathf.Tan(Mathf.DegToRad(cam.Fov / 2)) * cam.Position.Length() * Size.X / Size.Y;
        cam.HOffset = halfWidth * Covered / Size.X * 0.85f;
    }

    /// <summary>How far the car has been turned (kept across rebuilds of the screen).</summary>
    public float Yaw { get => _room.Yaw; set => _room.Yaw = value; }

    public CarGarage(Team team, Driver driver, IEnumerable<Marker> markers, IReadOnlyDictionary<CarPartType, int>? generations = null)
    {
        MouseFilter = MouseFilterEnum.Stop;
        _room = new Showroom(team, driver, garage: true, generations);
        _room.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_room);
        _box = ModelLibrary.ComputeAabb(_room.Car, Transform3D.Identity) ?? new Aabb(new Vector3(-0.5f, 0, -1.2f), new Vector3(1, 0.9f, 2.4f));

        foreach (var (id, at, text, tone, sel) in markers)
        {
            var b = new Button { FocusMode = FocusModeEnum.None, MouseFilter = MouseFilterEnum.Stop };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
                b.AddThemeStyleboxOverride(st, Ui.Box(sel ? new Color(0.06f, 0.08f, 0.11f, 0.97f) : new Color(0.06f, 0.08f, 0.11f, st == "hover" ? 0.95f : 0.85f), 22, 14, 6, sel ? Ui.Primary : tone, sel ? 4 : 3));
            var h = Ui.HBox(8);
            h.MouseFilter = MouseFilterEnum.Ignore;
            var dot = new Panel { CustomMinimumSize = new Vector2(16, 16), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            dot.AddThemeStyleboxOverride("panel", Ui.Box(tone, 8, 0, 0));
            h.AddChild(dot);
            var l = Ui.Label(text, 18, Colors.White, Ui.Bold);
            l.MouseFilter = MouseFilterEnum.Ignore;
            h.AddChild(l);
            var wrap = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
            foreach (var side in new[] { "left", "right" }) wrap.AddThemeConstantOverride("margin_" + side, 14);
            foreach (var side in new[] { "top", "bottom" }) wrap.AddThemeConstantOverride("margin_" + side, 8);
            wrap.AddChild(h);
            b.AddChild(wrap);
            b.Pressed += () => { if (Mathf.Abs(_dragged) < 12) Tapped?.Invoke(id); };
            AddChild(b);
            _markers[id] = (b, _box.Position + _box.Size * at);
        }
    }

    public override void _Ready()
    {
        foreach (var (m, _) in _markers.Values) m.CustomMinimumSize = m.GetChild<Control>(0).GetCombinedMinimumSize();
    }

    public override void _Process(double delta)
    {
        var cam = _room.Camera;
        if (!cam.IsInsideTree()) return;
        var scale = Size / (Vector2)cam.GetViewport().GetVisibleRect().Size;
        foreach (var (m, local) in _markers.Values)
        {
            var world = _room.Car.GlobalTransform * local;
            if (cam.IsPositionBehind(world)) { m.Visible = false; continue; }
            m.Visible = true;
            var p = cam.UnprojectPosition(world) * scale;
            m.Size = m.CustomMinimumSize;
            m.Position = new Vector2(Mathf.Clamp(p.X - m.Size.X / 2, 8, Mathf.Max(8, Size.X - Covered - m.Size.X - 16)), p.Y - m.Size.Y / 2);
        }
        Untangle();
    }

    /// <summary>Markers that would cover each other (two parts close together as the car turns) move apart up and down.</summary>
    private void Untangle()
    {
        const float gap = 6;
        var all = new List<Control>();
        foreach (var (m, _) in _markers.Values) if (m.Visible) all.Add(m);
        for (int pass = 0; pass < 6; pass++)
        {
            bool moved = false;
            for (int i = 0; i < all.Count; i++)
                for (int j = i + 1; j < all.Count; j++)
                {
                    var (a, b) = (all[i], all[j]);
                    if (a.Position.X > b.Position.X + b.Size.X + gap || b.Position.X > a.Position.X + a.Size.X + gap) continue;
                    var (up, down) = a.Position.Y <= b.Position.Y ? (a, b) : (b, a);
                    float over = up.Position.Y + up.Size.Y + gap - down.Position.Y;
                    if (over <= 0.5f) continue;
                    up.Position -= new Vector2(0, over / 2);
                    down.Position += new Vector2(0, over / 2);
                    moved = true;
                }
            if (!moved) break;
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            _dragging = mb.Pressed;
            if (mb.Pressed) _dragged = 0;
        }
        else if (e is InputEventMouseMotion mm && _dragging)
        {
            _dragged += mm.Relative.X;
            _room.Yaw += mm.Relative.X * 0.3f;
        }
        else if (e is InputEventScreenDrag sd)
        {
            _dragged += sd.Relative.X;
            _room.Yaw += sd.Relative.X * 0.3f;
        }
    }
}
