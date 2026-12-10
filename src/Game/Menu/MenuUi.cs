using System.Linq;
using System;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Look and building blocks of the menus: the web client's palette (#0B1017 background, #E10600 red,
/// #00B8FF accent) with the race HUD's Titillium fonts, sized for a landscape phone.
/// </summary>
public static class Ui
{
    public static readonly Color Background = new("#0B1017");
    public static readonly Color Background2 = new("#121923");
    public static readonly Color Surface = new("#1E2938");
    public static readonly Color SurfaceLight = new("#273445");
    public static readonly Color SurfaceHover = new("#324257");
    public static readonly Color Panel = new(0.07f, 0.098f, 0.137f, 0.96f);
    public static readonly Color Border = new(1, 1, 1, 0.08f);
    public static readonly Color Primary = new("#E10600");
    public static readonly Color PrimaryHover = new("#FF2B25");
    public static readonly Color Secondary = new("#00B8FF");
    public static readonly Color Success = new("#30D158");
    public static readonly Color Warning = new("#FFB020");
    public static readonly Color Danger = new("#FF4D4F");
    public static readonly Color Text = Colors.White;
    public static readonly Color TextSecondary = new("#B5C0CD");
    public static readonly Color TextMuted = new("#7E8A99");

    public static FontFile Regular = null!, Semi = null!, Bold = null!, Black = null!;

    /// <summary>Wide display face for titles (the web's --font-racing-wide).</summary>
    public static FontFile Wide = null!;

    /// <summary>The web client's racing fonts (Formula1 Regular/Bold/Wide); Titillium as a fallback.</summary>
    public static void LoadFonts()
    {
        if (Regular != null) return;
        FontFile Load(string path, string fallback) => GD.Load<FontFile>(path) ?? GD.Load<FontFile>(fallback);
        Regular = Load("res://assets/fonts/f1/Formula1-Regular.ttf", "res://assets/fonts/TitilliumWeb-SemiBold.ttf");
        Semi = Regular;
        Bold = Load("res://assets/fonts/f1/Formula1-Bold.ttf", "res://assets/fonts/TitilliumWeb-Bold.ttf");
        Black = Bold;
        Wide = Load("res://assets/fonts/f1/Formula1-Wide.ttf", "res://assets/fonts/TitilliumWeb-Black.ttf");
    }

    public static Theme BuildTheme()
    {
        LoadFonts();
        var t = new Theme { DefaultFont = Semi, DefaultFontSize = 20 };
        t.SetStylebox("panel", "PanelContainer", Box(Panel, 10, 18, 14, Border));
        t.SetColor("font_color", "Label", Text);
        foreach (var (state, color) in new[] { ("normal", Surface), ("hover", SurfaceHover), ("pressed", SurfaceLight), ("hover_pressed", SurfaceLight), ("disabled", new Color(0.1f, 0.13f, 0.18f, 0.8f)) })
            t.SetStylebox(state, "Button", Box(color, 8, 20, 10));
        t.SetStylebox("focus", "Button", new StyleBoxEmpty());
        t.SetFont("font", "Button", Bold);
        t.SetFontSize("font_size", "Button", 20);
        t.SetColor("font_color", "Button", Text);
        t.SetColor("font_hover_color", "Button", Text);
        t.SetColor("font_pressed_color", "Button", Text);
        t.SetColor("font_hover_pressed_color", "Button", Text);
        t.SetColor("font_disabled_color", "Button", new Color(1, 1, 1, 0.3f));
        var field = Box(Background2, 8, 18, 12, new Color(1, 1, 1, 0.45f));
        var fieldFocus = Box(Background2, 8, 18, 12, Colors.White);
        foreach (var type in new[] { "LineEdit", "TextEdit" })
        {
            t.SetStylebox("normal", type, field);
            t.SetStylebox("focus", type, fieldFocus);
            t.SetStylebox("read_only", type, field);
            t.SetColor("font_color", type, Text);
            t.SetColor("font_placeholder_color", type, new Color(1, 1, 1, 0.4f));
            t.SetColor("caret_color", type, Primary);
            t.SetFontSize("font_size", type, 24);
        }
        t.SetStylebox("panel", "PopupPanel", Box(Panel, 10, 12, 12, Border));
        t.SetStylebox("grabber", "VScrollBar", Box(new Color(1, 1, 1, 0.18f), 4, 0, 0));
        t.SetStylebox("grabber_highlight", "VScrollBar", Box(new Color(1, 1, 1, 0.3f), 4, 0, 0));
        t.SetStylebox("scroll", "VScrollBar", new StyleBoxEmpty());
        return t;
    }

