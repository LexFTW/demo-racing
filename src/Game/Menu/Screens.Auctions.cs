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

    private string? _auctionSel;
    private long _bidAmount;
    private VBoxContainer? _auctionDetail;
    private readonly Dictionary<string, Button> _auctionCards = new();
    /// <summary>
    /// Subastas for the phone: the round and the budget on top; the drivers as big cards on the left (photo once
    /// revealed, media or its range, demand, your bid); the chosen one on the right with everything known
    /// about them and the bid right there, no dialog.
    /// </summary>
    /// <summary>
    /// "Cierra en …" for the current round, counting down every second from what the server said; when it
    /// reaches zero the auctions are read again (the next round has opened).
    /// </summary>
    private Label RoundCountdown(long seconds)
    {
        double endsAt = Time.GetTicksMsec() / 1000.0 + seconds;
        var label = Ui.Label("", 16, Ui.Warning, Ui.Bold);
        bool refreshed = false;
        void Tick()
        {
            long left = (long)System.Math.Max(0, endsAt - Time.GetTicksMsec() / 1000.0);
            label.Text = "CIERRA EN " + CountdownText(left);
            if (left == 0 && !refreshed) { refreshed = true; _ = Refresh(); }
        }
        var timer = new Timer { WaitTime = 1, Autostart = true };
        timer.Timeout += Tick;
        label.AddChild(timer);
        Tick();
        return label;
    }

    private static string CountdownText(long s) =>
        s >= 86400 ? $"{s / 86400} D {s % 86400 / 3600} H"
        : s >= 3600 ? $"{s / 3600} H {s % 3600 / 60:00} MIN"
        : $"{s / 60:00}:{s % 60:00}";

    private Control BuildAuctionStage()
    {
        var stage = Ui.VBox(12);
        stage.SizeFlagsVertical = SizeFlags.ExpandFill;
        var mine = MyTeam;
        var open = _auctions.FirstOrDefault(a => a.Status == "OPEN");
        int phase = open?.CurrentPhase ?? 4;

        // Top: the four rounds, the budget, closing the round in local leagues.
        var top = Ui.HBox(14, stage);
        // The rounds as tall as the budget card and the buttons beside them.
        var steps = Ui.Expand(Ui.HBox(8));
        top.AddChild(steps);
        for (int i = 1; i <= 4; i++)
        {
            bool cur = open != null && i == phase, done = open == null || i < phase;
            var c = Ui.Card(cur ? new Color(Ui.Warning, 0.2f) : done ? new Color(1, 1, 1, 0.06f) : Ui.Panel, cur ? Ui.Warning : Ui.Border, 14, 8);
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            c.SizeFlagsVertical = SizeFlags.ExpandFill;
            var cv = Ui.VBox(2, c);
            cv.Alignment = BoxContainer.AlignmentMode.Center;
            cv.AddChild(Ui.Label($"RONDA {i}", 14, cur ? Ui.Warning : Ui.TextMuted, Ui.Bold));
            cv.AddChild(Ui.Label(LocalGameApi.PhaseNames[i - 1], 20, cur ? Ui.Text : done ? Ui.TextSecondary : Ui.TextMuted, Ui.Bold));
            if (cur && open!.PhaseEndsInSeconds is long secs)
            {
                cv.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6), MouseFilter = MouseFilterEnum.Ignore });
                cv.AddChild(RoundCountdown(secs));
            }
            steps.AddChild(c);
        }
        if (mine != null)
        {
            long pledged = _auctions.Where(a => a.Status == "OPEN").Sum(a => a.YourBid ?? 0);
            var budget = Ui.Card(Ui.Surface, null, 20, 10);
            budget.CustomMinimumSize = new Vector2(380, 0);
            var bv = Ui.VBox(0, budget);
            bv.AddChild(Ui.Caption("Presupuesto de fichajes", 14));
            bv.AddChild(Ui.Label(Ui.Money(mine.Finances.TransferBudget - pledged), 32, Ui.Success, Ui.Black));
            bv.AddChild(Ui.Label($"libre · {Ui.Money(pledged)} en pujas · pilotos {mine.DriverIds.Count}/2", 16, Ui.TextMuted));
            top.AddChild(budget);
        }
        top.AddChild(Ui.Button("?", () => Tutorial.Show(Menu, Tutorial.AuctionId, "Subasta de pilotos", Tutorial.Auction), Ui.Variant.Ghost, 74, 74));
        // Local leagues, and the creator of a test league online, can close the round by hand.
        if (open != null && (Menu.Api.IsLocal || _league is { TestMode: true } l && l.OwnerId == Menu.User?.UserId))
            top.AddChild(Ui.Button(phase < 4 ? "CERRAR RONDA  ›" : "RESOLVER  ›", async () =>
            {
                var r = await Menu.Call(Menu.Api.CloseAuctionRound(_leagueId));
                if (r != null) await Refresh();
            }, Ui.Variant.Ghost, 260, 74));

        var ordered = _auctions.OrderBy(a => a.Status == "OPEN" ? 0 : 1).ThenByDescending(a => a.YourBid ?? 0).ThenByDescending(a => a.Overall ?? a.PublicInfo.OverallState?.Max ?? 0).ThenByDescending(a => a.BidCount).ToList();
        if (ordered.Count == 0) { stage.AddChild(Ui.Paragraph("No hay subastas todavía.", 22, Ui.TextMuted)); return stage; }
        if (_auctionSel == null || ordered.All(a => a.Id != _auctionSel)) { _auctionSel = ordered[0].Id; _bidAmount = 0; }

        var row = Ui.HBox(14, stage);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;
        var grid = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 12);
        var scroll = Ui.Scroll(grid);
        scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(scroll);
        _auctionCards.Clear();
        foreach (var a in ordered) grid.AddChild(AuctionCard(a, mine));

        var detail = Ui.Card(Ui.Panel, Ui.Border, 24, 14);
        detail.CustomMinimumSize = new Vector2(760, 0);
        row.AddChild(detail);
        _auctionDetail = Ui.VBox(10);
        var detailScroll = Ui.Scroll(_auctionDetail);
        detailScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        detail.AddChild(detailScroll);
        FillAuctionDetail();
        return stage;
    }

    private string AuctionName(DriverAuctionResponse a) => a.IdentityRevealed ? a.DriverName ?? "" : $"Piloto #{a.MaskedCode}";

    private static Texture2D? AuctionPhoto(DriverAuctionResponse a) =>
        (a.IdentityRevealed ? DriverArt.Portrait(a.DriverId, "", a.DriverName ?? "") : null) ?? DriverArt.Portrait("", "", "");

    /// <summary>A driver up for auction: photo (a silhouette until revealed), name or code, media, demand and your bid.</summary>
    private Button AuctionCard(DriverAuctionResponse a, LeagueTeamResponse? mine)
    {
        bool sel = a.Id == _auctionSel;
        bool wonByMe = a.Winner != null && mine != null && a.Winner.TeamId == mine.Id;
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 190), SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        StyleAuctionCard(b, sel, wonByMe, a.YourBid != null && a.Winner == null);
        var photo = new TextureRect { Texture = AuctionPhoto(a), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
        photo.SetAnchorsPreset(LayoutPreset.LeftWide);
        photo.OffsetRight = 140; photo.OffsetTop = 4; photo.OffsetBottom = -4; photo.OffsetLeft = 4;
        if (!a.IdentityRevealed) photo.Modulate = new Color(0.25f, 0.27f, 0.32f);
        b.AddChild(photo);
        if (!a.IdentityRevealed)
        {
            var q = Ui.Label("?", 70, new Color(1, 1, 1, 0.75f), Ui.Black, HorizontalAlignment.Center);
            q.SetAnchorsPreset(LayoutPreset.LeftWide);
            q.OffsetRight = 140;
            q.VerticalAlignment = VerticalAlignment.Center;
            b.AddChild(q);
        }
        var v = Ui.VBox(2);
        v.MouseFilter = MouseFilterEnum.Ignore;
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.OffsetLeft = 156; v.OffsetRight = -14; v.OffsetTop = 10; v.OffsetBottom = -10;
        b.AddChild(v);
        var nh = Ui.HBox(8, v);
        nh.AddChild(Ui.Expand(Ui.Label(AuctionName(a), 21, Ui.Text, Ui.Black)));
        if (a.PublicInfo.Country?.Code is { } code)
        {
            var flag = Ui.Card(new Color(1, 1, 1, 0.9f), new Color(1, 1, 1, 0.9f), 6, 1);
            flag.AddChild(Ui.Label(code, 14, new Color(0.08f, 0.09f, 0.12f), Ui.Black));
            nh.AddChild(flag);
        }
        v.AddChild(Ui.Label(a.Overall?.ToString() ?? Reveal(a.PublicInfo.OverallState), 40, Ui.Text, Ui.Black));
        v.AddChild(Ui.Label(a.Winner is { } w
            ? (wonByMe ? "¡ES TUYO! " : $"→ {TeamOfLeagueTeam(w.TeamId)?.Name} ") + (w.Amount > 0 ? Ui.Money(w.Amount) : "sin coste")
            : a.Disputed ? $"DISPUTA {Ui.Money(a.TopBid ?? 0)}"
            : $"Interés {InterestLabel(a.InterestLevel).ToLowerInvariant()} · {a.BidCount} puja{(a.BidCount == 1 ? "" : "s")}", 17, a.Winner != null ? (wonByMe ? Ui.Success : Ui.TextMuted) : a.Disputed ? Ui.Warning : InterestColor(a.InterestLevel), Ui.Bold));
        if (a.Disputed)
            v.AddChild(mine != null && a.TopTeamId == mine.Id ? Ui.Label("La más alta es tuya", 17, Ui.Success, Ui.Bold) : Ui.Label($"Más alta: {TeamOfLeagueTeam(a.TopTeamId)?.Branding.Abbreviation ?? "—"}", 17, Ui.TextSecondary, Ui.Bold));
        else if (a.YourBid is { } yb)
            v.AddChild(a.Winner != null && !wonByMe ? Ui.Label($"Tu puja {Ui.Money(yb)} · superada", 17, Ui.TextMuted) : Ui.Label($"Tu puja {Ui.Money(yb)}", 18, Ui.Secondary, Ui.Bold));
        foreach (var c in v.GetChildren()) if (c is Control ctl) ctl.MouseFilter = MouseFilterEnum.Ignore;
        b.Pressed += () =>
        {
            _auctionSel = a.Id;
            _bidAmount = 0;
            foreach (var (id, card) in _auctionCards)
            {
                var x = _auctions.First(y => y.Id == id);
                StyleAuctionCard(card, id == a.Id, x.Winner != null && mine != null && x.Winner.TeamId == mine.Id, x.YourBid != null && x.Winner == null);
            }
            FillAuctionDetail();
        };
        _auctionCards[a.Id] = b;
        return b;
    }

    private static void StyleAuctionCard(Button b, bool selected, bool won, bool bid)
    {
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var box = Ui.Box(won ? new Color(Ui.Success, 0.12f) : bid ? new Color(Ui.Secondary, 0.1f) : st == "hover" ? Ui.SurfaceHover : Ui.Panel, 10, 0, 0,
                selected ? Ui.Primary : won ? Ui.Success : bid ? new Color(Ui.Secondary, 0.6f) : Ui.Border, selected ? 4 : 2);
            b.AddThemeStyleboxOverride(st, box);
        }
    }

    /// <summary>The chosen driver: what is known after this round, the demand and the bid with big buttons.</summary>
    private void FillAuctionDetail()
    {
        if (_auctionDetail == null || !IsInstanceValid(_auctionDetail)) return;
        var v = _auctionDetail;
        Ui.Clear(v);
        var a = _auctions.FirstOrDefault(x => x.Id == _auctionSel);
        var mine = MyTeam;
        if (a == null) return;

        var head = Ui.HBox(14, v);
        var hv = Ui.Expand(Ui.VBox(0));
        head.AddChild(hv);
        hv.AddChild(Ui.Label(AuctionName(a), 32, Ui.Text, Ui.Black));
        hv.AddChild(Ui.Label($"{a.PublicInfo.Country?.Name ?? "País oculto"} · {(a.PublicInfo.Age is { } age ? age + " años" : "edad oculta")}", 20, Ui.TextSecondary));
        var ov = Ui.VBox(0, head);
        ov.AddChild(Ui.Label(a.Overall?.ToString() ?? Reveal(a.PublicInfo.OverallState), 48, Ui.Text, Ui.Black, HorizontalAlignment.Right));
        ov.AddChild(Ui.Label("MEDIA", 13, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));

        foreach (var key in LocalGameApi.DriverStatKeys)
        {
            var reveal = a.Stats.GetValueOrDefault(key);
            var h = Ui.HBox(12, v);
            var l = Ui.Label(StatLabels[key], 20, Ui.TextSecondary);
            l.CustomMinimumSize = new Vector2(170, 0);
            h.AddChild(l);
            bool hidden = reveal == null || reveal.State == "hidden";
            int lo = reveal?.State == "exact" ? reveal.Value ?? 0 : reveal?.Min ?? 0;
            int hi = reveal?.State == "exact" ? reveal.Value ?? 0 : reveal?.Max ?? 0;
            h.AddChild(new SegmentBar
            {
                Value = hidden ? 0 : SkillScale(lo), Potential = hidden ? 0 : SkillScale(hi),
                FillColor = reveal?.State == "exact" ? Ui.Success : Ui.Warning,
                SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 20), SizeFlagsVertical = SizeFlags.ShrinkCenter,
            });
            var val = Ui.Label(hidden ? "??" : Reveal(reveal), 22, hidden ? Ui.TextMuted : Ui.Text, Ui.Black, HorizontalAlignment.Right);
            val.CustomMinimumSize = new Vector2(96, 0);
            h.AddChild(val);
        }

        if (a.Winner is { } w)
        {
            bool won = mine != null && w.TeamId == mine.Id;
            v.AddChild(Ui.Label(won ? $"Fichado por tu equipo · {(w.Amount > 0 ? Ui.Money(w.Amount) : "sin coste")}" : $"Fichado por {TeamOfLeagueTeam(w.TeamId)?.Name} · {(w.Amount > 0 ? Ui.Money(w.Amount) : "sin coste")}", 22, won ? Ui.Success : Ui.TextSecondary, Ui.Bold));
            return;
        }
        // In dispute: the top bid is public; it wins if nobody beats it this round.
        if (a.Disputed)
        {
            bool topMine = mine != null && a.TopTeamId == mine.Id;
            var dc = Ui.Card(new Color(Ui.Warning, 0.12f), Ui.Warning, 16, 10);
            v.AddChild(dc);
            var dv = Ui.VBox(2, dc);
            var dh = Ui.HBox(10, dv);
            dh.AddChild(Ui.Expand(Ui.Label("EN DISPUTA", 20, Ui.Warning, Ui.Black)));
            dh.AddChild(Ui.Label($"{Ui.Money(a.TopBid ?? 0)} · {(topMine ? "TÚ" : TeamOfLeagueTeam(a.TopTeamId)?.Name ?? "—")}", 22, topMine ? Ui.Success : Ui.Text, Ui.Black));
            dv.AddChild(Ui.Label(topMine
                ? "Tienes la puja más alta: si nadie la supera en esta ronda, es tuyo."
                : "Varios equipos lo quieren. Si nadie supera la puja más alta en esta ronda, se lo queda ese equipo.", 16, Ui.TextSecondary));
            if (topMine) return;
        }
        var demand = Ui.HBox(10, v);
        demand.AddChild(Ui.Expand(Ui.Label($"Interés {InterestLabel(a.InterestLevel).ToLowerInvariant()} · {a.BidCount} puja{(a.BidCount == 1 ? "" : "s")}", 20, InterestColor(a.InterestLevel), Ui.Bold)));
        demand.AddChild(Ui.Label($"Mínima {Ui.Money(a.MinBid ?? 0)}", 20, Ui.TextSecondary, Ui.Bold));
        if (a.Status != "OPEN" || mine == null) return;
        if (mine.DriverIds.Count >= 2) { v.AddChild(Ui.Label("Ya tienes tus dos pilotos.", 20, Ui.TextMuted)); return; }

        // MinBid already sits above a disputed driver's top bid.
        long min = a.YourBid is { } yb ? Math.Max(yb + LocalGameApi.MinRaise, a.MinBid ?? 0) : a.MinBid ?? 0;
        if (_bidAmount < min) _bidAmount = min;
        long room = mine.Finances.TransferBudget - _auctions.Where(x => x.Status == "OPEN" && x.Id != a.Id).Sum(x => x.YourBid ?? 0);
        var stepper = Ui.HBox(10, v);
        stepper.AddChild(Ui.Button("−", () => { _bidAmount = Math.Max(min, _bidAmount - 500_000); FillAuctionDetail(); }, Ui.Variant.Secondary, 84, 70));
        var amount = Ui.Expand(Ui.VBox(0));
        stepper.AddChild(amount);
        amount.AddChild(Ui.Label(Ui.Money(_bidAmount), 38, _bidAmount > room ? Ui.Danger : Ui.Text, Ui.Black, HorizontalAlignment.Center));
        amount.AddChild(Ui.Label(a.YourBid is { } current ? $"tu puja actual {Ui.Money(current)}" : $"margen {Ui.Money(room)}", 15, Ui.TextMuted, null, HorizontalAlignment.Center));
        stepper.AddChild(Ui.Button("+", () => { _bidAmount += 500_000; FillAuctionDetail(); }, Ui.Variant.Secondary, 84, 70));
        var quick = Ui.HBox(10, v);
        foreach (var step in new[] { 1_000_000L, 2_500_000L, 5_000_000L })
        {
            long s2 = step;
            var chip = Ui.Chip("+" + Ui.Money(step), false, () => { _bidAmount += s2; FillAuctionDetail(); });
            chip.CustomMinimumSize = new Vector2(0, 58);
            quick.AddChild(Ui.Expand(chip));
        }
        var go = Ui.Button(a.Disputed ? $"SUPERAR CON {Ui.Money(_bidAmount)}" : a.YourBid != null ? $"SUBIR A {Ui.Money(_bidAmount)}" : $"PUJAR {Ui.Money(_bidAmount)}", async () =>
        {
            var r = await Menu.Call(Menu.Api.PlaceBid(_leagueId, mine.Id, a.Id, _bidAmount));
            if (r == null) return;
            Menu.Toast($"Puja de {Ui.Money(_bidAmount)} por {AuctionName(a)}", MainMenu.ToastKind.Success);
            _bidAmount = 0;
            await Refresh();
        }, Ui.Variant.Primary, 0, 72);
        go.Disabled = _bidAmount > room;
        v.AddChild(go);
        v.AddChild(Ui.Paragraph("Si ganas, se descuenta del presupuesto al resolver. Si te superan, no pagas nada.", 16, Ui.TextMuted));
    }
}
