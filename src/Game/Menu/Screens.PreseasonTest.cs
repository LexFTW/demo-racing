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

    private Control LaunchStage(PreseasonResponse p)
    {
        var row = Ui.HBox(14);
        var stage = Ui.Expand(new Control { ClipContents = true });
        row.AddChild(stage);
        if (Teams.All.FirstOrDefault(t => t.Id == MyTeam!.TeamId) is { } team)
        {
            var parts = _cars.FirstOrDefault(c => c.TeamId == team.Id && c.Slot == 1)?.Parts;
            var car = new Showroom(team, Drivers.All.FirstOrDefault(x => x.TeamId == team.Id) ?? Drivers.All[0], parts: parts != null ? CarKits.Generations(parts) : null);
            car.SetAnchorsPreset(LayoutPreset.FullRect);
            stage.AddChild(car);
        }
        var livery = Ui.Button("DECORACIÓN  ›", () => Go(Page.Livery), Ui.Variant.Ghost, 240, 56);
        livery.SetAnchorsPreset(LayoutPreset.BottomLeft);
        (livery.OffsetLeft, livery.OffsetTop, livery.OffsetRight, livery.OffsetBottom) = (16, -72, 256, -16);
        foreach (var st in new[] { "normal", "hover", "pressed" }) livery.AddThemeStyleboxOverride(st, Ui.Box(PanelBg, 8, 18, 8, Ui.TextMuted));
        stage.AddChild(livery);

        var side = Ui.VBox(10);
        var scroll = Ui.Scroll(side);
        scroll.CustomMinimumSize = new Vector2(860, 0);
        scroll.SizeFlagsHorizontal = SizeFlags.Fill;
        row.AddChild(scroll);
        side.AddChild(Ui.Title("Concepto del coche", 28));
        side.AddChild(Ui.Paragraph("Para toda la temporada. Se puede cambiar hasta que salga a pista mañana.", 17, Ui.TextMuted));
        foreach (var o in p.Concepts)
        {
            string id = o.Id;
            var shift = LocalGameApi.ConceptShift(id).OrderByDescending(kv => kv.Value).Select(kv => ($"{CarDevelopment.Name(kv.Key)} {(kv.Value > 0 ? "+" : "−")}{Math.Abs(kv.Value):0.##}", kv.Value > 0 ? Ui.Success : Ui.Danger));
            side.AddChild(OptionCard(o.Name, o.Description, id == p.Plan.Concept, () => SavePreseason(new PreseasonRequest { Concept = id }), shift));
        }
        side.AddChild(Ui.Title("Presentación", 28));
        foreach (var o in p.Launches)
        {
            string id = o.Id;
            side.AddChild(OptionCard(o.Name, o.Description, id == p.Plan.Launch, () => SavePreseason(new PreseasonRequest { Launch = id }),
                new[] { (o.Cost > 0 ? $"Cuesta {Ui.Money(o.Cost)}" : "Gratis", o.Cost > 0 ? Ui.Warning : Ui.Success) }));
        }
        return row;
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
            v.AddChild(Fitted(Ui.Label(i.Found ? $"✓ {i.Name}" : i.Name, 17, i.Found ? Ui.Success : Ui.Warning, Ui.Bold)));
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

    /// <summary>Each team's best lap on the last sheet and where the engineers believe its real pace is.</summary>
    private Control RivalsView(PreseasonResponse p)
    {
        var test = p.Test!;
        var v = Ui.VBox(8);
        var head = Ui.HBox(14, v);
        int last = p.Laps.Select(l => l.Day).DefaultIfEmpty(0).Max();
        head.AddChild(Ui.Expand(Ui.Title(last > 0 ? $"Tras el día {last}" : "El ritmo de los rivales", 28)));
        head.AddChild(Ui.Label($"Los conocemos al {test.Scouting} %", 19, AreaColor(PreseasonTest.Rivals), Ui.Bold));
        if (test.Estimates.Count == 0)
        {
            v.AddChild(Ui.Paragraph("Todavía no hay datos: la primera tabla sale esta medianoche. Si dedicas una tanda a mirar a los rivales, los ingenieros ya podrán estimar su ritmo.", 20, Ui.TextSecondary));
            return v;
        }
        var columns = Ui.HBox(14, v);
        columns.AddChild(Cell("", 44, 16, Ui.TextMuted));
        columns.AddChild(Cell("EQUIPO", 250, 16, Ui.TextMuted, Ui.Bold));
        columns.AddChild(Cell("EN LA TABLA", 170, 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Right));
        columns.AddChild(Ui.Expand(Ui.Label("RITMO REAL ESTIMADO  ·  más rápido a la izquierda", 16, Ui.TextMuted, Ui.Bold, HorizontalAlignment.Center)));
        var list = Ui.VBox(5);
        v.AddChild(Ui.Scroll(list));
        var sheet = p.Laps.Where(l => l.Day == last).OrderBy(l => l.LapMs).ToList();
        long low = test.Estimates.Min(e => e.LowMs), high = test.Estimates.Max(e => e.HighMs);
        int k = 0;
        foreach (var e in test.Estimates)
        {
            k++;
            bool ours = e.TeamId == MyTeam?.TeamId;
            var color = TeamColor(e.TeamId);
            var line = Ui.Card(ours ? new Color(color, 0.22f) : Ui.Panel, ours ? color : Ui.Border, 0, 7);
            list.AddChild(line);
            var h = Ui.HBox(14, line);
            h.AddChild(Cell(k.ToString(), 44, 20, k <= 3 ? Ui.Warning : Ui.Text, Ui.Black, HorizontalAlignment.Center));
            var name = Ui.HBox(10, h);
            name.CustomMinimumSize = new Vector2(250, 0);
            name.AddChild(new ColorRect { Color = color, CustomMinimumSize = new Vector2(6, 28), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            name.AddChild(Fitted(Ui.Label(Team(e.TeamId)?.Name ?? e.TeamId, 19, Ui.Text, Ui.Bold)));
            var lap = sheet.FirstOrDefault(l => l.TeamId == e.TeamId);
            h.AddChild(Cell(lap == null ? "—" : $"{sheet.IndexOf(lap) + 1}.º · {LocalGameApi.LapText(lap.LapMs)}", 170, 18, Ui.TextSecondary, null, HorizontalAlignment.Right));
            h.AddChild(new PaceRange { From = (e.LowMs - low) / (float)(high - low), To = (e.HighMs - low) / (float)(high - low), Tone = ours ? Colors.White : color.Lightened(0.15f), SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 30) });
        }
        v.AddChild(Ui.Paragraph("Cuanto más corta la barra, más seguros estamos. En la tabla cada uno rueda con su gasolina, y algunos esconden su ritmo.", 16, Ui.TextMuted));
        return v;
    }

    // ---------- Day 5: the board ----------

    private Control BoardDay(PreseasonResponse p)
    {
        var row = Ui.HBox(16);
        var left = Ui.Expand(Ui.VBox(12));
        var scroll = Ui.Scroll(left);
        row.AddChild(scroll);
        left.AddChild(Ui.Title("Reunión con la junta", 30));
        if (p.Proposed != null)
        {
            left.AddChild(Ui.Paragraph((p.TestPlace is { } tp ? $"En el test fuimos {tp:0.#}.º de media. " : "") + $"La junta propone: {LocalGameApi.ObjectiveName(p.Proposed).ToLowerInvariant()}." + (p.Open ? " Puedes ir un paso más allá o ser más prudente." : ""), 20, Ui.TextSecondary));
            foreach (var o in p.Objectives)
            {
                string id = o.Id;
                var figures = new List<(string, Color)> { ($"Premio {Ui.Money(o.Bonus)}", Ui.Success) };
                if (o.Penalty > 0) figures.Add(($"Multa {Ui.Money(o.Penalty)}", Ui.Danger));
                if (o.Advance > 0) figures.Add(($"Adelanta {Ui.Money(o.Advance)} para desarrollo", Ui.Secondary));
                left.AddChild(OptionCard(o.Name + (id == p.Proposed ? " · propuesta de la junta" : ""), o.Description, id == p.Plan.Objective, () => { if (p.Open) SavePreseason(new PreseasonRequest { Objective = id }); }, figures));
            }
        }
        if (p.Test is { } test)
        {
            var right = Ui.VBox(8);
            right.CustomMinimumSize = new Vector2(760, 0);
            row.AddChild(right);
            right.AddChild(Ui.Title("Cómo sale el coche del test", 26));
            foreach (var a in test.Areas) right.AddChild(AreaCard(a));
        }
        return row;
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

/// <summary>A stretch of a scale: where a rival's pace may be.</summary>
public partial class PaceRange : Control
{
    public float From, To;
    public Color Tone = Colors.White;

    public PaceRange() => MouseFilter = MouseFilterEnum.Ignore;

    public override void _Draw()
    {
        float room = Size.X - 24, y = Size.Y / 2;
        DrawLine(new Vector2(12, y), new Vector2(12 + room, y), new Color(1, 1, 1, 0.08f), 2);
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
