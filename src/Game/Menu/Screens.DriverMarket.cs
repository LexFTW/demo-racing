using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Mercado › Pilotos (contracts). During the season: your drivers' contracts and the free agents (signed at once, to the
/// end of the season); drivers under contract elsewhere wait for the window. After the last Grand Prix, the
/// contract window: renew yours, make offers to anyone (a release clause for those still under contract),
/// and every midnight each driver takes the best offer he has, if it reaches what he wants.
/// </summary>
public partial class LeagueScreen
{
    private ContractsResponse? _contracts;
    private int _contractTab; // 0 acaban contrato, 1 con contrato, 2 libres

    private async System.Threading.Tasks.Task LoadMarket()
    {
        if (MyTeam is { } mine) _contracts = await Menu.Call(Menu.Api.GetContracts(_leagueId, mine.Id), false);
    }

    private LeagueDriverResponse? LeagueDriverOf(string id) => _drivers.FirstOrDefault(d => d.DriverId == id);

    private static int AgeOf(LeagueDriverResponse d) => LocalGameApi.AgeOf(d);

    private static string FullName(LeagueDriverResponse d) => $"{d.Identity.FirstName} {d.Identity.LastName}";
    private static string ShortName(LeagueDriverResponse d) => d.Identity.FirstName.Length > 0 ? $"{d.Identity.FirstName[0]}. {d.Identity.LastName}" : d.Identity.LastName;

    private static string AskText(DriverAsk a) => $"~{Ui.Money(a.Salary)} · {a.Seasons} temp.{(a.WantsLead ? " · nº 1" : "")}";

    private static Control Pill(string text, Color color)
    {
        var c = Ui.Card(new Color(color, 0.16f), null, 10, 3);
        c.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        c.AddChild(Ui.Label(text, 15, color, Ui.Bold));
        return c;
    }

    private Control DriverPhoto(LeagueDriverResponse d, string? teamId, float size)
    {
        var color = Team(teamId) is { } t ? new Color(t.Branding.PrimaryColor) : Ui.SurfaceLight;
        var frame = Ui.Card(new Color(color, 0.25f), color, 0, 0);
        frame.CustomMinimumSize = new Vector2(size, size);
        frame.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        frame.ClipContents = true;
        if ((DriverArt.Portrait(d.DriverId, teamId ?? "", FullName(d)) ?? DriverArt.Portrait("", teamId ?? "", "")) is { } photo)
            frame.AddChild(new TextureRect { Texture = photo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore });
        else frame.AddChild(Ui.Label(Ui.Initials(FullName(d)), (int)(size * 0.34f), Ui.Text, Ui.Black, HorizontalAlignment.Center));
        return frame;
    }

