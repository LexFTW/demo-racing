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
        head.AddChild(Ui.Label($"Caja {Ui.Money(a.Balance)}", 20, Ui.Success, Ui.Bold));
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
            var empty = Ui.Card(new Color(0, 0, 0, 0.25f), Ui.Border, 20, 26);
            empty.AddChild(Ui.Label("Plaza libre: elige un candidato", 20, Ui.TextMuted, null, HorizontalAlignment.Center));
            left.AddChild(empty);
        }
        left.AddChild(Ui.Paragraph($"Compiten en categorías inferiores y entrenan tras cada Gran Premio ({Ui.Money(Academy.PerRace)} por carrera cada uno). Desde los {Academy.DebutAge} años puedes subirlos, cederlos o venderlos; a los {Academy.LeaveAge} dejan la Academia.", 17, Ui.TextMuted));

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

    private static string BestOf(CadetView c)
    {
        var top = c.Stats.OrderByDescending(kv => kv.Value).Take(2).Select(kv => $"{StatName(kv.Key).ToLowerInvariant()} {kv.Value}");
        return $"Destaca en {string.Join(" y ", top)}";
    }

    private HBoxContainer CadetHead(CadetView c, VBoxContainer into)
    {
        var h = Ui.HBox(14, into);
        var t = Ui.Expand(Ui.VBox(0));
        t.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(t);
        var name = Ui.Label($"{c.FirstName} {c.LastName}", 25, Ui.Text, Ui.Black);
        name.ClipText = true;
        t.AddChild(name);
        t.AddChild(Ui.Label($"{c.Country} · {c.Age} años · {BestOf(c)}", 16, Ui.TextSecondary));
        h.AddChild(Figure("MEDIA", c.Overall.ToString(), Ui.Text, 80));
        h.AddChild(Figure("POTENCIAL", $"{c.PotentialLow}–{c.PotentialHigh}", c.PotentialHigh >= 92 ? Ui.Success : c.PotentialHigh >= 86 ? Ui.Warning : Ui.TextSecondary, 130));
        return h;
    }

    private Control CandidateCard(LeagueTeamResponse mine, AcademyResponse a, CadetView c)
    {
        var card = Ui.Card(Ui.Panel, Ui.Border, 18, 12);
        var h = CadetHead(c, Ui.VBox(0, card));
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
        CadetHead(c, v);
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