    public static StyleBoxFlat Box(Color color, int radius, float padX, float padY, Color? border = null, int borderWidth = 2)
    {
        var b = new StyleBoxFlat { BgColor = color };
        b.SetCornerRadiusAll(radius);
        b.ContentMarginLeft = b.ContentMarginRight = padX;
        b.ContentMarginTop = b.ContentMarginBottom = padY;
        if (border is { A: > 0 } c)
        {
            b.BorderColor = c;
            b.SetBorderWidthAll(borderWidth);
        }
        return b;
    }

    public static Label Label(string text, int size = 22, Color? color = null, FontFile? font = null, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var l = new Label { Text = text, HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontOverride("font", font ?? Semi);
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color ?? Text);
        return l;
    }

    /// <summary>Formula1 Wide runs about 30% wider than the body face, so titles are set smaller.</summary>
    public static Label Title(string text, int size = 40) => Label(text.ToUpperInvariant(), (int)(size * 0.72f), Text, Wide);
    public static Label Caption(string text, int size = 18) => Label(text.ToUpperInvariant(), size, TextMuted, Bold);

    public static Label Paragraph(string text, int size = 21, Color? color = null)
    {
        var l = Label(text, size, color ?? TextSecondary);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(80, 0);
        l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return l;
    }

    public enum Variant { Primary, Secondary, Ghost, Danger, Success }

