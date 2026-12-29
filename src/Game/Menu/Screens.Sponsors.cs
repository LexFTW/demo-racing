using System;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Sede → Patrocinadores (as in Motorsport Manager): the car with its four places for a sponsor marked on it. Tap
/// one for its contract (fee per race, objective and bonus, races left) or, when free, this round's offers; the
/// fuel supplier is in the same sheet. An offer is signed in one of three ways: balanced, more money now, or more
/// money per race.
/// </summary>
public partial class LeagueScreen
{
    private SponsorsResponse? _sponsors;
    private string? _sponsorSlot;
    /// <summary>What the sheet shows: a place of the car, the fuel supplier (<see cref="FuelSheet"/>) or, null, the summary.</summary>
    private string? _sponsorSel;
    private const string FuelSheet = "fuel";

    private FuelSuppliersResponse? _fuel;

    private async System.Threading.Tasks.Task LoadSponsors()
    {
        if (MyTeam is not { } mine) return;
        var s = Menu.Api.GetSponsors(_leagueId, mine.Id);
        var f = Menu.Api.GetFuelSuppliers(_leagueId, mine.Id);
        _sponsors = await Menu.Call(s, false);
        _fuel = (await f).Value;
    }

    private Control BuildSponsorStage()
    {
        var stage = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        var mine = MyTeam;
        if (mine == null || _sponsors is not { } sp || Teams.All.FirstOrDefault(t => t.Id == mine.TeamId) is not { } team)
        {
            stage.AddChild(Ui.Paragraph("No hay patrocinadores disponibles todavía."));
            return stage;
        }
        // An offer being negotiated has its place open.
        if (_sponsorSlot != null && sp.Offers.FirstOrDefault(o => o.Id == _sponsorSlot) is { } talking) _sponsorSel = talking.Slot;

        var markers = Sponsors.Slots.Select(slot =>
        {
            var contract = sp.Contracts.FirstOrDefault(c => c.Slot == slot.ToString());
            int offers = sp.Offers.Count(o => o.Slot == slot.ToString());
            return new CarGarage.Marker((int)slot, CarGarage.SponsorPlaces[slot],
                contract != null ? $"{(contract.Id == sp.TargetId ? "★  " : "")}{SlotShort(slot)}  ·  {contract.Name}" : $"{SlotShort(slot)}  ·  {(offers > 0 ? $"{offers} oferta{(offers > 1 ? "s" : "")}" : "libre")}",
                contract == null ? Ui.Warning : contract.RacesLeft == 1 ? Ui.Danger : Ui.Success, _sponsorSel == slot.ToString());
        }).ToList();
        var driver = Drivers.All.FirstOrDefault(d => d.TeamId == team.Id) ?? Drivers.All[0];
        var parts = _cars.FirstOrDefault(c => c.LeagueTeamId == mine.Id && c.Slot == 1)?.Parts;
        var garage = _garage = new CarGarage(team, driver, markers, parts != null ? CarKits.Generations(parts) : null) { Covered = 780 };
        if (_garageYaw is { } yaw) garage.Yaw = yaw;
        garage.SetAnchorsPreset(LayoutPreset.FullRect);
        garage.Tapped += id => Rebuild(() => { var tapped = ((SponsorSlot)id).ToString(); _sponsorSel = _sponsorSel == tapped ? null : tapped; _sponsorSlot = null; });
        stage.AddChild(garage);

        // What the car earns, at the bottom left.
        long perRace = sp.Contracts.Sum(c => c.PerRace), bonus = Target(sp)?.Bonus ?? 0;
        var sum = Ui.HBox(12);
        sum.SetAnchorsPreset(LayoutPreset.BottomLeft);
        sum.GrowVertical = GrowDirection.Begin;
        sum.OffsetLeft = 8; sum.OffsetBottom = -8;
        stage.AddChild(sum);
        int free = Sponsors.Slots.Length - sp.Contracts.Count;
        sum.AddChild(Stat("Por carrera", Ui.Money(perRace), Ui.Text));
        sum.AddChild(Stat("Bonus en juego", Ui.Money(bonus), Ui.Success));
        sum.AddChild(Stat("Huecos libres", free.ToString(), free > 0 ? Ui.Warning : Ui.Text));

        var sheet = Ui.Card(new Color(0.06f, 0.07f, 0.1f, 0.95f), Ui.Border, 24, 18);
        sheet.SetAnchorsPreset(LayoutPreset.RightWide);
        sheet.OffsetLeft = -780; sheet.OffsetTop = 8; sheet.OffsetRight = -8; sheet.OffsetBottom = -8;
        stage.AddChild(sheet);
        var v = Ui.VBox(12);
        sheet.AddChild(Ui.Scroll(v));
        if (_sponsorSel == FuelSheet) FillFuelSheet(v, mine);
        else if (Enum.TryParse<SponsorSlot>(_sponsorSel, out var chosen)) FillSlotSheet(v, mine, sp, chosen);
        else FillSponsorSummary(v, sp);
        return stage;
    }

