using System;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Equipo › Academia: the team's youngsters on the left (their year in the junior categories, what they train and,
/// from 18, what to do with them) and this season's candidates on the right.
/// </summary>
public partial class LeagueScreen
{
    private AcademyResponse? _academy;

    private async Task LoadAcademy()
    {
        if (MyTeam is { } mine) _academy = await Menu.Call(Menu.Api.GetAcademy(_leagueId, mine.Id), false);
    }

    private static string StatName(string key) => key switch
    {
        "pace" => "Ritmo", "braking" => "Frenada", "racecraft" => "Pilotaje", "defending" => "Defensa",
        "consistency" => "Consistencia", "tyreManagement" => "Neumáticos", _ => "Salidas",
    };

    private void BuildAcademy()
    {
        var mine = MyTeam;
        var a = _academy;
        if (mine == null || a == null) { _body.AddChild(Ui.Paragraph("La Academia no está disponible.")); return; }

        var head = Ui.HBox(14, _body);
        head.AddChild(Ui.Title("Academia", 32));
        head.AddChild(Pill($"NIVEL {a.Level}", Ui.Secondary));
        head.AddChild(Pill($"{a.Cadets.Count} DE {a.Slots} PLAZA{(a.Slots > 1 ? "S" : "")}", a.Cadets.Count < a.Slots ? Ui.Success : Ui.TextSecondary));
        head.AddChild(Ui.Spacer());
        head.AddChild(Ui.Button("MEJORAR LA ACADEMIA ›", () => { _hqSelected = Facility.YouthAcademy; Go(Page.Facilities); }, Ui.Variant.Ghost, 0, 54));

        var row = Ui.HBox(18, _body);
        var left = Ui.VBox(12);
        left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        left.SizeFlagsStretchRatio = 1.25f;
        row.AddChild(left);
        left.AddChild(Ui.Caption("Tus juveniles", 15));
        foreach (var c in a.Cadets) left.AddChild(CadetCard(mine, c));
        for (int i = a.Cadets.Count; i < a.Slots; i++)
        {
            var empty = Ui.Card(new Color(0, 0, 0, 0.25f), Ui.Border, 24, 24);
            var ev = Ui.VBox(6, empty);
            ev.AddChild(Ui.Label("Plaza libre", 24, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            ev.AddChild(Ui.Label(a.Candidates.Count == 0 ? "La próxima temporada llegan nuevos candidatos" : a.Balance < Academy.SignFee ? "No hay caja para fichar a un candidato" : "Ficha a uno de los candidatos de la derecha", 18, Ui.TextMuted, null, HorizontalAlignment.Center));
            left.AddChild(empty);
        }
        // What a youngster's years at home look like.
        var path = Ui.HBox(10, left);
        foreach (var (age, title, text) in new[]
        {
            ("16–17", "Se forman", $"Corren en categorías inferiores y entrenan tras cada GP ({Ui.Money(Academy.PerRace)} por carrera)."),
            ($"{Academy.DebutAge}", "Dan el salto", "Puedes subirlos al equipo, cederlos o venderlos."),
            ($"{Academy.LeaveAge}", "Se marchan", "Quien no haya subido deja la Academia."),
        })
        {
            var step = Ui.Card(Ui.Panel, Ui.Border, 16, 12);
            step.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            path.AddChild(step);
            var pv = Ui.VBox(4, step);
            pv.AddChild(Ui.Label($"{age} AÑOS", 16, Ui.Secondary, Ui.Black));
            pv.AddChild(Ui.Label(title, 20, Ui.Text, Ui.Bold));
            pv.AddChild(Ui.Paragraph(text, 16, Ui.TextMuted));
        }

        var right = Ui.VBox(10);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(right);
        right.AddChild(Ui.Caption($"Candidatos de la T{a.Season}", 15));
        if (a.Candidates.Count == 0) right.AddChild(Ui.Paragraph("No quedan candidatos: la próxima temporada llegarán otros.", 18, Ui.TextMuted));
        foreach (var c in a.Candidates) right.AddChild(CandidateCard(mine, a, c));
    }

    private static Control Figure(string label, string value, Color color, float width)
    {
        var v = Ui.VBox(0);
        v.CustomMinimumSize = new Vector2(width, 0);
        v.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        v.AddChild(Ui.Label(value, 28, color, Ui.Black, HorizontalAlignment.Center));
        v.AddChild(Ui.Label(label, 13, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center));
        return v;
    }

    /// <summary>His seven skills, those of what he trains lit.</summary>
    private static Control Skills(CadetView c)
    {
        var row = Ui.HBox(10);
        var trained = Academy.Focuses.FirstOrDefault(x => x.Id == (c.Junior?.Focus ?? "ALL")).Stats ?? Array.Empty<string>();
        foreach (var (key, value) in c.Stats)
        {
            var v = Ui.Expand(Ui.VBox(4, row));
            bool lit = trained.Contains(key);
            v.AddChild(Ui.Label(value.ToString(), 21, lit ? Ui.Secondary : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            v.AddChild(Ui.Meter((value - 50) / 50.0, lit ? Ui.Secondary : Ui.Tone(value), 0, 6));
            v.AddChild(Ui.Label(StatName(key), 16, Ui.TextMuted, null, HorizontalAlignment.Center));
        }
        return row;
    }

    private HBoxContainer CadetHead(CadetView c, VBoxContainer into, string? photoTeam = null)
    {
        var h = Ui.HBox(16, into);
        h.AddChild(DriverPhoto(new LeagueDriverResponse { DriverId = c.DriverId, Identity = new() { FirstName = c.FirstName, LastName = c.LastName } }, photoTeam, 92));
        var t = Ui.Expand(Ui.VBox(4));
        t.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(t);
        var name = Ui.Label($"{c.FirstName} {c.LastName}", 25, Ui.Text, Ui.Black);
        name.ClipText = true;
        t.AddChild(name);
        var under = Ui.Label($"{c.Country} · {c.Age} años", 17, Ui.TextSecondary);
        under.ClipText = true;
        under.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        t.AddChild(under);
        t.AddChild(new GrowthBar { Now = c.Overall, Low = c.PotentialLow, High = c.PotentialHigh, CustomMinimumSize = new Vector2(0, 14) });
        h.AddChild(Figure("MEDIA", c.Overall.ToString(), Ui.Text, 80));
        h.AddChild(Figure("POTENCIAL", $"{c.PotentialLow}–{c.PotentialHigh}", c.PotentialHigh >= 92 ? Ui.Success : c.PotentialHigh >= 86 ? Ui.Warning : Ui.TextSecondary, 130));
        return h;
    }

    private Control CandidateCard(LeagueTeamResponse mine, AcademyResponse a, CadetView c)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 18, 12);
        var v = Ui.VBox(12, card);
        var h = CadetHead(c, v);
        v.AddChild(Skills(c));
        var b = Ui.Button($"FICHAR\n{Ui.Money(Academy.SignFee)}", () => _ = AcademyDo(mine, AcademyActions.Sign, c), Ui.Variant.Primary, 170, 74);
        b.AddThemeFontSizeOverride("font_size", 18);
        b.Disabled = a.Cadets.Count >= a.Slots || a.Balance < Academy.SignFee;
        h.AddChild(b);
        return card;
    }

    private Control CadetCard(LeagueTeamResponse mine, CadetView c)
    {
        bool ready = c.Age >= Academy.DebutAge;
        var card = Ui.Card(Ui.Panel, c.LoanedTo == null && ready ? Ui.Warning : Ui.Border, 20, 14);
        var v = Ui.VBox(10, card);
        CadetHead(c, v, c.LoanedTo ?? mine.TeamId);
        v.AddChild(Skills(c));
        if (c.LoanedTo != null)
        {
            v.AddChild(Ui.Label($"Cedido a {Team(c.LoanedTo)?.Name}: corre allí toda la temporada y luego vuelve.", 18, Ui.Secondary, Ui.Bold));
            return card;
        }
        var j = c.Junior ?? new JuniorRecord();
        v.AddChild(Ui.Label(j.Races == 0 ? "Aún no ha corrido esta temporada en categorías inferiores."
            : $"Categorías inferiores: {j.Points} puntos en {j.Races} carrera{(j.Races > 1 ? "s" : "")} · última, {j.Last}.º{(j.Wins > 0 ? $" · {j.Wins} victoria{(j.Wins > 1 ? "s" : "")}" : j.Podiums > 0 ? $" · {j.Podiums} podio{(j.Podiums > 1 ? "s" : "")}" : "")}", 18, Ui.TextSecondary));
        var f = Ui.HBox(8, v);
        f.AddChild(Ui.Label("Entrena", 17, Ui.TextMuted));
        foreach (var focus in Academy.Focuses)
        {
            var chip = Ui.Chip(focus.Name, j.Focus == focus.Id, () => _ = AcademyDo(mine, AcademyActions.Focus, c, focus.Id));
            chip.TooltipText = focus.What;
            f.AddChild(chip);
        }
        if (!ready)
        {
            v.AddChild(Ui.Label($"Podrá debutar la temporada en que cumpla {Academy.DebutAge}.", 16, Ui.TextMuted));
            return card;
        }
        var act = Ui.HBox(8, v);
        Button Do(string text, Action go, Ui.Variant variant, bool can)
        {
            var b = Ui.Button(text, go, variant, 0, 64);
            b.AddThemeFontSizeOverride("font_size", 18);
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.Disabled = !can;
            act.AddChild(b);
            return b;
        }
        Do("SUBIR AL EQUIPO", () => AskPromote(mine, c), Ui.Variant.Primary, true);
        Do(c.LoanTo != null ? $"CEDER A {Teams.Get(c.LoanTo).ShortName} · {(c.LoanFee > 0 ? $"−{Ui.Money(c.LoanFee)}" : "GRATIS")}" : "NADIE LO PIDE CEDIDO", () => Confirm($"Cesión de {c.LastName}",
            $"{Team(c.LoanTo)?.Name} le dará un coche hasta el final de la temporada y pagará su sueldo{(c.LoanFee > 0 ? $", pero pide {Ui.Money(c.LoanFee)} por el asiento porque aún está verde" : "")}. Correr en la categoría reina enseña más que las inferiores. Después vuelve a tu Academia.",
            "CEDER", () => _ = AcademyDo(mine, AcademyActions.Loan, c)), Ui.Variant.Secondary, c.LoanTo != null && (_academy?.Balance ?? 0) >= c.LoanFee);
        Do(c.Buyer != null ? $"VENDER · {Ui.Money(c.Price)}" : "SIN COMPRADOR", () => Confirm($"Venta de {c.LastName}",
            $"{Team(c.Buyer)?.Name} paga {Ui.Money(c.Price)} y se lo queda para siempre.", "VENDER", () => _ = AcademyDo(mine, AcademyActions.Sell, c)), Ui.Variant.Secondary, c.Buyer != null);
        Do("LIBERAR", () => Confirm($"Liberar a {c.LastName}", "Queda como agente libre: cualquier equipo podrá ficharlo.", "LIBERAR", () => _ = AcademyDo(mine, AcademyActions.Release, c)), Ui.Variant.Ghost, true);
        return card;
    }

    private void Confirm(string title, string text, string yes, Action then)
    {
        var v = Ui.VBox(18);
        v.AddChild(Ui.Paragraph(text, 21, Ui.TextSecondary));
        v.AddChild(Ui.Button(yes, () => { Menu.CloseDialog(); then(); }, Ui.Variant.Primary, 0, 72));
        Menu.OpenDialog(v, 820, title);
    }

    private void AskPromote(LeagueTeamResponse mine, CadetView c)
    {
        if (LeagueDriverOf(c.DriverId) is not { } d) return;
        ChooseRelease(mine, d, $"Subir a {c.LastName} al equipo", 0, release => _ = AcademyDo(mine, AcademyActions.Promote, c, release: release));
    }

    private async Task AcademyDo(LeagueTeamResponse mine, string action, CadetView c, string focus = "ALL", string? release = null)
    {
        var r = await Menu.Call(Menu.Api.AcademyAction(_leagueId, mine.Id, new AcademyActionRequest { Action = action, DriverId = c.DriverId, Focus = focus, ReleaseDriverId = release }));
        if (r == null) return;
        _academy = r;
        if (action == AcademyActions.Focus) { Build(); return; }
        // Money, seats and the driver list have changed.
        await Refresh();
    }
}

/// <summary>What a youngster is now and what the scouts think he can become, on one bar (from 50 to 99).</summary>
public partial class GrowthBar : Control
{
    public int Now, Low, High;

    public override void _Draw()
    {
        float X(int v) => Size.X * Mathf.Clamp((v - 50) / 49f, 0, 1);
        void Bar(float from, float to, Color color)
        {
            var box = new StyleBoxFlat { BgColor = color };
            box.SetCornerRadiusAll((int)(Size.Y / 2));
            DrawStyleBox(box, new Rect2(from, 0, Mathf.Max(Size.Y, to - from), Size.Y));
        }
        Bar(0, Size.X, new Color(1, 1, 1, 0.08f));
        Bar(0, X(High), new Color(Ui.Secondary, 0.22f));
        Bar(0, X(Low), new Color(Ui.Secondary, 0.4f));
        Bar(0, X(Now), Ui.Secondary);
    }
}