    public static Button Button(string text, Action onPressed, Variant variant = Variant.Secondary, float minWidth = 0, float height = 64)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(minWidth, height) };
        Style(b, variant);
        b.Pressed += onPressed;
        return b;
    }

    public static void Style(Button b, Variant variant)
    {
        Color bg = variant switch
        {
            Variant.Primary => Primary,
            Variant.Danger => new Color(Danger, 0.18f),
            Variant.Success => Success.Darkened(0.35f),
            Variant.Ghost => new Color(1, 1, 1, 0.06f),
            _ => Surface,
        };
        Color? border = variant switch { Variant.Ghost => new Color(1, 1, 1, 0.5f), Variant.Danger => Danger, _ => null };
        b.AddThemeStyleboxOverride("normal", Box(bg, 8, 22, 10, border));
        b.AddThemeStyleboxOverride("hover", Box(bg.Lightened(0.12f), 8, 22, 10, border));
        b.AddThemeStyleboxOverride("pressed", Box(bg.Darkened(0.15f), 8, 22, 10, border));
        b.AddThemeStyleboxOverride("hover_pressed", Box(bg.Darkened(0.15f), 8, 22, 10, border));
        b.AddThemeStyleboxOverride("disabled", Box(new Color(bg, bg.A * 0.35f), 8, 22, 10, border is { } c ? new Color(c, 0.25f) : null));
        if (variant == Variant.Danger) b.AddThemeColorOverride("font_color", Danger);
    }

    /// <summary>A toggle chip (filters, seasons, assignments).</summary>
    public static Button Chip(string text, bool selected, Action onPressed, float minWidth = 0)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(minWidth, 56) };
        SetChip(b, selected);
        b.Pressed += onPressed;
        return b;
    }

    public static void SetChip(Button b, bool selected)
    {
        var bg = selected ? new Color(Primary, 0.22f) : new Color(1, 1, 1, 0.05f);
        var border = selected ? Primary : new Color(1, 1, 1, 0.18f);
        foreach (var s in new[] { "normal", "hover", "pressed", "hover_pressed" })
            b.AddThemeStyleboxOverride(s, Box(s == "hover" ? bg.Lightened(0.08f) : bg, 22, 20, 8, border));
        b.AddThemeStyleboxOverride("disabled", Box(new Color(1, 1, 1, 0.02f), 22, 20, 8, new Color(1, 1, 1, 0.08f)));
        b.AddThemeFontSizeOverride("font_size", 20);
    }

    public static PanelContainer Card(Color? color = null, Color? border = null, int padX = 22, int padY = 18)
    {
        var p = new PanelContainer();
        p.AddThemeStyleboxOverride("panel", Box(color ?? Panel, 10, padX, padY, border ?? Border));
        return p;
    }

    /// <summary>A card with a photo behind its content (darkened so text stays readable), clipped to the rounded card.</summary>
    public static (PanelContainer Card, MarginContainer Content) ImageCard(string texturePath, Color tint, Color border, int pad = 26)
    {
        var card = new PanelContainer { ClipChildren = CanvasItem.ClipChildrenMode.AndDraw };
        card.AddThemeStyleboxOverride("panel", Box(Panel, 12, 0, 0, border));
        if (GD.Load<Texture2D>(texturePath) is { } tex)
            card.AddChild(new TextureRect
            {
                Texture = tex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });
        card.AddChild(new GradientShade { Tint = tint, MouseFilter = Control.MouseFilterEnum.Ignore });
        var content = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Pass };
        foreach (var side in new[] { "left", "top", "right", "bottom" }) content.AddThemeConstantOverride("margin_" + side, pad);
        card.AddChild(content);
        return (card, content);
    }

    public static VBoxContainer VBox(int separation = 12, Node? into = null)
    {
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", separation);
        into?.AddChild(v);
        return v;
    }

    public static HBoxContainer HBox(int separation = 12, Node? into = null)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", separation);
        into?.AddChild(h);
        return h;
    }

    public static Control Spacer(bool horizontal = true) => new()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore,
        SizeFlagsHorizontal = horizontal ? Control.SizeFlags.ExpandFill : Control.SizeFlags.Fill,
        SizeFlagsVertical = horizontal ? Control.SizeFlags.Fill : Control.SizeFlags.ExpandFill,
    };

    public static T Expand<T>(T c, bool horizontal = true, bool vertical = false) where T : Control
    {
        if (horizontal) c.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        if (vertical) c.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        return c;
    }

    /// <summary>A vertical scroller for touch: drag anywhere to scroll, no visible bar.</summary>
    public static ScrollContainer Scroll(Control content)
    {
        var s = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            ScrollDeadzone = 14,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        s.AddChild(content);
        return s;
    }

    /// <summary>Round badge with initials (people) or a team abbreviation, tinted.</summary>
    public static Control Badge(string text, Color color, float size = 56, bool square = false)
    {
        var p = new PanelContainer { CustomMinimumSize = new Vector2(size, size), MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        var b = Box(new Color(color, 0.22f), square ? 8 : (int)(size / 2), 0, 0, color);
        p.AddThemeStyleboxOverride("panel", b);
        var l = Label(text, (int)(size * 0.36f), Text, Black, HorizontalAlignment.Center);
        l.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        p.AddChild(l);
        return p;
    }

    /// <summary>A team chip: colour stripe + abbreviation.</summary>
    public static Control TeamTag(string abbreviation, string colorHex, string? name = null, int size = 20)
    {
        var h = HBox(10);
        h.MouseFilter = Control.MouseFilterEnum.Ignore;
        var stripe = new ColorRect { Color = new Color(colorHex), CustomMinimumSize = new Vector2(6, size + 14), MouseFilter = Control.MouseFilterEnum.Ignore };
        h.AddChild(stripe);
        h.AddChild(Label(abbreviation, size, Text, Black));
        if (name != null) h.AddChild(Label(name, size, TextSecondary));
        return h;
    }

    /// <summary>A thin horizontal meter (0..1).</summary>
    public static Control Meter(double value, Color color, float width = 0, float height = 10) =>
        new MeterBar { Value = (float)Math.Clamp(value, 0, 1), FillColor = color, CustomMinimumSize = new Vector2(width, height), MouseFilter = Control.MouseFilterEnum.Ignore };

    public static Color Tone(int value) => value >= 75 ? Success : value >= 50 ? Warning : Danger;

    public static string Money(long amount)
    {
        double a = Math.Abs(amount);
        string s = a >= 1_000_000 ? $"{amount / 1_000_000.0:0.##} M $" : a >= 1_000 ? $"{amount / 1_000.0:0.#} K $" : $"{amount} $";
        return s.Replace('.', ',');
    }

    public static string Initials(string name)
    {
        var parts = name.Replace("(IA)", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant(),
            _ => $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant(),
        };
    }

    /// <summary>Five stars from an overall rating, in steps of 10 (as the web's StaffStars).</summary>
    public static Control Stars(int overall, float size = 22) =>
        new StarsView { Rating = Math.Clamp(overall / 20f, 0, 5), CustomMinimumSize = new Vector2(size * 5 + 8, size), MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };

    public static void Clear(Node node)
    {
        foreach (var c in node.GetChildren()) { node.RemoveChild(c); c.QueueFree(); }
    }
}

