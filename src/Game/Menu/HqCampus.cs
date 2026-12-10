using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The team's headquarters as an isometric 3D campus (iGP Manager / Top Eleven style): twelve plots, one
/// per facility, each showing its building at the facility's level (assets/props/hq, made by
/// tools/blender/make_hq.py), with its name and stars floating above it. Woods around, a road in front,
/// car parks; a crane stands by a facility under works. Drag to move around, pinch or wheel to zoom,
/// tap a building to select it.
/// </summary>
public partial class HqCampus : Control
{
    /// <summary>Plots: 4 columns × 3 rows (back to front).</summary>
    public static readonly Facility[,] Layout =
    {
        { Facility.WindTunnel, Facility.Simulator, Facility.DataCentre, Facility.EngineCentre },
        { Facility.Factory, Facility.YouthAcademy, Facility.ChassisWorkshop, Facility.Scouting },
        { Facility.TestTrack, Facility.Offices, Facility.Hospitality, Facility.Medical },
    };
    private const float ColStep = 38, RowStep = 34, PlotW = 34, PlotD = 28;

    public static string Model(Facility f) => f switch
    {
        Facility.WindTunnel => "hq_windtunnel",
        Facility.EngineCentre => "hq_engine",
        Facility.ChassisWorkshop => "hq_chassis",
        Facility.Simulator => "hq_simulator",
        Facility.Factory => "hq_factory",
        Facility.Offices => "hq_offices",
        Facility.YouthAcademy => "hq_academy",
        Facility.Scouting => "hq_scouting",
        Facility.Medical => "hq_medical",
        Facility.DataCentre => "hq_datacentre",
        Facility.TestTrack => "hq_testtrack",
        _ => "hq_hospitality",
    };

    public event Action<Facility>? Selected;

    private readonly SubViewport _vp;
    private readonly Camera3D _cam = new() { Fov = 30, Current = true };
    private readonly Control _overlay = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<(Vector3 Anchor, Control Label)> _labels = new();
    private readonly Dictionary<Facility, Vector3> _plots = new();
    private readonly MeshInstance3D _highlight;
    private Vector3 _target = new(22, 0, 8);
    private float _distance = 150, _yaw = 0.5f;
    private const float Pitch = 0.92f;

