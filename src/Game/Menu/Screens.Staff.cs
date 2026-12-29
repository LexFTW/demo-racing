using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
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

    private static readonly Dictionary<string, string> SpecialtyShort = new()
    {
        [Department.Aero] = "Aero", [Department.Chassis] = "Chasis", [Department.Powertrain] = "Motor",
    };

    /// <summary>A chief's specialties, short ("Aero + Chasis"); null for other roles.</summary>
    private string? StaffSpecialties(LeagueStaffMarketItemResponse s) =>
        s.Role == StaffRole.DepartmentChief && Catalog(s)?.Specialties is { Count: > 0 } sp ? string.Join(" + ", sp.Select(d => SpecialtyShort.GetValueOrDefault(d, d))) : null;

    /// <summary>The line under a member's name: role (for chiefs, their specialties) · country · age.</summary>
    private string StaffSubtitle(LeagueStaffMarketItemResponse s) =>
        $"{(StaffSpecialties(s) is { } sp ? "Jefe · " + sp : RoleLabels[s.Role])} · {Catalog(s)?.Country.Code ?? "—"} · {StaffAge(s)} años";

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
        hl.AddChild(Ui.Label($"{myStaff.Count} de {seats} puestos cubiertos · cada piloto con su ingeniero, la fábrica y el box", 19, Ui.TextSecondary));
        var pc = Ui.Card(Ui.Surface, null, 20, 10);
        pc.CustomMinimumSize = new Vector2(620, 0);
        var pv = Ui.VBox(4, pc);
        double usage = payroll.Available > 0 ? (double)payroll.Committed / payroll.Available : 0;
        var ph = Ui.HBox(10, pv);
        ph.AddChild(Ui.Expand(Ui.Caption("Nómina semanal", 15)));
        ph.AddChild(Ui.Label($"{Ui.Money(payroll.Committed)} de {Ui.Money(payroll.Available)}", 20, Ui.Text, Ui.Bold));
        pv.AddChild(Ui.Meter(usage, usage > 0.9 ? Ui.Danger : Ui.Secondary, 0, 12));
        header.AddChild(pc);

        // The org chart: each driver with his race engineer, then the factory chiefs and the pit crew.
        var team = Teams.All.FirstOrDefault(t => t.Id == mine.TeamId);
        var color = team != null ? new Color(team.Color) : Ui.Secondary;
        var pairs = Ui.HBox(16, _body);
        foreach (int slot in new[] { 1, 2 })
            pairs.AddChild(DriverPair(mine, slot, color, myStaff));

        var factory = Ui.HBox(14, _body);
        foreach (var dept in Department.All)
        {
            var chief = myStaff.FirstOrDefault(m => m.Role == StaffRole.DepartmentChief && m.Assignment?.Department == dept);
            factory.AddChild(StaffTile(DepartmentLabels[dept], chief, StaffRole.DepartmentChief, chief != null ? ChiefEffect(chief) : ("Sin jefe: las piezas se desgastan un 35 % más", Ui.Danger)));
        }
        var pit = myStaff.FirstOrDefault(m => m.Role == StaffRole.PitCrew);
        factory.AddChild(StaffTile("Pit crew", pit, StaffRole.PitCrew, pit != null ? PitEffect(pit, mine) : ("Sin pit crew: paradas lentas y fallos", Ui.Danger)));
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
        if (StaffSpecialties(m) is { } sp)
        {
            v.AddChild(Ui.Label($"Especialidad: {sp}", 19, Ui.Secondary, Ui.Bold));
            v.AddChild(Ui.Paragraph($"En su especialidad rinde más (+{LocalGameApi.SpecialtyBonus} en diseño, innovación y fiabilidad); en otro departamento, menos (−{LocalGameApi.OffSpecialtyPenalty} en diseño e innovación).", 15, Ui.TextMuted));
        }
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

    // ---------- Organigrama ----------

    /// <summary>A driver and his race engineer: the photo over the team colour, their chemistry, and the
    /// engineer (or the seat to sign one) with what he brings to the car.</summary>
    private Control DriverPair(LeagueTeamResponse mine, int slot, Color color, List<LeagueStaffMarketItemResponse> myStaff)
    {
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        card.AddThemeStyleboxOverride("panel", Ui.Box(new Color(0.09f, 0.1f, 0.13f, 0.97f), 12, 0, 0, new Color(color, 0.55f), 2));
        var h = Ui.HBox(0, card);

        string? driverId = mine.DriverIds.Count >= slot ? mine.DriverIds[slot - 1] : null;
        var d = _drivers.FirstOrDefault(x => x.DriverId == driverId);
        var photoBox = new Control { CustomMinimumSize = new Vector2(150, 190), ClipContents = true };
        h.AddChild(photoBox);
        var glow = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Gradient = new Gradient { Colors = new[] { new Color(color, 0.8f), new Color(color.Darkened(0.6f), 0.0f) }, Offsets = new[] { 0f, 1f } },
                Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.8f), FillTo = new Vector2(0.5f, 0f), Width = 128, Height = 128,
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
        };
        glow.SetAnchorsPreset(LayoutPreset.FullRect);
        photoBox.AddChild(glow);
        string fullName = d != null ? $"{d.Identity.FirstName} {d.Identity.LastName}" : "";
        var domain = d != null ? Drivers.All.FirstOrDefault(x => x.Key == d.DriverId || x.RosterId == d.DriverId) : null;
        if (d != null && DriverArt.Portrait(domain?.RosterId ?? d.DriverId, mine.TeamId, fullName) is { } photo)
        {
            var img = new TextureRect { Texture = photo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
            img.SetAnchorsPreset(LayoutPreset.FullRect);
            img.OffsetTop = 8;
            photoBox.AddChild(img);
        }
        else
        {
            var ini = Ui.Label(d != null ? Ui.Initials(fullName) : "?", 60, new Color(1, 1, 1, 0.5f), Ui.Black, HorizontalAlignment.Center);
            ini.SetAnchorsPreset(LayoutPreset.FullRect);
            ini.VerticalAlignment = VerticalAlignment.Center;
            photoBox.AddChild(ini);
        }

        var right = Ui.Card(new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), 16, 12);
        right.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(right);
        var v = Ui.VBox(6, right);
        var top = Ui.HBox(10, v);
        var nameCol = Ui.Expand(Ui.VBox(0));
        top.AddChild(nameCol);
        nameCol.AddChild(Ui.Caption($"Piloto {slot}", 15));
        var last = Ui.Label(d != null ? d.Identity.LastName.ToUpperInvariant() : "SIN PILOTO", 28, Ui.Text, Ui.Black);
        last.ClipText = true;
        nameCol.AddChild(last);
        if (d != null) top.AddChild(Ui.Label(LocalGameApi.RaceOverall(d).ToString(), 34, Ui.Tone((LocalGameApi.RaceOverall(d) - 60) * 3), Ui.Black, HorizontalAlignment.Right));

        var eng = myStaff.FirstOrDefault(m => m.Role == StaffRole.RaceEngineer && m.Assignment?.DriverSlot == slot);
        // The link between them: chemistry.
        var chemRow = Ui.HBox(10, v);
        int races = eng != null ? ChemistryRaces(eng) : 0;
        double chem = eng != null ? LocalGameApi.Chemistry(races, eng.Traits) : 0;
        chemRow.AddChild(Ui.Label("⟷ QUÍMICA", 15, Ui.TextMuted, Ui.Bold));
        var meter = Ui.Meter(chem, chem >= 0.7 ? Ui.Success : chem >= 0.3 ? Ui.Warning : Ui.TextMuted, 0, 10);
        meter.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        meter.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        chemRow.AddChild(meter);
        chemRow.AddChild(Ui.Label(eng == null ? "—" : $"{chem:P0} · {races} GP", 16, Ui.Text, Ui.Bold));

        if (eng == null)
        {
            var seat = EmptySeat(StaffRole.RaceEngineer);
            seat.CustomMinimumSize = new Vector2(0, 64);
            v.AddChild(seat);
            v.AddChild(Ui.Paragraph("Sin ingeniero el reglaje cuesta más de encontrar y la lluvia se lee tarde.", 14, Ui.Danger));
            return card;
        }
        v.AddChild(MemberRow(eng, 44));
        var crew = new Simulation.CarCrew { Setup = eng.Stats.GetValueOrDefault("setup"), Strategy = eng.Stats.GetValueOrDefault("strategy"), Traits = StaffTraits.Crew(eng.Traits) };
        double width = crew.SetupWidth;
        double bold = crew.WeatherBoldness;
        double pace = (crew with { Chemistry = chem }).ChemistryPace * 100 - 100;
        var effect = Ui.Label($"Zona de reglaje {width:0.00}x · lluvia {(bold < 0.95 ? "la canta antes" : bold > 1.05 ? "la canta tarde" : "a tiempo")} · "
            + (pace > 0.005 ? $"ritmo +{pace:0.00} %" : "la química sube cada GP"), 15, width <= 1 ? Ui.Success : Ui.Warning);
        effect.ClipText = true;
        v.AddChild(effect);
        return card;
    }

    /// <summary>A member in one line: initials, name, rating and stars, traits, and the i / × buttons.</summary>
    private Control MemberRow(LeagueStaffMarketItemResponse m, float badge = 48)
    {
        int ovr = Overall(m);
        var h = Ui.HBox(10);
        h.AddChild(Ui.Badge(Ui.Initials(StaffName(m)), Ui.Tone(ovr), badge));
        var info = Ui.Expand(Ui.VBox(0));
        h.AddChild(info);
        var nameRow = Ui.HBox(8, info);
        var name = Ui.Label(StaffName(m), 19, Ui.Text, Ui.Bold);
        name.ClipText = true;
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        nameRow.AddChild(name);
        nameRow.AddChild(Ui.Label(ovr.ToString(), 22, Ui.Tone(ovr), Ui.Black));
        var keys = LocalGameApi.StatOrder[m.Role].Take(2);
        var statsLine = Ui.Label(string.Join(" · ", keys.Select(k => $"{StatLabels[k].Replace("Fiabilidad", "Fiab.").Replace("Consistencia", "Cons.").Replace("Puesta a punto", "Reglaje")} {m.Stats.GetValueOrDefault(k)}")) + $" · {Ui.Money(m.Contract?.Salary ?? 0)}/sem", 14, Ui.TextMuted);
        statsLine.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        statsLine.ClipText = true;
        info.AddChild(statsLine);
        if (TraitTags(m, 14) is { } tags) info.AddChild(tags);
        var member = m;
        h.AddChild(Ui.Button("i", () => OpenStaffDetail(member), Ui.Variant.Ghost, 46, 46));
        h.AddChild(Ui.Button("×", () => ConfirmFire(member), Ui.Variant.Ghost, 46, 46));
        return h;
    }

    /// <summary>A factory or pit-lane post: its title, the member (or the seat to sign one) and what it does.</summary>
    private Control StaffTile(string title, LeagueStaffMarketItemResponse? m, string role, (string Text, Color Color) effect)
    {
        var card = Ui.Card(Ui.Panel, m != null ? new Color(Ui.Tone(Overall(m)), 0.35f) : Ui.Border, 14, 12);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var v = Ui.VBox(8, card);
        var head = Ui.HBox(8, v);
        head.AddChild(Ui.Expand(Ui.Caption(title, 15)));
        if (m != null) head.AddChild(Ui.Stars(Overall(m), 13));
        if (m == null)
        {
            var seat = (Button)EmptySeat(role);
            seat.CustomMinimumSize = new Vector2(0, 64);
            seat.Text = "+  FICHAR";
            v.AddChild(seat);
        }
        else v.AddChild(MemberRow(m, 42));
        v.AddChild(Ui.Paragraph(effect.Text, 14, effect.Color));
        return card;
    }

    /// <summary>A chief's mark on the car: how fast his department's parts wear (as the league computes it).</summary>
    private static (string, Color) ChiefEffect(LeagueStaffMarketItemResponse m)
    {
        double wear = (1.3 - 0.55 * m.Stats.GetValueOrDefault("reliability") / 100.0) * (m.Traits.Contains("CUIDADOSO") ? 0.85 : 1);
        string extra = m.Traits.Contains("AMBICIOSO") || m.Stats.GetValueOrDefault("leadership") >= 80 ? " · +1 diseño a la vez" : "";
        int pct = (int)Math.Round((wear - 1) * 100);
        // Out of his specialty he designs worse: say so where you see the department.
        if (m.Assignment?.Department is { } dept && !LocalGameApi.KnowsDepartment(m.StaffId, dept))
            return ($"Fuera de su especialidad: diseña peor · desgaste {(pct > 0 ? "+" : "")}{pct} %", Ui.Danger);
        return ($"Desgaste de piezas {(pct > 0 ? "+" : "")}{pct} %{extra}", pct <= 0 ? Ui.Success : Ui.Warning);
    }

    /// <summary>The pit crew's clean stop this weekend (the plan and tiredness count) and how tired they are.</summary>
    private static (string, Color) PitEffect(LeagueStaffMarketItemResponse m, LeagueTeamResponse mine)
    {
        var crew = new Simulation.CarCrew
        {
            PitSpeed = m.Stats.GetValueOrDefault("speed") - (mine.PitPlan == WeekendPlan.Rest ? 5 : 0),
            Fatigue = mine.PitFatigue, Training = mine.PitPlan == WeekendPlan.Train, Traits = StaffTraits.Crew(m.Traits),
        };
        double t = crew.StationarySeconds(0.99, 0.5, 0, false, false);
        return ($"Parada limpia {t:0.0} s · cansancio {mine.PitFatigue:P0}", t < 2.6 ? Ui.Success : t < 3 ? Ui.Warning : Ui.Danger);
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
    /// <summary>Only the members nobody has signed (default), or everyone (the rivals' staff dimmed).</summary>
    private bool _marketFreeOnly = true;

    /// <summary>
    /// The staff market, like the driver auction: role filters with counts and «Solo libres», cards or list
    /// (icon button), cards in as many ~420 px columns as fit. Each member shows one status line and one
    /// button; tapping the card opens everything about him (stats, traits).
    /// </summary>
    private void BuildMarket()
    {
        var mine = MyTeam;
        bool list = ListMode("staff");
        var head = Ui.HBox(10, _body);
        bool Shown(LeagueStaffMarketItemResponse s) => !_marketFreeOnly || s.LeagueTeamId == null;
        foreach (var (id, label) in new[] { ("ALL", "Todos"), (StaffRole.RaceEngineer, "Ingenieros"), (StaffRole.DepartmentChief, "Jefes"), (StaffRole.PitCrew, "Pit crew") })
        {
            string f = id;
            int n = _staff.Count(s => Shown(s) && (id == "ALL" || s.Role == id));
            head.AddChild(Ui.Chip($"{label}  {n}", _marketFilter == id, () => { _marketFilter = f; Build(); }));
        }
        head.AddChild(Ui.Expand(new Control { MouseFilter = MouseFilterEnum.Ignore }));
        head.AddChild(Ui.Chip("Solo libres", _marketFreeOnly, () => { _marketFreeOnly = !_marketFreeOnly; Build(); }));
        head.AddChild(ViewToggle("staff"));
        // Nobody waits 12 hours to try the game: test leagues end the open auctions by hand.
        int bidding = _staffAuctions.Values.Count(a => a.Phase == "BIDDING" && a.Managers > 0);
        if (bidding > 0 && CanHurry)
        {
            var hurry = Ui.HBox(14, _body);
            hurry.AddChild(Ui.Expand(Ui.Paragraph($"Liga de pruebas: {bidding} subasta{(bidding == 1 ? "" : "s")} con pujas de jugadores. Al cerrar, negocia el que vaya ganando.", 18, Ui.TextSecondary)));
            hurry.AddChild(Ui.Button("CERRAR SUBASTAS  ›", () => HurryAuction(null), Ui.Variant.Secondary, 300, 60));
        }

        var visible = _staff.Where(s => Shown(s) && (_marketFilter == "ALL" || s.Role == _marketFilter))
            .OrderByDescending(s => s.LeagueTeamId == null).ThenByDescending(Overall).ToList();
        if (visible.Count == 0) { _body.AddChild(Ui.Paragraph("No hay personal disponible en esta categoría.", 20, Ui.TextMuted)); return; }
        var grid = new GridContainer { Columns = list ? 1 : 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", list ? 6 : 10);
        _body.AddChild(grid);
        foreach (var s in visible) grid.AddChild(list ? StaffRow(s, mine) : StaffCard(s, mine));
        if (!list)
            grid.Resized += () =>
            {
                int cols = Math.Max(1, (int)((grid.Size.X + 10) / (520 + 10)));
                if (grid.Columns != cols) grid.Columns = cols;
            };
    }

    /// <summary>A member's status: his auction (top bid, whose turn), who has him, or what he asks; and a second short line.</summary>
    private (string Main, string? Sub, Color Color) StaffStatus(LeagueStaffMarketItemResponse s, LeagueTeamResponse? mine)
    {
        if (mine != null && s.LeagueTeamId == mine.Id) return ("En tu equipo", AssignmentLabel(s), Ui.Secondary);
        if (s.LeagueTeamId != null) return (TeamOfLeagueTeam(s.LeagueTeamId)?.Name ?? "Otro equipo", null, Ui.TextMuted);
        var a = _staffAuctions.GetValueOrDefault(s.Id);
        string asks = $"pide {Ui.Money(LocalGameApi.SuggestedWeeklySalary(Overall(s)))}/sem";
        switch (a?.Phase)
        {
            case "BIDDING":
                bool topMine = mine != null && a.TopTeamId == mine.Id;
                return ($"{Ui.Money(a.TopBid ?? 0)} · {(topMine ? "TÚ" : TeamOfLeagueTeam(a.TopTeamId)?.Branding.Abbreviation ?? "—")}", $"acaba en {Lasts(a.EndsInSeconds ?? 0)}", topMine ? Ui.Success : Ui.Warning);
            case "TURNS":
                bool myTurn = mine != null && a.CurrentTeamId == mine.Id;
                return (myTurn ? "Tu turno" : $"Negocia {TeamOfLeagueTeam(a.CurrentTeamId)?.Branding.Abbreviation ?? "—"}", asks, myTurn ? Ui.Success : Ui.TextSecondary);
            case "OPEN":
                return ("Libre", asks, Ui.TextSecondary);
            default:
                return ($"Desde {Ui.Money(a?.MinBid ?? LocalGameApi.StaffMinBid(s))}", asks, Ui.Text);
        }
    }

    /// <summary>The one button of a free member: PUJAR, NEGOCIAR on your turn, TURNOS while others negotiate.</summary>
    private Button? StaffAction(LeagueStaffMarketItemResponse s, LeagueTeamResponse? mine, float width, float height)
    {
        if (mine == null || s.LeagueTeamId != null) return null;
        var a = _staffAuctions.GetValueOrDefault(s.Id);
        bool negotiate = a?.Phase == "OPEN" || a?.Phase == "TURNS" && a.CurrentTeamId == mine.Id;
        if (negotiate) return Ui.Button("NEGOCIAR", () => OpenNegotiation(s), Ui.Variant.Primary, width, height);
        if (a?.Phase == "TURNS") return Ui.Button("TURNOS", () => _ = ShowContest(s, "La subasta ha terminado: negocian por orden de puja."), Ui.Variant.Secondary, width, height);
        // Dozens of these at once: outlined, so red stays for what asks for you (your turn to negotiate).
        return Ui.Button("PUJAR", () => OpenStaffBid(s), Ui.Variant.Ghost, width, height);
    }

    /// <summary>A tappable panel (opens the member's detail) with a border for yours and dimmed for the rivals'.</summary>
    private Button StaffTile(LeagueStaffMarketItemResponse s, LeagueTeamResponse? mine, float height)
    {
        bool isMine = mine != null && s.LeagueTeamId == mine.Id;
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, height), SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipContents = true };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
            b.AddThemeStyleboxOverride(st, Ui.Box(isMine ? new Color(Ui.Secondary, 0.1f) : st == "hover" ? Ui.SurfaceHover : Ui.Panel, 10, 0, 0,
                isMine ? new Color(Ui.Secondary, 0.6f) : Ui.Border, 2));
        if (s.LeagueTeamId != null && !isMine) b.Modulate = new Color(1, 1, 1, 0.6f);
        var who = s;
        b.Pressed += () => OpenStaffDetail(who);
        return b;
    }

    /// <summary>A member as a card: initials, name, role · country · age, rating and stars, the status and the button.</summary>
    private Control StaffCard(LeagueStaffMarketItemResponse s, LeagueTeamResponse? mine)
    {
        int ovr = Overall(s);
        var b = StaffTile(s, mine, 156);
        var v = Ui.VBox(8);
        v.SetAnchorsPreset(LayoutPreset.FullRect);
        v.OffsetLeft = 16; v.OffsetRight = -16; v.OffsetTop = 12; v.OffsetBottom = -12;
        v.MouseFilter = MouseFilterEnum.Ignore;
        b.AddChild(v);
        var h = Ui.HBox(12, v);
        h.MouseFilter = MouseFilterEnum.Ignore;
        h.AddChild(Ui.Badge(Ui.Initials(StaffName(s)), Ui.Tone(ovr), 54));
        var info = Ui.VBox(0);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        h.AddChild(info);
        info.AddChild(Fitted(Ui.Label(StaffName(s), 20, Ui.Text, Ui.Bold)));
        info.AddChild(Fitted(Ui.Label(StaffSubtitle(s), 14, Ui.TextMuted)));
        var rv = Ui.VBox(0, h);
        rv.AddChild(Ui.Label(ovr.ToString(), 32, Ui.Tone(ovr), Ui.Black, HorizontalAlignment.Right));
        rv.AddChild(Ui.Stars(ovr, 14));
        var foot = Ui.HBox(10, v);
        foot.SizeFlagsVertical = SizeFlags.ExpandFill;
        var (main, subline, color) = StaffStatus(s, mine);
        var sv = Ui.VBox(0, foot);
        sv.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sv.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        sv.AddChild(Fitted(Ui.Label(main, 17, color, Ui.Black)));
        if (subline != null) sv.AddChild(Fitted(Ui.Label(subline, 14, Ui.TextMuted)));
        if (StaffAction(s, mine, 150, 50) is { } act) { act.SizeFlagsVertical = SizeFlags.ShrinkCenter; foot.AddChild(act); }
        IgnoreMouse(v);
        return b;
    }

    /// <summary>List mode: one slim row (initials, name over role · country · age, status, rating, button).</summary>
    private Control StaffRow(LeagueStaffMarketItemResponse s, LeagueTeamResponse? mine)
    {
        int ovr = Overall(s);
        var b = StaffTile(s, mine, 70);
        var h = Ui.HBox(14);
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.OffsetLeft = 10; h.OffsetRight = -10; h.OffsetTop = 6; h.OffsetBottom = -6;
        b.AddChild(h);
        var badge = Ui.Badge(Ui.Initials(StaffName(s)), Ui.Tone(ovr), 46);
        badge.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(badge);
        var info = Ui.VBox(0);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        info.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(info);
        info.AddChild(Fitted(Ui.Label(StaffName(s), 19, Ui.Text, Ui.Bold)));
        info.AddChild(Fitted(Ui.Label(StaffSubtitle(s), 14, Ui.TextMuted)));
        var (main, subline, color) = StaffStatus(s, mine);
        var st = Fitted(Ui.Label(subline != null ? $"{main} · {subline}" : main, 15, color, Ui.Bold, HorizontalAlignment.Right));
        st.SizeFlagsStretchRatio = 0.9f;
        st.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        st.CustomMinimumSize = new Vector2(180, 0);
        h.AddChild(st);
        var ov = Ui.Label(ovr.ToString(), 28, Ui.Tone(ovr), Ui.Black, HorizontalAlignment.Right);
        ov.CustomMinimumSize = new Vector2(56, 0);
        ov.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(ov);
        var slot = new Control { CustomMinimumSize = new Vector2(140, 0) };
        h.AddChild(slot);
        if (StaffAction(s, mine, 140, 50) is { } act)
        {
            act.SetAnchorsPreset(LayoutPreset.Center);
            act.Position = new Vector2(0, 2);
            act.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            h.RemoveChild(slot);
            h.AddChild(act);
        }
        IgnoreMouse(h);
        return b;
    }

    /// <summary>Lets taps reach the tile under a layout, but keeps its buttons tappable.</summary>
    private static void IgnoreMouse(Control root)
    {
        if (root is not BaseButton) root.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var c in root.GetChildren()) if (c is Control ctl && ctl is not BaseButton) IgnoreMouse(ctl);
    }

    // ---------- Negociación ----------

    private static string Lasts(long seconds) =>
        seconds >= 3600 ? $"{seconds / 3600} h {seconds % 3600 / 60:00} min" : seconds >= 60 ? $"{seconds / 60} min" : $"{Math.Max(0, seconds)} s";

    /// <summary>
    /// The auction of a free member (Top Eleven style): the top bid and whose it is, the time left, your bid,
    /// and PUJAR / IGUALAR. The first bid needs the «Cronómetro a ciegas» (it settles equal bids).
    /// </summary>
    private async void OpenStaffBid(LeagueStaffMarketItemResponse item)
    {
        var mine = MyTeam!;
        var a = (await Menu.Api.GetStaffAuctions(_leagueId, mine.Id)).Value?.FirstOrDefault(x => x.LeagueStaffId == item.Id);
        if (a == null) { Menu.Toast("No se ha podido cargar la subasta", MainMenu.ToastKind.Error); return; }
        if (a.Phase is not ("NONE" or "BIDDING")) { OpenNegotiation(item); return; }
        if (a.TimerRequired && !a.YouPlayed)
        {
            AskToPlay(item);
            return;
        }
        long amount = a.MinNextBid;
        long step = LocalGameApi.BidStep(Math.Max(a.MinNextBid, a.MinBid));
        var root = Ui.VBox(16);
        void Render()
        {
            Ui.Clear(root);
            var info = Ui.HBox(14, root);
            void Tile(string caption, string value, Color color)
            {
                var card = Ui.Expand(Ui.Card(Ui.Surface, null, 16, 10));
                info.AddChild(card);
                var v = Ui.VBox(0, card);
                v.AddChild(Ui.Label(caption, 14, Ui.TextMuted, Ui.Bold));
                v.AddChild(Ui.Label(value, 26, color, Ui.Black));
            }
            var top = TeamOfLeagueTeam(a.TopTeamId);
            bool topMine = a.TopTeamId == mine.Id;
            Tile("PUJA MÁS ALTA", a.TopBid is { } tb ? $"{Ui.Money(tb)} · {(topMine ? "TÚ" : top?.Branding.Abbreviation ?? "—")}" : "Sin pujas", topMine ? Ui.Success : Ui.Text);
            Tile("TU PUJA", a.YourBid is { } yb ? Ui.Money(yb) : "—", Ui.Secondary);
            Tile(a.Phase == "BIDDING" ? "ACABA EN" : "DURACIÓN", a.Phase == "BIDDING" ? Lasts(a.EndsInSeconds ?? 0) : $"{LocalGameApi.StaffAuctionHours:0} h desde la 1.ª puja", Ui.Warning);
            if (a.Order.Count > 0)
            {
                var list = Ui.VBox(4, root);
                foreach (var o in a.Order.Take(5))
                {
                    var team = TeamOfLeagueTeam(o.LeagueTeamId);
                    var h = Ui.HBox(10, list);
                    h.AddChild(Ui.Label($"{o.Priority}.º", 18, Ui.TextMuted, Ui.Bold));
                    if (team != null) h.AddChild(Ui.TeamTag(team.Branding.Abbreviation, team.Branding.PrimaryColor, team.Name, 16));
                    h.AddChild(Ui.Expand(Ui.Label("", 16, Ui.Text)));
                    h.AddChild(Ui.Label(Ui.Money(o.Amount), 18, o.LeagueTeamId == mine.Id ? Ui.Secondary : Ui.Text, Ui.Bold));
                }
            }
            var stepper = Ui.HBox(12, root);
            stepper.AddChild(Ui.Button("−", () => { amount = Math.Max(a.MinNextBid, amount - step); Render(); }, Ui.Variant.Secondary, 80, 64));
            stepper.AddChild(Ui.Expand(Ui.Label(Ui.Money(amount), 34, Ui.Text, Ui.Black, HorizontalAlignment.Center)));
            stepper.AddChild(Ui.Button("+", () => { amount = Math.Min(Math.Max(a.MinNextBid, mine.Finances.Balance), amount + step); Render(); }, Ui.Variant.Secondary, 80, 64));
            string tie = a.TimerRequired ? "el empate lo gana quien más se acercó a 10 s en el Cronómetro a ciegas" : "en un empate gana la puja más antigua";
            root.AddChild(Ui.Paragraph($"Mínimo {Ui.Money(a.MinNextBid)} · caja {Ui.Money(mine.Finances.Balance)}. Puedes igualar la puja más alta: {tie}. La puja se paga de la caja al fichar; si no ganas, no pagas nada. Al acabar, el que más pujó negocia el contrato primero.", 17, Ui.TextMuted));
            var row = Ui.HBox(16, root);
            if (a.TopBid is { } match && a.TopTeamId != mine.Id && match >= a.MinNextBid)
            {
                var same = Ui.Button($"IGUALAR {Ui.Money(match)}", () => Place(match), Ui.Variant.Secondary, 0, 70);
                same.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                row.AddChild(same);
            }
            var bid = Ui.Button($"PUJAR {Ui.Money(amount)}", () => Place(amount), Ui.Variant.Primary, 0, 70);
            bid.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(bid);
            if (a.Phase == "BIDDING" && CanHurry) root.AddChild(Ui.Button("CERRAR LA SUBASTA YA (LIGA DE PRUEBAS)", () => HurryAuction(item), Ui.Variant.Ghost, 0, 60));
        }
        async void Place(long value)
        {
            var r = await Menu.Api.PlaceStaffBid(_leagueId, mine.Id, item.Id, new StaffBidRequest { Amount = value });
            if (!r.IsSuccess) { Menu.Toast(r.Error?.Message ?? "No se ha podido pujar", MainMenu.ToastKind.Error); return; }
            a = r.Value!;
            _staffAuctions[item.Id] = a;
            // Another team (the AI answers at once) went higher: say so and stay here to raise again.
            if (a.Phase == "BIDDING" && a.TopTeamId != mine.Id)
            {
                Menu.Toast($"{TeamOfLeagueTeam(a.TopTeamId)?.Name ?? "Otro equipo"} ha pujado {Ui.Money(a.TopBid ?? 0)}: puedes subir", MainMenu.ToastKind.Error);
                amount = a.MinNextBid;
                step = LocalGameApi.BidStep(Math.Max(a.MinNextBid, a.MinBid));
                Render();
                return;
            }
            Menu.CloseDialog();
            Menu.Toast(a.Phase == "TURNS" && a.CurrentTeamId == mine.Id ? "Subasta ganada: negocia el contrato" : $"Puja de {Ui.Money(value)} hecha", MainMenu.ToastKind.Success);
            if (a.Phase == "TURNS" && a.CurrentTeamId == mine.Id) OpenNegotiation(item);
            else await Refresh();
        }
        Render();
        Menu.OpenDialog(root, 900, $"Subasta · {StaffName(item)}");
    }

    /// <summary>Ends a member's auction now, or passes the turn on (null: every open auction).</summary>
    private async void HurryAuction(LeagueStaffMarketItemResponse? item)
    {
        var mine = MyTeam;
        var r = await Menu.Call(Menu.Api.CloseStaffAuctions(_leagueId, mine?.Id, item?.Id));
        if (r == null || !IsInsideTree()) return;
        Menu.CloseDialog();
        if (item != null && mine != null && r.FirstOrDefault(x => x.LeagueStaffId == item.Id) is { Phase: "TURNS" } a && a.CurrentTeamId == mine.Id) { OpenNegotiation(item); return; }
        int won = r.Count(x => x.Phase == "TURNS" && x.CurrentTeamId == mine?.Id);
        Menu.Toast(item != null ? "Subasta cerrada" : won > 0 ? $"Subastas cerradas: te toca negociar con {won}" : "Subastas cerradas", MainMenu.ToastKind.Success);
        await Refresh();
    }

    /// <summary>Before the first bid on a member: the «Cronómetro a ciegas», which settles equal bids.</summary>
    private void AskToPlay(LeagueStaffMarketItemResponse item)
    {
        var mine = MyTeam!;
        var v = Ui.VBox(18);
        v.AddChild(Ui.Paragraph("Antes de tu primera puja, juega al Cronómetro a ciegas: si dos equipos pujan lo mismo, gana quien más se acerque a 10 segundos."));
        v.AddChild(Ui.Paragraph("Cuenta 10 segundos sin mirar. Solo tienes un intento por subasta y nadie ve tu tiempo hasta que acaba.", 19, Ui.TextSecondary));
        var row = Ui.HBox(16, v);
        var later = Ui.Button("AHORA NO", () => Menu.CloseDialog(), Ui.Variant.Secondary, 0, 70);
        later.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(later);
        bool saved = false;
        var play = Ui.Button("JUGAR", () =>
        {
            Menu.CloseDialog();
            // Back from the game: on to the bid.
            _ = BlindTimerFlow.PlayForStaff(Menu, _leagueId, mine.Id, item, _ => saved = true, () => { if (saved) OpenStaffBid(item); });
        }, Ui.Variant.Primary, 0, 70);
        play.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(play);
        Menu.OpenDialog(v, 760, $"Cronómetro a ciegas · {StaffName(item)}");
    }

    /// <summary>Why you can't negotiate yet: the bidders in order and whose turn it is.</summary>
    private async Task ShowContest(LeagueStaffMarketItemResponse item, string why)
    {
        var mine = MyTeam!;
        var a = (await Menu.Api.GetStaffAuctions(_leagueId, mine.Id)).Value?.FirstOrDefault(x => x.LeagueStaffId == item.Id);
        if (a == null || a.Phase is not ("BIDDING" or "TURNS"))
        {
            Menu.Toast(why, MainMenu.ToastKind.Error);
            return;
        }
        if (a.Phase == "BIDDING") { OpenStaffBid(item); return; }
        var v = Ui.VBox(14);
        v.AddChild(Ui.Paragraph(why));
        foreach (var o in a.Order)
        {
            bool now = o.LeagueTeamId == a.CurrentTeamId, me = o.LeagueTeamId == mine.Id;
            var team = TeamOfLeagueTeam(o.LeagueTeamId);
            var card = Ui.Card(now ? new Color(Ui.Warning, 0.15f) : Ui.Surface, now ? Ui.Warning : me ? Ui.Secondary : null, 16, 8);
            var h = Ui.HBox(12, card);
            h.AddChild(Ui.Label($"{o.Priority}.º", 22, Ui.Text, Ui.Black));
            if (team != null) h.AddChild(Ui.TeamTag(team.Branding.Abbreviation, team.Branding.PrimaryColor, team.Name, 18));
            h.AddChild(Ui.Expand(Ui.Label(now ? $"NEGOCIANDO · {Lasts(a.TurnEndsInSeconds ?? 0)}" : "", 16, Ui.Warning, Ui.Bold)));
            h.AddChild(Ui.Label(Ui.Money(o.Amount) + (o.TimerDiffMs is { } d ? $" · ±{BlindTimer.Seconds(d / 1000.0, 3)} s" : ""), 20, me ? Ui.Secondary : Ui.TextSecondary, Ui.Bold));
            v.AddChild(card);
        }
        if (CanHurry) v.AddChild(Ui.Button("PASAR EL TURNO (LIGA DE PRUEBAS)", () => HurryAuction(item), Ui.Variant.Ghost, 0, 60));
        v.AddChild(Ui.Button("ENTENDIDO", () => Menu.CloseDialog(), Ui.Variant.Secondary, 0, 64));
        Menu.OpenDialog(v, 820, $"Turnos · {StaffName(item)}");
    }

    private async void OpenNegotiation(LeagueStaffMarketItemResponse item)
    {
        var mine = MyTeam!;
        // A free member is won at auction first: bid, or wait for your turn.
        var opened = await Menu.Api.OpenNegotiation(_leagueId, mine.Id, item.Id);
        if (!opened.IsSuccess)
        {
            if (opened.Error?.Name == LocalGameApi.StaffAuctionRequired) OpenStaffBid(item);
            else await ShowContest(item, opened.Error?.Message ?? "No puedes negociar ahora");
            return;
        }
        var negotiation = opened.Value!;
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
            // A chief: where he works best (his specialty), and a warning when the chosen post isn't one.
            right.AddChild(Ui.Caption(StaffSpecialties(item) is { } spec ? $"Puesto · su especialidad: {spec}" : "Puesto", 16));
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
            if (item.Role == StaffRole.DepartmentChief && assignment.Department is { } chosen && !LocalGameApi.KnowsDepartment(item.StaffId, chosen))
                right.AddChild(Ui.Label("Fuera de su especialidad: diseñará peor ahí.", 15, Ui.Danger, Ui.Bold));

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
