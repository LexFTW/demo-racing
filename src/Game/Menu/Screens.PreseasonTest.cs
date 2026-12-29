using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Paddock › Pretemporada: the five days as a strip and today's below. Day 1, the launch (the car on the turntable, its
/// concept, the size of the event); days 2–4, the test: what is known of the car on the left, the session on the right
/// (pick a plan and a driver, watch it run, decide what comes up, see what it left) or the rivals' pace; day 5, the board.
/// </summary>
public partial class LeagueScreen
{
    /// <summary>The test page shows the rivals instead of the track.</summary>
    private bool _testRivals;
    private string _testFocus = PreseasonTest.Aero;
    private int _testSlot = 1;
    /// <summary>The session on track now (day, number), the stretch of it being shown and since when.</summary>
    private (int Day, int Number, float From, float To, ulong Since)? _testRun;
    /// <summary>The session whose results are on screen until its manager moves on.</summary>
    private (int Day, int Number)? _testShown;
    /// <summary>What was known before the session on track: its results don't show until it ends.</summary>
    private List<TestAreaResponse>? _testBefore;
    private const float RunSeconds = 7;

    private Control BuildPreseasonPage()
    {
        var col = Ui.VBox(12);
        col.SizeFlagsVertical = SizeFlags.ExpandFill;
        var p = _preseason!;
        col.AddChild(PreseasonStrip(p));
        var stage = !p.Open ? BoardDay(p) : p.Phase switch { PreseasonPhase.Launch => LaunchStage(p), PreseasonPhase.Test => TestStage(p), _ => BoardDay(p) };
        stage.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(stage);
        return col;
    }

    private Control PreseasonStrip(PreseasonResponse p)
    {
        var row = Ui.HBox(8);
        string[] names = { "Presentación", "Test · día 1", "Test · día 2", "Test · día 3", "Junta" };
        for (int k = 1; k <= 5; k++)
        {
            bool now = p.Open && k == p.Day, past = !p.Open || k < p.Day;
            var c = Ui.Card(now ? new Color(Ui.Secondary, 0.2f) : PanelBg, now ? Ui.Secondary : Ui.Border, 16, 8);
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var h = Ui.HBox(10, c);
            h.AddChild(Ui.Label(past ? "✓" : k.ToString(), 20, past ? Ui.Success : now ? Ui.Secondary : Ui.TextMuted, Ui.Black));
            h.AddChild(Fitted(Ui.Label(names[k - 1], 18, now ? Ui.Text : Ui.TextSecondary, Ui.Bold)));
            row.AddChild(c);
        }
        if (p.Open && MyTeam is { } mine)
        {
            bool none = mine.FuelSupplier is null or FuelSuppliers.Standard;
            row.AddChild(Ui.Button(none ? "ELIGE COMBUSTIBLE  ›" : "COMBUSTIBLE  ›", () => { _sponsorSel = FuelSheet; Go(Page.Sponsors); }, Ui.Variant.Ghost, 0, 50));
        }
        return row;
    }

    // ---------- Day 1: the launch ----------

    private bool _launchRivals;
    /// <summary>When the cloth comes off (engine ms; null = nothing to unveil).</summary>
    private ulong? _unveilAt;

    /// <summary>The car under a cloth until its manager presents it; its concept and the event, or the rivals' cars, beside it.</summary>
    private Control LaunchStage(PreseasonResponse p)
    {
        bool shown = p.Plan.Launched, unveiling = _unveilAt is { } at && Time.GetTicksMsec() < at + 2500;
        var row = Ui.HBox(14);
        var stage = Ui.Expand(new Control { ClipContents = true });
        row.AddChild(stage);
        var color = TeamColor(MyTeam!.TeamId);
        if (Teams.All.FirstOrDefault(t => t.Id == MyTeam.TeamId) is { } team)
        {
            var parts = _cars.FirstOrDefault(c => c.TeamId == team.Id && c.Slot == 1)?.Parts;
            var car = new Showroom(team, Drivers.All.FirstOrDefault(x => x.TeamId == team.Id) ?? Drivers.All[0], parts: parts != null ? CarKits.Generations(parts) : null);
            car.SetAnchorsPreset(LayoutPreset.FullRect);
            car.Centre();
            if (!shown || unveiling) car.Cover($"{team.Id}|{(parts != null ? string.Join(",", CarKits.Generations(parts).OrderBy(x => x.Key).Select(x => x.Value)) : "")}", color.V > 0.85f && color.S < 0.15f ? new Color("#2b3038") : color.Darkened(0.3f), shown ? _unveilAt : null);
            stage.AddChild(car);
        }
        if (shown && _unveilAt != null) stage.AddChild(unveiling ? Enter(new Confetti(), 1.2f) : new Confetti());

        var plate = Ui.Card(PanelBg, shown ? Gold : color, 24, 16);
        plate.SetAnchorsPreset(LayoutPreset.TopLeft);
        plate.Position = new Vector2(16, 16);
        var pv = Ui.VBox(6, plate);
        pv.AddChild(Ui.Label(shown ? "YA ES PÚBLICO" : "HOY SE PRESENTA", 17, shown ? Gold : Ui.TextSecondary, Ui.Black));
        pv.AddChild(Ui.Title($"{Team(MyTeam.TeamId)?.Name} · T{p.Season}", 32));
        if (shown)
        {
            pv.AddChild(Ui.Label($"Concepto: {p.Concepts.FirstOrDefault(c => c.Id == p.Plan.Concept)?.Name.ToLowerInvariant()}", 19, Ui.Text, Ui.Bold));
            int hype = LocalGameApi.LaunchTerms(p.Plan.Launch).Hype;
            pv.AddChild(Ui.Label(hype > 0 ? $"Los patrocinadores pagan un {hype * 10} % más esta temporada" : "Sin evento: los patrocinadores pagan lo de siempre", 18, hype > 0 ? Ui.Success : Ui.TextSecondary));
        }
        stage.AddChild(unveiling ? Enter(plate, 2.1f) : plate);
        var livery = Ui.Button("DECORACIÓN  ›", () => Go(Page.Livery), Ui.Variant.Ghost, 240, 56);
        livery.SetAnchorsPreset(LayoutPreset.BottomLeft);
        (livery.OffsetLeft, livery.OffsetTop, livery.OffsetRight, livery.OffsetBottom) = (16, -72, 256, -16);
        foreach (var st in new[] { "normal", "hover", "pressed" }) livery.AddThemeStyleboxOverride(st, Ui.Box(PanelBg, 8, 18, 8, Ui.TextMuted));
        stage.AddChild(livery);

        var right = Ui.VBox(10);
        right.CustomMinimumSize = new Vector2(880, 0);
        row.AddChild(right);
        var tabs = Ui.HBox(8, right);
        foreach (var (name, rivals) in new[] { ("NUESTRO COCHE", false), ("LOS RIVALES", true) })
        {
            var chip = Ui.Chip(name, rivals == _launchRivals, () => { _launchRivals = rivals; Build(); }, 230);
            chip.CustomMinimumSize = new Vector2(230, 50);
            tabs.AddChild(chip);
        }
        var side = Ui.VBox(10);
        right.AddChild(Ui.Scroll(side));
        if (_launchRivals) { RivalCars(side, p); return row; }

        side.AddChild(Ui.Title("Concepto del coche", 26));
        side.AddChild(Ui.Paragraph("Para toda la temporada. Se puede cambiar hasta que salga a pista mañana.", 17, Ui.TextMuted));
        foreach (var o in p.Concepts)
        {
            string id = o.Id;
            var shift = LocalGameApi.ConceptShift(id).OrderByDescending(kv => kv.Value).Select(kv => ($"{CarDevelopment.Name(kv.Key)} {(kv.Value > 0 ? "+" : "−")}{Math.Abs(kv.Value):0.##}", kv.Value > 0 ? Ui.Success : Ui.Danger));
            side.AddChild(OptionCard(o.Name, o.Description, id == p.Plan.Concept, () => SavePreseason(new PreseasonRequest { Concept = id }), shift));
        }
        if (shown) return row;
        // The event, always in sight over the button: how big, what it costs and what it brings.
        right.AddChild(Ui.Title("El evento", 26));
        var events = Ui.HBox(10, right);
        foreach (var o in p.Launches)
        {
            string id = o.Id;
            int hype = LocalGameApi.LaunchTerms(id).Hype;
            var card = PressCard(o.Name, id == p.Plan.Launch, () => SavePreseason(new PreseasonRequest { Launch = id }), out var v, 14, 10);
            v.AddChild(Fitted(Ui.Label(id switch { CarLaunch.Grand => "Gran evento", CarLaunch.Online => "Online", _ => "Sin evento" }, 20, Ui.Text, Ui.Black)));
            v.AddChild(Fitted(Ui.Label(hype > 0 ? $"Patrocinios +{hype * 10} %" : "Sin extras", 17, hype > 0 ? Ui.Success : Ui.TextMuted, Ui.Bold)));
            v.AddChild(Fitted(Ui.Label(o.Cost > 0 ? $"Cuesta {Ui.Money(o.Cost)}" : "Gratis", 17, o.Cost > 0 ? Ui.Warning : Ui.TextSecondary, Ui.Bold)));
            events.AddChild(card);
        }
        long cost = LocalGameApi.LaunchTerms(p.Plan.Launch).Cost;
        right.AddChild(Ui.Button("DESTAPAR EL COCHE  ›" + (cost > 0 ? $"   {Ui.Money(cost)}" : ""), Unveil, Ui.Variant.Primary, 0, 76));
        return row;
    }

