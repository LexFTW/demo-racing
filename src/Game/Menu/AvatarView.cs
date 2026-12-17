using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// The signed-in manager's picture, round: the Google profile photo when there is one (downloaded once and
/// kept in user://avatars), the initials until it arrives or when there's none.
/// </summary>
public partial class AvatarView : Control
{
    private static readonly Dictionary<string, Texture2D> Loaded = new();
    private const string CacheDir = "user://avatars";

    private static Shader? _round;
    private static Shader Round => _round ??= new Shader
    {
        Code = """
            shader_type canvas_item;
            void fragment() {
                vec4 c = texture(TEXTURE, UV);
                float d = distance(UV, vec2(0.5));
                c.a *= 1.0 - smoothstep(0.48, 0.5, d);
                COLOR = c;
            }
            """,
    };

    private readonly string _url;
    private readonly float _size;

    public AvatarView(string name, string url, float size)
    {
        _url = url;
        _size = size;
        CustomMinimumSize = new Vector2(size, size);
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = MouseFilterEnum.Ignore;
        var badge = Ui.Badge(Ui.Initials(name), Ui.Secondary, size);
        badge.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(badge);
    }

    public override void _Ready()
    {
        if (string.IsNullOrEmpty(_url)) return;
        if (Loaded.TryGetValue(_url, out var tex)) { ShowPicture(tex); return; }
        string file = $"{CacheDir}/{_url.Md5Text()}.img";
        if (FileAccess.FileExists(file) && Decode(FileAccess.GetFileAsBytes(file)) is { } cached) { Loaded[_url] = cached; ShowPicture(cached); return; }

        var http = new HttpRequest();
        AddChild(http);
        http.RequestCompleted += (result, code, _, body) =>
        {
            http.QueueFree();
            if (result != (long)HttpRequest.Result.Success || code != 200 || Decode(body) is not { } t) return;
            DirAccess.MakeDirRecursiveAbsolute(CacheDir);
            using (var f = FileAccess.Open(file, FileAccess.ModeFlags.Write)) f?.StoreBuffer(body);
            Loaded[_url] = t;
            if (IsInstanceValid(this)) ShowPicture(t);
        };
        // Google's photo URLs end in "=s96-c" (size and crop): ask for one sharp enough for the header.
        string url = System.Text.RegularExpressions.Regex.Replace(_url, @"=s\d+-c$", "=s192-c");
        if (http.Request(url) != Error.Ok) http.QueueFree();
    }

    private static Texture2D? Decode(byte[] data)
    {
        var img = new Image();
        if (img.LoadJpgFromBuffer(data) != Error.Ok && img.LoadPngFromBuffer(data) != Error.Ok && img.LoadWebpFromBuffer(data) != Error.Ok)
            return null;
        return ImageTexture.CreateFromImage(img);
    }

    private void ShowPicture(Texture2D tex)
    {
        foreach (var c in GetChildren()) if (c is not HttpRequest) c.QueueFree();
        var pic = new TextureRect
        {
            Texture = tex,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            CustomMinimumSize = new Vector2(_size, _size),
            MouseFilter = MouseFilterEnum.Ignore,
            Material = new ShaderMaterial { Shader = Round },
        };
        pic.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(pic);
    }
}
