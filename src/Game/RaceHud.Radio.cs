using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Simulation;
using Godot;

namespace DemoRacing.Game;

/// <summary>
/// Team radio (F1 Manager style): one message at a time above the control bar, with the driver's portrait
/// (or the race engineer's headset), the team colour, a voice level meter while the message plays, the
/// words in quotes and, when the driver asks for a decision, the pit wall's replies. Messages queue up;
/// one with no question goes after a few seconds, one with a question waits longer for the answer.
/// </summary>
public partial class RaceHud
{
    /// <summary>The player answered a radio message (the controller turns it into orders).</summary>
    public event Action<string, RadioAction>? RadioReplied;

    private PanelContainer _radio = null!;
    private ColorRect _radioStripe = null!;
    private TextureRect _radioPortrait = null!;
    private ColorRect _radioPortraitBg = null!;
    private Label _radioInitials = null!;
    private Label _radioWho = null!;
    private Label _radioText = null!;
    private HBoxContainer _radioReplies = null!;
    private readonly List<ColorRect> _radioBars = new();
    private readonly Queue<RadioMessage> _radioQueue = new();
    private RadioMessage? _radioShown;
    private double _radioBorn, _radioUntil;

    /// <summary>Seconds (real time) a message stays up: without / with a question, and when others are waiting.</summary>
    private const double RadioSeconds = 7, RadioQuestionSeconds = 14, RadioBusySeconds = 3.5;

