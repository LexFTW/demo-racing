using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

public partial class LeagueScreen
{
    private static string Reveal(StatReveal? r) => r?.State switch
    {
        "exact" => r.Value?.ToString() ?? "?",
        "range" => $"{r.Min}–{r.Max}",
        _ => "??",
    };

    private static Color InterestColor(string level) => level switch
    {
        "HIGH" => Ui.Danger, "MEDIUM" => Ui.Warning, "LOW" => Ui.Secondary, _ => Ui.TextMuted,
    };

    private static string InterestLabel(string level) => level switch
    {
        "HIGH" => "ALTO", "MEDIUM" => "MEDIO", "LOW" => "BAJO", _ => "SIN PUJAS",
    };

    // ---------- Subastas ----------

    private void BuildAuctions()
    {
        var mine = MyTeam;
        var open = _auctions.FirstOrDefault(a => a.Status == "OPEN");
        int phase = open?.CurrentPhase ?? 4;

        var head = Ui.HBox(18, _body);
        var hv = Ui.VBox(4, head);
        hv.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        hv.AddChild(Ui.Title("Subasta de pilotos", 32));
        hv.AddChild(Ui.Label(open != null
            ? $"RONDA {phase} DE 4 · {LocalGameApi.PhaseNames[phase - 1].ToUpperInvariant()}"
            : _auctions.Count == 0 ? "LAS SUBASTAS EMPIEZAN AL INICIAR LA LIGA" : "SUBASTAS CERRADAS", 20, open != null ? Ui.Warning : Ui.TextMuted, Ui.Bold));
        if (mine != null)
        {
            long pledged = _auctions.Where(a => a.Status == "OPEN").Sum(a => a.YourBid ?? 0);
            var budget = Ui.Card(Ui.Surface, null, 20, 10);
            var bv = Ui.VBox(2, budget);
            bv.AddChild(Ui.Caption("Presupuesto de fichajes", 15));
            bv.AddChild(Ui.Label(Ui.Money(mine.Finances.TransferBudget), 30, Ui.Success, Ui.Black));
            bv.AddChild(Ui.Label($"En pujas: {Ui.Money(pledged)} · Pilotos: {mine.DriverIds.Count}/2", 17, Ui.TextMuted));
            head.AddChild(budget);
        }
        if (open != null && GameServices.Local is { } local)
            head.AddChild(Ui.Button(phase < 4 ? "CERRAR RONDA  ›" : "RESOLVER SUBASTAS  ›", async () =>
            {
                var r = await Menu.Call(local.AdvanceAuctionRound(_leagueId));
                if (r != null) await Refresh();
            }, Ui.Variant.Ghost, 300, 70));

        _body.AddChild(Ui.Paragraph(phase switch
        {
            1 => "Descubrimiento: solo sabes el país de cada piloto. Las primeras pujas son las más baratas.",
            2 => "Investigación: ya ves la edad, una horquilla de la media y tres atributos.",
            3 => "Evaluación: todos los atributos en horquillas estrechas.",
            _ => open != null ? "Resolución: se revela quién es cada piloto. Última oportunidad de pujar." : "Cada piloto fue para la puja más alta con plaza libre y presupuesto.",
        }, 18, Ui.TextMuted));

        var colsPad = new MarginContainer();
        colsPad.AddThemeConstantOverride("margin_left", 18);
        colsPad.AddThemeConstantOverride("margin_right", 18);
        _body.AddChild(colsPad);
        var cols = Ui.HBox(12, colsPad);
        void Col(string text, float w, bool expand = false)
        {
            var l = Ui.Caption(text, 15);
            l.CustomMinimumSize = new Vector2(w, 0);
            if (expand) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            cols.AddChild(l);
        }
        Col("Piloto", 0, true); Col("País", 70); Col("Edad", 70); Col("Media", 120); Col("Interés", 150); Col("Pujas", 80); Col("Tu puja", 150); Col("Mínima", 150); Col("", 180);

        foreach (var a in _auctions.OrderBy(a => a.Status == "OPEN" ? 0 : 1).ThenByDescending(a => a.YourBid ?? 0).ThenByDescending(a => a.BidCount))
        {
            bool wonByMe = a.Winner != null && mine != null && a.Winner.TeamId == mine.Id;
            var r = Ui.Card(wonByMe ? new Color(Ui.Success, 0.1f) : a.YourBid != null ? new Color(Ui.Secondary, 0.08f) : Ui.Surface, null, 16, 8);
            var h = Ui.HBox(12, r);
            void Cell(Control c, float w) { c.CustomMinimumSize = new Vector2(w, c.CustomMinimumSize.Y); h.AddChild(c); }
            var name = Ui.VBox(0);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.Alignment = BoxContainer.AlignmentMode.Center;
            name.AddChild(Ui.Label(a.IdentityRevealed ? a.DriverName ?? "" : $"Piloto #{a.MaskedCode}", 22, Ui.Text, Ui.Bold));
            if (a.Winner is { } w)
            {
                var wt = TeamOfLeagueTeam(w.TeamId);
                name.AddChild(Ui.Label(w.Amount > 0 ? $"→ {wt?.Name} · {Ui.Money(w.Amount)}" : $"→ {wt?.Name} · asignado sin coste", 16, wonByMe ? Ui.Success : Ui.TextMuted));
            }
            h.AddChild(name);
            Cell(Ui.Label(a.PublicInfo.Country?.Code ?? "??", 19, Ui.TextSecondary), 70);
            Cell(Ui.Label(a.PublicInfo.Age?.ToString() ?? "??", 19, Ui.TextSecondary), 70);
            Cell(Ui.Label(a.Overall?.ToString() ?? Reveal(a.PublicInfo.OverallState), 22, Ui.Text, Ui.Black), 120);
            Cell(Ui.Label(InterestLabel(a.InterestLevel), 17, InterestColor(a.InterestLevel), Ui.Bold), 150);
            Cell(Ui.Label(a.BidCount.ToString(), 19, Ui.TextSecondary), 80);
            Cell(Ui.Label(a.YourBid is { } yb ? Ui.Money(yb) : "—", 19, a.YourBid != null ? Ui.Secondary : Ui.TextMuted, Ui.Bold), 150);
            Cell(Ui.Label(a.MinBid is { } mb ? Ui.Money(mb) : "—", 19, Ui.TextSecondary), 150);
            var auction = a;
            Control action = a.Status == "OPEN" && mine != null && mine.DriverIds.Count < 2
                ? Ui.Button(a.YourBid != null ? "SUBIR" : "PUJAR", () => OpenBid(auction), Ui.Variant.Primary, 180, 54)
                : new Control { CustomMinimumSize = new Vector2(180, 54) };
            h.AddChild(action);
            _body.AddChild(r);
        }
    }

