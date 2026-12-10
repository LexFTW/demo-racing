using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Online;
using Godot;

namespace DemoRacing.Game.Menu;

/// <summary>
/// Paddock: the league's home, made for a phone. On the left, the one thing to do now (the next Grand
/// Prix with a big CORRER button, or the current phase); on the right, short alert tiles with a count that
/// take you straight to what needs attention (new parts, worn parts, an idle factory, the era vote…).
/// </summary>
public partial class LeagueScreen
{
    /// <summary>Something that needs attention: a tile on the Paddock and a badge on its section's icon.</summary>
    private sealed record Alert(string Section, string Text, Color Color, Page Target);

    private List<Alert> Alerts()
    {
        var list = new List<Alert>();
        var mine = MyTeam;
        var league = _league;
        if (mine == null || league == null) return list;
        if (_dev != null)
        {
            var fitted = _dev.Parts.Where(p => p.FittedTo != null).ToList();
            int better = _dev.Parts.Count(p => p.FittedTo == null && fitted.Any(f => f.Type == p.Type && f.Performance < p.Performance));
            if (better > 0) list.Add(new("Coche", $"{better} pieza{(better > 1 ? "s" : "")} nueva{(better > 1 ? "s" : "")} sin montar", Ui.Success, Page.Cars));
            int worn = fitted.Count(p => p.Condition < 0.7);
            if (worn > 0) list.Add(new("Coche", $"{worn} pieza{(worn > 1 ? "s" : "")} gastada{(worn > 1 ? "s" : "")}", Ui.Warning, Page.Cars));
            bool factoryOpen = league.Status is not (LeagueStatus.Waiting or LeagueStatus.Closed);
            if (factoryOpen && _dev.Projects.Count == 0) list.Add(new("Coche", "La fábrica está parada", Ui.Warning, Page.Factory));
            else if (factoryOpen && _dev.Projects.Count > 0)
            {
                int soonest = _dev.Projects.Min(p => p.RacesLeft);
                list.Add(new("Coche", $"{_dev.Projects.Count} diseño{(_dev.Projects.Count > 1 ? "s" : "")} en marcha · {(soonest == 1 ? "listo tras la carrera" : $"{soonest} carreras")}", Ui.TextSecondary, Page.Factory));
            }
            if (league.NextEraId != null && _dev.Prep.Values.Sum() == 0)
                list.Add(new("Coche", $"Prepara el coche de la {Eras.Get(league.NextEraId).Name.ToLowerInvariant()}", Ui.Secondary, Page.Factory));
            if (_dev.Works is { } works)
                list.Add(new("Sede", $"Obras: {Eras.Name(Enum.Parse<Facility>(works.Facility)).ToLowerInvariant()} ({works.RacesLeft} carr.)", Ui.TextSecondary, Page.Facilities));
        }
        if (_era?.Vote is { Open: true, YourVote: null })
            list.Add(new("Campeonato", "Vota la próxima era", Ui.Secondary, Page.Rules));
        if (league.Status == LeagueStatus.DriverAuction)
            list.Add(new("Equipo", "Subasta de pilotos abierta", Ui.Secondary, Page.Auctions));
        int staff = _staff.Count(s => s.LeagueTeamId == mine.Id);
        if (staff < 6 && league.Status != LeagueStatus.DriverAuction)
            list.Add(new("Equipo", $"Personal {staff}/6: hay puestos libres", staff == 0 ? Ui.Warning : Ui.TextSecondary, Page.Market));
        return list;
    }

    /// <summary>Alerts that call for action (not the informative ones) per section, for the bottom bar.</summary>
    private int Badge(string section) => Alerts().Count(a => a.Section == section && a.Color != Ui.TextSecondary && section != "Paddock");