    private async void Unveil()
    {
        if (MyTeam is not { } mine) return;
        var r = await Menu.Call(Menu.Api.SetPreseason(_leagueId, mine.Id, new PreseasonRequest { Present = true }));
        if (r == null || !IsInsideTree()) return;
        _preseason = r;
        _unveilAt = Time.GetTicksMsec() + 700;
        Build();
    }

    /// <summary>The rivals' cars as they presented them: how each looks and what it seems built for.</summary>
    private void RivalCars(VBoxContainer side, PreseasonResponse p)
    {
        side.AddChild(Ui.Paragraph("Lo que han enseñado hasta ahora. Su concepto dice en qué circuitos serán más fuertes.", 17, Ui.TextMuted));
        foreach (var t in _leagueTeams.Where(t => t.TeamId != MyTeam?.TeamId))
        {
            var seen = p.Launched.FirstOrDefault(l => l.TeamId == t.TeamId);
            var color = TeamColor(t.TeamId);
            var card = Ui.Card(PanelBg.Blend(new Color(color, 0.2f)), new Color(color, 0.7f), 18, 10);
            side.AddChild(card);
            var h = Ui.HBox(18, card);
            if (seen != null && Teams.All.FirstOrDefault(x => x.Id == t.TeamId) is { } model)
            {
                var picture = CarLivery.Picture(CarLivery.For(model));
                picture.CustomMinimumSize = new Vector2(250, 78);
                h.AddChild(picture);
            }
            else h.AddChild(Cell("?", 250, 48, Ui.TextMuted, Ui.Black, HorizontalAlignment.Center));
            var v = Ui.Expand(Ui.VBox(3, h));
            v.Alignment = BoxContainer.AlignmentMode.Center;
            v.AddChild(Fitted(Ui.Label(Team(t.TeamId)?.Name ?? t.TeamId, 22, Ui.Text, Ui.Black)));
            v.AddChild(Fitted(Ui.Label(seen == null ? "Aún no lo ha presentado" : p.Concepts.FirstOrDefault(c => c.Id == seen.Concept)?.Name ?? "", 18, seen?.Concept switch
            {
                CarConcept.Downforce => Ui.Secondary, CarConcept.LowDrag => Ui.Warning, _ => Ui.TextSecondary,
            }, Ui.Bold)));
            if (seen != null) v.AddChild(Fitted(Ui.Label(seen.Concept switch { CarConcept.Downforce => "Fuerte en circuitos de curvas", CarConcept.LowDrag => "Fuerte en circuitos rápidos", _ => "Parecido en todos los circuitos" }, 17, Ui.TextMuted)));
            if (seen?.Launch == CarLaunch.Grand) { var pill = Pill("GRAN EVENTO", Gold); pill.SizeFlagsVertical = SizeFlags.ShrinkCenter; h.AddChild(pill); }
        }
    }

    /// <summary>A choice as a wide card: its name, what it means and its figures; lit when chosen.</summary>
    private static Control OptionCard(string name, string text, bool chosen, Action pick, IEnumerable<(string Text, Color Tone)> figures)
    {
        var card = PressCard(name, chosen, pick, out var v, 18, 12);
        v.AddChild(Ui.Label(name, 22, Ui.Text, Ui.Black));
        v.AddChild(Ui.Paragraph(text, 17, Ui.TextSecondary));
        var f = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        f.AddThemeConstantOverride("h_separation", 16);
        foreach (var (t, tone) in figures) f.AddChild(Ui.Label(t, 17, tone, Ui.Bold));
        if (f.GetChildCount() > 0) v.AddChild(f); else f.Free();
        return card;
    }

    /// <summary>A card that is a button: its contents go in <paramref name="v"/>.</summary>
    private static Control PressCard(string name, bool chosen, Action press, out VBoxContainer v, int padX = 18, int padY = 14)
    {
        var card = Ui.Card(chosen ? Ui.Panel.Blend(new Color(Ui.Primary, 0.2f)) : Ui.Panel, chosen ? Ui.Primary : Ui.Border, 0, 0);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var hit = new Button { Name = "Card", Flat = true, FocusMode = FocusModeEnum.None, MouseFilter = MouseFilterEnum.Pass };
        hit.SetMeta("press", name);
        hit.SetMeta("sfx", (int)MenuAudio.Sfx.Tab);
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            hit.AddThemeStyleboxOverride(st, st is "pressed" or "hover_pressed" ? Ui.Box(new Color(1, 1, 1, 0.07f), 8, 0, 0) : new StyleBoxEmpty());
        hit.Pressed += press;
        card.AddChild(hit);
        var pad = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        foreach (var (side, n) in new[] { ("left", padX), ("right", padX), ("top", padY), ("bottom", padY) }) pad.AddThemeConstantOverride("margin_" + side, n);
        card.AddChild(pad);
        v = Ui.VBox(6, pad);
        v.MouseFilter = MouseFilterEnum.Ignore;
        return card;
    }

    // ---------- Days 2–4: the test ----------

