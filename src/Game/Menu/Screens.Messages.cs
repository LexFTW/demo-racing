using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Mensajes: situations the team brings up before and after each Grand Prix (a driver, the race engineer,
/// a chief, the mechanics, a sponsor), each with choices whose effects are shown on the button. Pending ones
/// show on the Paddock and, before going to the Grand Prix, in one dialog. Notices (a part out of the
/// factory, works finished, a sponsor's contract over) come in the same inbox with nothing to decide.
/// </summary>
public partial class LeagueScreen
{
    private List<TeamMessageResponse> _messages = new();
    private string? _msgSel;

    private List<TeamMessageResponse> PendingMessages => _messages.Where(m => m.AnsweredOptionId == null).ToList();
    private List<TeamMessageResponse> UnreadNotices => _messages.Where(m => m.Notice && !m.Read).ToList();

    /// <summary>Opening a notice marks it read (here at once, on the server in the background).</summary>
    private async void MarkRead(TeamMessageResponse m)
    {
        if (!m.Notice || m.Read || MyTeam is not { } mine) return;
        m.Read = true;
        await Menu.Call(Menu.Api.AnswerMessage(_leagueId, mine.Id, m.Id, new AnswerMessageRequest { OptionId = "read" }), false);
    }

    private static (string Label, Page Page)? LinkOf(TeamMessageResponse m) => m.Link switch
    {
        "cars" => ("IR A COCHES", Page.Cars),
        "academy" => ("IR A LA ACADEMIA", Page.Academy),
        "drivers" => ("VER MIS PILOTOS", Page.Drivers),
        "facilities" => ("IR A LA SEDE", Page.Facilities),
        "sponsors" => ("IR A PATROCINADORES", Page.Sponsors),
        "contracts" => ("IR AL MERCADO DE PILOTOS", Page.DriverMarket),
        "preseason" => ("IR A LA PRETEMPORADA", Page.Preseason),
        "finances" => ("IR A FINANZAS", Page.Finances),
        "board" => ("IR A LA JUNTA", Page.Board),
        "report" => ("VER EL INFORME", Page.Report),
        _ => null,
    };

    private static string When(TeamMessageResponse m) => m.Notice ? "aviso" : m.Kind == "pre" ? "antes del GP" : m.Kind == "raise" ? "negociación" : "tras el GP";

    private async Task LoadMessages()
    {
        _messages = MyTeam is { } mine && !AuctionPhase
            ? await Menu.Call(Menu.Api.GetMessages(_leagueId, mine.Id), false) ?? new()
            : new();
    }

    private static Color SenderColor(string sender) => sender switch
    {
        "driver" or "teammate" => Ui.Primary,
        "engineer" => Ui.Secondary,
        "chief" or "crew" => Ui.Warning,
        "sponsor" => Ui.Success,
        "hq" => Ui.Secondary,
        _ => Ui.TextSecondary,
    };

    private static string SenderRole(TeamMessageResponse m) => m.Sender switch
    {
        "driver" or "teammate" => "Piloto",
        "engineer" => "Tu equipo",
        "chief" => "Fábrica",
        "crew" => "Box",
        "sponsor" => "Patrocinador",
        "press" => "Prensa",
        "hq" => "Sede",
        _ => "",
    };

    /// <summary>The sender: the driver's photo when it's a driver, else a coloured circle with initials.</summary>
    private Control SenderPicture(TeamMessageResponse m, float size)
    {
        var color = SenderColor(m.Sender);
        if (m.Sender is "driver" or "teammate" && m.DriverId != null
            && _drivers.FirstOrDefault(d => d.DriverId == (m.Sender == "teammate" ? m.TeammateId : m.DriverId)) is { } d
            && DriverArt.Portrait(d.DriverId, MyTeam?.TeamId ?? "", $"{d.Identity.FirstName} {d.Identity.LastName}") is { } photo)
        {
            var frame = Ui.Card(new Color(color, 0.18f), color, 0, 0);
            frame.CustomMinimumSize = new Vector2(size, size);
            frame.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            frame.ClipContents = true;
            frame.AddChild(new TextureRect
            {
                Texture = photo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore,
            });
            return frame;
        }
        return Ui.Badge(Ui.Initials(m.SenderName), color, size);
    }

    private static string Left(long seconds) =>
        seconds >= 86400 ? $"{seconds / 86400} D {seconds % 86400 / 3600} H"
        : seconds >= 3600 ? $"{seconds / 3600} H {seconds % 3600 / 60:00} MIN"
        : $"{Math.Max(1, seconds / 60)} MIN";

    /// <summary>A line of a message row: one line, cut with "…" when it doesn't fit.</summary>
    private static Label RowLine(string text, int size, Color color, FontFile? font = null)
    {
        var l = Ui.Label(text, size, color, font);
        l.ClipText = true;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        l.MouseFilter = MouseFilterEnum.Ignore;
        return l;
    }

    private static Color Tone(string tone) => tone switch { "good" => Ui.Success, "bad" => Ui.Danger, _ => Ui.TextSecondary };

    // ---------- On the Paddock ----------

    /// <summary>The pending messages and new notices on the Paddock: up to two, and the way into the inbox.</summary>
    private Control? MessagesCard()
    {
        var pending = PendingMessages.Concat(UnreadNotices).ToList();
        if (pending.Count == 0) return null;
        var card = Ui.Card(new Color(0.07f, 0.08f, 0.11f, 0.95f), Ui.Warning, 18, 12);
        var v = Ui.VBox(10, card);
        var head = Ui.HBox(10, v);
        head.AddChild(Ui.Label("MENSAJES DEL EQUIPO", 16, Ui.Warning, Ui.Black));
        head.AddChild(Ui.Badge(pending.Count.ToString(), Ui.Primary, 30));
        head.AddChild(Ui.Spacer());
        head.AddChild(Ui.Button("VER TODOS  ›", () => Go(Page.Messages), Ui.Variant.Ghost, 0, 48));
        foreach (var m in pending.Take(2))
        {
            var row = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 84) };
            foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
                row.AddThemeStyleboxOverride(st, Ui.Box(st == "normal" ? new Color(1, 1, 1, 0.05f) : new Color(1, 1, 1, 0.1f), 10, 12, 8));
            var h = Ui.HBox(14);
            h.MouseFilter = MouseFilterEnum.Ignore;
            h.SetAnchorsPreset(LayoutPreset.FullRect);
            h.OffsetLeft = 12; h.OffsetRight = -12; h.OffsetTop = 8; h.OffsetBottom = -8;
            var pic = SenderPicture(m, 54);
            h.AddChild(pic);
            var t = Ui.Expand(Ui.VBox(2));
            t.MouseFilter = MouseFilterEnum.Ignore;
            t.Alignment = BoxContainer.AlignmentMode.Center;
            t.AddChild(RowLine($"{m.SenderName} · {SenderRole(m)}", 15, Ui.TextSecondary));
            t.AddChild(RowLine(m.Subject, 20, Ui.Text, Ui.Bold));
            h.AddChild(t);
            h.AddChild(m.Notice
                ? Ui.Label("NUEVO", 15, Ui.Secondary, Ui.Bold, HorizontalAlignment.Right)
                : Ui.Label(m.ExpiresInSeconds > 0 ? Left(m.ExpiresInSeconds) : "", 15, Ui.Warning, Ui.Bold, HorizontalAlignment.Right));
            foreach (var c in h.FindChildren("*", "Control", true, false).OfType<Control>()) c.MouseFilter = MouseFilterEnum.Ignore;
            row.AddChild(h);
            string id = m.Id;
            row.Pressed += () => { _msgSel = id; Go(Page.Messages); };
            v.AddChild(row);
        }
        return card;
    }

    // ---------- The inbox ----------

    private void BuildMessagesPage()
    {
        if (_messages.Count == 0)
        {
            _body.AddChild(Ui.Paragraph("No hay mensajes. Dos días antes de cada Gran Premio y al día siguiente, tu equipo te contará lo que pasa y tendrás que decidir. Aquí también te avisaremos cuando salga una pieza de fábrica, acaben unas obras de la sede o termine un patrocinio.", 22, Ui.TextMuted));
            return;
        }
        if (_msgSel == null || _messages.All(m => m.Id != _msgSel)) _msgSel = (PendingMessages.FirstOrDefault() ?? UnreadNotices.FirstOrDefault() ?? _messages[0]).Id;
        var row = Ui.HBox(14, _body);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;

        var list = Ui.VBox(8);
        list.CustomMinimumSize = new Vector2(440, 0);
        row.AddChild(list);
        void Group(string title, IEnumerable<TeamMessageResponse> items)
        {
            var some = items.ToList();
            if (some.Count == 0) return;
            list.AddChild(Ui.Caption(title, 15));
            foreach (var m in some) list.AddChild(MessageRow(m));
        }
        // The list as it stood on arrival: a notice opened now still shows among the new ones until next time.
        var unread = UnreadNotices;
        Group("Por decidir", PendingMessages);
        Group("Avisos nuevos", unread);
        Group("Anteriores", _messages.Where(m => m.AnsweredOptionId != null && !unread.Contains(m)));

        var sel = _messages.First(m => m.Id == _msgSel);
        MarkRead(sel);
        row.AddChild(MessageDetail(sel));
    }

    private Control MessageRow(TeamMessageResponse m)
    {
        bool on = m.Id == _msgSel, pending = m.AnsweredOptionId == null, fresh = pending || m.Notice && !m.Read;
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 84), ClipContents = true };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var box = Ui.Box(on ? new Color(Ui.Primary, 0.16f) : st == "normal" ? Ui.Panel : new Color(1, 1, 1, 0.08f), 10, 0, 0);
            box.BorderColor = on ? Ui.Primary : Ui.Border;
            box.SetBorderWidthAll(on ? 2 : 1);
            b.AddThemeStyleboxOverride(st, box);
        }
        var h = Ui.HBox(12);
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.OffsetLeft = 12; h.OffsetRight = -14; h.OffsetTop = 8; h.OffsetBottom = -8;
        h.AddChild(SenderPicture(m, 50));
        var t = Ui.Expand(Ui.VBox(2));
        t.Alignment = BoxContainer.AlignmentMode.Center;
        t.AddChild(RowLine($"{m.SenderName} · {When(m)}", 14, Ui.TextSecondary));
        t.AddChild(RowLine(m.Subject, 18, fresh ? Ui.Text : Ui.TextSecondary, Ui.Bold));
        h.AddChild(t);
        if (fresh) h.AddChild(new ColorRect { Color = pending ? Ui.Primary : Ui.Secondary, CustomMinimumSize = new Vector2(12, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        foreach (var c in h.FindChildren("*", "Control", true, false).OfType<Control>()) c.MouseFilter = MouseFilterEnum.Ignore;
        h.MouseFilter = MouseFilterEnum.Ignore;
        b.AddChild(h);
        if (!fresh) b.Modulate = new Color(1, 1, 1, 0.75f);
        string id = m.Id;
        b.Pressed += () => { _msgSel = id; Build(); };
        return b;
    }

    private Control MessageDetail(TeamMessageResponse m)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 26, 20);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(14, card);
        var head = Ui.HBox(18, v);
        head.AddChild(SenderPicture(m, 88));
        var who = Ui.Expand(Ui.VBox(2));
        head.AddChild(who);
        who.AddChild(Ui.Caption($"{m.SenderName} · {SenderRole(m)}", 15));
        var subject = Ui.Title(m.Subject, 30);
        subject.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        who.AddChild(subject);
        if (m.AnsweredOptionId == null && m.ExpiresInSeconds > 0)
        {
            var due = Ui.Card(new Color(Ui.Warning, 0.16f), Ui.Warning, 14, 8);
            due.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            var dv = Ui.VBox(0, due);
            dv.AddChild(Ui.Label(m.Kind == "pre" ? "DECIDE ANTES DEL GP" : "DECIDE EN", 13, Ui.Warning, Ui.Bold, HorizontalAlignment.Center));
            dv.AddChild(Ui.Label(Left(m.ExpiresInSeconds), 20, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            head.AddChild(due);
        }
        v.AddChild(Ui.Paragraph(m.Body, 21, Ui.TextSecondary));

        if (m.Raise is { } raise) RaiseBlock(v, m, raise);
        else if (m.Notice)
        {
            if (LinkOf(m) is { } link)
            {
                var go = Ui.HBox(0, v);
                go.AddChild(Ui.Button(link.Label + "  ›", () => Go(link.Page), Ui.Variant.Primary, 320, 64));
            }
        }
        else if (m.AnsweredOptionId == null)
        {
            v.AddChild(Ui.Caption("¿Qué haces?", 15));
            foreach (var o in m.Options) v.AddChild(OptionButton(m, o));
            v.AddChild(Ui.Label("Si no contestas a tiempo, se aplica la opción marcada «por defecto».", 15, Ui.TextMuted));
        }
        else
        {
            var chosen = m.Options.FirstOrDefault(o => o.Id == m.AnsweredOptionId);
            var done = Ui.Card(new Color(m.Expired ? Ui.TextSecondary : Ui.Success, 0.12f), m.Expired ? Ui.Border : Ui.Success, 18, 12);
            var dv = Ui.VBox(8, done);
            dv.AddChild(Ui.Label(m.Expired ? "SE ACABÓ EL TIEMPO · SE APLICÓ LA OPCIÓN POR DEFECTO" : "DECIDIDO", 14, m.Expired ? Ui.TextSecondary : Ui.Success, Ui.Black));
            if (chosen != null)
            {
                dv.AddChild(Ui.Label(chosen.Label, 22, Ui.Text, Ui.Bold));
                dv.AddChild(EffectChips(chosen));
            }
            if (!string.IsNullOrEmpty(m.Reply)) dv.AddChild(Ui.Paragraph(m.Reply!, 20, Ui.TextSecondary));
            v.AddChild(done);
        }
        return card;
    }

    // ---------- A driver asking for a raise: negotiated ----------

    private string? _raiseFor;
    private long _raiseSalary;
    private int _raiseUntil, _raiseRole;

    private void RaiseBlock(VBoxContainer v, TeamMessageResponse m, RaiseNegotiation n)
    {
        var facts = Ui.Card(Ui.Surface, null, 16, 8);
        var fh = Ui.HBox(24, facts);
        fh.AddChild(Ui.Label($"Ahora: {Ui.Money(n.CurrentSalary)} · hasta la T{n.CurrentUntil} · nº {Math.Max(1, n.CurrentRole)}", 18, Ui.TextSecondary));
        if (_drivers.FirstOrDefault(d => d.DriverId == m.DriverId) is { } dr)
            fh.AddChild(Ui.Label($"Valor de mercado: {Ui.Money(dr.MarketValue)}", 18, Ui.TextSecondary));
        v.AddChild(facts);
        if (m.AnsweredOptionId != null)
        {
            bool deal = m.AnsweredOptionId == "accepted";
            var done = Ui.Card(new Color(deal ? Ui.Success : Ui.Warning, 0.12f), deal ? Ui.Success : Ui.Warning, 18, 12);
            var dv = Ui.VBox(8, done);
            dv.AddChild(Ui.Label(deal ? "TRATO HECHO" : m.Expired ? "SE ACABÓ EL PLAZO · SE VA AL FINAL DE LA TEMPORADA" : "SIN ACUERDO · SE VA AL FINAL DE LA TEMPORADA", 15, deal ? Ui.Success : Ui.Warning, Ui.Black));
            if (!string.IsNullOrEmpty(m.Reply)) dv.AddChild(Ui.Paragraph(m.Reply!, 20, Ui.Text));
            if (!deal) dv.AddChild(Ui.Label("En la ventana de contratos estará libre: podrás intentar retenerlo, pero pedirá más.", 16, Ui.TextMuted));
            v.AddChild(done);
            return;
        }
        if (_raiseFor != m.Id)
        {
            _raiseFor = m.Id;
            _raiseSalary = (long)Math.Round(n.CurrentSalary * 1.15 / 50_000.0) * 50_000;
            _raiseUntil = n.CurrentUntil;
            _raiseRole = Math.Max(1, n.CurrentRole);
        }
        var body = Ui.HBox(22, v);
        var form = Ui.Expand(Ui.VBox(12));
        body.AddChild(form);
        form.AddChild(Ui.Caption("Tu propuesta", 15));
        var st = Ui.HBox(10, form);
        var sl = Ui.Label("Salario", 19, Ui.TextSecondary);
        sl.CustomMinimumSize = new Vector2(150, 0);
        st.AddChild(sl);
        st.AddChild(Ui.Button("−", () => { _raiseSalary = Math.Max(n.CurrentSalary, _raiseSalary - 100_000); Build(); }, Ui.Variant.Secondary, 70, 62));
        var amount = Ui.Card(Ui.Background2, Ui.Border, 12, 4);
        amount.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        amount.AddChild(Ui.Label(Ui.Money(_raiseSalary), 30, Ui.Text, Ui.Black, HorizontalAlignment.Center));
        st.AddChild(amount);
        st.AddChild(Ui.Button("+", () => { _raiseSalary += 100_000; Build(); }, Ui.Variant.Secondary, 70, 62));
        var uh = Ui.HBox(8, form);
        var ul = Ui.Label("Hasta la", 19, Ui.TextSecondary);
        ul.CustomMinimumSize = new Vector2(150, 0);
        uh.AddChild(ul);
        for (int s = n.MinUntil; s <= n.MaxUntil; s++)
        {
            int k = s;
            uh.AddChild(Ui.Expand(Ui.Chip($"T{s}", _raiseUntil == s, () => { _raiseUntil = k; Build(); })));
        }
        var rh = Ui.HBox(8, form);
        var rl = Ui.Label("Papel", 19, Ui.TextSecondary);
        rl.CustomMinimumSize = new Vector2(150, 0);
        rh.AddChild(rl);
        rh.AddChild(Ui.Expand(Ui.Chip("PILOTO Nº 1", _raiseRole == 1, () => { _raiseRole = 1; Build(); })));
        rh.AddChild(Ui.Expand(Ui.Chip("Nº 2", _raiseRole == 2, () => { _raiseRole = 2; Build(); })));

        body.AddChild(new ColorRect { Color = Ui.Border, CustomMinimumSize = new Vector2(1, 0) });
        var side = Ui.VBox(10);
        side.CustomMinimumSize = new Vector2(480, 0);
        body.AddChild(side);
        var sh = Ui.HBox(10, side);
        sh.AddChild(Ui.Expand(Ui.Caption("Cómo la ve", 15)));
        sh.AddChild(Ui.Label("Paciencia " + new string('●', n.Patience) + new string('○', Math.Max(0, n.MaxPatience - n.Patience)), 18, Ui.Warning, Ui.Bold));
        InterestBlock(side, LocalGameApi.RaiseScore(n, _raiseSalary, _raiseUntil, _raiseRole), LocalGameApi.OfferThreshold);
        if (n.LastReply != null)
        {
            var reply = Ui.Card(Ui.Surface, null, 14, 10);
            reply.AddChild(Ui.Paragraph(n.LastReply, 18, Ui.Text));
            side.AddChild(reply);
        }
        side.AddChild(Ui.Label($"Si se le acaba la paciencia o el plazo ({Left(m.ExpiresInSeconds)}), rescinde al final de la temporada.", 15, Ui.TextMuted));

        var nav = Ui.HBox(14, v);
        nav.AddChild(Ui.Spacer());
        nav.AddChild(Ui.Button("NO NEGOCIAR · SE VA AL FINAL DE TEMPORADA", async () =>
        {
            if (MyTeam is not { } mine) return;
            var r = await Menu.Call(Menu.Api.AnswerMessage(_leagueId, mine.Id, m.Id, new AnswerMessageRequest { OptionId = "refuse" }));
            if (r != null) Replace(r);
        }, Ui.Variant.Ghost, 0, 70));
        nav.AddChild(Ui.Button("PROPONER  ›", async () =>
        {
            if (MyTeam is not { } mine) return;
            var r = await Menu.Call(Menu.Api.ProposeRaise(_leagueId, mine.Id, m.Id, new RaiseProposalRequest { Salary = _raiseSalary, Until = _raiseUntil, Role = _raiseRole }));
            if (r == null) return;
            if (r.AnsweredOptionId == "accepted") Menu.Toast($"{r.SenderName} renueva: {Ui.Money(_raiseSalary)} hasta la T{_raiseUntil}", MainMenu.ToastKind.Success);
            Replace(r);
        }, Ui.Variant.Primary, 280, 70));
    }

    private async void Replace(TeamMessageResponse r)
    {
        int i = _messages.FindIndex(x => x.Id == r.Id);
        if (i >= 0) _messages[i] = r;
        _drivers = await Menu.Call(Menu.Api.GetLeagueDrivers(_leagueId), false) ?? _drivers;
        Build();
    }

    private Control EffectChips(TeamMessageOption o)
    {
        var flow = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        flow.AddThemeConstantOverride("h_separation", 8);
        flow.AddThemeConstantOverride("v_separation", 6);
        if (o.Effects.Count == 0) flow.AddChild(Ui.Label("Sin efectos", 16, Ui.TextMuted, Ui.Bold));
        foreach (var e in o.Effects)
        {
            var chip = Ui.Card(new Color(Tone(e.Tone), 0.16f), null, 10, 3);
            chip.MouseFilter = MouseFilterEnum.Ignore;
            var l = Ui.Label(e.Text, 16, Tone(e.Tone), Ui.Bold);
            l.MouseFilter = MouseFilterEnum.Ignore;
            chip.AddChild(l);
            flow.AddChild(chip);
        }
        if (o.Default) flow.AddChild(Ui.Label("· por defecto", 16, Ui.TextMuted, Ui.Bold));
        return flow;
    }

    private Control OptionButton(TeamMessageResponse m, TeamMessageOption o, Action? after = null)
    {
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 88), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var box = Ui.Box(st == "normal" ? new Color(1, 1, 1, 0.05f) : new Color(1, 1, 1, 0.11f), 10, 0, 0);
            box.BorderColor = Ui.Border;
            box.SetBorderWidthAll(1);
            b.AddThemeStyleboxOverride(st, box);
        }
        var v = Ui.VBox(4);
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.OffsetLeft = 16; v.OffsetRight = -16;
        v.Alignment = BoxContainer.AlignmentMode.Center;
        v.MouseFilter = MouseFilterEnum.Ignore;
        v.AddChild(Ui.Label(o.Label, 20, Ui.Text, Ui.Bold));
        v.AddChild(EffectChips(o));
        foreach (var c in v.FindChildren("*", "Control", true, false).OfType<Control>()) c.MouseFilter = MouseFilterEnum.Ignore;
        b.AddChild(v);
        b.Pressed += async () =>
        {
            if (MyTeam is not { } mine) return;
            var r = await Menu.Call(Menu.Api.AnswerMessage(_leagueId, mine.Id, m.Id, new AnswerMessageRequest { OptionId = o.Id }));
            if (r == null) return;
            int i = _messages.FindIndex(x => x.Id == r.Id);
            if (i >= 0) _messages[i] = r;
            if (after != null) { after(); return; }
            if (!string.IsNullOrEmpty(r.Reply)) Menu.Toast($"{r.SenderName}: {r.Reply}", MainMenu.ToastKind.Success);
            // The form changed: read the drivers again for the next race.
            _drivers = await Menu.Call(Menu.Api.GetLeagueDrivers(_leagueId), false) ?? _drivers;
            Build();
        };
        return b;
    }

    // ---------- Before the Grand Prix ----------

    /// <summary>
    /// Going to the Grand Prix: if pre-race messages are still open, decide them first (or go with their
    /// defaults), so the race starts with the form they give.
    /// </summary>
    private void GoToRace(Action launch)
    {
        var open = PendingMessages.Where(m => m.Kind == "pre").ToList();
        // Whose objective to race for, if it's still open (online the weekend has already started: it's chosen before).
        bool goal = _timeline?.LiveRace != true && _sponsors is { TargetChosen: false, Contracts.Count: > 1 };
        if (open.Count == 0 && !goal) { launch(); return; }
        var v = Ui.VBox(16);
        void Paint()
        {
            Ui.Clear(v);
            var left = PendingMessages.Where(m => m.Kind == "pre").ToList();
            if (goal)
            {
                v.AddChild(Ui.Caption(_sponsors!.TargetChosen ? "Objetivo de patrocinador" : "Elige el objetivo de un patrocinador: solo ese paga bonus", 17));
                v.AddChild(TargetPicker(Paint));
            }
            if (open.Count > 0) v.AddChild(Ui.Paragraph(left.Count == 0 ? "Todo decidido." : $"Te queda{(left.Count > 1 ? "n" : "")} {left.Count} decisi{(left.Count > 1 ? "ones" : "ón")}. Si sales sin decidir, se aplica la opción por defecto.", 19, Ui.TextSecondary));
            var grid = new GridContainer { Columns = Math.Min(2, Math.Max(1, open.Count)) };
            grid.AddThemeConstantOverride("h_separation", 14);
            grid.AddThemeConstantOverride("v_separation", 14);
            v.AddChild(grid);
            foreach (var m0 in open)
            {
                var m = _messages.First(x => x.Id == m0.Id);
                var c = Ui.Card(Ui.Panel, Ui.Border, 16, 12);
                c.CustomMinimumSize = new Vector2(open.Count > 1 ? 560 : 900, 0);
                var cv = Ui.VBox(10, c);
                var h = Ui.HBox(12, cv);
                h.AddChild(SenderPicture(m, 52));
                var t = Ui.Expand(Ui.VBox(0));
                t.AddChild(Ui.Label(m.SenderName, 15, Ui.TextSecondary));
                var s = Ui.Label(m.Subject, 19, Ui.Text, Ui.Bold);
                s.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                t.AddChild(s);
                h.AddChild(t);
                if (m.AnsweredOptionId == null)
                    foreach (var o in m.Options) cv.AddChild(OptionButton(m, o, Paint));
                else if (m.Options.FirstOrDefault(o => o.Id == m.AnsweredOptionId) is { } chosen)
                {
                    cv.AddChild(Ui.Label("✓ " + chosen.Label, 19, Ui.Success, Ui.Bold));
                    cv.AddChild(EffectChips(chosen));
                }
                grid.AddChild(c);
            }
            var nav = Ui.HBox(14, v);
            nav.AddChild(Ui.Spacer());
            async void Go(bool defaults)
            {
                if (defaults && MyTeam is { } mine)
                    foreach (var m in PendingMessages.Where(x => x.Kind == "pre").ToList())
                        if (m.Options.FirstOrDefault(o => o.Default) is { } d)
                            await Menu.Call(Menu.Api.AnswerMessage(_leagueId, mine.Id, m.Id, new AnswerMessageRequest { OptionId = d.Id }), false);
                // The race reads the drivers' form as it stands now.
                _drivers = await Menu.Call(Menu.Api.GetLeagueDrivers(_leagueId), false) ?? _drivers;
                Menu.CloseDialog();
                launch();
            }
            if (left.Count > 0) nav.AddChild(Ui.Button("SALIR SIN DECIDIR", () => Go(true), Ui.Variant.Ghost, 300, 70));
            var go = Ui.Button(left.Count > 0 ? "DECIDE PRIMERO" : "IR AL GRAN PREMIO  ›", () => Go(false), Ui.Variant.Primary, 320, 70);
            go.Disabled = left.Count > 0;
            nav.AddChild(go);
        }
        Paint();
        Menu.OpenDialog(v, open.Count > 0 ? 1240 : 900, "Antes de la salida");
    }
}
