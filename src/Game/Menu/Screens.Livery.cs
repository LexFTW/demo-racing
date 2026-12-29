using System;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Coche → Pintura: the paint shop (as Motorsport Manager's livery editor). Pick a layout and three colours,
/// see them on the car straight away, and save: both cars race in them, for every player in the league.
/// "Original" keeps the team's real livery.
/// </summary>
public partial class LeagueScreen
{
    /// <summary>The design being edited (null: the team's real livery); unset until the page opens.</summary>
    private LiveryResponse? _livDraft;
    private bool _livLoaded;
    /// <summary>Which colour the swatches paint: 0 main, 1 second, 2 accent.</summary>
    private int _livChannel;

    public override void _ExitTree() => CarLivery.EndPreview();

    private Control BuildLiveryPage()
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        var mine = MyTeam;
        if (mine == null || Teams.All.FirstOrDefault(t => t.Id == mine.TeamId) is not { } team)
        {
            stage.AddChild(Ui.Paragraph("Todavía no tienes equipo en esta liga."));
            return stage;
        }
        if (!_livLoaded) { _livDraft = Copy(mine.Livery); _livLoaded = true; }
        CarLivery.Preview(team.Id, _livDraft);

        var driver = Drivers.All.FirstOrDefault(d => d.TeamId == team.Id) ?? Drivers.All[0];
        var parts = _cars.FirstOrDefault(c => c.LeagueTeamId == mine.Id && c.Slot == 1)?.Parts;
        var room = new Showroom(team, driver, garage: true, parts != null ? CarKits.Generations(parts) : null) { Yaw = 140 };
        room.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(room);

        var sheet = Ui.Card(new Color(0.06f, 0.07f, 0.1f, 0.95f), Ui.Border, 24, 18);
        sheet.SetAnchorsPreset(LayoutPreset.RightWide);
        sheet.OffsetLeft = -560; sheet.OffsetTop = 8; sheet.OffsetRight = -8; sheet.OffsetBottom = -8;
        stage.AddChild(sheet);
        // The designs and colours scroll; undo and save are always in sight below them.
        var column = Ui.VBox(12, sheet);
        var v = Ui.VBox(14);
        column.AddChild(Ui.Scroll(v));

        v.AddChild(Ui.Title("Pintura", 30));
        v.AddChild(Ui.Caption("Diseño", 16));
        var templates = new GridContainer { Columns = 3 };
        templates.AddThemeConstantOverride("h_separation", 8);
        templates.AddThemeConstantOverride("v_separation", 8);
        v.AddChild(templates);
        templates.AddChild(DesignCard("ORIGINAL", CarLivery.Real(team), _livDraft == null, () => { _livDraft = null; Build(); }));
        foreach (var t in Liveries.Templates)
        {
            // Each design in the colours being tried.
            var tried = Copy(_livDraft) ?? Starting(team);
            tried.Template = t.ToString();
            templates.AddChild(DesignCard(Liveries.Name(t).ToUpperInvariant(), CarLivery.FromDesign(tried), _livDraft?.Template == t.ToString(), () => { _livDraft = tried; Build(); }));
        }
        if (_livDraft == null)
        {
            v.AddChild(Ui.Paragraph($"Los colores reales de {team.Name}. Elige un diseño para pintar el coche a tu gusto.", 18, Ui.TextMuted));
        }
        else
        {
            var tpl = Enum.TryParse<LiveryTemplate>(_livDraft.Template, out var tt) ? tt : LiveryTemplate.Classic;
            v.AddChild(Ui.Paragraph(Liveries.Describe(tpl), 18, Ui.TextMuted));

            // The three colours: tap one, then a swatch.
            v.AddChild(Ui.Caption("Colores", 16));
            var channels = Ui.HBox(10, v);
            string[] names = { "PRINCIPAL", "SECUNDARIO", "ACENTO" };
            for (int i = 0; i < 3; i++)
            {
                int ch = i;
                var b = ColourButton(names[i], Channel(_livDraft, i), _livChannel == i, () => { _livChannel = ch; Build(); });
                b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                channels.AddChild(b);
            }
            var swatches = new GridContainer { Columns = 5 };
            swatches.AddThemeConstantOverride("h_separation", 10);
            swatches.AddThemeConstantOverride("v_separation", 10);
            v.AddChild(swatches);
            foreach (var hex in Liveries.Palette)
            {
                bool on = string.Equals(Channel(_livDraft, _livChannel), hex, StringComparison.OrdinalIgnoreCase);
                swatches.AddChild(Swatch(hex, on, () => { SetChannel(_livDraft!, _livChannel, hex); Build(); }));
            }
        }

        bool changed = !Same(_livDraft, mine.Livery);
        var actions = Ui.HBox(12, column);
        var undo = Ui.Button("DESHACER", () => { _livDraft = Copy(mine.Livery); Build(); }, Ui.Variant.Ghost, 0, 72);
        undo.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        undo.Disabled = !changed;
        actions.AddChild(undo);
        var save = Ui.Button("GUARDAR PINTURA", () => _ = SaveLivery(mine), Ui.Variant.Primary, 0, 72);
        save.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        save.Disabled = !changed;
        actions.AddChild(save);
        v.AddChild(Ui.Paragraph("Los dos coches llevan esta pintura en las carreras, y así la ven todos los jugadores de la liga.", 16, Ui.TextMuted));
        return stage;
    }

    private static LiveryResponse Starting(Team team)
    {
        var (p, s, a) = Liveries.Defaults(team);
        return new LiveryResponse { Template = LiveryTemplate.Classic.ToString(), Primary = p, Secondary = s, Accent = a };
    }

    private static LiveryResponse? Copy(LiveryResponse? l) =>
        l == null ? null : new LiveryResponse { Template = l.Template, Primary = l.Primary, Secondary = l.Secondary, Accent = l.Accent };

    private static bool Same(LiveryResponse? a, LiveryResponse? b) =>
        a == null ? b == null : b != null && a.Template == b.Template && a.Primary == b.Primary && a.Secondary == b.Secondary && a.Accent == b.Accent;

    private static string Channel(LiveryResponse l, int i) => i switch { 0 => l.Primary, 1 => l.Secondary, _ => l.Accent };

    private static void SetChannel(LiveryResponse l, int i, string hex)
    {
        if (i == 0) l.Primary = hex; else if (i == 1) l.Secondary = hex; else l.Accent = hex;
    }

    private static StyleBoxFlat Box(Color bg, Color border, int width) => new()
    {
        BgColor = bg, BorderColor = border,
        BorderWidthLeft = width, BorderWidthRight = width, BorderWidthTop = width, BorderWidthBottom = width,
        CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12, CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12,
        ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 6, ContentMarginBottom = 6,
    };

    /// <summary>A design to choose: the car from the side painted in it, and its name.</summary>
    private static Button DesignCard(string name, CarLivery livery, bool selected, Action pressed)
    {
        var b = Ui.Button("", pressed, Ui.Variant.Secondary, 0, 84);
        b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        b.CustomMinimumSize = new Vector2(158, 84);
        var box = Box(Ui.Surface, selected ? Ui.Primary : Ui.Border, selected ? 4 : 2);
        foreach (string state in new[] { "normal", "hover", "pressed" }) b.AddThemeStyleboxOverride(state, box);
        var col = Ui.VBox(2);
        col.SetAnchorsPreset(LayoutPreset.FullRect);
        col.OffsetLeft = 5; col.OffsetRight = -5; col.OffsetTop = 8; col.OffsetBottom = -6;
        col.MouseFilter = MouseFilterEnum.Ignore;
        b.AddChild(col);
        col.AddChild(CarLivery.Picture(livery));
        col.AddChild(Ui.Label(name, 15, selected ? Colors.White : Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        return b;
    }

    private static Button ColourButton(string name, string hex, bool selected, Action pressed)
    {
        var b = Ui.Button("", pressed, Ui.Variant.Secondary, 0, 92);
        var box = Box(Ui.Surface, selected ? Ui.Primary : Ui.Border, selected ? 4 : 2);
        b.AddThemeStyleboxOverride("normal", box);
        b.AddThemeStyleboxOverride("hover", box);
        b.AddThemeStyleboxOverride("pressed", box);
        var col = Ui.VBox(6);
        col.SetAnchorsPreset(LayoutPreset.FullRect);
        col.OffsetLeft = 10; col.OffsetRight = -10; col.OffsetTop = 8; col.OffsetBottom = -8;
        col.MouseFilter = Control.MouseFilterEnum.Ignore;
        b.AddChild(col);
        var lbl = Ui.Label(name, 15, selected ? Ui.Text : Ui.TextSecondary, Ui.Bold, HorizontalAlignment.Center);
        lbl.MouseFilter = Control.MouseFilterEnum.Ignore;
        col.AddChild(lbl);
        var chip = new Panel { CustomMinimumSize = new Vector2(0, 40), MouseFilter = Control.MouseFilterEnum.Ignore };
        chip.AddThemeStyleboxOverride("panel", Box(new Color(hex), new Color(1, 1, 1, 0.25f), 1));
        col.AddChild(chip);
        return b;
    }

    private static Button Swatch(string hex, bool selected, Action pressed)
    {
        var b = new Button { CustomMinimumSize = new Vector2(88, 64), FocusMode = Control.FocusModeEnum.None };
        var box = Box(new Color(hex), selected ? Colors.White : new Color(1, 1, 1, 0.18f), selected ? 5 : 1);
        b.AddThemeStyleboxOverride("normal", box);
        b.AddThemeStyleboxOverride("hover", Box(new Color(hex).Lightened(0.12f), Colors.White, selected ? 5 : 2));
        b.AddThemeStyleboxOverride("pressed", box);
        b.Pressed += () => { MenuAudio.Play(MenuAudio.Sfx.Click); pressed(); };
        return b;
    }

    private async System.Threading.Tasks.Task SaveLivery(LeagueTeamResponse mine)
    {
        var r = await Menu.Call(Menu.Api.SetLivery(_leagueId, mine.Id, new SetLiveryRequest { Livery = Copy(_livDraft) }));
        if (r == null) return;
        Menu.Toast(_livDraft == null ? "Vuelves a los colores originales" : "Pintura guardada: así saldrán tus coches", MainMenu.ToastKind.Success);
        _livLoaded = false;
        await Refresh();
    }
}