    public HqCampus(IReadOnlyDictionary<string, int> levels, string? worksFacility, Facility selected, Color teamColor)
    {
        MouseFilter = MouseFilterEnum.Stop;
        var container = new SubViewportContainer { Stretch = true, MouseFilter = MouseFilterEnum.Ignore };
        container.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(container);
        _vp = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa2X };
        container.AddChild(_vp);
        _overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_overlay);

        var world = new Node3D();
        _vp.AddChild(world);
        world.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.24f, 0.36f, 0.2f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.85f, 0.9f, 1f),
                AmbientLightEnergy = 0.65f,
                TonemapMode = Godot.Environment.ToneMapper.Filmic,
            },
        });
        world.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-52, -35, 0), LightEnergy = 1.3f, ShadowEnabled = true, DirectionalShadowMaxDistance = 400 });
        world.AddChild(_cam);

        static StandardMaterial3D Mat(Color c, float rough = 0.9f) => new() { AlbedoColor = c, Roughness = rough };
        void Plane(Vector2 size, Vector3 pos, Material m) => world.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = size }, MaterialOverride = m, Position = pos });
        void Box(Vector3 size, Vector3 pos, Material m) => world.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = m, Position = pos });

        // Ground: rolling hills outside, a lawn inside the fence; the plots keep their grid, with
        // asphalt lanes between the rows and round the edge, and hedges and trees between the columns.
        float campusW = ColStep * 4 + 10, campusD = RowStep * 3 + 34;
        float roadZ = campusD / 2 + 10 + 14;
        world.AddChild(new MeshInstance3D { Mesh = Terrain(campusW, campusD, roadZ), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.95f } });
        Plane(new Vector2(campusW, campusD), new Vector3(0, 0.0f, 10), Mat(new Color(0.37f, 0.56f, 0.25f)));
        var asphalt = Mat(new Color(0.3f, 0.31f, 0.33f));
        var pad = Mat(new Color(0.46f, 0.47f, 0.49f));
        var line = Mat(new Color(0.92f, 0.92f, 0.9f), 0.6f);
        float back = 10 - campusD / 2, frontPlots = RowStep * 1.5f - 3;
        Plane(new Vector2(campusW - 6, 6), new Vector3(0, 0.01f, back + 7), asphalt);                       // back lane
        foreach (float sx in new[] { -1f, 1f })                                                                  // side lanes
            Plane(new Vector2(5, frontPlots - back - 4), new Vector3(sx * (campusW / 2 - 4.5f), 0.01f, (back + 4 + frontPlots) / 2), asphalt);
        Plane(new Vector2(campusW - 6, campusD / 2 + 10 - frontPlots - 3), new Vector3(0, 0.01f, (frontPlots + campusD / 2 + 7) / 2), asphalt); // front + car park
        for (int r = 0; r < 2; r++)
            Plane(new Vector2(campusW - 6, RowStep - PlotD), new Vector3(0, 0.01f, (r - 0.5f) * RowStep), asphalt);
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 4; c++)
            {
                var p = new Vector3((c - 1.5f) * ColStep, 0, (r - 1) * RowStep);
                _plots[Layout[r, c]] = p;
                Plane(new Vector2(PlotW, PlotD), p + new Vector3(0, 0.02f, 0), pad);
            }
        for (int r = 0; r < 2; r++)
            for (float x = -campusW / 2 + 6; x < campusW / 2 - 4; x += 6)
                Box(new Vector3(3, 0.04f, 0.35f), new Vector3(x, 0.03f, (r - 0.5f) * RowStep), line);
        // Hedges between the columns, with flower beds at their ends.
        var hedge = Mat(new Color(0.17f, 0.34f, 0.15f));
        var flowers = new[] { new Color(0.85f, 0.25f, 0.3f), new Color(0.95f, 0.8f, 0.2f), new Color(0.7f, 0.4f, 0.85f), new Color(0.95f, 0.95f, 0.95f) };
        int fb = 0;
        for (int r = 0; r < 3; r++)
            foreach (float gx in new[] { -ColStep, 0, ColStep })
            {
                float z = (r - 1) * RowStep;
                Box(new Vector3(1.4f, 1.1f, PlotD - 6), new Vector3(gx, 0.55f, z), hedge);
                foreach (float dz in new[] { -1f, 1f })
                    Box(new Vector3(2.6f, 0.35f, 2.2f), new Vector3(gx, 0.17f, z + dz * (PlotD / 2 - 1.6f)), Mat(flowers[fb++ % flowers.Length]));
            }
        // Car park along the front, then the main road.
        float parkZ = RowStep * 1.5f + 9;
        var carModels = new[] { "sedan", "suv", "van", "suv-luxury", "hatchback-sports", "sedan-sports" }
            .Select(n => ModelLibrary.CarKit + n + ".glb").Where(p => ResourceLoader.Exists(p)).ToArray();
        int k = 0;
        for (float x = -campusW / 2 + 8; x < campusW / 2 - 6; x += 3.2f)
        {
            Box(new Vector3(0.15f, 0.04f, 5), new Vector3(x - 1.6f, 0.03f, parkZ), line);
            if (carModels.Length > 0 && LocalRoll(k++) < 0.62f)
            {
                var car = ModelLibrary.Instance(carModels[k % carModels.Length], 1.6f);
                car.Position = new Vector3(x, 0, parkZ);
                car.RotationDegrees = new Vector3(0, LocalRoll(k + 50) < 0.5f ? 0 : 180, 0);
                world.AddChild(car);
            }
        }
        Plane(new Vector2(700, 20), new Vector3(0, 0.01f, roadZ), Mat(new Color(0.22f, 0.22f, 0.24f)));
        var yellow = Mat(new Color(0.95f, 0.78f, 0.15f), 0.6f);
        Box(new Vector3(700, 0.04f, 0.3f), new Vector3(0, 0.03f, roadZ - 0.4f), yellow);
        Box(new Vector3(700, 0.04f, 0.3f), new Vector3(0, 0.03f, roadZ + 0.4f), yellow);
        for (float x = -340; x < 340; x += 10)
            foreach (float dz in new[] { -5f, 5f })
                Box(new Vector3(4, 0.04f, 0.25f), new Vector3(x, 0.03f, roadZ + dz), line);
        // A low fence round the campus.
        var fence = Mat(new Color(0.75f, 0.76f, 0.78f), 0.5f);
        Box(new Vector3(campusW, 1.2f, 0.2f), new Vector3(0, 0.6f, 10 - campusD / 2), fence);
        Box(new Vector3(0.2f, 1.2f, campusD), new Vector3(-campusW / 2, 0.6f, 10), fence);
        Box(new Vector3(0.2f, 1.2f, campusD), new Vector3(campusW / 2, 0.6f, 10), fence);

        // pond off to the side, behind the fence.
        world.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 15, BottomRadius = 15, Height = 0.1f, RadialSegments = 40 }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.45f, 0.6f), Roughness = 0.1f, Metallic = 0.2f }, Position = new Vector3(campusW / 2 + 30, 0.05f, -20), Scale = new Vector3(0.9f, 1, 1.5f) });

        Trees(world, campusW, campusD, roadZ, parkZ);

        // The buildings, each at its level.
        foreach (var (f, p) in _plots)
        {
            int level = levels.TryGetValue(f.ToString(), out var l) ? Math.Clamp(l, 1, Eras.MaxLevel) : 1;
            string path = $"res://assets/props/hq/{Model(f)}.glb";
            if (ResourceLoader.Exists(path))
            {
                var holder = ModelLibrary.Instance(path, 1f);
                foreach (var node in Descendants(holder).OfType<Node3D>())
                    if (node.Name.ToString().Length == 2 && node.Name.ToString()[0] == 'L' && char.IsDigit(node.Name.ToString()[1]))
                        node.Visible = node.Name == $"L{level}";
                holder.Position = p;
                world.AddChild(holder);
            }
            if (worksFacility == f.ToString() && ResourceLoader.Exists("res://assets/props/hq/hq_crane.glb"))
            {
                var crane = ModelLibrary.Instance("res://assets/props/hq/hq_crane.glb", 1f);
                crane.Position = p + new Vector3(PlotW / 2 - 3, 0, -PlotD / 2 + 3);
                crane.RotationDegrees = new Vector3(0, 200, 0);
                world.AddChild(crane);
            }
            AddLabel(f, level, p + new Vector3(0, 16, 0), worksFacility == f.ToString());
        }

        _highlight = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(PlotW + 1, PlotD + 1) },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(teamColor, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                EmissionEnabled = true, Emission = teamColor, EmissionEnergyMultiplier = 0.6f, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
        };
        world.AddChild(_highlight);
        Select(selected);
        PlaceCamera();
    }

    private static float LocalRoll(int i)
    {
        uint h = (uint)i * 2654435761u;
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return (h & 0xFFFF) / 65535f;
    }

    private static IEnumerable<Node> Descendants(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }

    /// <summary>Height of the ground: rolling hills outside the campus, flat inside and along the road.</summary>
    private static float Height(float x, float z, float campusW, float campusD, float roadZ)
    {
        float dx = Mathf.Max(0, Mathf.Abs(x) - campusW / 2 - 6);
        float dz = Mathf.Max(0, Mathf.Max(10 - campusD / 2 - 6 - z, z - roadZ - 14));
        float edge = Mathf.Clamp(Mathf.Sqrt(dx * dx + dz * dz) / 30, 0, 1);
        if (Mathf.Abs(z - roadZ) < 14) edge = 0;
        float hills = 5 * Mathf.Sin(x * 0.022f + 1.3f) * Mathf.Cos(z * 0.028f + 0.4f) + 2.5f * Mathf.Sin(x * 0.05f - z * 0.04f) + 4.5f;
        return hills * edge - 0.06f;
    }

    private static ArrayMesh Terrain(float campusW, float campusD, float roadZ)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const float size = 6, half = 330;
        int n = (int)(2 * half / size);
        Color Col(float x, float z)
        {
            float v = 0.5f + 0.5f * Mathf.Sin(x * 0.1f + z * 0.07f) * Mathf.Cos(z * 0.09f - x * 0.05f);
            return new Color(0.23f, 0.39f, 0.16f).Lerp(new Color(0.34f, 0.48f, 0.2f), v);
        }
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                float x0 = -half + i * size, z0 = -half + j * size;
                var q = new[] { (x0, z0), (x0 + size, z0), (x0 + size, z0 + size), (x0, z0 + size) };
                foreach (int idx in new[] { 0, 2, 1, 0, 3, 2 })
                {
                    var (x, z) = q[idx];
                    st.SetColor(Col(x, z));
                    st.AddVertex(new Vector3(x, Height(x, z, campusW, campusD, roadZ), z));
                }
            }
        st.GenerateNormals();
        return st.Commit();
    }

    /// <summary>
    /// Woods on the hills all round, plus trees inside the grid: along the hedges between the columns,
    /// in the lawn margins, in islands in the car park and lining the road (multimeshes: two draw calls per kind).
    /// </summary>
    private static void Trees(Node3D world, float campusW, float campusD, float roadZ, float parkZ)
    {
        var inner = new List<(Vector3 Pos, float Scale)>();
        float back = 10 - campusD / 2;
        for (int r = 0; r < 3; r++)
            foreach (float gx in new[] { -ColStep, 0, ColStep })
                foreach (float dz in new[] { -6.5f, 6.5f })
                    inner.Add((new Vector3(gx, 0, (r - 1) * RowStep + dz), 0.8f));
        for (float x = -campusW / 2 + 5; x < campusW / 2 - 3; x += 9)          // back margin, behind the lane
            inner.Add((new Vector3(x, 0, back + 2), 0.9f));
        for (float x = -campusW / 2 + 22; x < campusW / 2 - 15; x += 22)       // car park islands
            inner.Add((new Vector3(x, 0, parkZ), 0.85f));
        for (float x = -300; x < 300; x += 14)                                  // lining the road
            foreach (float side in new[] { -1f, 1f })
                if (side > 0 || Mathf.Abs(x) > campusW / 2 + 2)
                    inner.Add((new Vector3(x, 0, roadZ + side * 13), 1.0f));

        foreach (var (kind, salt) in new[] { ("hq_tree_a", 0), ("hq_tree_b", 1) })
        {
            string path = $"res://assets/props/hq/{kind}.glb";
            if (!ResourceLoader.Exists(path)) continue;
            var holder = ModelLibrary.Instance(path, 1f);
            var mesh = Descendants(holder).OfType<MeshInstance3D>().FirstOrDefault()?.Mesh;
            holder.QueueFree();
            if (mesh == null) continue;
            var transforms = new List<Transform3D>();
            for (int i = 0; transforms.Count < 520 && i < 8000; i++)
            {
                float x = (LocalRoll(i * 7 + salt * 9973) - 0.5f) * 560;
                float z = (LocalRoll(i * 13 + salt * 7919) - 0.5f) * 460;
                bool inCampus = Mathf.Abs(x) < campusW / 2 + 4 && z > back - 4 && z < roadZ + 14;
                bool onRoad = Mathf.Abs(z - roadZ) < 16;
                bool pond = new Vector2((x - campusW / 2 - 30) / 0.9f, (z + 20) / 1.5f).Length() < 18;
                // Clearings: a noise field thins the woods into groves.
                bool clearing = Mathf.Sin(x * 0.03f + 2) * Mathf.Cos(z * 0.035f - 1) > 0.55f;
                if (inCampus || onRoad || pond || clearing) continue;
                float s = 1.3f + LocalRoll(i * 31 + salt) * 1.2f;
                transforms.Add(new Transform3D(Basis.FromEuler(new Vector3(0, LocalRoll(i * 3) * 6.28f, 0)).Scaled(Vector3.One * s), new Vector3(x, Height(x, z, campusW, campusD, roadZ), z)));
            }
            for (int i = salt; i < inner.Count; i += 2)
            {
                var (pos, sc) = inner[i];
                float s = sc * (0.85f + LocalRoll(i * 17 + 5) * 0.35f);
                transforms.Add(new Transform3D(Basis.FromEuler(new Vector3(0, LocalRoll(i * 11) * 6.28f, 0)).Scaled(Vector3.One * s), pos));
            }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = transforms.Count };
            for (int i = 0; i < transforms.Count; i++) mm.SetInstanceTransform(i, transforms[i]);
            world.AddChild(new MultiMeshInstance3D { Multimesh = mm });
        }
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
        if (_plots.TryGetValue(f, out var p)) _highlight.Position = p + new Vector3(0, 0.04f, 0);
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
        _target = new Vector3(Mathf.Clamp(_target.X, -90, 90), 0, Mathf.Clamp(_target.Z, -60, 75));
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
            if (Mathf.Abs(hit.X - p.X) < ColStep / 2 && Mathf.Abs(hit.Z - p.Z) < RowStep / 2)
            {
                Select(f);
                Selected?.Invoke(f);
                return;
            }
    }
}