    private Control TestStage(PreseasonResponse p)
    {
        var test = p.Test!;
        var row = Ui.HBox(14);
        var left = Ui.VBox(8);
        left.CustomMinimumSize = new Vector2(640, 0);
        row.AddChild(left);
        var areas = _testRun != null && _testBefore != null ? _testBefore : test.Areas;
        var known = areas.SelectMany(a => a.Issues).ToList();
        var head = Ui.HBox(12, left);
        head.AddChild(Ui.Expand(Ui.Title("El coche nuevo", 26)));
        head.AddChild(Ui.Label($"{Count(known.Count(i => i.Found), "arreglado", "arreglados")} de 3 o 4", 18, Ui.TextSecondary, Ui.Bold));
        foreach (var a in areas) left.AddChild(AreaCard(a));

        var right = Ui.Expand(Ui.VBox(10));
        row.AddChild(right);
        var tabs = Ui.HBox(8, right);
        void Side(bool rivals) { _testRivals = rivals; Build(); }
        foreach (var (name, rivals) in new[] { ("EN PISTA", false), ("LOS RIVALES", true) })
        {
            var chip = Ui.Chip(name, rivals == _testRivals, () => Side(rivals), 200);
            chip.CustomMinimumSize = new Vector2(200, 50);
            tabs.AddChild(chip);
        }
        tabs.AddChild(Ui.Spacer());
        var hide = Ui.Chip(p.Plan.HidePace ? "RITMO ESCONDIDO" : "RITMO A LA VISTA", p.Plan.HidePace, () => SavePreseason(new PreseasonRequest { HidePace = !p.Plan.HidePace }), 240);
        hide.CustomMinimumSize = new Vector2(240, 50);
        tabs.AddChild(hide);
        Control stage = _testRivals ? RivalsView(p) : SessionStage(p);
        stage.SizeFlagsVertical = SizeFlags.ExpandFill;
        right.AddChild(stage);
        return row;
    }

    private static Color AreaColor(string area) => area switch
    {
        PreseasonTest.Aero => new Color("#38bdf8"), PreseasonTest.Setup => new Color("#f59e0b"), PreseasonTest.Race => new Color("#a78bfa"),
        PreseasonTest.Reliability => new Color("#34d399"), _ => new Color("#f472b6"),
    };

