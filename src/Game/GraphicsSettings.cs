using Godot;

namespace DemoRacing.Game;

public enum GraphicsQuality { Low, Medium, High }

/// <summary>
/// Quality preset and frame-rate cap, saved in user://settings.cfg. On phones the 3D world is rendered below
/// the screen resolution and upscaled with FSR (the UI stays at full resolution), and <see cref="Update"/>
/// moves that render scale between the preset's limits from the measured GPU time, so the game keeps its
/// frame rate when the scene gets heavy (start, crowded stands) and looks sharper when there is headroom.
/// </summary>
public static class GraphicsSettings
{
    private const string Path = "user://settings.cfg";

    public static GraphicsQuality Quality { get; private set; } = GraphicsQuality.High;
    public static int Fps { get; private set; } = 60;
    /// <summary>Soft backgrounds: what the player chose or, if nothing yet, on except in the low preset.</summary>
    public static bool DepthOfField => _depthOfField ?? Quality != GraphicsQuality.Low;
    private static bool? _depthOfField;
    public static readonly int[] FpsOptions = { 30, 60, 90, 120 };

    /// <summary>Current 3D render scale (fraction of the screen resolution).</summary>
    public static float RenderScale { get; private set; } = 1f;

    private static readonly bool Mobile = OS.HasFeature("mobile") || System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--mobile") >= 0;
    private static Viewport? _viewport;
    private static double _gpuAverage;
    private static double _sinceChange;

    private static (float Min, float Max, float LodPixels, bool Shadows, float ShadowDistance) Preset => Quality switch
    {
        GraphicsQuality.Low => (0.5f, 0.65f, 6f, false, 0f),
        GraphicsQuality.Medium => (0.6f, 0.8f, 3f, true, 60f),
        _ => Mobile ? (0.7f, 0.95f, 2f, true, 90f) : (1f, 1f, 1f, true, 90f),
    };

    /// <summary>HUD scale on phones (see <see cref="Apply"/>).</summary>
    public static float UiScale = 1.12f;

    public static string QualityLabel => Quality switch { GraphicsQuality.Low => "BAJA", GraphicsQuality.Medium => "MEDIA", _ => "ALTA" };

    public static void Load()
    {
        var cfg = new ConfigFile();
        cfg.Load(Path);
        // First run on a phone: 120 Hz screens get 120 fps, the rest their own refresh rate.
        int screenHz = Mathf.RoundToInt(DisplayServer.ScreenGetRefreshRate());
        int defaultFps = Mobile ? (screenHz >= 110 ? 120 : screenHz >= 85 ? 90 : 60) : 0;
        Quality = (GraphicsQuality)(int)cfg.GetValue("graphics", "quality", (int)GraphicsQuality.High);
        Fps = (int)cfg.GetValue("graphics", "fps", defaultFps);
        _depthOfField = cfg.HasSectionKey("graphics", "depth_of_field") ? (bool)cfg.GetValue("graphics", "depth_of_field") : null;
    }

    private static void Save()
    {
        var cfg = new ConfigFile();
        cfg.Load(Path);
        cfg.SetValue("graphics", "quality", (int)Quality);
        cfg.SetValue("graphics", "fps", Fps);
        if (_depthOfField is { } chosen) cfg.SetValue("graphics", "depth_of_field", chosen);
        cfg.Save(Path);
    }

    public static void CycleQuality() =>
        SetQuality(Quality switch { GraphicsQuality.High => GraphicsQuality.Medium, GraphicsQuality.Medium => GraphicsQuality.Low, _ => GraphicsQuality.High });

    public static void SetQuality(GraphicsQuality quality)
    {
        Quality = quality;
        Save();
        if (_viewport != null) Apply(_viewport);
    }

    public static void SetDepthOfField(bool on)
    {
        _depthOfField = on;
        Save();
    }

    public static void CycleFps()
    {
        int i = System.Array.IndexOf(FpsOptions, Fps);
        SetFps(FpsOptions[(i + 1) % FpsOptions.Length]);
    }

    public static void SetFps(int fps)
    {
        Fps = fps;
        Save();
        Engine.MaxFps = Fps;
    }

    public static string FpsLabel => Fps <= 0 ? "FPS: MÁX" : $"FPS: {Fps}";

    /// <summary>Applies the preset to the main viewport and the sun; call again after the world is rebuilt.</summary>
    public static void Apply(Viewport viewport, DirectionalLight3D? sun = null)
    {
        _viewport = viewport;
        var p = Preset;
        Engine.MaxFps = Fps;
        viewport.MeshLodThreshold = p.LodPixels;
        // Phones: the HUD is laid out on a 1920x1080 canvas; on a ~6.5" screen that makes text tiny, so the
        // canvas is scaled up a little (the timing tower still fits all 22 rows at full height).
        if (viewport is Window window) window.ContentScaleFactor = Mobile ? UiScale : 1f;
        if (Mobile)
        {
            viewport.Scaling3DMode = Viewport.Scaling3DModeEnum.Fsr;
            viewport.FsrSharpness = 0.35f;
            RenderScale = Mathf.Clamp(RenderScale, p.Min, p.Max);
            if (RenderScale <= 0 || RenderScale > p.Max) RenderScale = p.Max;
            viewport.Scaling3DScale = RenderScale;
            RenderingServer.ViewportSetMeasureRenderTime(viewport.GetViewportRid(), true);
        }
        else
        {
            RenderScale = 1f;
            viewport.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
            viewport.Scaling3DScale = 1f;
        }
        _sun = sun ?? _sun;
        if (_sun != null)
        {
            _sun.ShadowEnabled = p.Shadows;
            _sun.DirectionalShadowMaxDistance = p.ShadowDistance;
            // Two cascades are plenty for a low camera and half the cost of four.
            _sun.DirectionalShadowMode = Mobile ? DirectionalLight3D.ShadowMode.Parallel2Splits : DirectionalLight3D.ShadowMode.Parallel4Splits;
        }
    }

    private static DirectionalLight3D? _sun;

    /// <summary>Drops the references to the scene's viewport and sun (scene closing).</summary>
    public static void Detach()
    {
        _viewport = null;
        _sun = null;
    }

    /// <summary>Dynamic resolution on phones: call every frame.</summary>
    public static void Update(double delta)
    {
        if (!Mobile || _viewport == null) return;
        double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewport.GetViewportRid());
        if (gpu <= 0) return;
        _gpuAverage = _gpuAverage <= 0 ? gpu : Mathf.Lerp(_gpuAverage, gpu, 1 - Mathf.Exp(-(float)delta * 2f));
        _sinceChange += delta;
        int fps = Fps > 0 ? Fps : Mathf.Max(60, Mathf.RoundToInt(DisplayServer.ScreenGetRefreshRate()));
        double budget = 1000.0 / fps;
        var p = Preset;
        float scale = RenderScale;
        // GPU cost grows roughly with the pixel count, i.e. with the square of the scale.
        if (_gpuAverage > budget * 0.92 && _sinceChange > 0.7 && scale > p.Min) scale = Mathf.Max(p.Min, scale - 0.05f);
        else if (_gpuAverage < budget * 0.7 && _sinceChange > 3 && scale < p.Max) scale = Mathf.Min(p.Max, scale + 0.05f);
        if (Mathf.IsEqualApprox(scale, RenderScale)) return;
        RenderScale = scale;
        _viewport.Scaling3DScale = scale;
        _sinceChange = 0;
    }
}
