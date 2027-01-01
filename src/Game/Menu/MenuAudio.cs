using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Menu music (see <see cref="Track"/>) and interface sounds (made by tools/make_menu_audio.py). The music loops while the menus are
/// open (fading in) and stops with them when a race starts. Every button in the menus clicks on its own:
/// the node watches the tree and hooks each new button — tabs and chips tick lighter, primary actions
/// confirm, "‹" buttons go back; toasts chime, errors buzz. Music and sounds can be turned off (saved).
/// </summary>
public partial class MenuAudio : Node
{
    public enum Sfx { Click, Tab, Confirm, Back, Error, Notify }

    private const string ConfigPath = "user://audio.cfg";
    private const string Bus = "Menu";
    private const float MusicDb = -9f;
    /// <summary>
    /// The music that plays. "menu_music_v2": recorded orchestra (tools/make_menu_music_v2.py). To go back to the first
    /// one, all synthesised (tools/make_menu_music.py), write "menu_music": its file is still there, at the same level.
    /// </summary>
    private const string Track = "menu_music_v2";

    public static MenuAudio? Instance { get; private set; }
    public static bool MusicOn { get; private set; } = true;
    public static bool SoundsOn { get; private set; } = true;

    private AudioStreamPlayer _music = null!;
    private readonly AudioStreamPlayer[] _sfx = new AudioStreamPlayer[4];
    private int _next;
    private readonly System.Collections.Generic.Dictionary<Sfx, AudioStream?> _streams = new();

    public override void _Ready()
    {
        Instance = this;
        var cfg = new ConfigFile();
        cfg.Load(ConfigPath);
        MusicOn = (bool)cfg.GetValue("audio", "music", true);
        SoundsOn = (bool)cfg.GetValue("audio", "sounds", true);
        if (AudioServer.GetBusIndex(Bus) < 0)
        {
            AudioServer.AddBus();
            int b = AudioServer.BusCount - 1;
            AudioServer.SetBusName(b, Bus);
            AudioServer.SetBusSend(b, "Master");
        }

        string music = GameAudio.Dir + Track + ".ogg";
        var stream = ResourceLoader.Exists(music) ? GD.Load<AudioStream>(music) : null;
        if (stream is AudioStreamOggVorbis ogg) ogg.Loop = true;
        _music = new AudioStreamPlayer { Stream = stream, Bus = Bus, VolumeDb = -60 };
        AddChild(_music);
        for (int i = 0; i < _sfx.Length; i++) { _sfx[i] = new AudioStreamPlayer { Bus = Bus, VolumeDb = -4 }; AddChild(_sfx[i]); }
        foreach (var (k, file) in new[] { (Sfx.Click, "ui_click"), (Sfx.Tab, "ui_tab"), (Sfx.Confirm, "ui_confirm"), (Sfx.Back, "ui_back"), (Sfx.Error, "ui_error"), (Sfx.Notify, "ui_notify") })
            _streams[k] = GameAudio.Load(file);

        GetTree().NodeAdded += Hook;
        if (MusicOn) FadeIn();
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        GetTree().NodeAdded -= Hook;
    }

    private void FadeIn()
    {
        if (_music.Stream == null) return;
        if (!_music.Playing) _music.Play();
        var tw = CreateTween();
        tw.TweenProperty(_music, "volume_db", MusicDb, 2.5f).SetTrans(Tween.TransitionType.Sine);
    }

    /// <summary>Every button of the menus sounds when pressed; which sound depends on what it is.</summary>
    private void Hook(Node node)
    {
        if (node is not BaseButton b || b.HasMeta("sfx_hooked")) return;
        b.SetMeta("sfx_hooked", true);
        b.Pressed += () =>
        {
            if (b.HasMeta("sfx")) { Play((Sfx)(int)b.GetMeta("sfx")); return; }
            string text = (b as Button)?.Text ?? "";
            Play(text.TrimStart().StartsWith("‹") ? Sfx.Back : Sfx.Click);
        };
    }

    /// <summary>Plays an interface sound (if sounds are on).</summary>
    public static void Play(Sfx s)
    {
        if (!SoundsOn || Instance is not { } a || !a._streams.TryGetValue(s, out var st) || st == null) return;
        var p = a._sfx[a._next++ % a._sfx.Length];
        p.Stream = st;
        p.PitchScale = s is Sfx.Click or Sfx.Tab ? (float)GD.RandRange(0.97, 1.03) : 1f;
        p.Play();
    }

    public static void ToggleMusic()
    {
        MusicOn = !MusicOn;
        Save();
        if (Instance is not { } a) return;
        if (MusicOn) a.FadeIn();
        else
        {
            var tw = a.CreateTween();
            tw.TweenProperty(a._music, "volume_db", -60f, 0.6f);
            tw.TweenCallback(Callable.From(() => { if (!MusicOn) a._music.Stop(); }));
        }
    }

    public static void ToggleSounds()
    {
        SoundsOn = !SoundsOn;
        Save();
    }

    private static void Save()
    {
        var cfg = new ConfigFile();
        cfg.Load(ConfigPath);
        cfg.SetValue("audio", "music", MusicOn);
        cfg.SetValue("audio", "sounds", SoundsOn);
        cfg.Save(ConfigPath);
    }
}
