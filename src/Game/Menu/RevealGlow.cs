using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>A soft halo of light behind what a reveal screen presents (rings fading out from the middle).</summary>
public partial class RevealGlow : Control
{
    public Color Tint { get; set; } = new(0, 0.72f, 1);

    public RevealGlow()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        var c = Size / 2;
        float r = Mathf.Min(Size.X, Size.Y) / 2;
        for (int i = 18; i >= 1; i--)
        {
            float k = i / 18f;
            DrawCircle(c, r * k, new Color(Tint, 0.035f * (1.1f - k)));
        }
    }
}
