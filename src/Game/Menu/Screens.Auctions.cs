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

    /// <summary>Which auctions the list shows.</summary>
    private enum AuctionFilter { Open, Mine, Disputed, Sold }
    private AuctionFilter _auctionFilter = AuctionFilter.Open;

    /// <summary>Cards or a compact list, per screen ("auction", "staff"); the choice is kept on the device.</summary>
    private const string UiPrefsPath = "user://ui_prefs.cfg";
    private static readonly Dictionary<string, bool> _listMode = new();
    private static bool ListMode(string screen)
    {
        if (!_listMode.TryGetValue(screen, out var list))
        {
            var cfg = new ConfigFile();
            _listMode[screen] = list = cfg.Load(UiPrefsPath) == Error.Ok && (bool)cfg.GetValue(screen, "list", false);
        }
        return list;
    }
    private static void SetListMode(string screen, bool value)
    {
        _listMode[screen] = value;
        var cfg = new ConfigFile();
        cfg.Load(UiPrefsPath);
        cfg.SetValue(screen, "list", value);
        cfg.Save(UiPrefsPath);
    }
    private static bool AuctionListMode { get => ListMode("auction"); set => SetListMode("auction", value); }

    /// <summary>
    /// The cards/list switch: one icon button showing the other view, which it switches to. It only redraws what
    /// is already loaded (Build, not Refresh): instant, nothing to fetch.
    /// </summary>
    private Button ViewToggle(string screen)
    {
        bool list = ListMode(screen);
        var view = Ui.Button("", () => { SetListMode(screen, !ListMode(screen)); Build(); }, Ui.Variant.Ghost, 68, 56);
        view.Name = list ? "VerTarjetas" : "VerLista";
        view.TooltipText = list ? "Ver como tarjetas" : "Ver como lista";
        var icon = new TextureRect
        {
            Texture = GD.Load<Texture2D>($"res://assets/ui/icons/{(list ? "grid" : "list")}.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        icon.SetAnchorsPreset(LayoutPreset.FullRect);
        icon.OffsetLeft = 16; icon.OffsetRight = -16; icon.OffsetTop = 12; icon.OffsetBottom = -12;
        view.AddChild(icon);
        return view;
    }

    /// <summary>May this player skip the waits? In local leagues, and the creator of a test league online.</summary>
    private bool CanHurry => Menu.Api.IsLocal || _league is { TestMode: true } l && l.OwnerId == Menu.User?.UserId;

    /// <summary>
    /// The driver auction, for any screen shape: one slim bar on top (round and countdown, free budget, help,
    /// close the round), filters, the drivers as a grid whose columns follow the width, and the chosen driver
    /// on the right with what is known and the bid.
    /// </summary>
    private Control BuildAuctionStage()
    {
        var stage = Ui.VBox(10);
        stage.SizeFlagsVertical = SizeFlags.ExpandFill;
        var mine = MyTeam;
        var open = _auctions.FirstOrDefault(a => a.Status == "OPEN");
        int phase = open?.CurrentPhase ?? 4;

        // Top bar: round (4 segments) and countdown · free budget · ? · close the round.
        var top = Ui.HBox(12, stage);
        var round = Ui.Card(new Color(Ui.Warning, 0.12f), Ui.Warning, 18, 8);
        round.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        top.AddChild(round);
        var rh = Ui.HBox(16, round);
        var rv = Ui.VBox(4, rh);
        rv.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        rv.AddChild(Ui.Label(open == null ? "SUBASTA RESUELTA" : $"RONDA {phase}/4 · {LocalGameApi.PhaseNames[phase - 1].ToUpperInvariant()}", 18, Ui.Text, Ui.Black));
        var segs = Ui.HBox(5, rv);
        for (int i = 1; i <= 4; i++)
            segs.AddChild(new ColorRect { Color = open == null || i < phase ? Ui.TextSecondary : i == phase ? Ui.Warning : new Color(1, 1, 1, 0.12f), CustomMinimumSize = new Vector2(38, 6), MouseFilter = MouseFilterEnum.Ignore });
        rh.AddChild(Ui.Expand(new Control { MouseFilter = MouseFilterEnum.Ignore }));
        if (open?.PhaseEndsInSeconds is long secs)
        {
            var cd = RoundCountdown(secs);
            cd.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            cd.AddThemeFontSizeOverride("font_size", 18);
            rh.AddChild(cd);
        }
        if (mine != null)
        {
            long pledged = _auctions.Where(a => a.Status == "OPEN").Sum(a => a.YourBid ?? 0);
            var budget = Ui.Card(Ui.Surface, null, 18, 8);
            var bv = Ui.VBox(0, budget);
            var bh = Ui.HBox(8, bv);
            bh.AddChild(Ui.Label(Ui.Money(mine.Finances.TransferBudget - pledged), 26, Ui.Success, Ui.Black));
            var free = Ui.Label("libres", 15, Ui.TextMuted, Ui.Bold);
            free.SizeFlagsVertical = SizeFlags.ShrinkEnd;
            bh.AddChild(free);
            bv.AddChild(Ui.Label(pledged > 0 ? $"{Ui.Money(pledged)} en pujas · {mine.DriverIds.Count}/2 pilotos" : $"{mine.DriverIds.Count}/2 pilotos", 14, Ui.TextMuted));
            top.AddChild(budget);
        }
        top.AddChild(Ui.Button("?", () => Tutorial.Show(Menu, Tutorial.AuctionId, "Subasta de pilotos", Tutorial.Auction), Ui.Variant.Ghost, 68, 68));
        // Local leagues, and the creator of a test league online, can close the round by hand.
        if (open != null && CanHurry)
            top.AddChild(Ui.Button(phase < 4 ? "CERRAR RONDA ›" : "RESOLVER ›", async () =>
            {
                var r = await Menu.Call(Menu.Api.CloseAuctionRound(_leagueId));
                if (r != null) await Refresh();
            }, Ui.Variant.Ghost, 0, 68));

        // Filters: what's still up (default), your bids, disputes, the ones already sold.
        bool Matches(DriverAuctionResponse a, AuctionFilter f) => f switch
        {
            AuctionFilter.Open => a.Status == "OPEN",
            AuctionFilter.Mine => a.YourBid != null || mine != null && a.Winner?.TeamId == mine.Id,
            AuctionFilter.Disputed => a.Disputed,
            _ => a.Status != "OPEN",
        };
        var chips = Ui.HBox(10, stage);
        foreach (var (f, label) in new[] { (AuctionFilter.Open, "En subasta"), (AuctionFilter.Mine, "Mis pujas"), (AuctionFilter.Disputed, "En disputa"), (AuctionFilter.Sold, "Fichados") })
        {
            int n = _auctions.Count(a => Matches(a, f));
            if (n == 0 && f != AuctionFilter.Open && f != _auctionFilter) continue;
            var ff = f;
            chips.AddChild(Ui.Chip($"{label}  {n}", f == _auctionFilter, () => { _auctionFilter = ff; _auctionSel = null; Build(); }));
        }
        // Cards or list, on the right of the filters.
        chips.AddChild(Ui.Expand(new Control { MouseFilter = MouseFilterEnum.Ignore }));
        bool list = AuctionListMode;
        chips.AddChild(ViewToggle("auction"));

        var ordered = _auctions.Where(a => Matches(a, _auctionFilter))
            .OrderByDescending(a => a.Disputed).ThenByDescending(a => a.YourBid ?? 0)
            .ThenByDescending(a => a.Overall ?? a.PublicInfo.OverallState?.Max ?? 0).ThenByDescending(a => a.BidCount).ToList();
        if (ordered.Count == 0) { stage.AddChild(Ui.Paragraph(_auctions.Count == 0 ? "No hay subastas todavía." : "Nada en este filtro.", 22, Ui.TextMuted)); return stage; }
        if (_auctionSel == null || ordered.All(a => a.Id != _auctionSel)) { _auctionSel = ordered[0].Id; _bidAmount = 0; }

        var row = Ui.HBox(12, stage);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;
        var grid = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        var scroll = Ui.Scroll(grid);
        scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        row.AddChild(scroll);
        _auctionCards.Clear();
        if (list) grid.AddThemeConstantOverride("v_separation", 6);
        foreach (var a in ordered) grid.AddChild(list ? AuctionRow(a, mine) : AuctionCard(a, mine));

        var detail = Ui.Card(Ui.Panel, Ui.Border, 22, 14);
        row.AddChild(detail);
        _auctionDetail = Ui.VBox(10);
        var detailScroll = Ui.Scroll(_auctionDetail);
        detailScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        detail.AddChild(detailScroll);
        // Responsive: the panel takes ~40 % of the width (560–720) and the cards as many ~320 px columns as fit.
        void Fit()
        {
            float w = row.Size.X;
            if (w <= 0) return;
            float panel = Mathf.Clamp(w * 0.4f, 560, 720);
            if (Math.Abs(detail.CustomMinimumSize.X - panel) > 1) detail.CustomMinimumSize = new Vector2(panel, 0);
            int cols = list ? 1 : Math.Max(1, (int)((w - panel - 12 + 10) / (320 + 10)));
            if (grid.Columns != cols) grid.Columns = cols;
        }
        row.Resized += Fit;
        detail.CustomMinimumSize = new Vector2(640, 0);
        FillAuctionDetail();
        return stage;
    }

    private string AuctionName(DriverAuctionResponse a) => a.IdentityRevealed ? a.DriverName ?? "" : $"Piloto #{a.MaskedCode}";

    private static Texture2D? AuctionPhoto(DriverAuctionResponse a) =>
        (a.IdentityRevealed ? DriverArt.Portrait(a.DriverId, "", a.DriverName ?? "") : null) ?? DriverArt.Portrait("", "", "");

    /// <summary>A label that cuts with "…" instead of pushing its card wider.</summary>
    private static Label Fitted(Label l)
    {
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.ClipText = true;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return l;
    }

    /// <summary>
    /// A driver up for auction: photo (a silhouette until revealed), name or code with the flag, media, and one
    /// status line: signed / in dispute / your bid / how many bids (nothing when nobody has bid).
    /// </summary>
    private Button AuctionCard(DriverAuctionResponse a, LeagueTeamResponse? mine)
    {
        bool sel = a.Id == _auctionSel;
        bool wonByMe = a.Winner != null && mine != null && a.Winner.TeamId == mine.Id;
        const float photoW = 104;
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 140), SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        StyleAuctionCard(b, sel, wonByMe, a.YourBid != null && a.Winner == null);
        var photo = new TextureRect { Texture = AuctionPhoto(a), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
        photo.SetAnchorsPreset(LayoutPreset.LeftWide);
        photo.OffsetRight = photoW; photo.OffsetTop = 4; photo.OffsetBottom = -4; photo.OffsetLeft = 4;
        if (!a.IdentityRevealed) photo.Modulate = new Color(0.25f, 0.27f, 0.32f);
        b.AddChild(photo);
        if (!a.IdentityRevealed)
        {
            var q = Ui.Label("?", 56, new Color(1, 1, 1, 0.75f), Ui.Black, HorizontalAlignment.Center);
            q.SetAnchorsPreset(LayoutPreset.LeftWide);
            q.OffsetRight = photoW;
            q.VerticalAlignment = VerticalAlignment.Center;
            b.AddChild(q);
        }
        var v = Ui.VBox(0);
        v.MouseFilter = MouseFilterEnum.Ignore;
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.OffsetLeft = photoW + 14; v.OffsetRight = -12; v.OffsetTop = 10; v.OffsetBottom = -10;
        b.AddChild(v);
        var nh = Ui.HBox(8, v);
        nh.AddChild(Fitted(Ui.Label(AuctionName(a), 20, Ui.Text, Ui.Black)));
        if (a.PublicInfo.Country?.Code is { } code)
        {
            var flag = Ui.Card(new Color(1, 1, 1, 0.9f), new Color(1, 1, 1, 0.9f), 6, 1);
            flag.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            flag.AddChild(Ui.Label(code, 13, new Color(0.08f, 0.09f, 0.12f), Ui.Black));
            nh.AddChild(flag);
        }
        v.AddChild(Ui.Label(a.Overall?.ToString() ?? Reveal(a.PublicInfo.OverallState), 38, Ui.Text, Ui.Black));
        v.AddChild(Ui.Expand(new Control { MouseFilter = MouseFilterEnum.Ignore }));
        if (AuctionStatus(a, mine) is { } st) v.AddChild(Fitted(Ui.Label(st.Text, 16, st.Color, Ui.Bold)));
        foreach (var c in v.GetChildren()) if (c is Control ctl) ctl.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var c in nh.GetChildren()) if (c is Control ctl) ctl.MouseFilter = MouseFilterEnum.Ignore;
        b.Pressed += () => SelectAuction(a.Id);
        _auctionCards[a.Id] = b;
        return b;
    }

    /// <summary>The one status line of a driver: signed / in dispute / your bid / how many bids (null: nobody bid).</summary>
    private (string Text, Color Color)? AuctionStatus(DriverAuctionResponse a, LeagueTeamResponse? mine)
    {
        bool wonByMe = a.Winner != null && mine != null && a.Winner.TeamId == mine.Id;
        string? abbr(string? teamId) => teamId != null && mine != null && teamId == mine.Id ? "TÚ" : TeamOfLeagueTeam(teamId)?.Branding.Abbreviation;
        return a switch
        {
            { Winner: { } w } => ((wonByMe ? "¡TUYO! " : $"{abbr(w.TeamId)} · ") + (w.Amount > 0 ? Ui.Money(w.Amount) : "sin coste"), wonByMe ? Ui.Success : Ui.TextMuted),
            { Disputed: true } => ($"DISPUTA {Ui.Money(a.TopBid ?? 0)} · {abbr(a.TopTeamId)}", mine != null && a.TopTeamId == mine.Id ? Ui.Success : Ui.Warning),
            { YourBid: { } yb } => ($"Tu puja {Ui.Money(yb)}", Ui.Secondary),
            { BidCount: > 0 } => ($"{a.BidCount} puja{(a.BidCount == 1 ? "" : "s")} · interés {InterestLabel(a.InterestLevel).ToLowerInvariant()}", InterestColor(a.InterestLevel)),
            _ => null,
        };
    }

    private void SelectAuction(string id)
    {
        var mine = MyTeam;
        _auctionSel = id;
        _bidAmount = 0;
        foreach (var (cid, card) in _auctionCards)
        {
            var x = _auctions.First(y => y.Id == cid);
            StyleAuctionCard(card, cid == id, x.Winner != null && mine != null && x.Winner.TeamId == mine.Id, x.YourBid != null && x.Winner == null);
        }
        FillAuctionDetail();
    }

    /// <summary>
    /// List mode: one slim row per driver (small photo, name and flag over country · age, media, status), to scan
    /// the whole auction at a glance.
    /// </summary>
    private Button AuctionRow(DriverAuctionResponse a, LeagueTeamResponse? mine)
    {
        bool wonByMe = a.Winner != null && mine != null && a.Winner.TeamId == mine.Id;
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 70), SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        StyleAuctionCard(b, a.Id == _auctionSel, wonByMe, a.YourBid != null && a.Winner == null);
        var h = Ui.HBox(14);
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.OffsetLeft = 4; h.OffsetRight = -16; h.OffsetTop = 4; h.OffsetBottom = -4;
        b.AddChild(h);
        var pic = new Control { CustomMinimumSize = new Vector2(62, 0) };
        h.AddChild(pic);
        var photo = new TextureRect { Texture = AuctionPhoto(a), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered };
        photo.SetAnchorsPreset(LayoutPreset.FullRect);
        if (!a.IdentityRevealed) photo.Modulate = new Color(0.25f, 0.27f, 0.32f);
        pic.AddChild(photo);
        if (!a.IdentityRevealed)
        {
            var q = Ui.Label("?", 32, new Color(1, 1, 1, 0.75f), Ui.Black, HorizontalAlignment.Center);
            q.SetAnchorsPreset(LayoutPreset.FullRect);
            q.VerticalAlignment = VerticalAlignment.Center;
            pic.AddChild(q);
        }
        var who = Ui.VBox(0);
        who.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        who.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(who);
        var nh = Ui.HBox(8, who);
        nh.AddChild(Fitted(Ui.Label(AuctionName(a), 19, Ui.Text, Ui.Black)));
        who.AddChild(Fitted(Ui.Label($"{a.PublicInfo.Country?.Code ?? "??"} · {(a.PublicInfo.Age is { } age ? age + " años" : "edad oculta")}", 14, Ui.TextMuted)));
        var status = AuctionStatus(a, mine);
        var sl = Ui.Label(status?.Text ?? "Sin pujas", 15, status?.Color ?? Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right);
        sl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        sl.ClipText = true;
        sl.CustomMinimumSize = new Vector2(200, 0);
        // Name and status share what's left: wide screens show the whole dispute line.
        sl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sl.SizeFlagsStretchRatio = 0.9f;
        sl.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(sl);
        var ov = Ui.Label(a.Overall?.ToString() ?? Reveal(a.PublicInfo.OverallState), 28, Ui.Text, Ui.Black, HorizontalAlignment.Right);
        ov.CustomMinimumSize = new Vector2(104, 0);
        ov.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(ov);
        foreach (var n in new Node[] { h, pic, who, nh })
            foreach (var c in n.GetChildren()) if (c is Control ctl) ctl.MouseFilter = MouseFilterEnum.Ignore;
        h.MouseFilter = MouseFilterEnum.Ignore;
        b.Pressed += () => SelectAuction(a.Id);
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
        hv.AddChild(Fitted(Ui.Label(AuctionName(a), 30, Ui.Text, Ui.Black)));
        hv.AddChild(Fitted(Ui.Label($"{a.PublicInfo.Country?.Name ?? "País oculto"} · {(a.PublicInfo.Age is { } age ? age + " años" : "edad oculta")}", 18, Ui.TextSecondary)));
        var ov = Ui.VBox(0, head);
        ov.AddChild(Ui.Label(a.Overall?.ToString() ?? Reveal(a.PublicInfo.OverallState), 48, Ui.Text, Ui.Black, HorizontalAlignment.Right));
        ov.AddChild(Ui.Label("MEDIA", 13, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));

        foreach (var key in LocalGameApi.DriverStatKeys)
        {
            var reveal = a.Stats.GetValueOrDefault(key);
            var h = Ui.HBox(10, v);
            var l = Ui.Label(StatLabels[key], 18, Ui.TextSecondary);
            l.CustomMinimumSize = new Vector2(140, 0);
            h.AddChild(l);
            bool hidden = reveal == null || reveal.State == "hidden";
            int lo = reveal?.State == "exact" ? reveal.Value ?? 0 : reveal?.Min ?? 0;
            int hi = reveal?.State == "exact" ? reveal.Value ?? 0 : reveal?.Max ?? 0;
            h.AddChild(new SegmentBar
            {
                Value = hidden ? 0 : SkillScale(lo), Potential = hidden ? 0 : SkillScale(hi),
                FillColor = reveal?.State == "exact" ? Ui.Success : Ui.Warning,
                SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 16), SizeFlagsVertical = SizeFlags.ShrinkCenter,
            });
            var val = Ui.Label(hidden ? "??" : Reveal(reveal), 20, hidden ? Ui.TextMuted : Ui.Text, Ui.Black, HorizontalAlignment.Right);
            val.CustomMinimumSize = new Vector2(80, 0);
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
            dh.AddChild(Ui.Label("EN DISPUTA", 18, Ui.Warning, Ui.Black));
            dh.AddChild(Fitted(Ui.Label($"{Ui.Money(a.TopBid ?? 0)} · {(topMine ? "TÚ" : TeamOfLeagueTeam(a.TopTeamId)?.Name ?? "—")}", 20, topMine ? Ui.Success : Ui.Text, Ui.Black, HorizontalAlignment.Right)));
            var why = Ui.Paragraph(topMine ? "La más alta es tuya: si nadie la supera esta ronda, es tuyo." : "Si nadie la supera esta ronda, se lo queda ese equipo.", 15, Ui.TextSecondary);
            dv.AddChild(why);
            if (topMine) return;
        }
        var demand = Ui.HBox(10, v);
        demand.AddChild(Fitted(Ui.Label(a.BidCount == 0 ? "Sin pujas" : $"{a.BidCount} puja{(a.BidCount == 1 ? "" : "s")} · interés {InterestLabel(a.InterestLevel).ToLowerInvariant()}", 18, a.BidCount == 0 ? Ui.TextMuted : InterestColor(a.InterestLevel), Ui.Bold)));
        demand.AddChild(Ui.Label($"Mínima {Ui.Money(a.MinBid ?? 0)}", 18, Ui.TextSecondary, Ui.Bold));
        if (a.Status != "OPEN" || mine == null) return;
        if (mine.DriverIds.Count >= 2) { v.AddChild(Ui.Label("Ya tienes tus dos pilotos.", 20, Ui.TextMuted)); return; }

        // MinBid already sits above a disputed driver's top bid.
        long min = a.YourBid is { } yb ? Math.Max(yb + LocalGameApi.MinRaise, a.MinBid ?? 0) : a.MinBid ?? 0;
        if (_bidAmount < min) _bidAmount = min;
        long room = mine.Finances.TransferBudget - _auctions.Where(x => x.Status == "OPEN" && x.Id != a.Id).Sum(x => x.YourBid ?? 0);
        var stepper = Ui.HBox(10, v);
        stepper.AddChild(Ui.Button("−", () => { _bidAmount = Math.Max(min, _bidAmount - 500_000); FillAuctionDetail(); }, Ui.Variant.Secondary, 76, 64));
        var amount = Ui.Expand(Ui.VBox(0));
        stepper.AddChild(amount);
        amount.AddChild(Ui.Label(Ui.Money(_bidAmount), 34, _bidAmount > room ? Ui.Danger : Ui.Text, Ui.Black, HorizontalAlignment.Center));
        amount.AddChild(Ui.Label(a.YourBid is { } current ? $"tu puja {Ui.Money(current)}" : $"margen {Ui.Money(room)}", 14, Ui.TextMuted, null, HorizontalAlignment.Center));
        stepper.AddChild(Ui.Button("+", () => { _bidAmount += 500_000; FillAuctionDetail(); }, Ui.Variant.Secondary, 76, 64));
        var quick = Ui.HBox(8, v);
        foreach (var step in new[] { 1_000_000L, 2_500_000L, 5_000_000L })
        {
            long s2 = step;
            var chip = Ui.Chip("+" + Ui.Money(step), false, () => { _bidAmount += s2; FillAuctionDetail(); });
            chip.CustomMinimumSize = new Vector2(0, 52);
            quick.AddChild(Ui.Expand(chip));
        }
        var go = Ui.Button(a.Disputed ? $"SUPERAR CON {Ui.Money(_bidAmount)}" : a.YourBid != null ? $"SUBIR A {Ui.Money(_bidAmount)}" : $"PUJAR {Ui.Money(_bidAmount)}", async () =>
        {
            var r = await Menu.Call(Menu.Api.PlaceBid(_leagueId, mine.Id, a.Id, _bidAmount));
            if (r == null) return;
            Menu.Toast($"Puja de {Ui.Money(_bidAmount)} por {AuctionName(a)}", MainMenu.ToastKind.Success);
            _bidAmount = 0;
            await Refresh();
        }, Ui.Variant.Primary, 0, 68);
        go.Disabled = _bidAmount > room;
        v.AddChild(go);
        v.AddChild(Ui.Label("Solo pagas si lo ganas.", 14, Ui.TextMuted, null, HorizontalAlignment.Center));
    }
}
