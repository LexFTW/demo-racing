using System;
using System.Collections.Generic;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Step-by-step explanations, like Motorsport Manager's: a card per step with a big number, a title and a
/// short text, dots for where you are, and ANTERIOR / SIGUIENTE. Each one shows by itself the first time
/// (remembered in user://tutorials.cfg once it has been used or closed) and can be opened again from its "?" button.
/// </summary>
public static class Tutorial
{
    public sealed record Step(string Title, string Text, Color Accent);

    private const string SeenPath = "user://tutorials.cfg";

    public static bool Seen(string id)
    {
        var cfg = new ConfigFile();
        cfg.Load(SeenPath);
        return (bool)cfg.GetValue("seen", id, false);
    }

    public static void MarkSeen(string id)
    {
        var cfg = new ConfigFile();
        cfg.Load(SeenPath);
        cfg.SetValue("seen", id, true);
        cfg.Save(SeenPath);
    }

    private static Control? _open;

    /// <summary>
    /// Opens the tutorial until the manager has gone through it (or skipped it): it counts as seen once a
    /// button in it is used, so a page that reloads and closes it before then shows it again.
    /// </summary>
    public static void ShowOnce(MainMenu menu, string id, string title, IReadOnlyList<Step> steps)
    {
        if (Seen(id) || (_open != null && GodotObject.IsInstanceValid(_open) && _open.IsInsideTree())) return;
        Show(menu, id, title, steps);
    }

    public static void Show(MainMenu menu, string id, string title, IReadOnlyList<Step> steps)
    {
        int at = 0;
        var root = Ui.VBox(18);
        _open = root;
        void Close() { MarkSeen(id); menu.CloseDialog(); }
        void Go(int to) { MarkSeen(id); at = to; Paint(); }
        // Closed with the ✕ or by tapping outside after having been on screen a moment: seen too (a page
        // reloading under it in the first instant doesn't count).
        ulong opened = Time.GetTicksMsec();
        root.TreeExiting += () => { if (Time.GetTicksMsec() - opened > 1500) MarkSeen(id); };
        void Paint()
        {
            Ui.Clear(root);
            var s = steps[at];

            var row = Ui.HBox(26, root);
            var num = Ui.Card(new Color(s.Accent, 0.16f), s.Accent, 0, 0);
            num.CustomMinimumSize = new Vector2(120, 120);
            num.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            var n = Ui.Label((at + 1).ToString(), 64, s.Accent, Ui.Black, HorizontalAlignment.Center);
            n.VerticalAlignment = VerticalAlignment.Center;
            n.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            num.AddChild(n);
            row.AddChild(num);
            var text = Ui.Expand(Ui.VBox(10));
            row.AddChild(text);
            text.AddChild(Ui.Caption($"Paso {at + 1} de {steps.Count}", 15));
            text.AddChild(Ui.Title(s.Title, 32));
            var p = Ui.Paragraph(s.Text, 21, Ui.TextSecondary);
            p.CustomMinimumSize = new Vector2(560, 0);
            text.AddChild(p);

            // Where you are.
            var dots = Ui.HBox(10, root);
            dots.Alignment = BoxContainer.AlignmentMode.Center;
            for (int i = 0; i < steps.Count; i++)
                dots.AddChild(new ColorRect
                {
                    Color = i == at ? s.Accent : new Color(1, 1, 1, 0.18f),
                    CustomMinimumSize = new Vector2(i == at ? 34 : 12, 12),
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                });

            var nav = Ui.HBox(14, root);
            if (at > 0) nav.AddChild(Ui.Button("‹  ANTERIOR", () => Go(at - 1), Ui.Variant.Secondary, 230, 68));
            else nav.AddChild(Ui.Button("SALTAR", Close, Ui.Variant.Ghost, 230, 68));
            nav.AddChild(Ui.Spacer());
            nav.AddChild(at < steps.Count - 1
                ? Ui.Button("SIGUIENTE  ›", () => Go(at + 1), Ui.Variant.Primary, 260, 68)
                : Ui.Button("ENTENDIDO", Close, Ui.Variant.Primary, 260, 68));
        }
        Paint();
        menu.OpenDialog(root, 1000, title);
    }

    // ---------- The tutorials ----------

    public const string AuctionId = "driver_auction";

    public static readonly Step[] Auction =
    {
        new("Todos empezáis igual",
            "Cada equipo arranca con el mismo coche, el mismo presupuesto y ningún piloto. Necesitas dos, y esta subasta es la única forma de conseguirlos ahora. El resto de la liga (coche, fábrica, patrocinadores…) se abre cuando termine.",
            Ui.Warning),
        new("Cuatro rondas, cada vez sabes más",
            "Ronda 1: solo el país. Ronda 2: la edad, una horquilla de su media y tres habilidades. Ronda 3: todas las habilidades, en horquillas estrechas. Ronda 4: se revela quién es. Cada ronda cierra a medianoche; en la tarjeta de la ronda ves cuánto le queda. Con mejores ojeadores verás una o dos rondas por delante.",
            Ui.Secondary),
        new("Pujas a ciegas",
            "No ves cuánto pujan los demás: solo cuántas pujas tiene cada piloto y si hay mucho interés (salvo cuando queda en disputa). La puja mínima sube en cada ronda, así que pujar pronto es más barato, pero arriesgas más porque sabes menos. Puedes subir tu puja mientras la ronda siga abierta.",
            Ui.Primary),
        new("Cada ronda adjudica",
            "Al cerrar cada ronda, un piloto por el que solo ha pujado un equipo se va a ese equipo y se revela quién era. Si han pujado dos o más, queda EN DISPUTA: la puja más alta y de quién es se hacen públicas, y la siguiente ronda los demás pueden superarla. La más alta se actualiza al momento: si te superan, puedes responder en la misma ronda. Si nadie la supera en toda la ronda, se lo queda; si alguien la supera, sigue en disputa otra ronda. Esperar te deja ver más del piloto, pero alguien puede llevárselo antes. Solo pagas lo que ganas: si te superan, no pierdes nada. Tras la ronda 4, los asientos vacíos se llenan gratis con los pilotos que nadie compró.",
            Ui.Success),
        new("Tu presupuesto",
            "Arriba a la derecha ves tu presupuesto de fichajes libre y lo que tienes comprometido en pujas. Reparte bien: dos pilotos buenos ganan más carreras que una estrella y un piloto de relleno. Al terminar la subasta, los pilotos se fichan en el mercado.",
            Ui.Warning),
    };
}
