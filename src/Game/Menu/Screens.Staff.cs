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
        ("Ingeniería de pista", "Ingeniería", "Uno por piloto: la puesta a punto acota antes el reglaje en libres, la estrategia acierta con la lluvia y la química con su piloto da ritmo.", StaffRole.RaceEngineer),
        ("Departamentos técnicos", "Técnico", "Diseñan las piezas. Su fiabilidad hace que se desgasten menos y un gran líder deja llevar un diseño más a la vez.", StaffRole.DepartmentChief),
        ("Pit crew", "Boxes", "El tiempo parado en boxes (velocidad), las paradas lentas (consistencia), las desastrosas (compostura) y la doble parada (equipo).", StaffRole.PitCrew),
    };

    private StaffMemberResponse? Catalog(LeagueStaffMarketItemResponse s) => LocalGameApi.StaffCatalog().FirstOrDefault(c => c.Id == s.StaffId);
    private string StaffName(LeagueStaffMarketItemResponse s) => Catalog(s) is { } c ? $"{c.FirstName} {c.LastName}" : "Miembro";
    private int StaffAge(LeagueStaffMarketItemResponse s) => Catalog(s) is { } c && c.DateOfBirth.Length >= 4 ? DateTime.UtcNow.Year - int.Parse(c.DateOfBirth[..4]) : 0;
    private static int Overall(LeagueStaffMarketItemResponse s) => LocalGameApi.StaffOverall(s.Role, s.Stats);

    private static string AssignmentLabel(LeagueStaffMarketItemResponse m) => m.Role == StaffRole.PitCrew && m.Assignment != null ? "Todo el equipo" : AssignmentLabel(m.Assignment);

    private static string AssignmentLabel(StaffAssignment? a) => a == null ? "—"
        : a.Kind == "driver" ? $"Piloto {a.DriverSlot}" : DepartmentLabels.GetValueOrDefault(a.Department ?? "", a.Department ?? "");

    // ---------- Personal ----------

    /// <summary>
    /// Personal: the payroll on top and the three departments as rows of seats, empty seats leading to the
    /// market (the drivers have their own page, Pilotos).
    /// </summary>
    private void BuildPersonal()
    {
        var mine = MyTeam;
        if (mine == null) { _body.AddChild(Ui.Paragraph("No se ha encontrado la escudería asignada a tu usuario.")); return; }
        var myStaff = _staff.Where(s => s.LeagueTeamId == mine.Id).ToList();
        var payroll = mine.Finances.StaffPayroll;
        int seats = Departments.Sum(d => LocalGameApi.MaxSlots(d.Role));

        var header = Ui.HBox(18, _body);
        var hl = Ui.Expand(Ui.VBox(2));
        header.AddChild(hl);
        hl.AddChild(Ui.Title("Personal", 34));
        hl.AddChild(Ui.Label($"{myStaff.Count} de {seats} puestos cubiertos · los pilotos están en Equipo › Pilotos", 19, Ui.TextSecondary));
        var pc = Ui.Card(Ui.Surface, null, 20, 10);
        pc.CustomMinimumSize = new Vector2(620, 0);
        var pv = Ui.VBox(4, pc);
        double usage = payroll.Available > 0 ? (double)payroll.Committed / payroll.Available : 0;
        var ph = Ui.HBox(10, pv);
        ph.AddChild(Ui.Expand(Ui.Caption("Nómina semanal", 15)));
        ph.AddChild(Ui.Label($"{Ui.Money(payroll.Committed)} de {Ui.Money(payroll.Available)}", 20, Ui.Text, Ui.Bold));
        pv.AddChild(Ui.Meter(usage, usage > 0.9 ? Ui.Danger : Ui.Secondary, 0, 12));
        header.AddChild(pc);

        var deps = Ui.HBox(16, _body);
        foreach (var dep in Departments)
        {
            var members = myStaff.Where(s => s.Role == dep.Role).ToList();
            int max = LocalGameApi.MaxSlots(dep.Role);
            var card = Ui.Card(Ui.Panel, Ui.Border, 20, 14);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            deps.AddChild(card);
            var v = Ui.VBox(10, card);
            var head = Ui.HBox(10, v);
            var ht = Ui.Expand(Ui.VBox(0));
            head.AddChild(ht);
            ht.AddChild(Ui.Label(dep.Title, 23, Ui.Text, Ui.Bold));
            ht.AddChild(Ui.Paragraph(dep.Description, 15, Ui.TextMuted));
            head.AddChild(Ui.Label($"{members.Count}/{max}", 24, members.Count == max ? Ui.Success : Ui.Warning, Ui.Black));
            for (int i = 0; i < max; i++)
                v.AddChild(i < members.Count ? StaffSeat(members[i]) : EmptySeat(dep.Role));
        }
        BuildWeekendPlan(mine);
    }

    /// <summary>The weekend decisions: what the pit crew does (train, normal, rest; its tiredness) and what the
    /// chiefs work on (the current car or, once it is known, the next era's).</summary>
    private void BuildWeekendPlan(LeagueTeamResponse mine)
    {
        var row = Ui.HBox(16, _body);
        var pitCard = Ui.Card(Ui.Panel, Ui.Border, 20, 14);
        pitCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(pitCard);
        var pv = Ui.VBox(10, pitCard);
        var ph = Ui.HBox(10, pv);
        ph.AddChild(Ui.Expand(Ui.Label("Pit crew este fin de semana", 23, Ui.Text, Ui.Bold)));
        double fatigue = mine.PitFatigue;
        ph.AddChild(Ui.Label($"Cansancio {fatigue:P0}", 18, fatigue > 0.6 ? Ui.Danger : fatigue > 0.3 ? Ui.Warning : Ui.Success, Ui.Bold));
        pv.AddChild(Ui.Meter(fatigue, fatigue > 0.6 ? Ui.Danger : fatigue > 0.3 ? Ui.Warning : Ui.Success, 0, 10));
        var pc = Ui.HBox(10, pv);
        foreach (var (plan, label) in new[] { (WeekendPlan.Train, "ENTRENAR"), (WeekendPlan.Normal, "NORMAL"), (WeekendPlan.Rest, "DESCANSAR") })
        {
            string p = plan;
            pc.AddChild(Ui.Chip(label, mine.PitPlan == plan, () => SetPlan(new WeekendPlanRequest { PitPlan = p }), 170));
        }
        pv.AddChild(Ui.Paragraph(mine.PitPlan switch
        {
            WeekendPlan.Train => "Ensayan paradas todo el fin de semana: más rápidos el domingo, pero acaban más cansados (y cansados fallan más).",
            WeekendPlan.Rest => "Descansan: pierden algo de ritmo en las paradas, pero recuperan mucho cansancio.",
            _ => "Rutina habitual: recuperan un poco de cansancio.",
        }, 15, Ui.TextMuted));

        var chiefCard = Ui.Card(Ui.Panel, Ui.Border, 20, 14);
        chiefCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(chiefCard);
        var cv = Ui.VBox(10, chiefCard);
        cv.AddChild(Ui.Label("Los jefes trabajan en", 23, Ui.Text, Ui.Bold));
        bool nextKnown = _league?.NextEraId != null;
        var cc = Ui.HBox(10, cv);
        cc.AddChild(Ui.Chip("COCHE ACTUAL", mine.ChiefFocus != WeekendPlan.NextEra, () => SetPlan(new WeekendPlanRequest { ChiefFocus = WeekendPlan.Current }), 220));
        if (nextKnown)
            cc.AddChild(Ui.Chip("PRÓXIMA ERA", mine.ChiefFocus == WeekendPlan.NextEra, () => SetPlan(new WeekendPlanRequest { ChiefFocus = WeekendPlan.NextEra }), 220));
        cv.AddChild(Ui.Paragraph(!nextKnown
            ? "Cuando se vote la próxima era podrás poner a los jefes a preparar su coche."
            : mine.ChiefFocus == WeekendPlan.NextEra
                ? "Tras cada carrera cada jefe suma trabajo de transición gratis a su departamento (más con buen liderazgo), pero los diseños actuales van a mitad de velocidad."
                : "Los diseños del coche actual avanzan a toda velocidad.", 15, Ui.TextMuted));
    }

    private async void SetPlan(WeekendPlanRequest req)
    {
        if (MyTeam is not { } mine) return;
        if (await Menu.Call(Menu.Api.SetWeekendPlan(_leagueId, mine.Id, req)) != null) await Refresh();
    }

    /// <summary>Races an engineer has done with the driver he works with now (0 after a change of driver).</summary>
    private int ChemistryRaces(LeagueStaffMarketItemResponse m)
    {
        if (m.Role != StaffRole.RaceEngineer || m.Assignment?.DriverSlot is not { } slot) return 0;
        var team = _leagueTeams.FirstOrDefault(t => t.Id == m.LeagueTeamId);
        return team != null && team.DriverIds.Count >= slot && team.DriverIds[slot - 1] == m.ChemistryDriver ? m.ChemistryRaces : 0;
    }

    /// <summary>A member's traits as small coloured tags (red for the bad ones).</summary>
    private static Control? TraitTags(LeagueStaffMarketItemResponse m, int size = 16)
    {
        var traits = m.Traits.Select(StaffTraits.Get).Where(t => t != null).ToList();
        if (traits.Count == 0) return null;
        var flow = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        flow.AddThemeConstantOverride("h_separation", 6);
        flow.AddThemeConstantOverride("v_separation", 4);
        foreach (var t in traits)
        {
            var color = t!.Negative ? Ui.Danger : Ui.Secondary;
            var c = Ui.Card(new Color(color, 0.12f), new Color(color, 0.5f), 10, 3);
            c.AddChild(Ui.Label(t.Name, size, color, Ui.Bold));
            flow.AddChild(c);
        }
        return flow;
    }

    /// <summary>A member in detail: stats, traits with what they do, and an engineer's chemistry with his driver.</summary>
    private void OpenStaffDetail(LeagueStaffMarketItemResponse m)
    {
        var v = Ui.VBox(12);
        v.AddChild(Ui.Label($"{RoleLabels[m.Role]} · {AssignmentLabel(m)}", 18, Ui.TextMuted));
        foreach (var k in LocalGameApi.StatOrder[m.Role])
            v.AddChild(StatRow(StatLabels[k], m.Stats.GetValueOrDefault(k), m.Stats.GetValueOrDefault(k)));
        if (m.Role == StaffRole.RaceEngineer)
        {
            int races = ChemistryRaces(m);
            double chem = LocalGameApi.Chemistry(races, m.Traits);
            v.AddChild(StatRow("Química", (int)Math.Round(chem * 100), chem * 100));
            v.AddChild(Ui.Paragraph(races > 0
                ? $"{races} carreras con su piloto. Si le cambias de piloto, la química empieza de cero."
                : "Todavía no ha corrido con su piloto: la química crece carrera a carrera.", 15, Ui.TextMuted));
        }
        if (m.Role == StaffRole.PitCrew)
        {
            var crew = new Simulation.CarCrew { PitSpeed = m.Stats.GetValueOrDefault("speed"), Traits = StaffTraits.Crew(m.Traits) };
            v.AddChild(Ui.Paragraph($"Parada limpia: unos {crew.StationarySeconds(0.99, 0.5, 0, false, false):0.0} s parado (descansado y sin entrenar).", 15, Ui.TextMuted));
        }
        var traits = m.Traits.Select(StaffTraits.Get).Where(t => t != null).ToList();
        if (traits.Count == 0) v.AddChild(Ui.Paragraph("Sin rasgos especiales.", 16, Ui.TextMuted));
        foreach (var t in traits)
        {
            var h = Ui.HBox(10, v);
            var tag = Ui.Label(t!.Name, 18, t.Negative ? Ui.Danger : Ui.Secondary, Ui.Bold);
            tag.CustomMinimumSize = new Vector2(220, 0);
            h.AddChild(tag);
            h.AddChild(Ui.Expand(Ui.Paragraph(t.Description, 16, Ui.TextSecondary)));
        }
        Menu.OpenDialog(v, 820, StaffName(m));
    }

    /// <summary>A filled seat: initials in the member's tone, name, where they work, rating, fire.</summary>
    private Control StaffSeat(LeagueStaffMarketItemResponse m)
    {
        int ovr = Overall(m);
        var r = Ui.Card(Ui.Surface, new Color(Ui.Tone(ovr), 0.35f), 12, 8);
        var h = Ui.HBox(12, r);
        h.AddChild(Ui.Badge(Ui.Initials(StaffName(m)), Ui.Tone(ovr), 52));
        var info = Ui.Expand(Ui.VBox(0));
        h.AddChild(info);
        info.AddChild(Ui.Label(StaffName(m), 20, Ui.Text, Ui.Bold));
        string chem = ChemistryRaces(m) > 0 ? $" · química {LocalGameApi.Chemistry(ChemistryRaces(m), m.Traits):P0}" : "";
        info.AddChild(Ui.Label($"{AssignmentLabel(m)} · {Ui.Money(m.Contract?.Salary ?? 0)}/sem{chem}", 15, Ui.TextMuted));
        if (TraitTags(m) is { } tags) info.AddChild(tags);
        var rv = Ui.VBox(0, h);
        rv.AddChild(Ui.Label(ovr.ToString(), 28, Ui.Tone(ovr), Ui.Black, HorizontalAlignment.Right));
        rv.AddChild(Ui.Stars(ovr, 14));
        var member = m;
        h.AddChild(Ui.Button("i", () => OpenStaffDetail(member), Ui.Variant.Ghost, 52, 52));
        h.AddChild(Ui.Button("×", () => ConfirmFire(member), Ui.Variant.Ghost, 52, 52));
        return r;
    }

    /// <summary>An empty seat: a dashed slot that opens the market on that role.</summary>
    private Control EmptySeat(string role)
    {
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 72) };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var box = Ui.Box(st == "hover" ? new Color(1, 1, 1, 0.06f) : new Color(1, 1, 1, 0.02f), 10, 0, 0, new Color(1, 1, 1, st == "hover" ? 0.35f : 0.18f), 2);
            b.AddThemeStyleboxOverride(st, box);
        }
        b.Text = "+  PUESTO LIBRE · FICHAR";
        b.AddThemeFontOverride("font", Ui.Bold);
        b.AddThemeFontSizeOverride("font_size", 18);
        b.AddThemeColorOverride("font_color", Ui.TextSecondary);
        b.Pressed += () => { _marketFilter = role; Go(Page.Market); };
        return b;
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

        var visible = _staff.Where(s => _marketFilter == "ALL" || s.Role == _marketFilter).OrderByDescending(s => s.LeagueTeamId == null).ThenByDescending(Overall).ToList();
        if (visible.Count == 0) _body.AddChild(Ui.Paragraph("No hay personal disponible en esta categoría."));
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        _body.AddChild(grid);
        foreach (var s in visible) grid.AddChild(StaffCard(s, mine));
        _body.AddChild(Ui.Paragraph("El salario sugerido se calcula a partir de la media del miembro. Puedes ajustarlo al negociar.", 17, Ui.TextMuted));
    }

    /// <summary>A member of the market as a card: initials, name, role, rating and stars, salary, owner or NEGOCIAR.</summary>
    private Control StaffCard(LeagueStaffMarketItemResponse s, LeagueTeamResponse? mine)
    {
        bool isMine = mine != null && s.LeagueTeamId == mine.Id;
        bool free = s.LeagueTeamId == null;
        int ovr = Overall(s);
        var card = Ui.Card(isMine ? new Color(Ui.Secondary, 0.1f) : Ui.Panel, isMine ? new Color(Ui.Secondary, 0.6f) : free ? Ui.Border : new Color(1, 1, 1, 0.04f), 18, 12);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        if (!free && !isMine) card.Modulate = new Color(1, 1, 1, 0.6f);
        var v = Ui.VBox(8, card);
        var h = Ui.HBox(12, v);
        h.AddChild(Ui.Badge(Ui.Initials(StaffName(s)), Ui.Tone(ovr), 58));
        var info = Ui.Expand(Ui.VBox(0));
        h.AddChild(info);
        info.AddChild(Ui.Label(StaffName(s), 21, Ui.Text, Ui.Bold));
        info.AddChild(Ui.Label($"{RoleLabels[s.Role]} · {Catalog(s)?.Country.Code ?? "—"} · {StaffAge(s)} años", 15, Ui.TextMuted));
        var rv = Ui.VBox(0, h);
        rv.AddChild(Ui.Label(ovr.ToString(), 34, Ui.Tone(ovr), Ui.Black, HorizontalAlignment.Right));
        rv.AddChild(Ui.Stars(ovr, 15));
        var keys = LocalGameApi.StatOrder[s.Role].OrderByDescending(k => s.Stats.GetValueOrDefault(k)).Take(2);
        v.AddChild(Ui.Label("Destaca en " + string.Join(" y ", keys.Select(k => $"{StatLabels[k].ToLowerInvariant()} ({s.Stats.GetValueOrDefault(k)})")), 15, Ui.TextSecondary));
        if (TraitTags(s) is { } tags) v.AddChild(tags);
        var foot = Ui.HBox(10, v);
        var owner = TeamOfLeagueTeam(s.LeagueTeamId);
        if (free)
        {
            var sv = Ui.Expand(Ui.VBox(0));
            foot.AddChild(sv);
            sv.AddChild(Ui.Label("Pide unos", 13, Ui.TextMuted));
            sv.AddChild(Ui.Label($"{Ui.Money(LocalGameApi.SuggestedWeeklySalary(ovr))}/sem", 19, Ui.Text, Ui.Bold));
            if (mine != null) foot.AddChild(Ui.Button("NEGOCIAR", () => OpenNegotiation(s), Ui.Variant.Primary, 170, 52));
        }
        else if (isMine) foot.AddChild(Ui.Label($"EN TU EQUIPO · {AssignmentLabel(s)}", 16, Ui.Secondary, Ui.Bold));
        else if (owner != null) foot.AddChild(Ui.TeamTag(owner.Branding.Abbreviation, owner.Branding.PrimaryColor, owner.Name, 17));
        var who = s;
        foot.AddChild(Ui.Button("i", () => OpenStaffDetail(who), Ui.Variant.Ghost, 52, 52));
        return card;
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
                : item.Role == StaffRole.PitCrew ? new List<StaffAssignment> { StaffAssignment.ForDriver(1) }
                : new List<StaffAssignment> { StaffAssignment.ForDriver(1), StaffAssignment.ForDriver(2) };
            foreach (var o in options)
            {
                var opt = o;
                var chip = Ui.Chip(item.Role == StaffRole.PitCrew ? "TODO EL EQUIPO" : AssignmentLabel(o).ToUpperInvariant(), assignment.SameSlot(o), () => { assignment = opt; Render(); });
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