/// <summary>A rounded progress bar (stats, payroll, patience).</summary>
public partial class MeterBar : Control
{
    public float Value;
    public Color FillColor = Ui.Success;

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        int radius = (int)(Size.Y / 2);
        var bg = new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.08f) };
        bg.SetCornerRadiusAll(radius);
        DrawStyleBox(bg, r);
        if (Value <= 0) return;
        var fill = new StyleBoxFlat { BgColor = FillColor };
        fill.SetCornerRadiusAll(radius);
        DrawStyleBox(fill, new Rect2(0, 0, Mathf.Max(Size.Y, Size.X * Value), Size.Y));
    }
}

public partial class StarsView : Control
{
    public float Rating;

    public override void _Draw()
    {
        float s = Size.Y, gap = (Size.X - 5 * s) / 4;
        for (int i = 0; i < 5; i++)
        {
            var c = new Vector2(i * (s + gap) + s / 2, s / 2);
            var pts = new Vector2[10];
            for (int k = 0; k < 10; k++)
            {
                float r = k % 2 == 0 ? s / 2 : s * 0.21f;
                float a = -Mathf.Pi / 2 + k * Mathf.Pi / 5;
                pts[k] = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
            float fill = Mathf.Clamp(Rating - i, 0, 1);
            DrawColoredPolygon(pts, new Color(1, 1, 1, 0.14f));
            if (fill >= 0.5f) DrawColoredPolygon(pts, Ui.Warning);
        }
    }
}

/// <summary>Left-to-right darkening over a photo: solid where the text sits, clear on the far side.</summary>
public partial class GradientShade : Control
{
    public Color Tint = new(0.043f, 0.063f, 0.09f);

    public override void _Draw()
    {
        var grad = new Gradient();
        grad.SetColor(0, new Color(Tint, 0.96f));
        grad.SetColor(1, new Color(Tint, 0.25f));
        grad.AddPoint(0.55f, new Color(Tint, 0.75f));
        var tex = new GradientTexture2D { Gradient = grad, Width = 256, Height = 4 };
        DrawTextureRect(tex, new Rect2(Vector2.Zero, Size), false);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }
}

/// <summary>A radar of skills (0..1 each): the drivers' profile in Plantilla.</summary>
public partial class RadarChart : Control
{
    private readonly string[] _labels;
    private readonly float[] _values;
    private readonly Color _color;

    public RadarChart(string[] labels, float[] values, Color color)
    {
        _labels = labels;
        _values = values;
        _color = color;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        int n = _labels.Length;
        if (n < 3) return;
        var c = Size / 2 + new Vector2(0, 6);
        float r = Mathf.Min(Size.X, Size.Y) / 2 - 46;
        Vector2 P(int i, float k) => c + new Vector2(Mathf.Sin(Mathf.Tau * i / n), -Mathf.Cos(Mathf.Tau * i / n)) * r * k;
        foreach (float k in new[] { 0.25f, 0.5f, 0.75f, 1f })
        {
            var ring = Enumerable.Range(0, n + 1).Select(i => P(i % n, k)).ToArray();
            DrawPolyline(ring, new Color(1, 1, 1, k == 1 ? 0.22f : 0.08f), 2, true);
        }
        for (int i = 0; i < n; i++) DrawLine(c, P(i, 1), new Color(1, 1, 1, 0.08f), 2, true);
        var pts = Enumerable.Range(0, n).Select(i => P(i, Mathf.Clamp(_values[i], 0.05f, 1))).ToArray();
        DrawColoredPolygon(pts, new Color(_color, 0.35f));
        DrawPolyline(pts.Append(pts[0]).ToArray(), _color.Lightened(0.2f), 3, true);
        foreach (var p in pts) DrawCircle(p, 5, _color.Lightened(0.35f));
        var font = Ui.Bold;
        for (int i = 0; i < n; i++)
        {
            var at = P(i, 1.17f);
            var size = font.GetStringSize(_labels[i], HorizontalAlignment.Left, -1, 15);
            DrawString(font, at - new Vector2(size.X / 2, -size.Y / 3), _labels[i], HorizontalAlignment.Left, -1, 15, Ui.TextSecondary);
        }
    }
}
