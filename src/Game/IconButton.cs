using System;
using Godot;

namespace DemoRacing.Game;

public enum IconKind { Menu, Camera, Pause, Play, Fast, Panels, PanelsShow, Timing, Radar }

/// <summary>
/// Square icon button drawn with vector shapes (no icon font needed), optionally with a row of dots
/// under the icon showing which of several states is active (camera, speed) and a small caption.
/// </summary>
public partial class IconButton : Button
{
    public IconKind Kind;
    public int Dots;
    public int ActiveDot;
    public string Caption = "";
    private readonly Color _color;

    public IconButton() { }

    public IconButton(IconKind kind, Action onPressed, int dots, Color color)
    {
        Kind = kind;
        Dots = dots;
        _color = color;
        FocusMode = FocusModeEnum.None;
        CustomMinimumSize = new Vector2(78, 72);
        var normal = new StyleBoxFlat { BgColor = color };
        normal.SetCornerRadiusAll(8);
        AddThemeStyleboxOverride("normal", normal);
        var hover = (StyleBoxFlat)normal.Duplicate();
        hover.BgColor = color.Lightened(0.1f);
        AddThemeStyleboxOverride("hover", hover);
        var pressed = (StyleBoxFlat)normal.Duplicate();
        pressed.BgColor = color.Darkened(0.2f);
        AddThemeStyleboxOverride("pressed", pressed);
        Pressed += onPressed;
    }

    public override void _Draw()
    {
        var size = Size;
        var c = new Vector2(size.X / 2, Dots > 0 ? size.Y * 0.42f : size.Y / 2);
        var white = Colors.White;
        switch (Kind)
        {
            case IconKind.Menu:
                for (int i = -1; i <= 1; i++)
                    DrawRect(new Rect2(c.X - 15, c.Y + i * 9 - 2, 30, 4), white);
                break;
            case IconKind.Camera:
                DrawRect(new Rect2(c.X - 17, c.Y - 9, 24, 18), white);
                DrawColoredPolygon(new[] { new Vector2(c.X + 8, c.Y - 2), new Vector2(c.X + 17, c.Y - 8), new Vector2(c.X + 17, c.Y + 8), new Vector2(c.X + 8, c.Y + 2) }, white);
                DrawCircle(new Vector2(c.X - 11, c.Y - 13), 4, white);
                DrawCircle(new Vector2(c.X - 1, c.Y - 13), 4, white);
                break;
            case IconKind.Pause:
                DrawRect(new Rect2(c.X - 10, c.Y - 12, 7, 24), white);
                DrawRect(new Rect2(c.X + 3, c.Y - 12, 7, 24), white);
                break;
            case IconKind.Play:
                DrawColoredPolygon(new[] { new Vector2(c.X - 9, c.Y - 13), new Vector2(c.X + 13, c.Y), new Vector2(c.X - 9, c.Y + 13) }, white);
                break;
            case IconKind.Panels:
            case IconKind.PanelsShow:
            {
                // Screen outline with the two side panels; hollow panels when they are hidden.
                var r = new Rect2(c.X - 18, c.Y - 12, 36, 24);
                DrawRect(r, white, false, 2.5f);
                var left = new Rect2(c.X - 15, c.Y - 9, 8, 18);
                var right = new Rect2(c.X + 7, c.Y - 9, 8, 18);
                bool filled = Kind == IconKind.Panels;
                DrawRect(left, white, filled, filled ? -1 : 1.5f);
                DrawRect(right, white, filled, filled ? -1 : 1.5f);
                break;
            }
            case IconKind.Fast:
                for (int i = 0; i < 2; i++)
                {
                    float x = c.X - 14 + i * 14;
                    DrawColoredPolygon(new[] { new Vector2(x, c.Y - 11), new Vector2(x + 13, c.Y), new Vector2(x, c.Y + 11) }, white);
                }
                break;
            case IconKind.Timing:
                // A timing sheet: rows with a position block and a time bar.
                for (int i = 0; i < 4; i++)
                {
                    float y = c.Y - 12 + i * 7;
                    DrawRect(new Rect2(c.X - 17, y, 6, 4), i == 0 ? new Color("#b36bff") : white);
                    DrawRect(new Rect2(c.X - 8, y, 25 - i * 3, 4), white);
                }
                break;
            case IconKind.Radar:
                // Radar: rings, a sweep and a rain cell.
                DrawArc(c, 15, 0, Mathf.Tau, 32, white, 2.2f, true);
                DrawArc(c, 8, 0, Mathf.Tau, 24, new Color(1, 1, 1, 0.6f), 1.6f, true);
                DrawLine(c, c + new Vector2(11, -11), white, 2.4f, true);
                DrawCircle(c + new Vector2(-6, 5), 3.6f, new Color("#6fb1ff"));
                break;
        }
        if (Dots > 0)
        {
            float y = size.Y - 13;
            float start = c.X - (Dots - 1) * 6;
            for (int i = 0; i < Dots; i++)
                DrawCircle(new Vector2(start + i * 12, y), 3.2f, i == ActiveDot ? new Color("#7cf2a6") : new Color(1, 1, 1, 0.35f));
        }
    }
}
