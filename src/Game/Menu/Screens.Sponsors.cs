using System;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Sede → Patrocinadores (as in Motorsport Manager): the four places on the car, each with its sponsor
/// (fee per race, objective and bonus, races left) or, when free, this round's offers. An offer is signed
/// in one of three ways: balanced, more money now, or more money per race.
/// </summary>
public partial class LeagueScreen
{
    private SponsorsResponse? _sponsors;
    private string? _sponsorSlot;

    private FuelSuppliersResponse? _fuel;

    private async System.Threading.Tasks.Task LoadSponsors()
    {
        if (MyTeam is not { } mine) return;
        var s = Menu.Api.GetSponsors(_leagueId, mine.Id);
        var f = Menu.Api.GetFuelSuppliers(_leagueId, mine.Id);
        _sponsors = await Menu.Call(s, false);
        _fuel = (await f).Value;
    }

    /// <summary>
    /// The fuel supplier: the four companies (what each gives, its free places) and the standard fuel.
    /// Free to change until the first race of the season; after that the break fee applies.
    /// </summary>
    private void BuildFuelSupplier(LeagueTeamResponse mine)
    {
        if (_fuel is not { } fuel) return;
        var card = Ui.Card(Ui.Panel, Ui.Border, 20, 14);
        _body.AddChild(card);
        var v = Ui.VBox(10, card);
        var h = Ui.HBox(12, v);
        h.AddChild(Ui.Expand(Ui.Label("PROVEEDOR DE COMBUSTIBLE", 20, Ui.Text, Ui.Black)));
        h.AddChild(Ui.Label(fuel.ChangeFee > 0 ? $"Cambiar cuesta {Ui.Money(fuel.ChangeFee)}" : "Cambio gratis hasta el primer GP", 15, fuel.ChangeFee > 0 ? Ui.Warning : Ui.Success, Ui.Bold));
        v.AddChild(Ui.Paragraph("Potencia en recta, menos consumo (salidas más ligeras, menos ahorro), menos averías de motor o dinero en cada GP. Cada marca suministra a 3 equipos como mucho.", 15, Ui.TextMuted));
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        v.AddChild(grid);
        foreach (var s in fuel.Suppliers)
        {
            bool full = s.MaxTeams > 0 && s.Teams >= s.MaxTeams && !s.Mine;
            var c = Ui.Card(s.Mine ? Ui.Surface : Ui.Panel, s.Mine ? Ui.Secondary : Ui.Border, 14, 10);
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            c.CustomMinimumSize = new Vector2(300, 0);
            grid.AddChild(c);
            var cv = Ui.VBox(4, c);
            var ch = Ui.HBox(8, cv);
            ch.AddChild(Ui.Expand(Ui.Label(s.Name, 18, Ui.Text, Ui.Black)));
            if (s.MaxTeams > 0) ch.AddChild(Ui.Label($"{s.Teams}/{s.MaxTeams}", 15, full ? Ui.Danger : Ui.TextMuted, Ui.Bold));
            cv.AddChild(Ui.Paragraph(s.Tagline, 14, Ui.TextSecondary));
            foreach (var e in s.Effects) cv.AddChild(Ui.Label("• " + e, 14, e.StartsWith("+") && e.Contains("consumo") || e.StartsWith("Cuesta") ? Ui.Warning : Ui.Success, Ui.Bold));
            if (s.Mine) cv.AddChild(Ui.Label("TU PROVEEDOR", 14, Ui.Secondary, Ui.Black));
            else
            {
                var id = s.Id;
                var b = Ui.Button(full ? "SIN PLAZAS" : "FIRMAR", async () =>
                {
                    var r = await Menu.Call(Menu.Api.SetFuelSupplier(_leagueId, mine.Id, new FuelSupplierRequest { SupplierId = id }));
                    if (r != null)
                    {
                        _fuel = r;
                        Build();
                        if (r.Suppliers.FirstOrDefault(x => x.Id == id) is { } signed) ShowSupplierReveal(signed, _league?.SeasonNumber ?? 1);
                    }
                }, Ui.Variant.Ghost, 0, 44);
                b.Disabled = full;
                cv.AddChild(b);
            }
        }
    }