    private static string SlotShort(SponsorSlot s) => s == SponsorSlot.Main ? "Pontones" : Sponsors.SlotName(s);

    private Control SheetHead(string caption, string title)
    {
        var head = Ui.HBox(10);
        var hv = Ui.Expand(Ui.VBox(2, head));
        hv.AddChild(Ui.Caption(caption, 16));
        hv.AddChild(Ui.Title(title, 32));
        head.AddChild(Ui.Button("✕", () => Rebuild(() => { _sponsorSel = null; _sponsorSlot = null; }), Ui.Variant.Ghost, 60, 60));
        return head;
    }

    /// <summary>Nothing chosen: the four places and the fuel supplier, one row each.</summary>
    private void FillSponsorSummary(VBoxContainer v, SponsorsResponse sp)
    {
        var head = Ui.HBox(12, v);
        head.AddChild(Ui.Expand(Ui.Title("Patrocinadores", 32)));
        head.AddChild(Ui.Label($"Marcas hasta {new string('★', sp.MaxPrestige)}", 18, Ui.Warning, Ui.Bold));
        if (sp.Contracts.Count > 0)
        {
            v.AddChild(TargetHead(sp));
            v.AddChild(TargetPicker(null));
            v.AddChild(Ui.Caption("Los huecos del coche", 16));
        }
        foreach (var slot in Sponsors.Slots)
        {
            string name = slot.ToString();
            var c = sp.Contracts.FirstOrDefault(x => x.Slot == name);
            int offers = sp.Offers.Count(o => o.Slot == name);
            v.AddChild(SheetRow(c != null ? Logo(c.SponsorId, 110, 48) : null, SlotShort(slot),
                c != null ? $"{c.Name} · {(c.RacesLeft == 1 ? "última carrera" : $"{c.RacesLeft} carreras")}" : offers > 0 ? $"Libre · {offers} oferta{(offers > 1 ? "s" : "")}" : "Libre · nadie llama esta semana",
                c != null ? $"{Ui.Money(c.PerRace)}/c" : $"~{Ui.Money(Sponsors.SlotValue(slot))}/c", c == null ? Ui.Warning : c.RacesLeft == 1 ? Ui.Danger : Ui.Success, name));
        }
        if (_fuel?.Suppliers.FirstOrDefault(s => s.Mine) is { } supplier)
        {
            v.AddChild(Ui.Caption("Proveedor de combustible", 16));
            v.AddChild(SheetRow(null, supplier.Name, supplier.Tagline, "", Ui.Secondary, FuelSheet));
        }
        v.AddChild(Ui.Paragraph("Al firmar cobras la prima; en cada carrera, la cuota de todos y el bonus de uno solo: el del objetivo que elijas, si lo cumples. Cuanto mejor vas en el campeonato, y mejores son tus oficinas, mejores marcas llaman. Las ofertas cambian tras cada carrera.", 17, Ui.TextMuted));
    }