    private void BuildSummary()
    {
        var league = _league!;
        var mine = MyTeam;
        var row = Ui.HBox(18, _body);
        row.SizeFlagsVertical = SizeFlags.ExpandFill;

        var hero = Ui.Card(Ui.Panel, new Color(Ui.Primary, 0.45f), 26, 20);
        hero.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        hero.SizeFlagsStretchRatio = 1.35f;
        hero.CustomMinimumSize = new Vector2(0, 600);
        row.AddChild(hero);
        BuildHero(Ui.VBox(10, hero), league, mine);

        var side = Ui.VBox(12, row);
        side.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        if (mine == null) { side.AddChild(Ui.Paragraph("No se ha encontrado la escudería asignada a tu usuario.")); return; }
        foreach (var alert in Alerts().Take(5)) side.AddChild(AlertTile(alert));
        if (LastRace is { } last) side.AddChild(LastRaceCard(last, mine));
    }

    private void BuildHero(VBoxContainer v, LeagueResponse league, LeagueTeamResponse? mine)
    {
        var me = _season?.Teams.FirstOrDefault(t => t.Id == mine?.TeamId);
        string standing = me == null || _season!.Races.Count == 0 ? "" : $"{me.Position}º en constructores · {me.Points} pts";
        if (league.Status == LeagueStatus.Season && NextRound is { } next)
        {
            var top = Ui.HBox(18, v);
            var info = Ui.VBox(4);
            info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            top.AddChild(info);
            info.AddChild(Ui.Caption($"Ronda {next.Round} de {_season!.Calendar.Count}", 17));
            info.AddChild(Ui.Title(next.Name, 38));
            info.AddChild(Ui.Label(next.Country, 20, Ui.TextSecondary));
            if (standing.Length > 0) info.AddChild(Ui.Label(standing, 20, Ui.Text, Ui.Bold));
            var outline = new TrackOutline(TrackLibrary.Get(next.TrackId)) { CustomMinimumSize = new Vector2(300, 190) };
            top.AddChild(outline);
            v.AddChild(Ui.Spacer(false));
            if (mine != null)
                v.AddChild(Ui.Button("CORRER  ›", () => Menu.LaunchRace(_leagueId, mine.TeamId, Lineup(), next.TrackId, next.Round, Cars(), league.EraId), Ui.Variant.Primary, 0, 92));
            return;
        }

        var (title, text, action, target) = league.Status switch
        {
            LeagueStatus.DriverAuction => ("Subasta de pilotos", "Los 22 pilotos salen a subasta a ciegas: cada ronda revela más datos. Solo puedes fichar a dos.", "IR A LAS SUBASTAS", Page.Auctions),
            LeagueStatus.StaffNegotiations => ("Fichajes de personal", "Completa tu ingeniería, los jefes de departamento y el pit crew.", "IR AL MERCADO", Page.Market),
            LeagueStatus.Preseason => ("Pretemporada", $"Prepara el coche y el equipo antes del {LeagueCalendar.Get(league.Calendar.FirstOrDefault() ?? "").Name}.", "IR A LA FÁBRICA", Page.Factory),
            LeagueStatus.Offseason or LeagueStatus.Closed => ($"Fin de la temporada {league.SeasonNumber}", ChampionText(), "VER CLASIFICACIÓN", Page.Standings),
            _ => ("Temporada", NextRoundText(), "VER CALENDARIO", Page.Calendar),
        };
        v.AddChild(Ui.Caption($"Temporada {league.SeasonNumber} · {Eras.Get(league.EraId).Name}", 17));
        v.AddChild(Ui.Title(title, 38));
        v.AddChild(Ui.Paragraph(text, 20, Ui.TextSecondary));
        if (standing.Length > 0) v.AddChild(Ui.Label(standing, 20, Ui.Text, Ui.Bold));
        v.AddChild(Ui.Spacer(false));
        var actions = Ui.HBox(12, v);
        actions.AddChild(Ui.Expand(Ui.Button(action + "  ›", () => Go(target), Ui.Variant.Secondary, 0, 76)));
        if (league.Status == LeagueStatus.Preseason && mine != null)
            actions.AddChild(Ui.Expand(Ui.Button("TEST  ›", () => Menu.LaunchRace(_leagueId, mine.TeamId, Lineup(), league.Calendar.FirstOrDefault(), null, Cars(), league.EraId), Ui.Variant.Ghost, 0, 76)));
        // On the on-device server the owner moves the league on.
        if (GameServices.Local is { } local && league.OwnerId == Menu.User?.UserId && league.Status != LeagueStatus.Season)
        {
            string label = league.Status switch
            {
                LeagueStatus.Offseason or LeagueStatus.Closed => $"EMPEZAR LA TEMPORADA {league.SeasonNumber + 1}",
                LeagueStatus.Preseason => "EMPEZAR LA TEMPORADA",
                _ => "SIGUIENTE FASE",
            };
            v.AddChild(Ui.Button(label + "  ›", async () =>
            {
                var r = await Menu.Call(local.AdvanceLeagueStage(_leagueId));
                if (r != null) { Menu.Toast($"Fase: {HomeScreen.StatusLabel(r.Status)}", MainMenu.ToastKind.Success); await Refresh(); }
            }, Ui.Variant.Primary, 0, 92));
        }
    }