    private void BuildSponsorsPage()
    {
        var mine = MyTeam;
        if (mine == null || _sponsors == null) { _body.AddChild(Ui.Paragraph("No hay patrocinadores disponibles todavía.")); return; }
        var sp = _sponsors;

        var head = Ui.HBox(18);
        head.AddChild(Ui.Title("Patrocinadores", 32));
        head.AddChild(Ui.Spacer());
        head.AddChild(Ui.Label(sp.Standing > 0 ? $"{sp.Standing}º en constructores" : "Sin carreras todavía", 20, Ui.TextSecondary, Ui.Bold));
        head.AddChild(Ui.Label($"Marcas hasta {new string('★', sp.MaxPrestige)}", 20, Ui.Warning, Ui.Bold));
        _body.AddChild(head);
        _body.AddChild(Ui.Paragraph("Cada hueco del coche lleva un patrocinador. Al firmar cobras la prima; en cada carrera, su cuota y, si cumples el objetivo, el bonus. Cuanto mejor vas en el campeonato (y mejores son tus oficinas), mejores marcas llaman a tu puerta. Las ofertas se renuevan tras cada carrera.", 19, Ui.TextMuted));

        long perRace = sp.Contracts.Sum(c => c.PerRace), bonus = sp.Contracts.Sum(c => c.Bonus);
        var sum = Ui.HBox(18);
        sum.AddChild(Stat("Por carrera", Ui.Money(perRace), Ui.Text));
        sum.AddChild(Stat("Bonus en juego", Ui.Money(bonus), Ui.Success));
        sum.AddChild(Stat("Huecos libres", $"{Sponsors.Slots.Length - sp.Contracts.Count}", sp.Contracts.Count < Sponsors.Slots.Length ? Ui.Warning : Ui.Text));
        _body.AddChild(sum);
        BuildFuelSupplier(mine);

        foreach (var slot in Sponsors.Slots)
        {
            string name = slot.ToString();
            var contract = sp.Contracts.FirstOrDefault(c => c.Slot == name);
            if (contract != null) _body.AddChild(ContractCard(slot, contract));
            else _body.AddChild(FreeSlotCard(mine, slot, sp.Offers.Where(o => o.Slot == name).ToList()));
        }
    }