    private void BuildDriverMarket()
    {
        var mine = MyTeam;
        var c = _contracts;
        if (mine == null || c == null) { _body.AddChild(Ui.Paragraph("Los contratos no están disponibles.")); return; }

        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Title("Mercado de pilotos", 32));
        if (c.Window)
        {
            head.AddChild(Pill($"VENTANA DE CONTRATOS · CIERRA EN {Left(c.ClosesInSeconds)}", Ui.Warning));
            head.AddChild(Ui.Spacer());
            head.AddChild(Ui.Label($"Los pilotos eligen a las 00:00 · faltan {Left(c.DecidesInSeconds)}", 18, Ui.TextSecondary));
        }
        else
        {
            var banner = Ui.Card(Ui.Panel, Ui.Border, 20, 14);
            _body.AddChild(banner);
            var bh = Ui.HBox(18, banner);
            var bt = Ui.Expand(Ui.VBox(2));
            bh.AddChild(bt);
            bt.AddChild(Ui.Label("El mercado de contratos abre al acabar la temporada", 24, Ui.Text, Ui.Black));
            bt.AddChild(Ui.Paragraph($"Tras el último Gran Premio tendrás {c.ContractDays} días para renovar a los tuyos y fichar a pilotos de otros equipos. Ahora solo puedes fichar agentes libres.", 18, Ui.TextSecondary));
            if (c.RacesToWindow > 0)
            {
                var opens = Ui.Card(Ui.Surface, null, 18, 8);
                opens.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                var ov = Ui.VBox(0, opens);
                ov.AddChild(Ui.Label("ABRE EN", 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
                ov.AddChild(Ui.Label($"{c.RacesToWindow} GP", 28, Ui.Text, Ui.Black, HorizontalAlignment.Center));
                bh.AddChild(opens);
            }
        }

        var row = Ui.HBox(18, _body);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;
        var left = Ui.VBox(12);
        left.CustomMinimumSize = new Vector2(600, 0);
        row.AddChild(left);
        left.AddChild(Ui.Caption("Tus pilotos", 15));
        foreach (var cd in c.Mine)
            if (LeagueDriverOf(cd.DriverId) is { } d) left.AddChild(MyDriverCard(mine, c, cd, d));
        if (c.Window)
        {
            var offers = c.Offers.Where(o => !c.Mine.Any(m => m.DriverId == o.DriverId && o.Status == DriverOfferStatus.Pending)).Take(6).ToList();
            if (offers.Count > 0)
            {
                left.AddChild(Ui.Caption("Tus ofertas", 15));
                var oc = Ui.Card(Ui.Panel, Ui.Border, 18, 10);
                var ov = Ui.VBox(8, oc);
                foreach (var o in offers) ov.AddChild(OfferLine(mine, o));
                left.AddChild(oc);
            }
        }
        else left.AddChild(Ui.Paragraph("Despedir a un piloto cuesta media temporada de su salario. Si un asiento se queda vacío, antes del Gran Premio lo ocupa el mejor agente libre.", 17, Ui.TextMuted));

        var panel = Ui.Card(Ui.Panel, Ui.Border, 18, 14);
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(panel);
        var pv = Ui.VBox(8, panel);
        if (c.Window)
        {
            var tabs = Ui.HBox(8, pv);
            var groups = new[]
            {
                (0, "ACABAN CONTRATO", c.Market.Where(x => x.Expiring).ToList()),
                (1, "CON CONTRATO", c.Market.Where(x => !x.Expiring && !x.Free).ToList()),
                (2, "LIBRES", c.Market.Where(x => x.Free).ToList()),
            };
            foreach (var (i, label, list) in groups)
            {
                int k = i;
                tabs.AddChild(Ui.Chip($"{label} · {list.Count}", _contractTab == i, () => { _contractTab = k; Build(); }));
            }
            pv.AddChild(MarketHead(true));
            var shown = groups[Math.Clamp(_contractTab, 0, 2)].Item3;
            if (shown.Count == 0) pv.AddChild(Ui.Paragraph("No hay pilotos en este grupo.", 18, Ui.TextMuted));
            foreach (var cd in shown)
                if (LeagueDriverOf(cd.DriverId) is { } d) pv.AddChild(WindowRow(mine, c, cd, d));
        }
        else
        {
            pv.AddChild(Ui.Caption("Agentes libres · se fichan al momento, contrato hasta final de temporada", 15));
            pv.AddChild(MarketHead(false));
            if (c.Market.Count == 0) pv.AddChild(Ui.Paragraph("No queda ningún piloto libre.", 18, Ui.TextMuted));
            foreach (var cd in c.Market)
                if (LeagueDriverOf(cd.DriverId) is { } d) pv.AddChild(FreeRow(mine, cd, d));
            var locked = Ui.Card(new Color(0, 0, 0, 0.25f), new Color(1, 1, 1, 0.12f), 18, 12);
            var lh = Ui.HBox(10, locked);
            lh.AddChild(Ui.Expand(Ui.Label("Pilotos con contrato en otros equipos", 18, Ui.TextMuted)));
            lh.AddChild(Ui.Label("Se negocian en la ventana de contratos", 18, Ui.TextMuted, Ui.Bold));
            pv.AddChild(locked);
        }
    }

    private static Label Cell(string text, float width, int size, Color color, FontFile? font = null, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var l = Ui.Label(text, size, color, font, align);
        l.CustomMinimumSize = new Vector2(width, 0);
        l.ClipText = true;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        return l;
    }

    private Control MarketHead(bool window)
    {
        var h = Ui.HBox(12);
        var name = Cell("PILOTO", 0, 14, Ui.TextMuted, Ui.Bold);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(new Control { CustomMinimumSize = new Vector2(74, 0) });
        h.AddChild(name);
        h.AddChild(Cell("MEDIA", 70, 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        h.AddChild(Cell("EDAD", 60, 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        if (window)
        {
            h.AddChild(Cell("CONTRATO", 210, 14, Ui.TextMuted, Ui.Bold));
            h.AddChild(Cell("PIDE", 130, 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
            h.AddChild(Cell("OFERTAS", 100, 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        }
        else
        {
            h.AddChild(Cell("FICHAJE", 130, 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
            h.AddChild(Cell("SALARIO", 190, 14, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        }
        h.AddChild(new Control { CustomMinimumSize = new Vector2(160, 0) });
        return h;
    }

    private Control RowShell(string? teamId, out HBoxContainer h)
    {
        var card = Ui.Card(Ui.Surface, null, 14, 6);
        h = Ui.HBox(12, card);
        var bar = new ColorRect { Color = Team(teamId) is { } t ? new Color(t.Branding.PrimaryColor) : Ui.TextMuted, CustomMinimumSize = new Vector2(8, 40), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        h.AddChild(bar);
        return card;
    }

    private void NameCell(HBoxContainer h, LeagueDriverResponse d, string? teamName, string? teamId = null)
    {
        h.AddChild(DriverPhoto(d, teamId, 54));
        var name = Ui.VBox(0);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var n = Cell(teamName != null ? ShortName(d) : FullName(d), 0, 22, Ui.Text, Ui.Bold);
        n.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.AddChild(n);
        string? under = d.Retiring ? "Se retira al acabar la temporada" : teamName ?? (AgeOf(d) <= 23 ? $"Promesa · {LocalGameApi.PotentialText(d)}" : null);
        if (under != null) name.AddChild(Cell(under, 0, 15, d.Retiring ? Ui.Warning : Ui.TextSecondary));
        h.AddChild(name);
        h.AddChild(Cell(LocalGameApi.RaceOverall(d).ToString(), 70, 26, Ui.Tone((LocalGameApi.RaceOverall(d) - 60) * 3), Ui.Black, HorizontalAlignment.Center));
        h.AddChild(Cell(AgeOf(d).ToString(), 60, 20, Ui.TextSecondary, null, HorizontalAlignment.Center));
    }

    private Control WindowRow(LeagueTeamResponse mine, ContractsResponse c, ContractDriverResponse cd, LeagueDriverResponse d)
    {
        var team = TeamOfLeagueTeam(cd.LeagueTeamId);
        var card = RowShell(team?.Id, out var h);
        NameCell(h, d, team?.Name, team?.Id);
        var (contract, tone) = cd.Free ? ("Libre", Ui.Success)
            : cd.Leaving ? ("Rescindió: libre", Ui.Warning)
            : cd.Expiring ? ($"Acaba en T{c.Season}", Ui.Warning)
            : ($"Hasta T{cd.ContractUntil} · cláusula {Ui.Money(cd.Clause)}", Ui.TextSecondary);
        h.AddChild(Cell(contract, 210, 17, tone, Ui.Bold));
        h.AddChild(Cell($"~{Ui.Money(cd.Ask.Salary)}", 130, 19, Ui.Text, Ui.Bold, HorizontalAlignment.Right));
        h.AddChild(Cell(cd.Offers.ToString(), 100, 19, Ui.TextSecondary, null, HorizontalAlignment.Center));
        h.AddChild(Ui.Button(cd.MyOfferId != null ? "MEJORAR" : "OFERTA", () => OpenOffer(mine, cd, d), cd.MyOfferId != null ? Ui.Variant.Secondary : Ui.Variant.Ghost, 160, 54));
        return card;
    }

    private Control FreeRow(LeagueTeamResponse mine, ContractDriverResponse cd, LeagueDriverResponse d)
    {
        var card = RowShell(null, out var h);
        NameCell(h, d, null);
        h.AddChild(Cell(Ui.Money(cd.SigningFee), 130, 19, Ui.Text, Ui.Bold, HorizontalAlignment.Right));
        h.AddChild(Cell($"{Ui.Money(LocalGameApi.DriverSalary(d))}/temp.", 190, 18, Ui.TextSecondary, null, HorizontalAlignment.Right));
        h.AddChild(Ui.Button("FICHAR", () => ChooseRelease(mine, d, $"Fichar a {d.Identity.LastName} por {Ui.Money(cd.SigningFee)}", cd.SigningFee,
            release => _ = SignFree(mine, d, release)), Ui.Variant.Ghost, 160, 54));
        return card;
    }

    private Control MyDriverCard(LeagueTeamResponse mine, ContractsResponse c, ContractDriverResponse cd, LeagueDriverResponse d)
    {
        bool renew = c.Window && cd.Expiring && !d.Retiring;
        var card = Ui.Card(Ui.Panel, renew || cd.Leaving ? Ui.Warning : Ui.Border, 16, 12);
        var v = Ui.VBox(8, card);
        var h = Ui.HBox(14, v);
        h.AddChild(DriverPhoto(d, mine.TeamId, 84));
        var t = Ui.Expand(Ui.VBox(0));
        h.AddChild(t);
        t.AddChild(Ui.Label(ShortName(d).ToUpperInvariant(), 28, Ui.Text, Ui.Black));
        t.AddChild(Ui.Label($"{AgeOf(d)} años · media {LocalGameApi.RaceOverall(d)} · {Ui.Money(cd.Salary)}/temp. · nº {Math.Max(1, cd.Role)}", 18, Ui.TextSecondary));
        // (Its own line: next to the name it takes the width from the market's table.)
        var state = Ui.HBox(0, t);
        t.AddThemeConstantOverride("separation", 4);
        state.AddChild(d.Retiring ? Pill("SE RETIRA AL ACABAR LA TEMPORADA", Ui.Warning)
            : cd.Leaving ? Pill("SE VA AL FINAL DE TEMPORADA", Ui.Warning)
            : cd.Expiring ? Pill(c.Window ? "ACABA CONTRATO" : "ACABA ESTA TEMPORADA", Ui.Warning)
            : Pill($"HASTA LA T{cd.ContractUntil}", Ui.TextSecondary));
        if (renew)
        {
            v.AddChild(Ui.Label($"Pide renovar: {AskText(cd.Ask)}", 19, Ui.Text));
            var a = Ui.HBox(10, v);
            var mineOffer = c.Offers.FirstOrDefault(o => o.Id == cd.MyOfferId);
            a.AddChild(Ui.Expand(Ui.Label(mineOffer != null ? $"Tu oferta: {Ui.Money(mineOffer.Salary)} · {mineOffer.Seasons} temp. · decide esta noche"
                : cd.Offers > 0 ? $"{cd.Offers} equipo{(cd.Offers > 1 ? "s le han" : " le ha")} hecho oferta" : "Nadie más le ha hecho oferta todavía", 16, Ui.TextMuted)));
            a.AddChild(Ui.Button(mineOffer != null ? "MEJORAR" : "RENOVAR", () => OpenOffer(mine, cd, d), Ui.Variant.Primary, 200, 60));
        }
        return card;
    }

    private Control OfferLine(LeagueTeamResponse mine, DriverOfferResponse o)
    {
        var d = LeagueDriverOf(o.DriverId);
        var h = Ui.HBox(12);
        var t = Ui.Expand(Ui.VBox(0));
        h.AddChild(t);
        t.AddChild(Ui.Label($"{(d != null ? ShortName(d) : "?")} · {Ui.Money(o.Salary)} · {o.Seasons} temp.", 19, o.Status == DriverOfferStatus.Pending ? Ui.Text : Ui.TextSecondary, Ui.Bold));
        t.AddChild(Ui.Label(o.Status == DriverOfferStatus.Pending ? "Decide esta noche" : o.Message ?? "", 15, Ui.TextMuted));
        var (label, tone) = o.Status switch
        {
            DriverOfferStatus.Pending => ("PENDIENTE", Ui.Secondary),
            DriverOfferStatus.Accepted => ("FIRMADO", Ui.Success),
            DriverOfferStatus.Rejected => ("RECHAZADA", Ui.Danger),
            _ => ("PERDIDA", Ui.Danger),
        };
        h.AddChild(Pill(label, tone));
        return h;
    }

    private async System.Threading.Tasks.Task SignFree(LeagueTeamResponse mine, LeagueDriverResponse d, string? release)
    {
        var r = await Menu.Call(Menu.Api.SignFreeAgent(_leagueId, mine.Id, new SignFreeAgentRequest { DriverId = d.DriverId, ReleaseDriverId = release }));
        if (r == null) return;
        Menu.Toast($"{FullName(d)} ficha por tu equipo", MainMenu.ToastKind.Success);
        await Refresh();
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
            var b = Ui.Button($"{FullName(d)}  ·  {LocalGameApi.RaceOverall(d)}\nindemnización {Ui.Money(rescission)} · total {Ui.Money(cost + rescission)}", () => { Menu.CloseDialog(); then(id); }, Ui.Variant.Secondary, 0, 96);
            b.Disabled = mine.Finances.Balance < cost + rescission;
            v.AddChild(b);
        }
        Menu.OpenDialog(v, 900, title);
    }

    // ---------- The offer ----------

    private long _offSalary;
    private int _offSeasons, _offRole;
    private string? _offRelease;

    /// <summary>An offer (or a renewal) in the window: salary, length and role, and how the driver sees it.</summary>
    private void OpenOffer(LeagueTeamResponse mine, ContractDriverResponse cd, LeagueDriverResponse d)
    {
        var c = _contracts!;
        var existing = c.Offers.FirstOrDefault(o => o.Id == cd.MyOfferId);
        _offSalary = existing?.Salary ?? cd.Ask.Salary;
        _offSeasons = existing?.Seasons ?? cd.Ask.Seasons;
        _offRole = existing?.Role ?? (cd.Ask.WantsLead ? 1 : 2);
        bool renewal = cd.LeagueTeamId == mine.Id;
        // Who stays next season: if both do, one must make room.
        var staying = c.Mine.Where(m => !m.Expiring).Select(m => LeagueDriverOf(m.DriverId)).OfType<LeagueDriverResponse>().ToList();
        bool needRelease = !renewal && staying.Count >= 2;
        _offRelease = existing?.ReleaseDriverId ?? (needRelease ? staying.OrderBy(x => x.Overall).First().DriverId : null);
        var team = TeamOfLeagueTeam(cd.LeagueTeamId);
        var v = Ui.VBox(18);

        void Paint()
        {
            Ui.Clear(v);
            var head = Ui.HBox(18, v);
            head.AddChild(DriverPhoto(d, team?.Id, 110));
            var ht = Ui.Expand(Ui.VBox(2));
            head.AddChild(ht);
            string state = cd.Free ? "AGENTE LIBRE" : renewal ? "RENOVACIÓN" : cd.Expiring ? $"{team?.Name?.ToUpperInvariant()} · ACABA CONTRATO EN LA T{c.Season}" : $"{team?.Name?.ToUpperInvariant()} · CONTRATO HASTA LA T{cd.ContractUntil}";
            ht.AddChild(Ui.Caption(state, 15));
            ht.AddChild(Ui.Label(FullName(d).ToUpperInvariant(), 40, Ui.Text, Ui.Black));
            ht.AddChild(Ui.Label($"{d.Identity.Country.Name} · {AgeOf(d)} años · media {LocalGameApi.RaceOverall(d)}", 19, Ui.TextSecondary));
            var due = Ui.Card(new Color(Ui.Secondary, 0.14f), Ui.Secondary, 16, 8);
            due.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            var dv = Ui.VBox(0, due);
            dv.AddChild(Ui.Label("DECIDE A LAS 00:00", 14, Ui.Secondary, Ui.Bold, HorizontalAlignment.Center));
            dv.AddChild(Ui.Label(Left(c.DecidesInSeconds), 26, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            head.AddChild(due);

            var body = Ui.HBox(24, v);
            var form = Ui.Expand(Ui.VBox(14));
            body.AddChild(form);
            form.AddChild(Ui.Caption("Tu oferta", 15));
            form.AddChild(Ui.Label("Salario por temporada", 19, Ui.TextSecondary));
            var st = Ui.HBox(10, form);
            st.AddChild(Ui.Button("−", () => { _offSalary = Math.Max(100_000, _offSalary - 100_000); Paint(); }, Ui.Variant.Secondary, 76, 66));
            var amount = Ui.Card(Ui.Background2, Ui.Border, 12, 6);
            amount.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            amount.AddChild(Ui.Label(Ui.Money(_offSalary), 34, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            st.AddChild(amount);
            st.AddChild(Ui.Button("+", () => { _offSalary += 100_000; Paint(); }, Ui.Variant.Secondary, 76, 66));
            var opts = Ui.HBox(20, form);
            var sv = Ui.Expand(Ui.VBox(8));
            opts.AddChild(sv);
            sv.AddChild(Ui.Label("Temporadas", 19, Ui.TextSecondary));
            var sh = Ui.HBox(8, sv);
            foreach (int n in new[] { 1, 2, 3 })
            {
                int k = n;
                sh.AddChild(Ui.Expand(Ui.Chip(n.ToString(), _offSeasons == n, () => { _offSeasons = k; Paint(); })));
            }
            var rv = Ui.Expand(Ui.VBox(8));
            opts.AddChild(rv);
            rv.AddChild(Ui.Label("Papel en el equipo", 19, Ui.TextSecondary));
            var rh = Ui.HBox(8, rv);
            rh.AddChild(Ui.Expand(Ui.Chip("PILOTO Nº 1", _offRole == 1, () => { _offRole = 1; Paint(); })));
            rh.AddChild(Ui.Expand(Ui.Chip("Nº 2", _offRole == 2, () => { _offRole = 2; Paint(); })));
            if (needRelease)
            {
                var box = Ui.Card(Ui.Surface, null, 16, 10);
                var bv = Ui.VBox(8, box);
                bv.AddChild(Ui.Label("Tienes los dos asientos ocupados la próxima temporada: si firma, ¿quién deja su sitio?", 17, Ui.TextSecondary));
                var bh = Ui.HBox(8, bv);
                foreach (var x in staying)
                {
                    string id = x.DriverId;
                    bh.AddChild(Ui.Expand(Ui.Chip($"{ShortName(x)} · indemnización {Ui.Money(LocalGameApi.ReleaseCost(x))}", _offRelease == id, () => { _offRelease = id; Paint(); })));
                }
                form.AddChild(box);
            }

            body.AddChild(new ColorRect { Color = Ui.Border, CustomMinimumSize = new Vector2(1, 0) });
            var side = Ui.VBox(12);
            side.CustomMinimumSize = new Vector2(520, 0);
            body.AddChild(side);
            side.AddChild(Ui.Caption("Cómo la ve", 15));
            int score = LocalGameApi.OfferScore(cd.Ask, _offSalary, _offSeasons, _offRole, cd.Appeal);
            InterestBlock(side, score, c.Threshold);
            InfoRow(side, "Pide", AskText(cd.Ask));
            InfoRow(side, "Le atrae tu equipo", cd.Appeal >= 7 ? "Mucho" : cd.Appeal >= 4 ? "Algo" : "Poco");
            InfoRow(side, "Otras ofertas", (cd.Offers - (cd.MyOfferId != null ? 1 : 0)) switch { <= 0 => "Ninguna", 1 => "1 equipo", var n => $"{n} equipos" });
            if (cd.Clause > 0) InfoRow(side, "Cláusula (si firma)", Ui.Money(cd.Clause));
            side.AddChild(Ui.Paragraph("Esta noche elegirá la oferta que más le guste. Puedes mejorarla hasta entonces; si la pierdes, te llegará un aviso.", 17, Ui.TextMuted));

            var nav = Ui.HBox(14, v);
            nav.AddChild(Ui.Spacer());
            if (cd.MyOfferId is { } offerId)
                nav.AddChild(Ui.Button("RETIRAR OFERTA", async () =>
                {
                    var r = await Menu.Call(Menu.Api.WithdrawDriverOffer(_leagueId, mine.Id, offerId));
                    if (r == null) return;
                    _contracts = r;
                    Menu.CloseDialog();
                    Build();
                }, Ui.Variant.Ghost, 280, 74));
            nav.AddChild(Ui.Button("CANCELAR", Menu.CloseDialog, Ui.Variant.Ghost, 220, 74));
            nav.AddChild(Ui.Button((renewal ? "PROPONER RENOVACIÓN" : cd.MyOfferId != null ? "MEJORAR OFERTA" : "ENVIAR OFERTA") + "  ›", async () =>
            {
                var r = await Menu.Call(Menu.Api.MakeDriverOffer(_leagueId, mine.Id, new DriverOfferRequest
                {
                    DriverId = d.DriverId, Salary = _offSalary, Seasons = _offSeasons, Role = _offRole, ReleaseDriverId = needRelease ? _offRelease : null,
                }));
                if (r == null) return;
                _contracts = r;
                Menu.CloseDialog();
                Menu.Toast($"Oferta enviada: {d.Identity.LastName} decide esta noche", MainMenu.ToastKind.Success);
                Build();
            }, Ui.Variant.Primary, 340, 74));
        }
        Paint();
        Menu.OpenDialog(v, 1560, renewal ? $"Renovar a {FullName(d)}" : $"Oferta a {FullName(d)}");
    }

    private static void InfoRow(VBoxContainer into, string label, string value)
    {
        var h = Ui.HBox(10, into);
        h.AddChild(Ui.Expand(Ui.Label(label, 19, Ui.TextSecondary)));
        h.AddChild(Ui.Label(value, 19, Ui.Text, Ui.Bold, HorizontalAlignment.Right));
    }

    /// <summary>The interest meter: the score filled, with a mark at what he accepts.</summary>
    private static void InterestBlock(VBoxContainer into, int score, int threshold)
    {
        var (word, tone) = score >= threshold + 12 ? ("MUY BUENO", Ui.Success) : score >= threshold ? ("BUENO", Ui.Success) : score >= threshold - 15 ? ("JUSTO", Ui.Warning) : ("BAJO", Ui.Danger);
        var h = Ui.HBox(10, into);
        h.AddChild(Ui.Expand(Ui.Label("Interés en tu oferta", 19, Ui.TextSecondary)));
        h.AddChild(Ui.Label(word, 26, tone, Ui.Black));
        into.AddChild(new InterestBar { Value = score / 100f, Mark = threshold / 100f, Tone = tone, CustomMinimumSize = new Vector2(0, 26) });
        into.AddChild(Ui.Label("La raya es lo mínimo que aceptaría", 15, Ui.TextMuted));
    }

    private sealed partial class InterestBar : Control
    {
        public float Value { get; set; }
        public float Mark { get; set; }
        public Color Tone { get; set; }

        public override void _Draw()
        {
            float h = 16, y = (Size.Y - h) / 2;
            DrawRect(new Rect2(0, y, Size.X, h), new Color(1, 1, 1, 0.1f));
            DrawRect(new Rect2(0, y, Size.X * Math.Clamp(Value, 0, 1), h), Tone);
            DrawRect(new Rect2(Size.X * Mark - 2, 0, 4, Size.Y), Colors.White);
        }
    }
}