    private Button SheetRow(Control? logo, string title, string under, string money, Color tone, string target)
    {
        var b = new Button { Name = target, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 86) };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var box = Ui.Box(st == "normal" ? Ui.Panel : Ui.Surface, 8, 0, 0);
            box.BorderColor = tone;
            box.BorderWidthLeft = 7;
            b.AddThemeStyleboxOverride(st, box);
        }
        var h = Ui.HBox(14);
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.OffsetLeft = 24; h.OffsetRight = -18;
        b.AddChild(h);
        if (logo != null) { logo.SizeFlagsVertical = SizeFlags.ShrinkCenter; h.AddChild(logo); }
        var t = Ui.Expand(Ui.VBox(3, h));
        t.Alignment = BoxContainer.AlignmentMode.Center;
        t.AddChild(Fitted(Ui.Label(title, 22, Ui.Text, Ui.Black)));
        t.AddChild(Fitted(Ui.Label(under, 17, tone == Ui.Warning ? tone : Ui.TextSecondary)));
        if (money.Length > 0) h.AddChild(Ui.Label(money, 20, Ui.Text, Ui.Bold));
        h.AddChild(Ui.Label("›", 34, Ui.TextSecondary, Ui.Black));
        IgnoreMouse(h);
        b.Pressed += () => Rebuild(() => _sponsorSel = target);
        return b;
    }

    /// <summary>
    /// The fuel supplier: the four companies (what each gives, its free places) and the standard fuel.
    /// Free to change until the first race of the season; after that the break fee applies.
    /// </summary>
    private void FillFuelSheet(VBoxContainer v, LeagueTeamResponse mine)
    {
        v.AddChild(SheetHead("Contrato por temporada", "Combustible"));
        if (_fuel is not { } fuel) { v.AddChild(Ui.Paragraph("Los proveedores no están disponibles.")); return; }
        v.AddChild(Ui.Label(fuel.ChangeFee > 0 ? $"Cambiar ahora cuesta {Ui.Money(fuel.ChangeFee)}" : "Cambio gratis hasta el primer GP", 18, fuel.ChangeFee > 0 ? Ui.Warning : Ui.Success, Ui.Bold));
        foreach (var s in fuel.Suppliers.OrderByDescending(x => x.Mine))
        {
            bool full = s.MaxTeams > 0 && s.Teams >= s.MaxTeams && !s.Mine;
            var card = Ui.Card(s.Mine ? Ui.Panel.Blend(new Color(Ui.Secondary, 0.14f)) : Ui.Panel, s.Mine ? Ui.Secondary : Ui.Border, 18, 12);
            if (full) card.Modulate = new Color(1, 1, 1, 0.6f);
            v.AddChild(card);
            var h = Ui.HBox(14, card);
            var cv = Ui.Expand(Ui.VBox(5, h));
            cv.AddChild(Ui.Label(s.Name, 22, Ui.Text, Ui.Black));
            cv.AddChild(Ui.Paragraph(s.Tagline, 17, Ui.TextSecondary));
            foreach (var e in s.Effects) cv.AddChild(Ui.Label("• " + e, 17, e.StartsWith("+") && e.Contains("consumo") || e.StartsWith("Cuesta") ? Ui.Warning : Ui.Success, Ui.Bold));
            var act = Ui.VBox(6, h);
            act.Alignment = BoxContainer.AlignmentMode.Center;
            act.CustomMinimumSize = new Vector2(190, 0);
            if (s.Mine) act.AddChild(Ui.Label("TU PROVEEDOR", 17, Ui.Secondary, Ui.Black, HorizontalAlignment.Center));
            else
            {
                var id = s.Id;
                var b = Ui.Button(full ? "SIN PLAZAS" : "FIRMAR", async () =>
                {
                    var r = await Menu.Call(Menu.Api.SetFuelSupplier(_leagueId, mine.Id, new FuelSupplierRequest { SupplierId = id }));
                    if (r != null)
                    {
                        _fuel = r;
                        Rebuild(() => { });
                        if (r.Suppliers.FirstOrDefault(x => x.Id == id) is { } signed) ShowSupplierReveal(signed, _league?.SeasonNumber ?? 1);
                    }
                }, Ui.Variant.Ghost, 0, 58);
                b.Disabled = full;
                act.AddChild(b);
            }
            if (s.MaxTeams > 0) act.AddChild(Ui.Label($"{s.Teams} de {s.MaxTeams} equipos", 16, full ? Ui.Danger : Ui.TextMuted, null, HorizontalAlignment.Center));
        }
    }

    /// <summary>A place of the car: its contract, or the offers for it.</summary>
    private void FillSlotSheet(VBoxContainer v, LeagueTeamResponse mine, SponsorsResponse sp, SponsorSlot slot)
    {
        string name = slot.ToString();
        v.AddChild(SheetHead($"Vale unos {Ui.Money(Sponsors.SlotValue(slot))} por carrera", SlotShort(slot)));
        if (sp.Contracts.FirstOrDefault(c => c.Slot == name) is { } contract) { FillContract(v, contract, sp); return; }
        var offers = sp.Offers.Where(o => o.Slot == name).OrderByDescending(o => o.Prestige).ToList();
        if (offers.Count == 0) v.AddChild(Ui.Paragraph("Nadie llama esta semana. Vuelve tras la próxima carrera.", 19, Ui.TextSecondary));
        foreach (var offer in offers) v.AddChild(OfferCard(mine, slot, offer));
    }

    // ---------- The objective of the next Grand Prix ----------

    private bool LiveNow => _timeline?.LiveNow ?? false;

    private static SponsorContractResponse? Target(SponsorsResponse? sp) => sp?.Contracts.FirstOrDefault(c => c.Id == sp.TargetId);

    private Control TargetHead(SponsorsResponse sp)
    {
        var h = Ui.HBox(10);
        h.AddChild(Ui.Expand(Ui.Caption(NextRound is { } r ? $"Objetivo para el {LeagueCalendar.Get(r.TrackId).Name}" : "Objetivo del próximo GP", 16)));
        h.AddChild(Ui.Label(LiveNow ? "En marcha" : sp.TargetChosen ? "Elegido" : "Por defecto, el más fácil", 16, sp.TargetChosen ? Ui.Success : Ui.Warning, Ui.Bold));
        return h;
    }

    /// <summary>
    /// The signed sponsors to choose from: only the chosen one can pay its bonus. <paramref name="after"/> runs once it
    /// is saved (null: the page is built again).
    /// </summary>
    private VBoxContainer TargetPicker(Action? after)
    {
        var v = Ui.VBox(8);
        if (_sponsors is not { } sp) return v;
        foreach (var c in sp.Contracts.OrderBy(c => c.Bonus))
        {
            bool on = c.Id == sp.TargetId;
            var b = new Button { Name = "target" + c.Slot, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 72), SizeFlagsHorizontal = SizeFlags.ExpandFill, Disabled = LiveNow };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
                b.AddThemeStyleboxOverride(st, Ui.Box(on ? Ui.Panel.Blend(new Color(Ui.Success, 0.18f)) : st == "hover" ? Ui.Surface : Ui.Panel, 8, 0, 0, on ? Ui.Success : Ui.Border, on ? 3 : 2));
            var h = Ui.HBox(14);
            h.SetAnchorsPreset(LayoutPreset.FullRect);
            h.OffsetLeft = 18; h.OffsetRight = -18;
            b.AddChild(h);
            h.AddChild(Cell(on ? "★" : "", 26, 24, Ui.Success, Ui.Black));
            var t = Ui.Expand(Ui.VBox(2, h));
            t.Alignment = BoxContainer.AlignmentMode.Center;
            t.AddChild(Fitted(Ui.Label(ObjectiveShort(c.Objective), 19, Ui.Text, Ui.Bold)));
            t.AddChild(Fitted(Ui.Label(c.Name, 16, Ui.TextSecondary)));
            h.AddChild(Ui.Label("+" + Ui.Money(c.Bonus), 21, on ? Ui.Success : Ui.TextSecondary, Ui.Black));
            IgnoreMouse(h);
            string id = c.Id;
            b.Pressed += () => _ = ChooseTarget(id, after);
            v.AddChild(b);
        }
        return v;
    }

    private async System.Threading.Tasks.Task ChooseTarget(string contractId, Action? after)
    {
        if (MyTeam is not { } mine) return;
        var r = await Menu.Call(Menu.Api.SetSponsorTarget(_leagueId, mine.Id, new SponsorTargetRequest { ContractId = contractId }));
        if (r == null || !IsInsideTree()) return;
        _sponsors = r;
        if (after != null) after(); else Rebuild(() => { });
    }

    /// <summary>The choice in a dialog, from the Paddock.</summary>
    private void OpenTargetDialog()
    {
        if (_sponsors is not { Contracts.Count: > 0 }) { Go(Page.Sponsors); return; }
        var v = Ui.VBox(16);
        v.AddChild(Ui.Paragraph("Todos tus patrocinadores pagan su cuota, pero en cada Gran Premio solo puedes correr por el objetivo de uno. Si lo cumples, cobras su bonus. Si no eliges, cuenta el más fácil.", 19, Ui.TextSecondary));
        v.AddChild(TargetPicker(() => { Menu.CloseDialog(); Build(); }));
        Menu.OpenDialog(v, 900, "Objetivo del Gran Premio");
    }

    private static string ObjectiveShort(string objective) => Enum.TryParse<SponsorObjective>(objective, out var o) ? Sponsors.ObjectiveShort(o) : objective;

    private static string ObjectiveText(string objective) => Enum.TryParse<SponsorObjective>(objective, out var o) ? Sponsors.ObjectiveName(o) : objective;

    private static Control Stat(string caption, string value, Color tone)
    {
        var card = Ui.Card(new Color(0.06f, 0.07f, 0.1f, 0.92f), Ui.Border, 20, 12);
        card.CustomMinimumSize = new Vector2(210, 0);
        var v = Ui.VBox(4, card);
        v.AddChild(Ui.Caption(caption, 16));
        v.AddChild(Ui.Label(value, 28, tone, Ui.Black));
        return card;
    }

    private static Control Logo(string sponsorId, float w = 150, float h = 64)
    {
        string path = $"res://assets/decals/sponsor_{sponsorId}.png";
        var box = new PanelContainer { CustomMinimumSize = new Vector2(w + 16, h + 12) };
        box.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color("#10151d"), CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10, ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 6, ContentMarginBottom = 6 });
        if (ResourceLoader.Exists(path))
            box.AddChild(new TextureRect
            {
                Texture = GD.Load<Texture2D>(path), CustomMinimumSize = new Vector2(w, h),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            });
        return box;
    }

    private static string Stars(int n) => new string('★', n) + new string('☆', Math.Max(0, 5 - n));

    private static HBoxContainer Brand(VBoxContainer into, string id, string name, string sector, int prestige)
    {
        var row = Ui.HBox(16, into);
        row.AddChild(Logo(id, 130, 56));
        var info = Ui.Expand(Ui.VBox(4, row));
        info.Alignment = BoxContainer.AlignmentMode.Center;
        info.AddChild(Ui.Label(name, 25, Ui.Text, Ui.Black));
        info.AddChild(Ui.Label($"{sector} · {Stars(prestige)}", 17, Ui.TextSecondary, Ui.Bold));
        return row;
    }

    private static void Figures(VBoxContainer into, params (string Label, string Value, Color Tone)[] figures)
    {
        var tiles = Ui.HBox(10, into);
        foreach (var (label, value, tone) in figures) tiles.AddChild(RuleTile(label, value, tone));
    }

    private void FillContract(VBoxContainer v, SponsorContractResponse c, SponsorsResponse sp)
    {
        Brand(v, c.SponsorId, c.Name, c.Sector, c.Prestige);
        Figures(v, ("Por carrera", Ui.Money(c.PerRace), Ui.Text), ("Bonus", "+" + Ui.Money(c.Bonus), Ui.Success), ("Cobrado", Ui.Money(c.Paid), Ui.TextSecondary));
        v.AddChild(Ui.Paragraph($"Bonus: {ObjectiveText(c.Objective).ToLowerInvariant()}.{(c.Chosen > 0 ? $" Lo has elegido {c.Chosen} {(c.Chosen == 1 ? "vez" : "veces")} y cumplido {c.BonusesWon}." : "")}", 18, Ui.TextSecondary));
        v.AddChild(Ui.Label(c.RacesLeft == 1 ? "Le queda una carrera: después el hueco queda libre" : $"Le quedan {c.RacesLeft} de {c.Races} carreras", 18, c.RacesLeft == 1 ? Ui.Warning : Ui.Text, Ui.Bold));
        v.AddChild(Ui.Meter((c.Races - c.RacesLeft) / (double)Math.Max(1, c.Races), Ui.Secondary, 0, 12));
        bool on = c.Id == sp.TargetId;
        var b = Ui.Button(on ? "★  ES EL OBJETIVO DEL PRÓXIMO GP" : "CORRER POR ESTE OBJETIVO", () => _ = ChooseTarget(c.Id, null), on ? Ui.Variant.Secondary : Ui.Variant.Primary, 0, 64);
        b.Disabled = on && sp.TargetChosen || LiveNow;
        v.AddChild(b);
        v.AddChild(Ui.Paragraph("En cada Gran Premio solo paga el bonus un patrocinador.", 17, Ui.TextMuted));
    }

    private Control OfferCard(LeagueTeamResponse mine, SponsorSlot slot, SponsorOfferResponse offer)
    {
        bool open = _sponsorSlot == offer.Id;
        var card = Ui.Card(Ui.Panel, open ? Ui.Primary : Ui.Border, 18, 14);
        var v = Ui.VBox(12, card);
        var row = Brand(v, offer.SponsorId, offer.Name, offer.Sector, offer.Prestige);
        if (!open) row.AddChild(Ui.Button("NEGOCIAR", () => Rebuild(() => _sponsorSlot = offer.Id), Ui.Variant.Ghost, 180, 60));
        Figures(v, ("Al firmar", Ui.Money(offer.Upfront), Ui.Text), ("Por carrera", Ui.Money(offer.PerRace), Ui.Text), ("Bonus", "+" + Ui.Money(offer.Bonus), Ui.Success));
        v.AddChild(Ui.Label($"{offer.Races} carreras · bonus: {ObjectiveText(offer.Objective).ToLowerInvariant()}", 17, Ui.TextSecondary));
        if (!open) return card;
        v.AddChild(Ui.Caption("Elige el acuerdo", 16));
        var deals = Ui.HBox(10, v);
        var terms = new SponsorTerms(slot, offer.Upfront, offer.PerRace, offer.Bonus, Enum.TryParse<SponsorObjective>(offer.Objective, out var ob) ? ob : default, offer.Races);
        foreach (var deal in new[] { SponsorDeal.Upfront, SponsorDeal.Balanced, SponsorDeal.PerRace })
        {
            var t = Sponsors.Negotiate(terms, deal);
            string label = deal switch { SponsorDeal.Upfront => "DINERO YA", SponsorDeal.PerRace => "POR CARRERA", _ => "EQUILIBRADO" };
            var b = Ui.Button($"{label}\n{Ui.Money(t.Upfront)}\n+ {Ui.Money(t.PerRace)}/c", () => _ = Sign(mine, offer, deal), deal == SponsorDeal.Balanced ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 112);
            b.AddThemeFontSizeOverride("font_size", 18);
            b.AddThemeConstantOverride("line_spacing", 6);
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            deals.AddChild(b);
        }
        return card;
    }

    private async System.Threading.Tasks.Task Sign(LeagueTeamResponse mine, SponsorOfferResponse offer, SponsorDeal deal)
    {
        var r = await Menu.Call(Menu.Api.SignSponsor(_leagueId, mine.Id, new SignSponsorRequest { OfferId = offer.Id, Deal = deal.ToString() }));
        if (r == null) return;
        Menu.Toast($"{offer.Name} patrocina tu coche: {SlotShort(Enum.Parse<SponsorSlot>(offer.Slot)).ToLowerInvariant()}", MainMenu.ToastKind.Success);
        _sponsorSlot = null;
        await Refresh();
    }
}
