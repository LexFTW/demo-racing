using DemoRacing.Domain;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The driver's portrait in Pilotos (Motorsport Manager's driver screen): their helmet turning slowly in
/// front of a backdrop in the team's colour. Own 3D world in a SubViewport.
/// </summary>
public partial class HelmetPortrait : SubViewportContainer
{
    private readonly Node3D _pivot = new();

    public HelmetPortrait(Team team, Driver driver)
    {
        Stretch = true;
        MouseFilter = MouseFilterEnum.Ignore;
        var vp = new SubViewport { OwnWorld3D = true, TransparentBg = true, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(vp);
        var world = new Node3D();
        vp.AddChild(world);
        world.AddChild(new WorldEnvironment
        {
            Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.ClearColor,
                AmbientLightSource = Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.9f, 0.93f, 1f),
                AmbientLightEnergy = 0.6f,
                TonemapMode = Environment.ToneMapper.Filmic,
            },
        });
        world.AddChild(_pivot);
        if (CarView.Helmet(team, driver) is { } helmet)
        {
            var box = ModelLibrary.ComputeAabb(helmet, Transform3D.Identity) ?? new Aabb(Vector3.Zero, Vector3.One);
            float scale = 1.35f / Mathf.Max(box.Size.X, Mathf.Max(box.Size.Y, box.Size.Z));
            helmet.Scale = Vector3.One * scale;
            helmet.Position = -box.GetCenter() * scale;
            _pivot.AddChild(helmet);
        }
        _pivot.RotationDegrees = new Vector3(0, 35, 0);
        world.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-35, 40, 0), LightEnergy = 1.4f });
        world.AddChild(new OmniLight3D { Position = new Vector3(-2, 1, 2), OmniRange = 8, LightEnergy = 1.2f, LightColor = new Color(team.Color).Lerp(Colors.White, 0.5f) });
        var cam = new Camera3D { Fov = 30, Current = true };
        world.AddChild(cam);
        cam.LookAtFromPosition(new Vector3(0, 1.0f, 3.4f), new Vector3(0, -0.05f, 0), Vector3.Up);
    }

    public override void _Process(double delta) => _pivot.RotateY((float)delta * 0.35f);
}
