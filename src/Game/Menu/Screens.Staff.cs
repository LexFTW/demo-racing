using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

public partial class LeagueScreen
{
    public static readonly Dictionary<string, string> RoleLabels = new()
    {
        [StaffRole.RaceEngineer] = "Ingeniero de pista",
        [StaffRole.DepartmentChief] = "Jefe de departamento",
        [StaffRole.PitCrew] = "Pit crew",
    };

    public static readonly Dictionary<string, string> StatLabels = new()
    {
        ["communication"] = "Comunicación", ["setup"] = "Puesta a punto", ["strategy"] = "Estrategia",
        ["motivation"] = "Motivación", ["experience"] = "Experiencia", ["design"] = "Diseño",
        ["reliability"] = "Fiabilidad", ["innovation"] = "Innovación", ["leadership"] = "Liderazgo",
        ["speed"] = "Velocidad", ["consistency"] = "Consistencia", ["composure"] = "Compostura",
        ["teamwork"] = "Trabajo en equipo",
        ["pace"] = "Ritmo", ["braking"] = "Frenada", ["racecraft"] = "Pilotaje", ["defending"] = "Defensa",
        ["tyreManagement"] = "Neumáticos", ["starts"] = "Salidas",
    };

    public static readonly Dictionary<string, string> DepartmentLabels = new()
    {
        [Department.Aero] = "Aerodinámica", [Department.Chassis] = "Chasis", [Department.Powertrain] = "Motor",
    };

    private static readonly (string Title, string Short, string Description, string Role)[] Departments =
    {
        ("Ingeniería de pista", "Ingeniería", "Se emparejan con tus pilotos para maximizar su rendimiento en carrera.", StaffRole.RaceEngineer),
        ("Departamentos técnicos", "Técnico", "Diseñan las piezas del coche. Su fiabilidad determina la de las piezas fabricadas.", StaffRole.DepartmentChief),
        ("Pit crew", "Boxes", "Trabajan en boxes. Sus bonificaciones pueden ser vitales en la estrategia de carrera.", StaffRole.PitCrew),
    };

    private StaffMemberResponse? Catalog(LeagueStaffMarketItemResponse s) => LocalGameApi.StaffCatalog().FirstOrDefault(c => c.Id == s.StaffId);
    private string StaffName(LeagueStaffMarketItemResponse s) => Catalog(s) is { } c ? $"{c.FirstName} {c.LastName}" : "Miembro";
    private int StaffAge(LeagueStaffMarketItemResponse s) => Catalog(s) is { } c && c.DateOfBirth.Length >= 4 ? DateTime.UtcNow.Year - int.Parse(c.DateOfBirth[..4]) : 0;
    private static int Overall(LeagueStaffMarketItemResponse s) => LocalGameApi.StaffOverall(s.Role, s.Stats);

    private static string AssignmentLabel(StaffAssignment? a) => a == null ? "—"
        : a.Kind == "driver" ? $"Piloto {a.DriverSlot}" : DepartmentLabels.GetValueOrDefault(a.Department ?? "", a.Department ?? "");

    // ---------- Personal ----------