    private Control BuildRadio()
    {
        _radio = new PanelContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(620, 0), MouseFilter = Control.MouseFilterEnum.Stop };
        _radio.AddThemeStyleboxOverride("panel", Style(CarbonDeep with { A = 0.94f }, 8, 0, 0));
        _radio.GuiInput += e =>
        {
            // Tap the message (not a reply) to dismiss it.
            if (e is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } || e is InputEventScreenTouch { Pressed: false })
                if (_radioShown != null && _radioShown.Replies.Count == 0) NextRadio();
        };
        var h = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 0);
        _radioStripe = new ColorRect { CustomMinimumSize = new Vector2(6, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        h.AddChild(_radioStripe);

        // Portrait (driver) or headset initials (engineer).
        var frame = new PanelContainer { CustomMinimumSize = new Vector2(92, 92), ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        frame.AddThemeStyleboxOverride("panel", Style(Colors.Transparent, 0, 0, 0));
        _radioPortraitBg = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddChild(_radioPortraitBg);
        _radioInitials = Text("", _black, 30, new Color(1, 1, 1, 0.9f));
        _radioInitials.HorizontalAlignment = HorizontalAlignment.Center;
        frame.AddChild(_radioInitials);
        _radioPortrait = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddChild(_radioPortrait);
        h.AddChild(frame);

        var pad = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var (side, value) in new[] { ("left", 14), ("right", 14), ("top", 8), ("bottom", 10) }) pad.AddThemeConstantOverride($"margin_{side}", value);
        var v = Box(new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 4);

        // Header: RADIO tag, who is talking, voice meter.
        var head = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore }, 10);
        var tag = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        tag.AddThemeStyleboxOverride("panel", Style(F1Red, 4, 8, 1));
        tag.AddChild(Text("RADIO", _black, 13, Colors.White));
        head.AddChild(tag);
        _radioWho = Text("", _bold, 17, Colors.White);
        _radioWho.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _radioWho.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _radioWho.CustomMinimumSize = new Vector2(20, 0);
        head.AddChild(_radioWho);
        var meter = Box(new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(0, 22) }, 3);
        for (int i = 0; i < 7; i++)
        {
            var bar = new ColorRect { CustomMinimumSize = new Vector2(4, 4), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
            meter.AddChild(bar);
            _radioBars.Add(bar);
        }
        head.AddChild(meter);
        v.AddChild(head);

        _radioText = Text("", _bold, 21, Colors.White);
        _radioText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _radioText.CustomMinimumSize = new Vector2(440, 0);
        v.AddChild(_radioText);

        _radioReplies = Box(new HBoxContainer { Visible = false }, 8);
        v.AddChild(_radioReplies);
        pad.AddChild(v);
        h.AddChild(pad);
        _radio.AddChild(h);
        return _radio;
    }

    private void QueueRadio(RadioMessage message)
    {
        // Keep the queue short: old chatter goes first, questions stay.
        if (_radioQueue.Count >= 4)
        {
            var all = _radioQueue.ToList();
            var drop = all.FirstOrDefault(m => m.Replies.Count == 0) ?? all[0];
            _radioQueue.Clear();
            foreach (var m in all) if (!ReferenceEquals(m, drop)) _radioQueue.Enqueue(m);
        }
        _radioQueue.Enqueue(message);
        if (_radioShown == null) NextRadio();
    }

    private void NextRadio()
    {
        _radioShown = null;
        if (_radioQueue.Count == 0)
        {
            _radio.Visible = false;
            return;
        }
        Show(_radioQueue.Dequeue());
    }

    private void Show(RadioMessage m)
    {
        _radioShown = m;
        _radioBorn = _time;
        _radioUntil = _time + (m.Replies.Count > 0 ? RadioQuestionSeconds : RadioSeconds);
        var driver = Drivers.Get(m.CarId);
        var team = Teams.Get(driver.TeamId);
        var colour = new Color(team.Color);
        _radioStripe.Color = colour;
        _radioPortraitBg.Color = colour.Darkened(0.3f);
        bool engineer = m.Speaker == RadioSpeaker.Engineer;
        var tex = engineer ? null : Portrait(driver);
        _radioPortrait.Texture = tex;
        var parts = driver.Name.Split(' ');
        _radioInitials.Text = engineer ? "ING" : $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant();
        _radioInitials.Visible = tex == null;
        _radioWho.Text = engineer ? $"INGENIERO  ›  {Surname(driver).ToUpperInvariant()}" : Surname(driver).ToUpperInvariant();
        _radioText.Text = $"«{m.Text}»";
        foreach (var child in _radioReplies.GetChildren()) child.QueueFree();
        _radioReplies.Visible = m.Replies.Count > 0;
        bool first = true;
        foreach (var reply in m.Replies)
        {
            var button = new Button { Text = reply.Label, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 50), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            button.AddThemeFontOverride("font", _black);
            button.AddThemeFontSizeOverride("font_size", 16);
            var bg = first ? F1Red : new Color("#2c3542");
            button.AddThemeStyleboxOverride("normal", Style(bg, 6, 8, 4));
            button.AddThemeStyleboxOverride("hover", Style(bg.Lightened(0.1f), 6, 8, 4));
            button.AddThemeStyleboxOverride("pressed", Style(bg.Darkened(0.15f), 6, 8, 4));
            var message = m;
            button.Pressed += () => Answer(message, reply);
            _radioReplies.AddChild(button);
            first = false;
        }
        _radio.Visible = !_panelsHidden;
    }

    /// <summary>The pit wall answers: the order goes out and the driver acknowledges it.</summary>
    private void Answer(RadioMessage m, RadioReply reply)
    {
        if (!ReferenceEquals(_radioShown, m)) return;
        if (reply.Action != RadioAction.None) RadioReplied?.Invoke(m.CarId, reply.Action);
        string ack = reply.Action switch
        {
            RadioAction.BoxThisLap => "Box, box. Entendido.",
            RadioAction.StayOut => "Recibido, me quedo fuera.",
            RadioAction.Push => "¡Vamos allá!",
            RadioAction.Conserve => "Entendido, cuido las gomas.",
            RadioAction.Harvest => "Recargando batería.",
            RadioAction.Normal => "Copiado, con paciencia.",
            RadioAction.GiveBack => "Entendido, le dejo pasar.",
            _ => "Copiado.",
        };
        _radioShown = m with { Speaker = RadioSpeaker.Driver, Text = ack, Replies = RadioMessage.NoReplies };
        var driver = Drivers.Get(m.CarId);
        var tex = Portrait(driver);
        _radioPortrait.Texture = tex;
        var parts = driver.Name.Split(' ');
        _radioInitials.Text = $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant();
        _radioInitials.Visible = tex == null;
        _radioWho.Text = Surname(driver).ToUpperInvariant();
        _radioText.Text = $"«{ack}»";
        _radioReplies.Visible = false;
        _radioBorn = _time;
        _radioUntil = _time + 1.8;
    }

    private void UpdateRadio()
    {
        if (_radioShown == null) return;
        _radio.Visible = !_panelsHidden;
        double age = _time - _radioBorn;
        // Hurry plain messages along when others are waiting (questions wait for their answer).
        double until = _radioQueue.Count > 0 && _radioShown.Replies.Count == 0 ? Math.Min(_radioUntil, _radioBorn + RadioBusySeconds) : _radioUntil;
        if (_time >= until) { NextRadio(); return; }
        // Voice meter: busy while the message is "spoken" (about 14 characters a second), then quiet.
        bool talking = age < 0.4 + _radioShown.Text.Length / 14.0;
        for (int i = 0; i < _radioBars.Count; i++)
        {
            float level = talking ? 0.25f + 0.75f * Mathf.Abs(Mathf.Sin((float)_time * (9f + i * 2.3f) + i * 1.7f)) : 0.15f;
            _radioBars[i].CustomMinimumSize = new Vector2(4, 4 + 18 * level);
            _radioBars[i].Color = talking ? new Color(1, 1, 1, 0.9f) : Muted;
        }
        // Fade out over the last half second.
        double left = until - _time;
        _radio.Modulate = new Color(1, 1, 1, (float)Math.Clamp(left / 0.5, 0, 1));
    }

    private void ClearRadio()
    {
        _radioQueue.Clear();
        _radioShown = null;
        if (_radio != null) _radio.Visible = false;
    }
}
