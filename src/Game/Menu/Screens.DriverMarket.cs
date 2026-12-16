using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Equipo › Fichajes: the driver market once the starting auction is over. Offers received and sent on top,
/// then the free agents (signed at once) and the drivers of the other teams (an offer: a computer-run team
/// says yes at its price, another player decides). Signing with both seats taken asks who leaves.
/// </summary>
public partial class LeagueScreen
{
    private DriverMarketResponse? _market;
    private int _marketTab; // 0 libres, 1 otros equipos

    private async System.Threading.Tasks.Task LoadMarket()
    {
        if (MyTeam is { } mine) _market = await Menu.Call(Menu.Api.GetDriverMarket(_leagueId, mine.Id), false);
    }

    private LeagueDriverResponse? LeagueDriverOf(string id) => _drivers.FirstOrDefault(d => d.DriverId == id);

    private static int AgeOf(LeagueDriverResponse d) =>
        int.TryParse(d.Identity.DateOfBirth.Length >= 4 ? d.Identity.DateOfBirth[..4] : "", out int y) ? DateTime.UtcNow.Year - y : 0;

    private void BuildDriverMarket()
    {
        var mine = MyTeam;
        if (mine == null || _market == null) { _body.AddChild(Ui.Paragraph("El mercado de pilotos no está disponible.")); return; }
        if (!_market.Open) { _body.AddChild(Ui.Paragraph("El mercado de pilotos abre cuando acaba la subasta.", 20, Ui.TextSecondary)); return; }

        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Title("Fichajes", 32));
        head.AddChild(Ui.Spacer());
        head.AddChild(Ui.Label($"Caja {Ui.Money(mine.Finances.Balance)}", 22, Ui.Success, Ui.Bold));
        _body.AddChild(Ui.Paragraph("Ficha agentes libres al momento o haz ofertas por pilotos de otros equipos. Si tienes los dos asientos ocupados, elige quién sale: pasa a agente libre y su rescisión cuesta la mitad de su sueldo. Las ofertas caducan en la próxima carrera, y un asiento vacío lo ocupa el mejor agente libre el día de la carrera.", 18, Ui.TextMuted));

        // Offers for my drivers, waiting for an answer.
        var incoming = _market.Incoming.Where(o => o.Status == TransferStatus.Pending).ToList();
        if (incoming.Count > 0)
        {
            _body.AddChild(Ui.Caption("Ofertas recibidas", 16));
            foreach (var o in incoming) _body.AddChild(IncomingCard(mine, o));
        }
        if (_market.Outgoing.Count > 0)
        {
            _body.AddChild(Ui.Caption("Tus ofertas", 16));
            foreach (var o in _market.Outgoing.OrderBy(o => o.Status == TransferStatus.Pending ? 0 : 1)) _body.AddChild(OutgoingCard(mine, o));
        }

