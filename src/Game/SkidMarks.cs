using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Black rubber marks left on the track by lock-ups and cars sliding wide: flat strips (one MultiMesh,
/// recycled as a ring) that fade away slowly over a couple of minutes.
/// </summary>
public partial class SkidMarks : MultiMeshInstance3D
{
    /// <summary>The marks of the session being shown (cars add to it).</summary>
    public static SkidMarks? Active { get; set; }

    private const int Max = 1500;
    private const double FadeSeconds = 150;
    private readonly double[] _born = new double[Max];
    private readonly float[] _alpha = new float[Max];
    private int _next;
    private double _time;
    private double _refresh;

    public SkidMarks()
    {
        Name = "SkidMarks";
        CastShadow = ShadowCastingSetting.Off;
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new QuadMesh { Size = Vector2.One, Orientation = PlaneMesh.OrientationEnum.Y },
            InstanceCount = Max,
        };
        var hidden = new Transform3D(Basis.Identity.Scaled(Vector3.Zero), new Vector3(0, -1000, 0));
        for (int i = 0; i < Max; i++)
        {
            mm.SetInstanceTransform(i, hidden);
            mm.SetInstanceColor(i, new Color(0, 0, 0, 0));
        }
        Multimesh = mm;
        MaterialOverride = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
            AlbedoColor = Colors.White,
            Roughness = 1,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RenderPriority = 1,
        };
    }

    /// <summary>A strip of rubber from <paramref name="from"/> to <paramref name="to"/> (contact points on the road).</summary>
    public void Add(Vector3 from, Vector3 to, float width, float alpha)
    {
        var dir = to - from;
        float len = dir.Length();
        if (len < 1e-3f) return;
        var side = dir.Cross(Vector3.Up).Normalized() * width;
        var basis = new Basis(side, Vector3.Up, dir);
        var mid = (from + to) * 0.5f + Vector3.Up * 0.012f;
        int i = _next;
        _next = (_next + 1) % Max;
        _born[i] = _time;
        _alpha[i] = alpha;
        Multimesh.SetInstanceTransform(i, new Transform3D(basis, mid));
        Multimesh.SetInstanceColor(i, new Color(0.04f, 0.04f, 0.045f, alpha));
    }

    public override void _Process(double delta)
    {
        _time += delta;
        _refresh -= delta;
        if (_refresh > 0) return;
        _refresh = 1.0;
        // Slow fade: rewrite the colours of marks that are getting old.
        for (int i = 0; i < Max; i++)
        {
            if (_alpha[i] <= 0) continue;
            double age = _time - _born[i];
            float a = _alpha[i] * (float)Mathf.Clamp(1 - age / FadeSeconds, 0, 1);
            if (a <= 0.01f) _alpha[i] = 0;
            Multimesh.SetInstanceColor(i, new Color(0.04f, 0.04f, 0.045f, a));
        }
    }
}