    private static Control Stat(string caption, string value, Color tone)
    {
        var card = Ui.Card(Ui.Surface);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(4, card);
        v.AddChild(Ui.Caption(caption, 16));
        v.AddChild(Ui.Label(value, 32, tone, Ui.Black));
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

    private static Control SlotHeader(SponsorSlot slot, string state, Color tone)
    {
        var h = Ui.HBox(12);
        h.AddChild(Ui.Label(Sponsors.SlotName(slot).ToUpperInvariant(), 22, Ui.Text, Ui.Wide));
        h.AddChild(Ui.Label($"valor ~{Ui.Money(Sponsors.SlotValue(slot))}/carrera", 18, Ui.TextMuted, Ui.Bold));
        h.AddChild(Ui.Spacer());
        h.AddChild(Ui.Label(state, 18, tone, Ui.Bold));
        return h;
    }

    private Control ContractCard(SponsorSlot slot, SponsorContractResponse c)
    {
        var card = Ui.Card();
        var v = Ui.VBox(12, card);
        v.AddChild(SlotHeader(slot, c.RacesLeft == 1 ? "ÚLTIMA CARRERA" : $"{c.RacesLeft} CARRERAS", c.RacesLeft == 1 ? Ui.Warning : Ui.Success));
        var row = Ui.HBox(18, v);
        row.AddChild(Logo(c.SponsorId));
        var info = Ui.VBox(4, row);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        info.AddChild(Ui.Label(c.Name, 26, Ui.Text, Ui.Black));
        info.AddChild(Ui.Label($"{c.Sector} · {Stars(c.Prestige)}", 18, Ui.TextSecondary, Ui.Bold));
        var o = Enum.TryParse<SponsorObjective>(c.Objective, out var obj) ? Sponsors.ObjectiveName(obj) : c.Objective;
        var money = Ui.VBox(4, row);
        money.AddChild(Ui.Label($"{Ui.Money(c.PerRace)} / carrera", 22, Ui.Text, Ui.Bold, HorizontalAlignment.Right));
        money.AddChild(Ui.Label($"+{Ui.Money(c.Bonus)} si: {o}", 18, Ui.Success, Ui.Bold, HorizontalAlignment.Right));
        money.AddChild(Ui.Label($"Cobrado {Ui.Money(c.Paid)} · bonus {c.BonusesWon}/{c.Races - c.RacesLeft}", 16, Ui.TextMuted, null, HorizontalAlignment.Right));
        return card;
    }

    private Control FreeSlotCard(LeagueTeamResponse mine, SponsorSlot slot, System.Collections.Generic.List<SponsorOfferResponse> offers)
    {
        string name = slot.ToString();
        var card = Ui.Card(null, Ui.Warning);
        var v = Ui.VBox(12, card);
        v.AddChild(SlotHeader(slot, offers.Count > 0 ? $"LIBRE · {offers.Count} OFERTAS" : "LIBRE", Ui.Warning));
        if (offers.Count == 0) { v.AddChild(Ui.Paragraph("Nadie llama esta semana. Vuelve tras la próxima carrera.", 18, Ui.TextMuted)); return card; }
        foreach (var offer in offers.OrderByDescending(x => x.Prestige))
        {
            bool open = _sponsorSlot == offer.Id;
            var o = Ui.Card(open ? Ui.SurfaceLight : Ui.Surface, null, 16, 12);
            var ov = Ui.VBox(10, o);
            var row = Ui.HBox(16, ov);
            row.AddChild(Logo(offer.SponsorId, 120, 52));
            var info = Ui.VBox(2, row);
            info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            info.AddChild(Ui.Label(offer.Name, 22, Ui.Text, Ui.Black));
            info.AddChild(Ui.Label($"{offer.Sector} · {Stars(offer.Prestige)} · {offer.Races} carreras", 17, Ui.TextSecondary, Ui.Bold));
            var obj = Enum.TryParse<SponsorObjective>(offer.Objective, out var ob) ? Sponsors.ObjectiveName(ob) : offer.Objective;
            var money = Ui.VBox(2, row);
            money.AddChild(Ui.Label($"{Ui.Money(offer.PerRace)} / carrera", 20, Ui.Text, Ui.Bold, HorizontalAlignment.Right));
            money.AddChild(Ui.Label($"+{Ui.Money(offer.Bonus)} si: {obj}", 17, Ui.Success, Ui.Bold, HorizontalAlignment.Right));
            money.AddChild(Ui.Label($"Prima {Ui.Money(offer.Upfront)}", 17, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
            if (!open)
            {
                var see = Ui.Button("NEGOCIAR", () => { _sponsorSlot = offer.Id; Build(); }, Ui.Variant.Secondary, 200, 60);
                row.AddChild(see);
            }
            else
            {
                ov.AddChild(Ui.Caption("Elige el acuerdo", 16));
                var deals = Ui.HBox(12, ov);
                var terms = new SponsorTerms(slot, offer.Upfront, offer.PerRace, offer.Bonus, ob, offer.Races);
                foreach (var deal in new[] { SponsorDeal.Upfront, SponsorDeal.Balanced, SponsorDeal.PerRace })
                {
                    var t = Sponsors.Negotiate(terms, deal);
                    string label = deal switch
                    {
                        SponsorDeal.Upfront => $"DINERO YA\n{Ui.Money(t.Upfront)} + {Ui.Money(t.PerRace)}/c",
                        SponsorDeal.PerRace => $"POR CARRERA\n{Ui.Money(t.Upfront)} + {Ui.Money(t.PerRace)}/c",
                        _ => $"EQUILIBRADO\n{Ui.Money(t.Upfront)} + {Ui.Money(t.PerRace)}/c",
                    };
                    var b = Ui.Button(label, () => _ = Sign(mine, offer, deal), deal == SponsorDeal.Balanced ? Ui.Variant.Primary : Ui.Variant.Secondary, 0, 96);
                    b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    deals.AddChild(b);
                }
            }
            v.AddChild(o);
        }
        return card;
    }

    private async System.Threading.Tasks.Task Sign(LeagueTeamResponse mine, SponsorOfferResponse offer, SponsorDeal deal)
    {
        var r = await Menu.Call(Menu.Api.SignSponsor(_leagueId, mine.Id, new SignSponsorRequest { OfferId = offer.Id, Deal = deal.ToString() }));
        if (r == null) return;
        Menu.Toast($"{offer.Name} patrocina tu {Sponsors.SlotName(Enum.Parse<SponsorSlot>(offer.Slot)).ToLowerInvariant()}", MainMenu.ToastKind.Success);
        _sponsorSlot = null;
        await Refresh();
    }
}