    /// <summary>A big tappable alert: a coloured edge, the text and a chevron.</summary>
    private Control AlertTile(Alert alert)
    {
        var b = new Button { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 74) };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var box = Ui.Box(st is "pressed" or "hover_pressed" ? new Color(alert.Color, 0.22f) : new Color(alert.Color, 0.1f), 12, 20, 10);
            box.BorderColor = alert.Color;
            box.BorderWidthLeft = 8;
            b.AddThemeStyleboxOverride(st, box);
        }
        var h = Ui.HBox(10);
        h.MouseFilter = MouseFilterEnum.Ignore;
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.OffsetLeft = 26; h.OffsetRight = -18;
        var label = Ui.Label(alert.Text, 21, Ui.Text, Ui.Bold);
        label.MouseFilter = MouseFilterEnum.Ignore;
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(label);
        var arrow = Ui.Label("›", 34, alert.Color, Ui.Bold);
        arrow.MouseFilter = MouseFilterEnum.Ignore;
        arrow.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(arrow);
        b.AddChild(h);
        b.Pressed += () => Go(alert.Target);
        return b;
    }

    // ---------- Reglamento ----------

    private void BuildRules()
    {
        if (_era == null) { _body.AddChild(Ui.Paragraph("No se ha podido cargar el reglamento.")); return; }
        _body.AddChild(EraCard(_era, MyTeam));
    }
}

/// <summary>The circuit's outline, drawn from its centre line (the Paddock's next Grand Prix).</summary>
public partial class TrackOutline : Control
{
    private readonly Vector2[] _points;

    public TrackOutline(TrackDefinition track)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _points = track.CenterLine.Where((_, i) => i % 3 == 0).Select(p => new Vector2((float)p.X, (float)p.Y)).ToArray();
    }

    public override void _Draw()
    {
        if (_points.Length < 3) return;
        var min = _points.Aggregate((a, b) => new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y)));
        var max = _points.Aggregate((a, b) => new Vector2(Mathf.Max(a.X, b.X), Mathf.Max(a.Y, b.Y)));
        var span = max - min;
        float scale = Mathf.Min((Size.X - 20) / Mathf.Max(span.X, 1), (Size.Y - 20) / Mathf.Max(span.Y, 1));
        var offset = (Size - span * scale) / 2;
        var pts = _points.Select(p => (p - min) * scale + offset).Append((_points[0] - min) * scale + offset).ToArray();
        DrawPolyline(pts, new Color(1, 1, 1, 0.9f), 6, true);
        DrawCircle(pts[0], 9, Ui.Primary);
    }
}