        var tabs = Ui.HBox(10, _body);
        foreach (var (i, label) in new[] { (0, $"AGENTES LIBRES · {_market.FreeAgents.Count}"), (1, $"OTROS EQUIPOS · {_market.Listed.Count}") })
        {
            var chip = Ui.Chip(label, _marketTab == i, () => { _marketTab = i; Build(); });
            chip.CustomMinimumSize = new Vector2(0, 60);
            tabs.AddChild(Ui.Expand(chip));
        }
        if (_marketTab == 0)
        {
            if (_market.FreeAgents.Count == 0) _body.AddChild(Ui.Paragraph("No queda ningún piloto libre.", 18, Ui.TextMuted));
            foreach (var fa in _market.FreeAgents)
                if (LeagueDriverOf(fa.DriverId) is { } d)
                    _body.AddChild(MarketRow(d, null, $"Fichaje {Ui.Money(fa.SigningFee)}", $"sueldo {Ui.Money(fa.Salary)}/temp.", null,
                        "FICHAR", () => ChooseRelease(mine, d, $"Fichar a {d.Identity.LastName} por {Ui.Money(fa.SigningFee)}", fa.SigningFee,
                            release => _ = SignFree(mine, d, release))));
        }
        else
        {
            foreach (var l in _market.Listed)
            {
                if (LeagueDriverOf(l.DriverId) is not { } d) continue;
                var team = TeamOfLeagueTeam(l.LeagueTeamId);
                bool pending = _market.Outgoing.Any(o => o.DriverId == d.DriverId && o.Status == TransferStatus.Pending);
                string price = l.AskingFee is { } ask ? $"Piden {Ui.Money(ask)}" : "Equipo de un jugador";
                _body.AddChild(MarketRow(d, team, price, $"valor {Ui.Money(d.MarketValue)} · sueldo {Ui.Money(l.Salary)}", l.Locked ?? (pending ? "Oferta enviada: esperando respuesta" : null),
                    "OFERTA", () => OfferDialog(mine, d, l)));
            }
        }
    }

    private Control MarketRow(LeagueDriverResponse d, TeamResponse? team, string price, string sub, string? blocked, string action, Action go)
    {
        var card = Ui.Card(Ui.Panel, team != null ? new Color(team.Branding.PrimaryColor) : Ui.Border, 18, 12);
        var h = Ui.HBox(16, card);
        var ov = Ui.VBox(0);
        ov.CustomMinimumSize = new Vector2(76, 0);
        ov.AddChild(Ui.Label(d.Overall.ToString(), 36, Ui.Text, Ui.Black, HorizontalAlignment.Center));
        ov.AddChild(Ui.Label($"pot. {d.Potential}", 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        h.AddChild(ov);
        var info = Ui.Expand(Ui.VBox(2));
        h.AddChild(info);
        var name = Ui.HBox(10, info);
        name.AddChild(Ui.Label($"{d.Identity.FirstName} {d.Identity.LastName}", 24, Ui.Text, Ui.Black));
        if (team != null) name.AddChild(Ui.TeamTag(team.Branding.Abbreviation, team.Branding.PrimaryColor, null, 16));
        info.AddChild(Ui.Label($"{d.Identity.Country.Code} · {AgeOf(d)} años · ritmo {d.Stats.GetValueOrDefault("pace")} · regularidad {d.Stats.GetValueOrDefault("consistency")}", 17, Ui.TextSecondary));
        info.AddChild(Ui.Label(blocked ?? sub, 16, blocked != null ? Ui.Warning : Ui.TextMuted, Ui.Bold));
        var money = Ui.VBox(2);
        money.AddChild(Ui.Label(price, 20, Ui.Text, Ui.Bold, HorizontalAlignment.Right));
        h.AddChild(money);
        var b = Ui.Button(action, go, Ui.Variant.Primary, 190, 70);
        b.Disabled = blocked != null;
        h.AddChild(b);
        return card;
    }

    /// <summary>With both seats taken, asks which driver leaves; then runs <paramref name="then"/> with him (or null).</summary>
    private void ChooseRelease(LeagueTeamResponse mine, LeagueDriverResponse incoming, string title, long cost, Action<string?> then)
    {
        if (mine.DriverIds.Count < 2) { then(null); return; }
        var v = Ui.VBox(14);
        v.AddChild(Ui.Paragraph($"Tienes los dos asientos ocupados. ¿Quién deja el equipo para que entre {incoming.Identity.LastName}?", 20, Ui.TextSecondary));
        foreach (var id in mine.DriverIds)
        {
            if (LeagueDriverOf(id) is not { } d) continue;
            long rescission = LocalGameApi.ReleaseCost(d);
            var b = Ui.Button($"{d.Identity.FirstName} {d.Identity.LastName}  ·  {d.Overall}\nrescisión {Ui.Money(rescission)} · total {Ui.Money(cost + rescission)}", () => { Menu.CloseDialog(); then(id); }, Ui.Variant.Secondary, 0, 96);
            b.Disabled = mine.Finances.Balance < cost + rescission;
            v.AddChild(b);
        }
        Menu.OpenDialog(v, 900, title);
    }

    private async System.Threading.Tasks.Task SignFree(LeagueTeamResponse mine, LeagueDriverResponse d, string? release)
    {
        var r = await Menu.Call(Menu.Api.SignFreeAgent(_leagueId, mine.Id, new SignFreeAgentRequest { DriverId = d.DriverId, ReleaseDriverId = release }));
        if (r == null) return;
        Menu.Toast($"{d.Identity.FirstName} {d.Identity.LastName} ficha por tu equipo", MainMenu.ToastKind.Success);
        await Refresh();
    }

    private long _offerFee;

    private void OfferDialog(LeagueTeamResponse mine, LeagueDriverResponse d, ListedDriverResponse l)
    {
        if (_offerFee <= 0) _offerFee = l.AskingFee ?? d.MarketValue;
        var v = Ui.VBox(14);
        var team = TeamOfLeagueTeam(l.LeagueTeamId);
        v.AddChild(Ui.Paragraph(l.AskingFee is { } ask
            ? $"{team?.Name} lo lleva la IA: acepta si llegas a {Ui.Money(ask)}. Por debajo, dice que no."
            : $"{team?.Name} es de otro jugador: le llega tu oferta y decide antes de la próxima carrera.", 19, Ui.TextSecondary));
        var stepper = Ui.HBox(10, v);
        stepper.AddChild(Ui.Button("−", () => { _offerFee = Math.Max(500_000, _offerFee - 500_000); OfferDialog(mine, d, l); }, Ui.Variant.Secondary, 84, 70));
        var amount = Ui.Expand(Ui.VBox(0));
        stepper.AddChild(amount);
        amount.AddChild(Ui.Label(Ui.Money(_offerFee), 38, _offerFee > mine.Finances.Balance ? Ui.Danger : Ui.Text, Ui.Black, HorizontalAlignment.Center));
        amount.AddChild(Ui.Label($"valor de mercado {Ui.Money(d.MarketValue)}", 15, Ui.TextMuted, null, HorizontalAlignment.Center));
        stepper.AddChild(Ui.Button("+", () => { _offerFee += 500_000; OfferDialog(mine, d, l); }, Ui.Variant.Secondary, 84, 70));
        var quick = Ui.HBox(10, v);
        foreach (var step in new[] { 1_000_000L, 5_000_000L })
        {
            long s2 = step;
            var chip = Ui.Chip("+" + Ui.Money(step), false, () => { _offerFee += s2; OfferDialog(mine, d, l); });
            chip.CustomMinimumSize = new Vector2(0, 58);
            quick.AddChild(Ui.Expand(chip));
        }
        var send = Ui.Button($"OFRECER {Ui.Money(_offerFee)}", () =>
        {
            long fee = _offerFee;
            Menu.CloseDialog();
            ChooseRelease(mine, d, $"Oferta por {d.Identity.LastName}: {Ui.Money(fee)}", fee, release => _ = SendOffer(mine, d, fee, release));
        }, Ui.Variant.Primary, 0, 80);
        send.Disabled = _offerFee > mine.Finances.Balance;
        v.AddChild(send);
        Menu.OpenDialog(v, 900, $"Oferta por {d.Identity.FirstName} {d.Identity.LastName}");
    }

    private async System.Threading.Tasks.Task SendOffer(LeagueTeamResponse mine, LeagueDriverResponse d, long fee, string? release)
    {
        var r = await Menu.Call(Menu.Api.OfferForDriver(_leagueId, mine.Id, new TransferOfferRequest { DriverId = d.DriverId, Fee = fee, ReleaseDriverId = release }));
        _offerFee = 0;
        if (r == null) return;
        var o = r.Outgoing.LastOrDefault(x => x.DriverId == d.DriverId);
        if (o?.Status == TransferStatus.Accepted) Menu.Toast($"¡Hecho! {d.Identity.LastName} es tu piloto", MainMenu.ToastKind.Success);
        else if (o?.Status == TransferStatus.Rejected) Menu.Toast(o.Message ?? "Oferta rechazada", MainMenu.ToastKind.Error);
        else Menu.Toast("Oferta enviada: el otro manager decide", MainMenu.ToastKind.Success);
        await Refresh();
    }

    private Control IncomingCard(LeagueTeamResponse mine, DriverTransferResponse o)
    {
        var d = LeagueDriverOf(o.DriverId);
        var buyer = TeamOfLeagueTeam(o.ToLeagueTeamId);
        var card = Ui.Card(new Color(Ui.Warning, 0.1f), Ui.Warning, 18, 12);
        var h = Ui.HBox(14, card);
        var info = Ui.Expand(Ui.VBox(2));
        h.AddChild(info);
        info.AddChild(Ui.Label($"{buyer?.Name} ofrece {Ui.Money(o.Fee)} por {d?.Identity.FirstName} {d?.Identity.LastName}", 22, Ui.Text, Ui.Bold));
        info.AddChild(Ui.Label($"valor {Ui.Money(d?.MarketValue ?? 0)} · si aceptas, su asiento queda libre hasta que fiches a otro (o el día de la carrera entra el mejor agente libre)", 16, Ui.TextMuted));
        h.AddChild(Ui.Button("RECHAZAR", () => _ = Answer(mine, o, false), Ui.Variant.Ghost, 170, 70));
        h.AddChild(Ui.Button("ACEPTAR", () => _ = Answer(mine, o, true), Ui.Variant.Primary, 170, 70));
        return card;
    }

    private async System.Threading.Tasks.Task Answer(LeagueTeamResponse mine, DriverTransferResponse o, bool accept)
    {
        var r = await Menu.Call(Menu.Api.RespondTransfer(_leagueId, mine.Id, o.Id, new RespondTransferRequest { Accept = accept }));
        if (r == null) { await Refresh(); return; }
        Menu.Toast(accept ? $"Vendido por {Ui.Money(o.Fee)}" : "Oferta rechazada", accept ? MainMenu.ToastKind.Success : MainMenu.ToastKind.Info);
        await Refresh();
    }

    private Control OutgoingCard(LeagueTeamResponse mine, DriverTransferResponse o)
    {
        var d = LeagueDriverOf(o.DriverId);
        var seller = TeamOfLeagueTeam(o.FromLeagueTeamId);
        var (label, tone) = o.Status switch
        {
            TransferStatus.Pending => ("ESPERANDO RESPUESTA", Ui.Warning),
            TransferStatus.Accepted => ("ACEPTADA", Ui.Success),
            TransferStatus.Rejected => ("RECHAZADA", Ui.Danger),
            TransferStatus.Withdrawn => ("RETIRADA", Ui.TextMuted),
            _ => ("CADUCADA", Ui.TextMuted),
        };
        var card = Ui.Card(Ui.Panel, Ui.Border, 18, 10);
        var h = Ui.HBox(14, card);
        var info = Ui.Expand(Ui.VBox(2));
        h.AddChild(info);
        info.AddChild(Ui.Label($"{d?.Identity.FirstName} {d?.Identity.LastName} ({seller?.Name}) · {Ui.Money(o.Fee)}", 20, Ui.Text, Ui.Bold));
        info.AddChild(Ui.Label(o.Message is { } m ? $"{label} · {m}" : label, 16, tone, Ui.Bold));
        if (o.Status == TransferStatus.Pending)
            h.AddChild(Ui.Button("RETIRAR", async () =>
            {
                if (await Menu.Call(Menu.Api.WithdrawTransfer(_leagueId, mine.Id, o.Id)) != null) await Refresh();
            }, Ui.Variant.Ghost, 170, 64));
        return card;
    }
}