    private void OpenBid(DriverAuctionResponse auction)
    {
        var mine = MyTeam!;
        long min = auction.YourBid is { } yb ? Math.Max(yb + LocalGameApi.MinRaise, auction.MinBid ?? 0) : auction.MinBid ?? 0;
        long amount = min;
        var root = Ui.VBox(16);
        void Render()
        {
            Ui.Clear(root);
            var top = Ui.HBox(24, root);
            var left = Ui.VBox(10, top);
            left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            left.AddChild(Ui.Label(auction.IdentityRevealed ? auction.DriverName ?? "" : $"Piloto #{auction.MaskedCode}", 30, Ui.Text, Ui.Black));
            left.AddChild(Ui.Label($"{auction.PublicInfo.Country?.Code ?? "Nacionalidad desconocida"} · {(auction.PublicInfo.Age is { } age ? age + " años" : "edad desconocida")} · media {auction.Overall?.ToString() ?? Reveal(auction.PublicInfo.OverallState)}", 19, Ui.TextMuted));
            left.AddChild(Ui.Caption($"Información descubierta en la ronda {auction.CurrentPhase}", 15));
            foreach (var key in LocalGameApi.DriverStatKeys)
            {
                var reveal = auction.Stats.GetValueOrDefault(key);
                var h = Ui.HBox(10, left);
                var l = Ui.Label(StatLabels[key], 19, Ui.TextSecondary);
                l.CustomMinimumSize = new Vector2(190, 0);
                h.AddChild(l);
                double lo = reveal?.State switch { "exact" => reveal.Value ?? 0, "range" => reveal.Min ?? 0, _ => 0 };
                double hi = reveal?.State switch { "exact" => reveal.Value ?? 0, "range" => reveal.Max ?? 0, _ => 0 };
                var bar = Ui.Meter(reveal?.State == "hidden" ? 0 : (hi - 60) / 40.0, reveal?.State == "exact" ? Ui.Success : Ui.Warning, 0, 10);
                bar.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                bar.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                h.AddChild(bar);
                var vl = Ui.Label(Reveal(reveal), 20, reveal?.State == "hidden" ? Ui.TextMuted : Ui.Text, Ui.Bold, HorizontalAlignment.Right);
                vl.CustomMinimumSize = new Vector2(90, 0);
                h.AddChild(vl);
            }

            var right = Ui.VBox(12, top);
            right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var demand = Ui.Card(Ui.Surface, null, 18, 12);
            var dv = Ui.VBox(4, demand);
            dv.AddChild(Ui.Caption("Demanda", 15));
            dv.AddChild(Ui.Label($"{InterestLabel(auction.InterestLevel)} · {auction.BidCount} pujas", 24, InterestColor(auction.InterestLevel), Ui.Black));
            right.AddChild(demand);
            right.AddChild(Ui.Caption($"Puja mínima (ronda {auction.CurrentPhase}): {Ui.Money(auction.MinBid ?? 0)}", 16));
            if (auction.YourBid is { } mineBid) right.AddChild(Ui.Label($"Tu puja actual: {Ui.Money(mineBid)} (sube al menos 500 K $)", 18, Ui.Secondary));
            var stepper = Ui.HBox(10, right);
            stepper.AddChild(Ui.Button("−", () => { amount = Math.Max(min, amount - 500_000); Render(); }, Ui.Variant.Secondary, 76, 66));
            stepper.AddChild(Ui.Expand(Ui.Label(Ui.Money(amount), 38, Ui.Text, Ui.Black, HorizontalAlignment.Center)));
            stepper.AddChild(Ui.Button("+", () => { amount += 500_000; Render(); }, Ui.Variant.Secondary, 76, 66));
            var quick = Ui.HBox(10, right);
            foreach (var step in new[] { 1_000_000L, 2_500_000L, 5_000_000L })
            {
                long s = step;
                quick.AddChild(Ui.Expand(Ui.Chip("+" + Ui.Money(step), false, () => { amount += s; Render(); })));
            }
            long pledged = _auctions.Where(a => a.Status == "OPEN" && a.Id != auction.Id).Sum(a => a.YourBid ?? 0);
            long room = mine.Finances.TransferBudget - pledged;
            right.AddChild(Ui.Label($"Margen de presupuesto: {Ui.Money(room)}", 18, amount > room ? Ui.Danger : Ui.TextMuted));
            right.AddChild(Ui.Paragraph("Si ganas, la puja se descuenta del presupuesto de fichajes al resolver la subasta. Si te superan, no pagas nada.", 16, Ui.TextMuted));
        }
        Render();
        var foot = Ui.HBox(14);
        foot.AddChild(Ui.Spacer());
        foot.AddChild(Ui.Button("CANCELAR", Menu.CloseDialog, Ui.Variant.Secondary, 200, 68));
        foot.AddChild(Ui.Button("CONFIRMAR PUJA", async () =>
        {
            var r = await Menu.Call(Menu.Api.PlaceBid(_leagueId, mine.Id, auction.Id, amount));
            if (r == null) return;
            Menu.CloseDialog();
            Menu.Toast($"Puja de {Ui.Money(amount)} por el piloto #{auction.MaskedCode}", MainMenu.ToastKind.Success);
            await Refresh();
        }, Ui.Variant.Primary, 300, 68));
        var wrap = Ui.VBox(16);
        wrap.AddChild(root);
        wrap.AddChild(foot);
        Menu.OpenDialog(wrap, 1500, "Pujar");
    }
}