    private void BuildPersonal()
    {
        var mine = MyTeam;
        if (mine == null) { _body.AddChild(Ui.Paragraph("No se ha encontrado la escudería asignada a tu usuario.")); return; }
        var myStaff = _staff.Where(s => s.LeagueTeamId == mine.Id).ToList();
        var payroll = mine.Finances.StaffPayroll;

        var header = Ui.HBox(18, _body);
        var hl = Ui.VBox(4, header);
        hl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        hl.AddChild(Ui.Title("Personal", 34));
        hl.AddChild(Ui.Label($"{myStaff.Count} / {Departments.Sum(d => LocalGameApi.MaxSlots(d.Role))} empleados", 20, Ui.TextSecondary));
        var pc = Ui.Card(Ui.Surface, null, 20, 12);
        pc.CustomMinimumSize = new Vector2(640, 0);
        var pv = Ui.VBox(6, pc);
        var ph = Ui.HBox(10, pv);
        ph.AddChild(Ui.Expand(Ui.Caption("Presupuesto de personal", 16)));
        double usage = payroll.Available > 0 ? (double)payroll.Committed / payroll.Available : 0;
        ph.AddChild(Ui.Label($"{Math.Round(usage * 100)}%", 20, Ui.Text, Ui.Bold));
        pv.AddChild(Ui.Label($"{Ui.Money(payroll.Committed)} / {Ui.Money(payroll.Available)} sem.", 26, Ui.Text, Ui.Black));
        pv.AddChild(Ui.Meter(usage, usage > 0.9 ? Ui.Danger : Ui.Primary, 0, 12));
        header.AddChild(pc);

        // Drivers first: they are what the auctions bought.
        _body.AddChild(Ui.Caption("Pilotos", 18));
        var drow = Ui.HBox(16, _body);
        if (mine.DriverIds.Count == 0)
            drow.AddChild(Ui.Paragraph(_league!.Status == LeagueStatus.DriverAuction ? "Todavía no tienes pilotos: consíguelos en las subastas." : "Sin pilotos en plantilla."));
        for (int i = 0; i < mine.DriverIds.Count; i++)
        {
            var d = _drivers.FirstOrDefault(x => x.DriverId == mine.DriverIds[i]);
            if (d != null) drow.AddChild(DriverCard(d, i + 1));
        }

        _body.AddChild(Ui.Caption("Departamentos", 18));
        var deps = Ui.HBox(16, _body);
        foreach (var dep in Departments)
        {
            var members = myStaff.Where(s => s.Role == dep.Role).ToList();
            var card = Ui.Card();
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            deps.AddChild(card);
            var v = Ui.VBox(10, card);
            var head = Ui.HBox(10, v);
            var ht = Ui.VBox(2, head);
            ht.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            ht.AddChild(Ui.Label(dep.Title, 24, Ui.Text, Ui.Bold));
            ht.AddChild(Ui.Paragraph(dep.Description, 16, Ui.TextMuted));
            head.AddChild(Ui.Label($"{members.Count} / {LocalGameApi.MaxSlots(dep.Role)}", 24, Ui.TextSecondary, Ui.Black));
            if (members.Count == 0) v.AddChild(Ui.Label("Sin personal asignado.", 19, Ui.TextMuted));
            foreach (var m in members)
            {
                var r = Ui.Card(Ui.Surface, null, 14, 8);
                var h = Ui.HBox(12, r);
                int ovr = Overall(m);
                h.AddChild(Ui.Badge(Ui.Initials(StaffName(m)), Ui.Tone(ovr), 48));
                var info = Ui.VBox(0, h);
                info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                info.AddChild(Ui.Label(StaffName(m), 21, Ui.Text, Ui.Bold));
                info.AddChild(Ui.Label($"{AssignmentLabel(m.Assignment)} · {StaffAge(m)} años · {Ui.Money(m.Contract?.Salary ?? 0)}/sem", 16, Ui.TextMuted));
                h.AddChild(Ui.Label(ovr.ToString(), 26, Ui.Tone(ovr), Ui.Black));
                var member = m;
                h.AddChild(Ui.Button("✕", () => ConfirmFire(member), Ui.Variant.Danger, 56, 52));
                v.AddChild(r);
            }
            if (members.Count < LocalGameApi.MaxSlots(dep.Role))
                v.AddChild(Ui.Button("FICHAR EN EL MERCADO  ›", () => { _marketFilter = dep.Role; Go(Page.Market); }, Ui.Variant.Ghost, 0, 54));
        }
    }

