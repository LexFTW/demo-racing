using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The team's headquarters as a 3D campus seen from above: nine plots, one per facility, each with its building at the
/// facility's level and its name and stars floating over it (what there is to see: <see cref="HqScenery"/>). Drag to
/// move around, pinch or wheel to zoom, tap a building to select it.
/// </summary>
public partial class HqCampus : Control
{
    public static string Model(Facility f) => f switch
    {
        Facility.WindTunnel => "hq_windtunnel",
        Facility.EngineCentre => "hq_engine",
        Facility.ChassisWorkshop => "hq_chassis",
        Facility.Simulator => "hq_simulator",
        Facility.Factory => "hq_factory",
        Facility.Offices => "hq_offices",
        Facility.YouthAcademy => "hq_academy",
        Facility.DataCentre => "hq_datacentre",
        _ => "hq_testtrack",
    };

    public event Action<Facility>? Selected;

    private readonly SubViewport _vp;
    private readonly Camera3D _cam = new() { Fov = 30, Near = 15, Far = 900, Current = true };
    private readonly Control _overlay = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<(Vector3 Anchor, Control Label)> _labels = new();
    private readonly Dictionary<Facility, Transform3D> _plots = new();
    private readonly MeshInstance3D _highlight;
    private Vector3 _target = new(41, 0, -1);
    private float _distance = 216, _yaw = 0.14f;
    private const float Pitch = 0.92f;