    /// <summary>What has been looked at in an area and what has come out.</summary>
    private static Control AreaCard(TestAreaResponse a)
    {
        var color = AreaColor(a.Id);
        var open = a.Issues.Where(i => !i.Found).ToList();
        var card = Ui.Card(open.Count > 0 ? Ui.Panel.Blend(new Color(Ui.Warning, 0.1f)) : Ui.Panel, open.Count > 0 ? new Color(Ui.Warning, 0.7f) : Ui.Border, 16, 10);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        var h = Ui.HBox(16, card);
        h.AddChild(new TestGlyph(a.Id) { Tint = color, CustomMinimumSize = new Vector2(52, 52), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        var v = Ui.Expand(Ui.VBox(5, h));
        v.Alignment = BoxContainer.AlignmentMode.Center;
        var t = Ui.HBox(10, v);
        t.AddChild(Fitted(Ui.Label(PreseasonTest.AreaName(a.Id), 21, Ui.Text, Ui.Black)));
        t.AddChild(Ui.Label(a.Clean ? "TODO VISTO" : $"{a.Evidence:0} %", 17, a.Clean ? Ui.Success : Ui.TextSecondary, Ui.Bold));
        v.AddChild(Ui.Meter(a.Evidence / 100, color));
        foreach (var i in a.Issues)
        {
            var line = Ui.Paragraph(i.Found ? $"✓ {i.Name}" : i.Name, 17, i.Found ? Ui.Success : Ui.Warning);
            line.AddThemeFontOverride("font", Ui.Bold);
            v.AddChild(line);
        }
        if (a.Issues.Count == 0) v.AddChild(Fitted(Ui.Label(a.Evidence <= 0 ? "Sin mirar todavía" : a.Clean ? "Sin problemas" : "Nada raro de momento", 17, Ui.TextMuted)));
        return card;
    }

    private Control SessionStage(PreseasonResponse p)
    {
        var test = p.Test!;
        if (_testRun is { } run && test.Sessions.FirstOrDefault(s => s.Day == run.Day && s.Number == run.Number) is { } on)
            return RunView(on, run);
        if (test.Sessions.FirstOrDefault(s => s.Day == test.Day && !s.Done) is { } waiting) return EventView(waiting);
        if (_testShown is { } shown && test.Sessions.FirstOrDefault(s => s.Day == shown.Day && s.Number == shown.Number) is { } done) return ResultView(done, test);
        return test.NextSession > 0 ? PlanView(p) : DayDone(p);
    }

    private static string Half(int number) => number == 1 ? "mañana" : "tarde";

    /// <summary>The next session: the plan, the driver, and out.</summary>
    private Control PlanView(PreseasonResponse p)
    {
        var test = p.Test!;
        var v = Ui.VBox(12);
        v.AddChild(Ui.Title($"Día {test.Day} · {Half(test.NextSession)}: ¿qué miramos?", 28));
        var row = Ui.HBox(10, v);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;
        foreach (var id in PreseasonTest.Focuses)
        {
            var f = PreseasonTest.Focus(id);
            var card = PressCard(f.Name, id == _testFocus, () => { _testFocus = id; Build(); }, out var cv, 16, 14);
            card.SizeFlagsVertical = SizeFlags.ExpandFill;
            var top = Ui.HBox(10, cv);
            top.MouseFilter = MouseFilterEnum.Ignore;
            top.AddChild(new TestGlyph(id) { Tint = AreaColor(id), CustomMinimumSize = new Vector2(72, 72) });
            top.AddChild(Ui.Spacer());
            var area = test.Areas.FirstOrDefault(a => a.Id == id);
            if (area != null && (area.Clean || area.Issues.Any(i => !i.Found)))
            {
                var tag = Pill(area.Clean ? "VISTO" : "PISTA", area.Clean ? Ui.Success : Ui.Warning);
                tag.SizeFlagsVertical = SizeFlags.ShrinkBegin;
                tag.MouseFilter = MouseFilterEnum.Ignore;
                top.AddChild(tag);
            }
            var name = Ui.Paragraph(f.Name, 23, Ui.Text);
            name.AddThemeFontOverride("font", Ui.Black);
            cv.AddChild(name);
            cv.AddChild(Ui.Paragraph(f.Description, 19, Ui.TextSecondary));
            cv.AddChild(Ui.Label($"Unas {f.Laps} vueltas", 17, Ui.TextMuted, Ui.Bold));
            cv.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
            cv.AddChild(Ui.Paragraph("+ " + f.Extra, 18, AreaColor(id).Lightened(0.2f)));
            row.AddChild(card);
        }
        var who = Ui.HBox(10, v);
        for (int slot = 1; slot <= 2; slot++)
        {
            int n = slot;
            if (MyTeam!.DriverIds.Count < slot || LeagueDriverOf(MyTeam.DriverIds[slot - 1]) is not { } d) continue;
            var card = PressCard("PILOTO " + n, n == _testSlot, () => { _testSlot = n; Build(); }, out var cv, 14, 10);
            var h = Ui.HBox(14, cv);
            h.MouseFilter = MouseFilterEnum.Ignore;
            var photo = DriverPhoto(d, MyTeam.TeamId, 76);
            photo.MouseFilter = MouseFilterEnum.Ignore;
            h.AddChild(photo);
            var t = Ui.Expand(Ui.VBox(3, h));
            t.Alignment = BoxContainer.AlignmentMode.Center;
            t.AddChild(Fitted(Ui.Label(ShortName(d), 21, Ui.Text, Ui.Black)));
            string stat = PreseasonTest.StatFor(_testFocus);
            int good = d.Stats.GetValueOrDefault(stat);
            t.AddChild(Fitted(Ui.Label($"{(stat == "pace" ? "Ritmo" : stat == "tyreManagement" ? "Neumáticos" : "Consistencia")}: {good}", 17, Ui.Tone((good - 60) * 3), Ui.Bold)));
            who.AddChild(card);
        }
        var go = Ui.Button("SALIR A PISTA  ›", RunTest, Ui.Variant.Primary, 420, 96);
        who.AddChild(go);
        return v;
    }

    private async void RunTest()
    {
        if (MyTeam is not { } mine) return;
        var r = await Menu.Call(Menu.Api.SetPreseason(_leagueId, mine.Id, new PreseasonRequest { RunFocus = _testFocus, RunSlot = mine.DriverIds.Count >= _testSlot ? _testSlot : 1 }));
        if (r?.Test == null || !IsInsideTree()) return;
        _testBefore = _preseason?.Test?.Areas;
        _preseason = r;
        var s = r.Test.Sessions[^1];
        _testShown = (s.Day, s.Number);
        _testRun = (s.Day, s.Number, 0, s.Done ? 1 : 0.5f, Time.GetTicksMsec());
        Build();
    }

    private async void AnswerTest(int answer)
    {
        if (MyTeam is not { } mine || _preseason?.Test?.Sessions.FirstOrDefault(s => !s.Done) is not { } s) return;
        var r = await Menu.Call(Menu.Api.SetPreseason(_leagueId, mine.Id, new PreseasonRequest { Answer = answer }));
        if (r?.Test == null || !IsInsideTree()) return;
        _testBefore = _preseason?.Test?.Areas;
        _preseason = r;
        _testShown = (s.Day, s.Number);
        _testRun = (s.Day, s.Number, 0.5f, 1, Time.GetTicksMsec());
        Build();
        // The answer may have cost money: the header shows it.
        _ = Refresh();
    }

    /// <summary>The stage behind the track: the plan's colour, the circuit and whoever is driving.</summary>
    private (Control Stage, VBoxContainer Body) TestBoard(TestSessionResponse s, string title)
    {
        var stage = new Control { ClipContents = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var ground = new MailStripes { Tint = AreaColor(s.Focus).Darkened(0.35f), MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(ground);
        var pad = new MarginContainer();
        pad.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride("margin_" + side, 24);
        stage.AddChild(pad);
        var v = Ui.VBox(14, pad);
        var h = Ui.HBox(14, v);
        h.AddChild(new TestGlyph(s.Focus) { Tint = Colors.White, CustomMinimumSize = new Vector2(48, 48) });
        var t = Ui.Expand(Ui.VBox(2, h));
        t.AddChild(Ui.Label($"Día {s.Day} · {Half(s.Number)} · {PreseasonTest.Focus(s.Focus).Name}{(LeagueDriverOf(s.DriverId) is { } d ? $" · {ShortName(d)}" : "")}", 18, Ui.TextSecondary, Ui.Bold));
        t.AddChild(Fitted(Ui.Title(title, 34)));
        return (stage, v);
    }

    private Control RunView(TestSessionResponse s, (int Day, int Number, float From, float To, ulong Since) run)
    {
        var (stage, v) = TestBoard(s, "En pista");
        var plan = PreseasonTest.Focus(s.Focus);
        int laps = s.Done ? s.Laps : plan.Laps;
        var row = Ui.HBox(30, v);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;
        var side = Ui.VBox(14);
        side.CustomMinimumSize = new Vector2(420, 0);
        side.Alignment = BoxContainer.AlignmentMode.Center;
        var big = Ui.Label("0", 90, Ui.Text, Ui.Black);
        side.AddChild(big);
        side.AddChild(Ui.Label("VUELTAS", 20, Ui.TextSecondary, Ui.Bold));
        var note = Ui.Paragraph("", 21, Ui.Text);
        note.CustomMinimumSize = new Vector2(420, 60);
        side.AddChild(note);
        string[] talk = RunTalk(s.Focus);
        var lap = new TestLapView(TrackLibrary.Get(TestTrack), new Color(Team(MyTeam?.TeamId)?.Branding.PrimaryColor ?? "#ffffff"), run.Since, RunSeconds * (run.To - run.From))
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill,
            Moved = t =>
            {
                float at = run.From + (run.To - run.From) * t;
                big.Text = ((int)(laps * at)).ToString();
                note.Text = talk[Math.Min(talk.Length - 1, (int)(at * talk.Length))];
            },
            Finished = () => { _testRun = null; Build(); },
        };
        row.AddChild(lap);
        row.AddChild(side);
        return stage;
    }

    private const string TestTrack = LocalGameApi.TestTrackId;

    private static string[] RunTalk(string focus) => focus switch
    {
        PreseasonTest.Aero => new[] { "«Velocidad constante en la recta, por favor.»", "Parafina en el suelo: a ver por dónde va el aire.", "«Datos recibidos. Una más igual.»", "Comparando la carga con la del túnel…" },
        PreseasonTest.Setup => new[] { "«Salimos con poca gasolina.»", "Cambio de alerón y otra vez fuera.", "«Mejor así, el coche gira más.»", "Última salida con goma blanda." },
        PreseasonTest.Race => new[] { "«Depósito lleno, a tu ritmo.»", "Los tiempos se mantienen… de momento.", "«La goma trasera empieza a caer.»", "Últimas vueltas de la tanda larga." },
        PreseasonTest.Reliability => new[] { "«Hoy toca sumar kilómetros.»", "Temperaturas estables.", "«Seguimos, no pares.»", "El motor ya lleva una carrera entera." },
        _ => new[] { "Los ingenieros miran a los demás desde el muro.", "«¿Cuánta gasolina llevará ese?»", "Cronómetro en mano en la última curva.", "Cruzando datos de velocidad punta…" },
    };

    /// <summary>Something came up: what it is and the two ways out.</summary>
    private Control EventView(TestSessionResponse s)
    {
        var (stage, v) = TestBoard(s, s.EventTitle);
        v.AddChild(Ui.Paragraph(s.EventText, 24, Ui.Text));
        v.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        v.AddChild(StageCaption("¿Qué hacemos?"));
        var row = Ui.HBox(16, v);
        row.CustomMinimumSize = new Vector2(0, 190);
        for (int i = 0; i < s.Answers.Count; i++)
        {
            int n = i;
            var a = s.Answers[i];
            var card = PressCard("OPCION " + (n + 1), false, () => AnswerTest(n), out var cv, 24, 20);
            cv.AddChild(Ui.Label(a.Name, 26, Ui.Text, Ui.Black));
            cv.AddChild(Ui.Paragraph(a.Text, 19, Ui.TextSecondary));
            cv.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
            if (a.Cost > 0) cv.AddChild(Ui.Label($"Cuesta {Ui.Money(a.Cost)}", 19, Ui.Warning, Ui.Bold));
            row.AddChild(card);
        }
        return stage;
    }

    /// <summary>What a session left, and on to the next.</summary>
    private Control ResultView(TestSessionResponse s, PreseasonTestResponse test)
    {
        int found = s.News.Count(n => n.Kind == TestNewsResponse.Found);
        var (stage, v) = TestBoard(s, found > 0 ? $"{Count(found, "problema resuelto", "problemas resueltos")}" : s.News.Any(n => n.Kind == TestNewsResponse.Symptom) ? "Tenemos una pista" : "Tanda terminada");
        var tiles = new List<(string, string, Color)> { ("Vueltas", s.Laps.ToString(), Ui.Text), ("Mejor vuelta", LocalGameApi.LapText(s.LapMs), Ui.Text) };
        if (s.Focus != PreseasonTest.Rivals) tiles.Add(($"{PreseasonTest.AreaName(s.Focus)}: revisado", $"{s.Before:0} → {s.After:0} %", AreaColor(s.Focus).Lightened(0.2f)));
        Tiles(v, tiles.ToArray());
        var list = Ui.VBox(8);
        v.AddChild(Ui.Scroll(list));
        foreach (var n in s.News.OrderBy(n => Array.IndexOf(new[] { TestNewsResponse.Break, TestNewsResponse.Found, TestNewsResponse.Symptom, TestNewsResponse.Clean, TestNewsResponse.Info, TestNewsResponse.Bonus }, n.Kind)))
            list.AddChild(Enter(NewsRow(n), 0.1f + 0.15f * list.GetChildCount()));
        if (s.News.Count == 0) list.AddChild(Ui.Paragraph("Todo normal: nada raro en lo que habéis mirado.", 20, Ui.TextSecondary));
        var nav = Ui.HBox(12, v);
        nav.AddChild(Ui.Spacer());
        nav.AddChild(Ui.Button(test.NextSession > 0 ? "PREPARAR LA TARDE  ›" : "TERMINAR EL DÍA  ›", () => { _testShown = null; Build(); }, Ui.Variant.Primary, 380, 72));
        return stage;
    }

    private static Control NewsRow(TestNewsResponse n)
    {
        var (tone, tag) = n.Kind switch
        {
            TestNewsResponse.Found => (Ui.Success, "ARREGLADO"), TestNewsResponse.Symptom => (Ui.Warning, "PISTA"), TestNewsResponse.Break => (Ui.Danger, "AVERÍA"),
            TestNewsResponse.Clean => (Ui.Success, "REVISADO"), TestNewsResponse.Bonus => (Ui.Secondary, "EXTRA"), _ => (Ui.TextSecondary, "EN PISTA"),
        };
        var card = Ui.Card(PanelBg.Blend(new Color(tone, 0.12f)), new Color(tone, 0.6f), 18, 10);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var h = Ui.HBox(18, card);
        var t = Ui.Expand(Ui.VBox(2, h));
        t.AddChild(Fitted(Ui.Label(n.Title, 21, Ui.Text, Ui.Black)));
        if (n.Text != "") t.AddChild(Fitted(Ui.Label(n.Text, 17, Ui.TextSecondary)));
        var pill = Pill(tag, tone);
        pill.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(pill);
        return card;
    }

    /// <summary>Both sessions run: how the day went; the sheet comes out at midnight.</summary>
    private Control DayDone(PreseasonResponse p)
    {
        var test = p.Test!;
        var v = Ui.VBox(12);
        v.AddChild(Ui.Title($"Día {test.Day} terminado", 28));
        var row = Ui.HBox(12, v);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;
        foreach (var s in test.Sessions.Where(s => s.Day == test.Day))
        {
            var card = Ui.Expand(Ui.Card(Ui.Panel, new Color(AreaColor(s.Focus), 0.6f), 20, 16));
            card.SizeFlagsVertical = SizeFlags.ExpandFill;
            row.AddChild(card);
            var cv = Ui.VBox(10, card);
            var h = Ui.HBox(14, cv);
            h.AddChild(new TestGlyph(s.Focus) { Tint = AreaColor(s.Focus), CustomMinimumSize = new Vector2(48, 48) });
            var t = Ui.Expand(Ui.VBox(2, h));
            t.AddChild(Ui.Label(Cap(Half(s.Number)) + (LeagueDriverOf(s.DriverId) is { } d ? $" · {ShortName(d)}" : ""), 17, Ui.TextSecondary, Ui.Bold));
            t.AddChild(Fitted(Ui.Label(PreseasonTest.Focus(s.Focus).Name, 22, Ui.Text, Ui.Black)));
            cv.AddChild(Ui.Label($"{s.Laps} vueltas · {LocalGameApi.LapText(s.LapMs)}", 20, Ui.Text, Ui.Bold));
            foreach (var n in s.News.Take(4)) cv.AddChild(NewsRow(n));
        }
        var foot = Ui.HBox(14, v);
        foot.AddChild(Ui.Expand(Ui.Paragraph("La tabla de tiempos con los rivales sale a medianoche.", 19, Ui.TextSecondary)));
        foot.AddChild(Ui.Button("VER A LOS RIVALES  ›", () => { _testRivals = true; Build(); }, Ui.Variant.Ghost, 320, 64));
        return v;
    }

    private static string Secs(double s) => $"{Math.Abs(s):0.0}".Replace('.', ',');

    /// <summary>The rivals listed by the day's sheet instead of by their estimated pace.</summary>
    private bool _rivalsBySheet;

    /// <summary>
    /// The rivals seen from our car: whether each is quicker, about the same or slower than us and by how much (the
    /// engineers' estimate, as a stretch on a scale with us as the line), beside its lap on the last public sheet.
    /// </summary>
    private Control RivalsView(PreseasonResponse p)
    {
        var test = p.Test!;
        if (test.Estimates.FirstOrDefault(e => e.TeamId == MyTeam?.TeamId) is not { } us) return NoRivalsYet(test);
        int last = p.Laps.Select(l => l.Day).DefaultIfEmpty(0).Max();
        var sheet = p.Laps.Where(l => l.Day == last).OrderBy(l => l.LapMs).ToList();
        bool bySheet = _rivalsBySheet && sheet.Count > 0;
        long ours = (us.LowMs + us.HighMs) / 2;
        // Quicker or slower only when the whole stretch is on one side of us.
        int Side(PaceEstimateResponse e) => e.HighMs < ours ? -1 : e.LowMs > ours ? 1 : 0;
        var others = test.Estimates.Where(e => e != us).ToList();

        var v = Ui.VBox(6);
        var head = Ui.HBox(12, v);
        head.AddChild(Ui.Expand(Ui.Title(last > 0 ? $"Los rivales tras el día {last}" : "Los rivales", 28)));
        head.AddChild(Ui.Label($"Los conocemos al {test.Scouting} %", 18, AreaColor(PreseasonTest.Rivals), Ui.Bold));
        if (sheet.Count > 0)
            foreach (var (name, on) in new[] { ("POR RITMO", false), ("POR TABLA", true) })
            {
                var chip = Ui.Chip(name, on == bySheet, () => { _rivalsBySheet = on; Build(); }, 150);
                chip.CustomMinimumSize = new Vector2(150, 42);
                head.AddChild(chip);
            }

        // The answer first.
        var sum = Ui.HBox(10, v);
        foreach (var (side, one, many, tone) in new[] { (-1, "más rápido que tú", "más rápidos que tú", Ui.Danger), (0, "igualado o por ver", "igualados o por ver", Ui.Warning), (1, "más lento que tú", "más lentos que tú", Ui.Success) })
        {
            int n = others.Count(e => Side(e) == side);
            var card = Ui.Card(Ui.Panel.Blend(new Color(tone, 0.1f)), new Color(tone, 0.5f), 16, 7);
            card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var ch = Ui.HBox(12, card);
            ch.AddChild(Ui.Label(n.ToString(), 28, tone, Ui.Black));
            ch.AddChild(Fitted(Ui.Label(n == 1 ? one : many, 18, Ui.Text, Ui.Bold)));
            sum.AddChild(card);
        }
        if (Math.Abs(test.SinceSheetMs) >= 100)
            v.AddChild(Ui.Paragraph($"Tu coche es ahora {Secs(test.SinceSheetMs / 1000.0)} s más {(test.SinceSheetMs < 0 ? "rápido" : "lento")} que cuando se hizo la tabla{(test.SinceSheetMs < 0 ? ": piezas nuevas o problemas arreglados" : "")}. A los rivales se les juzga por lo que rodaron.", 17, test.SinceSheetMs < 0 ? Ui.Success : Ui.Warning));

        const int posW = 46, sheetW = 176, gapW = 116;
        var names = Ui.HBox(12, v);
        names.AddChild(Cell("", posW, 16, Ui.TextMuted));
        names.AddChild(Cell("EQUIPO", 270, 16, Ui.TextMuted, Ui.Bold));
        names.AddChild(Cell(last > 0 ? $"TABLA DÍA {last}" : "TABLA", sheetW, 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        names.AddChild(Fitted(Ui.Label("‹ MÁS RÁPIDO  ·  RITMO REAL ESTIMADO  ·  MÁS LENTO ›", 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center)));
        names.AddChild(Cell("CONTIGO", gapW, 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        var list = Ui.VBox(3);
        v.AddChild(Ui.Scroll(list));
        long low = test.Estimates.Min(e => e.LowMs), high = test.Estimates.Max(e => e.HighMs);
        float At(long ms) => (ms - low) / (float)Math.Max(1, high - low);
        int Place(string teamId) => sheet.FindIndex(l => l.TeamId == teamId) + 1;
        int k = 0;
        foreach (var e in bySheet ? test.Estimates.OrderBy(e => Place(e.TeamId)).ToList() : test.Estimates)
        {
            k++;
            bool me = e == us;
            int side = Side(e);
            var color = TeamColor(e.TeamId);
            var tone = me ? Colors.White : side < 0 ? Ui.Danger : side > 0 ? Ui.Success : Ui.Warning;
            var line = Ui.Card(me ? new Color(color, 0.22f) : Ui.Panel, me ? color : Ui.Border, 0, 5);
            list.AddChild(line);
            var h = Ui.HBox(12, line);
            h.AddChild(Cell(k.ToString(), posW, 20, Ui.Text, Ui.Black, HorizontalAlignment.Center));
            var name = Ui.HBox(10, h);
            name.CustomMinimumSize = new Vector2(270, 0);
            name.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(6, 28), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            name.AddChild(Fitted(Ui.Label(Team(e.TeamId)?.Name ?? e.TeamId, 19, Ui.Text, me ? Ui.Black : Ui.Bold)));
            // Another player's: whose.
            if (!me && e.Player != "")
            {
                var who = Pill(e.Player.Split(' ')[0].ToUpperInvariant(), Ui.Secondary);
                who.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                name.AddChild(who);
            }
            var lap = sheet.FirstOrDefault(l => l.TeamId == e.TeamId);
            h.AddChild(Cell(lap == null ? "—" : $"{Place(e.TeamId)}.º  {LocalGameApi.LapText(lap.LapMs)}", sheetW, 18, bySheet ? Ui.Text : Ui.TextSecondary, bySheet ? Ui.Bold : null, HorizontalAlignment.Right));
            h.AddChild(new PaceRange { From = At(e.LowMs), To = At(e.HighMs), Us = At(ours), Mine = me, Tone = tone, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 30) });
            double gap = ((e.LowMs + e.HighMs) / 2 - ours) / 1000.0;
            var g = Cell(me ? "TÚ" : $"{(gap < 0 ? "−" : "+")}{Secs(gap)} s", gapW - 14, 19, tone, Ui.Black, HorizontalAlignment.Right);
            h.AddChild(g);
            h.AddChild(new Control { CustomMinimumSize = new Vector2(2, 0) });
        }
        v.AddChild(Ui.Paragraph("Línea blanca: tú. Barra: dónde creemos que está su ritmo real (corta = seguros). Tabla: su mejor vuelta, con la gasolina que llevara.", 16, Ui.TextMuted));
        return v;
    }

    /// <summary>Before the first sheet: when it comes, and how not to wait for it.</summary>
    private Control NoRivalsYet(PreseasonTestResponse test)
    {
        var pink = AreaColor(PreseasonTest.Rivals);
        var stage = new Control { ClipContents = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var ground = new MailStripes { Tint = pink.Darkened(0.35f), MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.AddChild(ground);
        var pad = new MarginContainer();
        pad.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var (side, n) in new[] { ("left", 44), ("right", 44), ("top", 36), ("bottom", 36) }) pad.AddThemeConstantOverride("margin_" + side, n);
        stage.AddChild(pad);
        var v = Ui.VBox(28, pad);
        var h = Ui.HBox(28, v);
        h.SizeFlagsVertical = SizeFlags.ExpandFill;
        h.AddChild(new TestGlyph(PreseasonTest.Rivals) { Tint = pink, CustomMinimumSize = new Vector2(120, 120), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        var t = Ui.Expand(Ui.VBox(12, h));
        t.Alignment = BoxContainer.AlignmentMode.Center;
        t.AddChild(Ui.Title("Aún no sabemos cómo van", 38));
        t.AddChild(Ui.Paragraph("Aquí verás qué equipos son más rápidos que tú, cuáles van a tu ritmo y cuáles más lentos.", 21, Ui.TextSecondary));

        var ways = Ui.HBox(18, v);
        VBoxContainer Way(string when, string title, string text, Color tone)
        {
            var card = Ui.Expand(Ui.Card(PanelBg, new Color(tone, 0.6f), 28, 24));
            ways.AddChild(card);
            var cv = Ui.VBox(12, card);
            cv.AddChild(Ui.Label(when, 17, tone, Ui.Black));
            var tl = Ui.Paragraph(title, 24, Ui.Text);
            tl.AddThemeFontOverride("font", Ui.Black);
            cv.AddChild(tl);
            cv.AddChild(Ui.Paragraph(text, 18, Ui.TextSecondary));
            cv.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
            return cv;
        }
        var wait = Way("ESTA MEDIANOCHE", "Sale la primera tabla", "La mejor vuelta de cada equipo, con una primera estimación de su ritmo real.", Ui.Secondary);
        bool left = test.NextSession > 0 && test.Sessions.All(s => s.Done);
        var look = Way(left ? "SI NO QUIERES ESPERAR" : "MAÑANA", "Dedica una tanda a mirarlos", left ? "Tus ingenieros los miden desde el muro y la estimación sale mucho más fina." : "Hoy ya no te quedan tandas. Con una de mañana, la estimación será mucho más fina.", pink);
        wait.CustomMinimumSize = look.CustomMinimumSize = new Vector2(0, 230);
        if (left)
            look.AddChild(Ui.Button("PREPARAR ESA TANDA  ›", () => { _testFocus = PreseasonTest.Rivals; _testRivals = false; _testShown = null; Build(); }, Ui.Variant.Primary, 0, 64));
        return stage;
    }

    // ---------- Day 5: the board ----------

    /// <summary>The meeting: the objective, one thing to ask for, and on the right the deal and how the car came out of the test.</summary>
    private Control BoardDay(PreseasonResponse p)
    {
        var row = Ui.HBox(18);
        var left = Ui.VBox(10);
        row.AddChild(Ui.Scroll(left));
        bool closed = p.Plan.Condition != BoardCondition.None;
        left.AddChild(Ui.Title("1 · El objetivo", 26));
        left.AddChild(Ui.Paragraph((p.TestPlace is { } tp ? $"En el test fuimos {tp:0.#}.º de media. " : "") + (p.Proposed != null ? $"La junta propone {LocalGameApi.ObjectiveName(p.Proposed).ToLowerInvariant()}." : ""), 18, Ui.TextSecondary));
        var goals = Ui.HBox(10, left);
        foreach (var o in p.Proposed != null ? p.Objectives : new())
        {
            string id = o.Id;
            bool chosen = id == p.Plan.Objective;
            var card = PressCard(o.Name, chosen, () => { if (p.Open && !closed) SavePreseason(new PreseasonRequest { Objective = id }); }, out var v, 18, 12);
            card.Modulate = closed && !chosen ? new Color(1, 1, 1, 0.45f) : Colors.White;
            v.AddChild(Ui.Label(o.Name, 26, Ui.Text, Ui.Black));
            int step = Array.IndexOf(BoardObjective.All, p.Proposed) - Array.IndexOf(BoardObjective.All, id);
            v.AddChild(Ui.Label(step > 0 ? "Más ambicioso" : step < 0 ? "Más prudente" : "Lo que propone la junta", 17, step > 0 ? Ui.Warning : step < 0 ? Ui.Secondary : Ui.TextSecondary, Ui.Bold));
            v.AddChild(Ui.Label($"Premio {Ui.Money(o.Bonus)}", 17, Ui.Success, Ui.Bold));
            v.AddChild(Ui.Label(o.Penalty > 0 ? $"Multa {Ui.Money(o.Penalty)}" : "Sin multa", 17, o.Penalty > 0 ? Ui.Danger : Ui.TextMuted, Ui.Bold));
            goals.AddChild(card);
        }
        if (p.Open && p.Conditions.Count > 0)
        {
            var ask = Ui.HBox(12, left);
            ask.AddChild(Ui.Expand(Ui.Title("2 · Pide una condición", 26)));
            ask.AddChild(Ui.Label(closed ? "TRATO CERRADO" : p.AsksLeft == 0 ? "La junta no escucha más" : p.AsksLeft == 1 ? "Te queda 1 intento" : $"Tienes {p.AsksLeft} intentos", 18, closed ? Ui.Success : p.AsksLeft == 0 ? Ui.Danger : Ui.Warning, Ui.Bold));
            left.AddChild(Ui.Paragraph("Con un objetivo más ambicioso la junta es más generosa. Si acepta, el trato queda cerrado.", 17, Ui.TextMuted));
            var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            grid.AddThemeConstantOverride("h_separation", 10);
            grid.AddThemeConstantOverride("v_separation", 10);
            left.AddChild(grid);
            foreach (var c in p.Conditions) grid.AddChild(ConditionCard(p, c, closed));
        }

        var right = Ui.VBox(10);
        right.CustomMinimumSize = new Vector2(880, 0);
        row.AddChild(right);
        right.AddChild(Ui.Title("El trato", 26));
        DealTiles(right, p.Agreed);
        if (p.Test is not { } test) return row;
        if (GridForecast(test) is { } forecast) right.AddChild(forecast);
        right.AddChild(Ui.Title("Cómo sale el coche del test", 26));
        var areas = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        areas.AddThemeConstantOverride("h_separation", 10);
        areas.AddThemeConstantOverride("v_separation", 10);
        right.AddChild(areas);
        foreach (var a in test.Areas) areas.AddChild(Ui.Expand(AreaCard(a)));
        return row;
    }

    private Control ConditionCard(PreseasonResponse p, BoardConditionResponse c, bool closed)
    {
        bool mine = p.Plan.Condition == c.Id;
        var card = PressCard(c.Name, mine, () => AskBoard(c), out var v, 18, 12);
        if (!mine && (closed || c.Refused || p.AsksLeft == 0)) card.Modulate = new Color(1, 1, 1, 0.45f);
        var h = Ui.HBox(10, v);
        h.MouseFilter = MouseFilterEnum.Ignore;
        h.AddChild(Fitted(Ui.Label(c.Name, 22, Ui.Text, Ui.Black)));
        var pill = mine ? Pill("ACEPTADA", Ui.Success) : c.Refused ? Pill("RECHAZADA", Ui.Danger) : Pill($"{c.Chance} %", Ui.Tone(c.Chance));
        pill.MouseFilter = MouseFilterEnum.Ignore;
        h.AddChild(pill);
        v.AddChild(Ui.Paragraph(c.Text, 17, Ui.TextSecondary));
        var f = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore };
        f.AddThemeConstantOverride("h_separation", 16);
        void Fig(string text, Color tone) => f.AddChild(Ui.Label(text, 17, tone, Ui.Bold));
        var now = LocalGameApi.ObjectiveTerms(p.Plan.Objective);
        if (c.Terms.Advance != now.Advance) Fig($"Adelanto {Ui.Money(c.Terms.Advance)}", Ui.Secondary);
        if (c.Terms.Bonus != now.Bonus) Fig($"Premio {Ui.Money(c.Terms.Bonus)}", c.Terms.Bonus > now.Bonus ? Ui.Success : Ui.Warning);
        if (c.Terms.Penalty != now.Penalty) Fig($"Multa {Ui.Money(c.Terms.Penalty)}", c.Terms.Penalty > now.Penalty ? Ui.Danger : Ui.Success);
        if (c.Terms.ChallengePrize > 0) Fig($"+{Ui.Money(c.Terms.ChallengePrize)} si sale, sin multa", Ui.Success);
        v.AddChild(f);
        return card;
    }

    private async void AskBoard(BoardConditionResponse c)
    {
        if (MyTeam is not { } mine || _preseason is not { Open: true, AsksLeft: > 0 } || c.Refused) return;
        var r = await Menu.Call(Menu.Api.SetPreseason(_leagueId, mine.Id, new PreseasonRequest { Condition = c.Id }));
        if (r == null || !IsInsideTree()) return;
        _preseason = r;
        bool yes = r.Plan.Condition == c.Id;
        Menu.Toast(yes ? $"La junta acepta: {c.Name.ToLowerInvariant()}. Trato cerrado" : $"La junta dice que no a «{c.Name.ToLowerInvariant()}»", yes ? MainMenu.ToastKind.Success : MainMenu.ToastKind.Info);
        Build();
    }

    /// <summary>What is at stake with the board, in figures (and the extra challenge, if there is one).</summary>
    private static void DealTiles(VBoxContainer v, BoardTermsResponse t)
    {
        Tiles(v, ("Si se cumple", "+" + Ui.Money(t.Bonus), Ui.Success), ("Si no se cumple", t.Penalty > 0 ? "−" + Ui.Money(t.Penalty) : "Sin multa", t.Penalty > 0 ? Ui.Danger : Ui.TextSecondary),
            ("Adelanto", t.Advance > 0 ? Ui.Money(t.Advance) : "—", t.Advance > 0 ? Ui.Secondary : Ui.TextSecondary));
        if (t.Challenge == "") return;
        var card = Ui.Card(Ui.Panel.Blend(new Color(Gold, 0.1f)), new Color(Gold, 0.6f), 20, 12);
        v.AddChild(card);
        var h = Ui.HBox(14, card);
        var text = Ui.Expand(Ui.VBox(2, h));
        text.AddChild(Ui.Label("RETO EXTRA", 16, Gold, Ui.Black));
        text.AddChild(Fitted(Ui.Label(t.Challenge + (t.ChallengeProgress != "" ? $" · {t.ChallengeProgress}" : ""), 20, Ui.Text, Ui.Bold)));
        h.AddChild(Ui.Label((t.ChallengeMet ? "✓ " : "") + "+" + Ui.Money(t.ChallengePrize), 24, t.ChallengeMet ? Ui.Success : Gold, Ui.Black));
    }

    /// <summary>The engineers' grid for the first race, from their estimates, and between what places we may be.</summary>
    private Control? GridForecast(PreseasonTestResponse test)
    {
        if (test.Estimates.FirstOrDefault(e => e.TeamId == MyTeam?.TeamId) is not { } us) return null;
        int best = 1 + test.Estimates.Count(e => e != us && e.HighMs < us.LowMs), worst = 1 + test.Estimates.Count(e => e != us && e.LowMs < us.HighMs);
        var card = Ui.Card(Ui.Panel, Ui.Border, 18, 12);
        var v = Ui.VBox(8, card);
        v.AddChild(Fitted(Ui.Label(best == worst ? $"Según los ingenieros, somos el {best}.º coche" : $"Según los ingenieros, estamos entre el {best}.º y el {worst}.º coche", 20, Ui.Text, Ui.Bold)));
        var row = Ui.HBox(5, v);
        foreach (var e in test.Estimates)
        {
            bool ours = e == us;
            var color = TeamColor(e.TeamId);
            var tag = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 40) };
            tag.AddThemeStyleboxOverride("panel", Ui.Box(new Color(color, ours ? 0.55f : 0.2f), 6, 2, 2, ours ? Colors.White : new Color(color, 0.7f)));
            tag.AddChild(Ui.Label(Team(e.TeamId)?.Branding.Abbreviation ?? "?", 16, Ui.Text, ours ? Ui.Black : Ui.Bold, HorizontalAlignment.Center));
            row.AddChild(tag);
        }
        return card;
    }
}

/// <summary>A sign for each plan of the test, drawn: air, sliders, a tyre, a gear, an eye.</summary>
public partial class TestGlyph : Control
{
    public Color Tint = Colors.White;
    private readonly string _id;

    public TestGlyph(string id) { _id = id; MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Draw()
    {
        float s = Mathf.Min(Size.X, Size.Y);
        var o = (Size - new Vector2(s, s)) / 2;
        Vector2 P(float x, float y) => o + new Vector2(x, y) * s;
        float w = s * 0.075f;
        var box = new StyleBoxFlat { BgColor = new Color(Tint, 0.16f) };
        box.SetCornerRadiusAll((int)(s * 0.22f));
        DrawStyleBox(box, new Rect2(o, new Vector2(s, s)));
        switch (_id)
        {
            case PreseasonTest.Aero:
                foreach (var (y, len, curl) in new[] { (0.34f, 0.62f, 0.09f), (0.52f, 0.74f, 0f), (0.70f, 0.52f, -0.09f) })
                {
                    DrawLine(P(0.16f, y), P(0.1f + len, y), Tint, w, true);
                    if (curl != 0) DrawArc(P(0.1f + len, y - curl), Mathf.Abs(curl) * s, curl > 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2, curl > 0 ? -Mathf.Pi * 0.75f : Mathf.Pi * 0.75f, 16, Tint, w, true);
                }
                break;
            case PreseasonTest.Setup:
                foreach (var (x, y) in new[] { (0.28f, 0.62f), (0.5f, 0.36f), (0.72f, 0.55f) })
                {
                    DrawLine(P(x, 0.2f), P(x, 0.8f), new Color(Tint, 0.5f), w * 0.8f, true);
                    DrawCircle(P(x, y), s * 0.09f, Tint);
                }
                break;
            case PreseasonTest.Race:
                DrawArc(P(0.5f, 0.5f), s * 0.29f, 0, Mathf.Tau, 40, Tint, w * 1.7f, true);
                DrawArc(P(0.5f, 0.5f), s * 0.12f, 0, Mathf.Tau, 24, Tint, w * 0.8f, true);
                break;
            case PreseasonTest.Reliability:
                DrawArc(P(0.5f, 0.5f), s * 0.2f, 0, Mathf.Tau, 32, Tint, w * 1.3f, true);
                for (int i = 0; i < 8; i++)
                {
                    var d = Vector2.Right.Rotated(Mathf.Tau * i / 8);
                    DrawLine(P(0.5f, 0.5f) + d * s * 0.24f, P(0.5f, 0.5f) + d * s * 0.34f, Tint, w * 1.4f, true);
                }
                break;
            default:
                var lid = new List<Vector2>();
                for (int i = 0; i <= 16; i++) lid.Add(P(0.15f + 0.7f * i / 16, 0.5f - 0.2f * Mathf.Sin(Mathf.Pi * i / 16)));
                DrawPolyline(lid.ToArray(), Tint, w, true);
                DrawPolyline(lid.Select(p => new Vector2(p.X, 2 * P(0, 0.5f).Y - p.Y)).ToArray(), Tint, w, true);
                DrawCircle(P(0.5f, 0.5f), s * 0.1f, Tint);
                break;
        }
    }
}

/// <summary>A stretch of a scale: where a rival's pace may be, with our own as a line.</summary>
public partial class PaceRange : Control
{
    public float From, To, Us;
    public bool Mine;
    public Color Tone = Colors.White;

    public PaceRange() => MouseFilter = MouseFilterEnum.Ignore;

    public override void _Draw()
    {
        float room = Size.X - 24, y = Size.Y / 2;
        DrawLine(new Vector2(12, y), new Vector2(12 + room, y), new Color(1, 1, 1, 0.08f), 2);
        // Us, all the way down the list.
        float us = 12 + room * Us;
        DrawLine(new Vector2(us, -7), new Vector2(us, Size.Y + 7), new Color(1, 1, 1, 0.75f), 2);
        if (Mine) { DrawCircle(new Vector2(us, y), 9, Colors.White); return; }
        var bar = new StyleBoxFlat { BgColor = new Color(Tone, 0.55f) };
        bar.SetCornerRadiusAll(7);
        float a = 12 + room * From, b = 12 + room * To;
        DrawStyleBox(bar, new Rect2(a, y - 7, Mathf.Max(14, b - a), 14));
        DrawCircle(new Vector2((a + b) / 2, y), 5, Colors.White);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }
}

/// <summary>The circuit with the car lapping it for a few seconds (from a moment on, so a rebuilt page goes on where it was).</summary>
public partial class TestLapView : Control
{
    private readonly Vector2[] _line;
    private readonly Color _car;
    private readonly ulong _since;
    private readonly float _seconds;
    private bool _done;
    /// <summary>Told how far it has got (0..1) each frame, and once when it ends.</summary>
    public Action<float>? Moved;
    public Action? Finished;

    public TestLapView(TrackDefinition track, Color car, ulong since, float seconds)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        (_car, _since, _seconds) = (car, since, seconds);
        _line = track.CenterLine.Where((_, i) => i % 3 == 0).Select(p => new Vector2((float)p.X, (float)p.Y)).ToArray();
    }

    private float At => Mathf.Clamp((Time.GetTicksMsec() - _since) / 1000f / Mathf.Max(_seconds, 0.1f), 0, 1);

    public override void _Process(double delta)
    {
        if (_done) return;
        float at = At;
        Moved?.Invoke(at);
        QueueRedraw();
        if (at < 1) return;
        _done = true;
        // The page is built again: not from inside this node's own frame.
        if (Finished != null) Callable.From(Finished).CallDeferred();
    }

    public override void _Draw()
    {
        if (_line.Length < 3) return;
        var min = _line.Aggregate((a, b) => new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y)));
        var max = _line.Aggregate((a, b) => new Vector2(Mathf.Max(a.X, b.X), Mathf.Max(a.Y, b.Y)));
        var span = max - min;
        const float room = 40;
        float scale = Mathf.Min((Size.X - room) / Mathf.Max(span.X, 1), (Size.Y - room) / Mathf.Max(span.Y, 1));
        var offset = (Size - span * scale) / 2;
        var pts = _line.Select(p => (p - min) * scale + offset).Append((_line[0] - min) * scale + offset).ToArray();
        DrawPolyline(pts, new Color(0, 0, 0, 0.35f), 18, true);
        DrawPolyline(pts, new Color(1, 1, 1, 0.85f), 7, true);
        // Two seconds and a bit a lap, with a tail behind.
        float lap = (Time.GetTicksMsec() - _since) / 1000f / 2.2f % 1;
        for (int k = 14; k >= 0; k--)
        {
            float x = (lap - k * 0.006f + 1) % 1 * (pts.Length - 1);
            int i = (int)x;
            var p = pts[i].Lerp(pts[Math.Min(i + 1, pts.Length - 1)], x - i);
            if (k > 0) DrawCircle(p, 11 - k * 0.6f, new Color(_car, 0.5f - k * 0.03f));
            else { DrawCircle(p, 15, Colors.White); DrawCircle(p, 11, _car); }
        }
    }
}