    private Control DriverCard(LeagueDriverResponse d, int seat)
    {
        var card = Ui.Card(Ui.Panel, new Color(Ui.Secondary, 0.4f));
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(8, card);
        var h = Ui.HBox(14, v);
        h.AddChild(Ui.Badge(seat.ToString(), Ui.Secondary, 56, true));
        var info = Ui.VBox(0, h);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        info.AddChild(Ui.Label($"{d.Identity.FirstName} {d.Identity.LastName}", 26, Ui.Text, Ui.Bold));
        info.AddChild(Ui.Label($"{d.Identity.Country.Code} · {DateTime.UtcNow.Year - int.Parse(d.Identity.DateOfBirth[..4])} años · valor {Ui.Money(d.MarketValue)}", 17, Ui.TextMuted));
        h.AddChild(Ui.Label(d.Overall.ToString(), 40, Ui.Tone((d.Overall - 60) * 3), Ui.Black));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 22);
        foreach (var key in LocalGameApi.DriverStatKeys)
            grid.AddChild(StatRow(StatLabels[key], d.Stats.GetValueOrDefault(key), (d.Stats.GetValueOrDefault(key) - 50) * 2));
        v.AddChild(grid);
        return card;
    }

    private static Control StatRow(string label, int value, double meter)
    {
        var h = Ui.HBox(10);
        h.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var l = Ui.Label(label, 18, Ui.TextSecondary);
        l.CustomMinimumSize = new Vector2(170, 0);
        h.AddChild(l);
        var m = Ui.Meter(meter / 100, Ui.Tone((int)meter), 0, 10);
        m.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        m.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(m);
        var vl = Ui.Label(value.ToString(), 19, Ui.Text, Ui.Bold, HorizontalAlignment.Right);
        vl.CustomMinimumSize = new Vector2(44, 0);
        h.AddChild(vl);
        return h;
    }

    private void ConfirmFire(LeagueStaffMarketItemResponse member)
    {
        var v = Ui.VBox(16);
        v.AddChild(Ui.Paragraph($"¿Despedir a {StaffName(member)}? Su salario ({Ui.Money(member.Contract?.Salary ?? 0)}/sem) vuelve a tu nómina, pero no querrá volver a negociar contigo esta temporada."));
        var h = Ui.HBox(14, v);
        h.AddChild(Ui.Spacer());
        h.AddChild(Ui.Button("CANCELAR", Menu.CloseDialog, Ui.Variant.Secondary, 200, 64));
        h.AddChild(Ui.Button("DESPEDIR", async () =>
        {
            var r = await Menu.Call(Menu.Api.FireStaff(_leagueId, MyTeam!.Id, member.Id));
            Menu.CloseDialog();
            if (r != null) { Menu.Toast($"{StaffName(member)} despedido", MainMenu.ToastKind.Success); await Refresh(); }
        }, Ui.Variant.Danger, 200, 64));
        Menu.OpenDialog(v, 820, "Despedir");
    }

    // ---------- Mercado ----------

    private string _marketFilter = "ALL";

    private void BuildMarket()
    {
        var mine = MyTeam;
        var head = Ui.HBox(12, _body);
        head.AddChild(Ui.Expand(Ui.Title("Personal de la liga", 32)));
        foreach (var (id, label) in new[] { ("ALL", "Todos"), (StaffRole.RaceEngineer, "Ingenieros"), (StaffRole.DepartmentChief, "Jefes"), (StaffRole.PitCrew, "Pit crew") })
        {
            string f = id;
            head.AddChild(Ui.Chip(label, _marketFilter == id, () => { _marketFilter = f; Build(); }, 140));
        }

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
        Col("Nombre", 0, true); Col("Rol", 230); Col("País", 70); Col("Edad", 70); Col("Valoración", 140); Col("Media", 80); Col("Salario sugerido", 190); Col("Estado", 200); Col("", 180);

        var visible = _staff.Where(s => _marketFilter == "ALL" || s.Role == _marketFilter).OrderByDescending(Overall).ToList();
        if (visible.Count == 0) _body.AddChild(Ui.Paragraph("No hay personal disponible en esta categoría."));
        foreach (var s in visible)
        {
            bool isMine = mine != null && s.LeagueTeamId == mine.Id;
            bool free = s.LeagueTeamId == null;
            var r = Ui.Card(isMine ? new Color(Ui.Secondary, 0.1f) : Ui.Surface, null, 16, 8);
            var h = Ui.HBox(12, r);
            void Cell(Control c, float w) { c.CustomMinimumSize = new Vector2(w, c.CustomMinimumSize.Y); h.AddChild(c); }
            h.AddChild(Ui.Expand(Ui.Label(StaffName(s), 22, Ui.Text, Ui.Bold)));
            Cell(Ui.Label(RoleLabels[s.Role], 19, Ui.TextSecondary), 230);
            Cell(Ui.Label(Catalog(s)?.Country.Code ?? "—", 19, Ui.TextSecondary), 70);
            Cell(Ui.Label(StaffAge(s).ToString(), 19, Ui.TextSecondary), 70);
            var stars = new CenterContainer();
            stars.AddChild(Ui.Stars(Overall(s), 22));
            Cell(stars, 140);
            Cell(Ui.Label(Overall(s).ToString(), 24, Ui.Tone(Overall(s)), Ui.Black), 80);
            Cell(Ui.Label(Ui.Money(LocalGameApi.SuggestedWeeklySalary(Overall(s))), 19, Ui.TextSecondary), 190);
            var owner = TeamOfLeagueTeam(s.LeagueTeamId);
            Control status = free ? Ui.Label("AGENTE LIBRE", 17, Ui.Success, Ui.Bold)
                : isMine ? Ui.Label("TU EQUIPO", 17, Ui.Secondary, Ui.Bold)
                : owner != null ? Ui.TeamTag(owner.Branding.Abbreviation, owner.Branding.PrimaryColor, null, 19) : Ui.Label("OTRO EQUIPO", 17, Ui.TextMuted);
            var sc = Ui.HBox(0);
            sc.CustomMinimumSize = new Vector2(200, 50);
            status.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            sc.AddChild(status);
            h.AddChild(sc);
            var item = s;
            var action = free && mine != null
                ? Ui.Button("NEGOCIAR", () => OpenNegotiation(item), Ui.Variant.Primary, 180, 54)
                : (Control)new Control { CustomMinimumSize = new Vector2(180, 54) };
            h.AddChild(action);
            _body.AddChild(r);
        }
        _body.AddChild(Ui.Paragraph("El salario sugerido se calcula a partir de la media del miembro. Puedes ajustarlo al negociar.", 17, Ui.TextMuted));
    }

    // ---------- Negociación ----------

    private async void OpenNegotiation(LeagueStaffMarketItemResponse item)
    {
        var mine = MyTeam!;
        var negotiation = await Menu.Call(Menu.Api.OpenNegotiation(_leagueId, mine.Id, item.Id));
        if (negotiation == null) return;
        long salary = LocalGameApi.SuggestedWeeklySalary(Overall(item));
        int seasons = 1;
        var assignment = item.Role == StaffRole.DepartmentChief ? StaffAssignment.ForDepartment(Department.Aero) : StaffAssignment.ForDriver(1);
        int? lastScore = null;
        long? counter = null;
        int patience = negotiation.Patience;
        var takenSlots = _staff.Where(s => s.LeagueTeamId == mine.Id && s.Role == item.Role && s.Assignment != null).Select(s => s.Assignment!).ToList();

        var root = Ui.VBox(18);
        void Render()
        {
            Ui.Clear(root);
            var top = Ui.HBox(22, root);
            // Profile and stats.
            var left = Ui.VBox(10, top);
            left.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var who = Ui.HBox(14, left);
            who.AddChild(Ui.Badge(Ui.Initials(StaffName(item)), Ui.Tone(Overall(item)), 64));
            var wv = Ui.VBox(0, who);
            wv.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            wv.AddChild(Ui.Label(StaffName(item), 28, Ui.Text, Ui.Bold));
            wv.AddChild(Ui.Label($"{RoleLabels[item.Role]} · {StaffAge(item)} años · {Catalog(item)?.Country.Name}", 18, Ui.TextMuted));
            who.AddChild(Ui.Stars(Overall(item), 24));
            foreach (var key in LocalGameApi.StatOrder[item.Role])
                left.AddChild(StatRow(StatLabels[key], item.Stats.GetValueOrDefault(key), item.Stats.GetValueOrDefault(key)));

            // Offer.
            var right = Ui.VBox(12, top);
            right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            right.AddChild(Ui.Caption("Salario semanal", 16));
            var sh = Ui.HBox(10, right);
            sh.AddChild(Ui.Button("−", () => { salary = Math.Max(5000, salary - 5000); Render(); }, Ui.Variant.Secondary, 76, 64));
            sh.AddChild(Ui.Expand(Ui.Label(Ui.Money(salary), 34, Ui.Text, Ui.Black, HorizontalAlignment.Center)));
            sh.AddChild(Ui.Button("+", () => { salary += 5000; Render(); }, Ui.Variant.Secondary, 76, 64));
            right.AddChild(Ui.Label($"Nómina restante: {Ui.Money(mine.Finances.StaffPayroll.Remaining)}/sem", 17, salary > mine.Finances.StaffPayroll.Remaining ? Ui.Danger : Ui.TextMuted));
            right.AddChild(Ui.Caption("Temporadas", 16));
            var seas = Ui.HBox(10, right);
            for (int y = 1; y <= 3; y++)
            {
                int yy = y;
                seas.AddChild(Ui.Expand(Ui.Chip(y == 1 ? "1 TEMPORADA" : $"{y} TEMPORADAS", seasons == y, () => { seasons = yy; Render(); })));
            }
            right.AddChild(Ui.Caption("Puesto", 16));
            var slots = Ui.HBox(10, right);
            var options = item.Role == StaffRole.DepartmentChief
                ? Department.All.Select(StaffAssignment.ForDepartment).ToList()
                : new List<StaffAssignment> { StaffAssignment.ForDriver(1), StaffAssignment.ForDriver(2) };
            foreach (var o in options)
            {
                var opt = o;
                var chip = Ui.Chip(AssignmentLabel(o).ToUpperInvariant(), assignment.SameSlot(o), () => { assignment = opt; Render(); });
                chip.Disabled = takenSlots.Any(t => t.SameSlot(o));
                slots.AddChild(Ui.Expand(chip));
            }

            // Mood: patience and how close the last offer was.
            var mood = Ui.Card(Ui.Surface, null, 18, 12);
            var mv = Ui.VBox(8, mood);
            var mh = Ui.HBox(10, mv);
            mh.AddChild(Ui.Expand(Ui.Caption("Paciencia", 16)));
            for (int p = 0; p < LocalGameApi.NegotiationPatience; p++)
                mh.AddChild(new ColorRect { Color = p < patience ? Ui.Warning : new Color(1, 1, 1, 0.12f), CustomMinimumSize = new Vector2(34, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            if (lastScore is { } sc)
            {
                mv.AddChild(Ui.Label($"Última oferta: {sc}/100 (necesita {LocalGameApi.AcceptanceScore})", 19, sc >= 60 ? Ui.Warning : Ui.Danger, Ui.Bold));
                mv.AddChild(Ui.Meter(sc / 100.0, sc >= 60 ? Ui.Warning : Ui.Danger, 0, 10));
            }
            if (counter is { } c) mv.AddChild(Ui.Label($"Pide alrededor de {Ui.Money(c)}/sem", 19, Ui.Text));
            if (lastScore == null) mv.AddChild(Ui.Paragraph("Haz tu oferta. Cada propuesta rechazada le resta paciencia.", 17, Ui.TextMuted));
            root.AddChild(mood);

            var foot = Ui.HBox(14, root);
            foot.AddChild(Ui.Spacer());
            foot.AddChild(Ui.Button("CERRAR", Menu.CloseDialog, Ui.Variant.Secondary, 200, 68));
            foot.AddChild(Ui.Button("PROPONER CONTRATO", async () =>
            {
                var r = await Menu.Call(Menu.Api.Propose(_leagueId, mine.Id, negotiation.Id, new ProposalRequest { Salary = salary, Seasons = seasons, Assignment = assignment }));
                if (r == null) return;
                switch (r.Outcome.Kind)
                {
                    case "accepted":
                        Menu.CloseDialog();
                        Menu.Toast($"{StaffName(item)} ha firmado con tu equipo", MainMenu.ToastKind.Success);
                        await Refresh();
                        return;
                    case "broken":
                        Menu.CloseDialog();
                        Menu.Toast($"{StaffName(item)} ha roto las negociaciones", MainMenu.ToastKind.Error);
                        return;
                    default:
                        lastScore = r.Outcome.Score;
                        counter = r.Outcome.ExpectedWeeklySalary;
                        patience = r.Outcome.PatienceLeft ?? patience;
                        Render();
                        return;
                }
            }, Ui.Variant.Primary, 320, 68));
        }
        Render();
        Menu.OpenDialog(root, 1500, "Negociar contrato");
    }
}