    public HqCampus(IReadOnlyDictionary<string, int> levels, string? worksFacility, Facility selected, Team? team, Color teamColor)
    {
        MouseFilter = MouseFilterEnum.Stop;
        var container = new SubViewportContainer { Stretch = true, MouseFilter = MouseFilterEnum.Ignore };
        container.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(container);
        _vp = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa2X };
        container.AddChild(_vp);
        _overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_overlay);

        var world = new HqScenery(levels, worksFacility, team, teamColor);
        _vp.AddChild(world);
        world.AddChild(_cam);
        foreach (var (f, p) in HqScenery.Plots())
        {
            _plots[f] = p;
            int level = levels.TryGetValue(f.ToString(), out var l) ? Math.Clamp(l, 1, Eras.MaxLevel) : 1;
            AddLabel(f, level, p * (f == Facility.Offices && level == Eras.MaxLevel ? new Vector3(-8, 33, -7) : new Vector3(0, 14, 0)), worksFacility == f.ToString());
        }

        // The plot selected: a frame of light round it, over the ground.
        _highlight = new MeshInstance3D
        {
            Mesh = Frame(HqScenery.PlotW + 1.2f, HqScenery.PlotD + 1.2f, 0.55f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = teamColor.Lightened(0.15f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
        world.AddChild(_highlight);
        Select(selected);
        PlaceCamera();
    }

    /// <summary>A line round a plot, its corners rounded.</summary>
    private static ArrayMesh Frame(float w, float d, float thick)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetNormal(Vector3.Up);
        const float r = 4;
        Vector3 P(int k, float grow)
        {
            int corner = k / 8 % 4;
            float a = Mathf.Pi / 2 * (corner + k % 8 / 7f) + Mathf.Pi;                     // clockwise from the back left
            return new Vector3((corner is 0 or 3 ? -1 : 1) * (w / 2 - r) + Mathf.Cos(a) * (r + grow), 0, (corner < 2 ? -1 : 1) * (d / 2 - r) + Mathf.Sin(a) * (r + grow));
        }
        for (int k = 0; k < 32; k++)
            foreach (var v in new[] { P(k, thick), P(k + 1, thick), P(k + 1, 0), P(k, thick), P(k + 1, 0), P(k, 0) }) st.AddVertex(v);
        return st.Commit();
    }

    /// <summary>The floating name and level stars over a building (iGP Manager's labels).</summary>
    private void AddLabel(Facility f, int level, Vector3 anchor, bool works)
    {
        var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        box.AddThemeConstantOverride("separation", 0);
        var name = Ui.Label(Eras.Name(f), 20, Colors.White, Ui.Bold, HorizontalAlignment.Center);
        name.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        name.AddThemeConstantOverride("outline_size", 8);
        box.AddChild(name);
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 1);
        var full = GD.Load<Texture2D>("res://assets/ui/icons/star_full.png");
        var empty = GD.Load<Texture2D>("res://assets/ui/icons/star_empty.png");
        for (int i = 1; i <= Eras.MaxLevel; i++)
            row.AddChild(new TextureRect
            {
                Texture = i <= level ? full : empty, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(22, 22), MouseFilter = MouseFilterEnum.Ignore,
            });
        box.AddChild(row);
        if (works)
        {
            var w = Ui.Label("EN OBRAS", 15, new Color(1, 0.8f, 0.2f), Ui.Black, HorizontalAlignment.Center);
            w.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
            w.AddThemeConstantOverride("outline_size", 6);
            box.AddChild(w);
        }
        _overlay.AddChild(box);
        _labels.Add((anchor, box));
    }

    public void Select(Facility f)
    {
        if (_plots.TryGetValue(f, out var p)) _highlight.Transform = p * new Transform3D(Basis.Identity, new Vector3(0, 0.14f, 0));
    }

    private void PlaceCamera()
    {
        var dir = new Vector3(Mathf.Sin(_yaw) * Mathf.Cos(Pitch), Mathf.Sin(Pitch), Mathf.Cos(_yaw) * Mathf.Cos(Pitch));
        _cam.LookAtFromPosition(_target + dir * _distance, _target, Vector3.Up);
    }

    public override void _Process(double delta)
    {
        foreach (var (anchor, label) in _labels)
        {
            bool behind = _cam.IsPositionBehind(anchor);
            label.Visible = !behind;
            if (behind) continue;
            var screen = _cam.UnprojectPosition(anchor) * (Size / (Vector2)_vp.Size);
            label.Size = label.GetCombinedMinimumSize();
            label.Position = screen - new Vector2(label.Size.X / 2, label.Size.Y);
        }
    }

    // ---------- Input: drag to pan, pinch / wheel to zoom, tap to select ----------

    private readonly Dictionary<int, Vector2> _touches = new();
    private Vector2 _pressAt;
    private float _dragged;
    private float _pinchStart, _distanceStart;

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventScreenTouch t:
                if (t.Pressed) { _touches[t.Index] = t.Position; if (_touches.Count == 1) { _pressAt = t.Position; _dragged = 0; } StartPinch(); }
                else
                {
                    _touches.Remove(t.Index);
                    if (_touches.Count == 0 && _dragged < 14) Tap(t.Position);
                    StartPinch();
                }
                AcceptEvent();
                break;
            case InputEventScreenDrag d:
                _touches[d.Index] = d.Position;
                if (_touches.Count >= 2)
                {
                    float now = _touches.Values.First().DistanceTo(_touches.Values.Skip(1).First());
                    if (_pinchStart > 0) Zoom(_distanceStart * _pinchStart / Mathf.Max(now, 1) / _distance);
                    _dragged += 100;
                }
                else Pan(d.Relative);
                AcceptEvent();
                break;
            case InputEventMouseButton mb when mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed: Zoom(0.9f); AcceptEvent(); break;
            case InputEventMouseButton mb when mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed: Zoom(1.1f); AcceptEvent(); break;
            case InputEventMouseButton mb when mb.ButtonIndex == MouseButton.Left && !DisplayServer.IsTouchscreenAvailable():
                if (mb.Pressed) { _pressAt = mb.Position; _dragged = 0; }
                else if (_dragged < 14) Tap(mb.Position);
                AcceptEvent();
                break;
            case InputEventMouseMotion mm when (mm.ButtonMask & MouseButtonMask.Left) != 0 && !DisplayServer.IsTouchscreenAvailable():
                Pan(mm.Relative);
                AcceptEvent();
                break;
        }
    }

    private void StartPinch()
    {
        if (_touches.Count >= 2)
        {
            _pinchStart = _touches.Values.First().DistanceTo(_touches.Values.Skip(1).First());
            _distanceStart = _distance;
        }
        else _pinchStart = 0;
    }

    private void Pan(Vector2 rel)
    {
        _dragged += rel.Length();
        float scale = _distance / Mathf.Max(Size.Y, 1) * 1.1f;
        var right = new Vector3(Mathf.Cos(_yaw), 0, -Mathf.Sin(_yaw));
        var forward = new Vector3(-Mathf.Sin(_yaw), 0, -Mathf.Cos(_yaw));
        _target += (-right * rel.X + forward * rel.Y) * scale;
        _target = new Vector3(Mathf.Clamp(_target.X, -110, 110), 0, Mathf.Clamp(_target.Z, -80, 95));
        PlaceCamera();
    }

    private void Zoom(float factor)
    {
        _distance = Mathf.Clamp(_distance * factor, 70, 260);
        PlaceCamera();
    }

    private void Tap(Vector2 at)
    {
        var vpPos = at * ((Vector2)_vp.Size / Size);
        var origin = _cam.ProjectRayOrigin(vpPos);
        var dir = _cam.ProjectRayNormal(vpPos);
        if (Mathf.Abs(dir.Y) < 1e-4f) return;
        var hit = origin + dir * (-origin.Y / dir.Y);
        foreach (var (f, p) in _plots)
            if (p.AffineInverse() * hit is var local && Mathf.Abs(local.X) < HqScenery.PlotW / 2 + 1 && Mathf.Abs(local.Z) < HqScenery.PlotD / 2 + 2)
            {
                Select(f);
                Selected?.Invoke(f);
                return;
            }
    }
}
