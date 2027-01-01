using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;

namespace DemoRacing.Online;

/// <summary>The message templates: the copy built into the game, read once.</summary>
public static partial class EventTemplates
{
    private static List<EventTemplate>? _default;

    public static List<EventTemplate> Default => _default ??= Parse(DefaultJson);

    public static List<EventTemplate> Parse(string json) =>
        JsonSerializer.Deserialize<List<EventTemplate>>(json, Json.Options) ?? new();
}

/// <summary>
/// Team messages, as in Motorsport Manager: two days before each Grand Prix and the day after it, people in
/// the team (a driver, the race engineer, a chief, the mechanics, a sponsor) bring up a situation and the
/// manager picks what to do. Choices move driver form (points on top of each stat, capped ±5, that ease
/// back by one after every race), money or a part's condition. Unanswered, a message applies its default
/// option when it runs out (before the start, or a day after the race); AI teams answer at once.
/// </summary>
public sealed partial class LocalGameApi
{
    public const int FormCap = 5;
    private const int PreDays = 2;          // days before the race the pre-race messages come
    private const int MaxPerTeam = 2;       // messages per team each time
    private const int MaxNotices = 40;      // notices kept per team (the oldest go)

    /// <summary>The templates in use: the built-in ones, or those the server loads from Supabase.</summary>
    public List<EventTemplate> Templates { get; set; } = EventTemplates.Default;

    public sealed class StoredMessage
    {
        public TeamMessageResponse Message { get; set; } = new();
        /// <summary>Real moment it runs out, as the league clock reads it.</summary>
        public DateTime Expires { get; set; }
    }

    public static readonly Dictionary<string, string> StatNames = new()
    {
        ["pace"] = "Ritmo", ["braking"] = "Frenada", ["racecraft"] = "Pilotaje", ["defending"] = "Defensa",
        ["consistency"] = "Consistencia", ["tyreManagement"] = "Neumáticos", ["starts"] = "Salidas",
    };

    /// <summary>
    /// What a league's drivers race with on top of their base: trained points plus form plus the season bonus (driver key → stat →
    /// points). The game's own race and the simulated ones both use it.
    /// </summary>
    /// <summary>
    /// The overall a driver races with: his overall (training included) plus the season bonus (every stat) and
    /// his form, weighted like the overall (pace counts most).
    /// </summary>
    public static int RaceOverall(LeagueDriverResponse d)
    {
        double form = 0.4 * d.Form.GetValueOrDefault("pace") + 0.6 * DriverStatKeys.Sum(k => d.Form.GetValueOrDefault(k)) / DriverStatKeys.Length;
        return Math.Clamp(d.Overall + d.SeasonBonus + (int)Math.Round(form), 1, 99);
    }

    public static Dictionary<string, Dictionary<string, int>> RaceAdjustments(IEnumerable<LeagueDriverResponse> drivers) =>
        drivers.Where(d => d.Trained.Count > 0 || d.Form.Values.Any(v => v != 0) || d.SeasonBonus != 0).ToDictionary(d => d.DriverId, d =>
            DriverStatKeys.ToDictionary(k => k, k => d.Trained.GetValueOrDefault(k) + d.Form.GetValueOrDefault(k) + d.SeasonBonus));

    // ---------- API ----------

    public Task<ApiResult<List<TeamMessageResponse>>> GetMessages(string leagueId, string leagueTeamId)
    {
        if (!_s.Leagues.Any(l => l.Id == leagueId)) return Done(NotFound<List<TeamMessageResponse>>("Liga"));
        if (!_s.LeagueTeams.Any(t => t.Id == leagueTeamId && t.LeagueId == leagueId)) return Done(NotFound<List<TeamMessageResponse>>("Equipo"));
        Sync(leagueId);
        var now = Clock();
        var list = _s.Messages.Where(m => m.Message.LeagueTeamId == leagueTeamId)
            .OrderBy(m => m.Message.AnsweredOptionId == null ? 0 : m.Message.Notice && !m.Message.Read ? 1 : 2)
            .ThenByDescending(m => m.Message.Day)
            .Take(30).Select(m => View(m, now)).ToList();
        return Done(ApiResult<List<TeamMessageResponse>>.Ok(list));
    }

    public Task<ApiResult<TeamMessageResponse>> AnswerMessage(string leagueId, string leagueTeamId, string messageId, AnswerMessageRequest req)
    {
        Sync(leagueId);
        var stored = _s.Messages.FirstOrDefault(m => m.Message.Id == messageId && m.Message.LeagueTeamId == leagueTeamId && m.Message.LeagueId == leagueId);
        if (stored == null) return Done(NotFound<TeamMessageResponse>("Mensaje"));
        if (stored.Message.Notice)
        {
            // A notice has nothing to decide: answering it marks it read.
            if (!stored.Message.Read) { stored.Message.Read = true; Commit(); }
            return Done(ApiResult<TeamMessageResponse>.Ok(View(stored, Clock())));
        }
        if (stored.Message.AnsweredOptionId != null) return Done(Conflict<TeamMessageResponse>("Ya está decidido"));
        if (stored.Message.Raise != null)
        {
            // Not negotiating: he rescinds and leaves at the end of the season.
            if (req.OptionId != "refuse") return Done(Invalid<TeamMessageResponse>("Esto se negocia: haz una propuesta"));
            if (_s.Drivers.FirstOrDefault(d => d.LeagueId == leagueId && d.DriverId == stored.Message.DriverId) is { } driver) Rescind(driver, stored.Message);
            stored.Message.Reply = "«Entendido. Cumpliré hasta final de temporada y luego buscaré equipo.»";
            stored.Message.Raise.LastReply = stored.Message.Reply;
            Commit();
            return Done(ApiResult<TeamMessageResponse>.Ok(View(stored, Clock())));
        }
        var option = TemplateOption(stored.Message, req.OptionId);
        if (option == null) return Done(Invalid<TeamMessageResponse>("Esa opción no existe"));
        var team = _s.LeagueTeams.First(t => t.Id == leagueTeamId);
        long cost = -(long)option.Effects.Where(e => e.Type == "money" && e.Amount < 0).Sum(e => e.Amount);
        if (cost > 0 && CanSpend(team, cost) is { } why) return Done(Conflict<TeamMessageResponse>(why));
        Resolve(stored, option, expired: false);
        Commit();
        Publish(leagueId, "MessageAnswered", new { leagueTeamId, messageId });
        return Done(ApiResult<TeamMessageResponse>.Ok(View(stored, Clock())));
    }

    // ---------- Notices ----------

    /// <summary>
    /// News for a manager's inbox, with nothing to decide (computer-run teams get none). Only the last
    /// <see cref="MaxNotices"/> of a team are kept.
    /// </summary>
    private TeamMessageResponse? Notify(LeagueTeamResponse team, string sender, string senderName, string subject, string body, string? link, string? partId = null)
    {
        if (IsAiTeam(team) || _s.Leagues.FirstOrDefault(l => l.Id == team.LeagueId) is not { } league) return null;
        var message = new TeamMessageResponse
        {
            Id = NewId(), LeagueId = league.Id, LeagueTeamId = team.Id, Kind = "notice", Notice = true,
            Round = RacesOf(league.Id).Count, Sender = sender, SenderName = senderName, Subject = subject, Body = body,
            Link = link, PartId = partId, Day = league.ProcessedDay, AnsweredOptionId = "",
        };
        _s.Messages.Add(new StoredMessage { Expires = Clock(), Message = message });
        var notices = _s.Messages.Where(m => m.Message.LeagueTeamId == team.Id && m.Message.Notice).ToList();
        foreach (var old in notices.Take(Math.Max(0, notices.Count - MaxNotices))) _s.Messages.Remove(old);
        Push(team, PushKind.Of(link), subject, body, link, message.Id);
        return message;
    }

    /// <summary>A part is built: what it gives against what was forecast (for the wings, how the tunnel correlated with the track).</summary>
    private void NotifyPartBuilt(LeagueTeamResponse team, string name, int units, int gain, DesignProjectResponse? design = null)
    {
        string verdict = "";
        if (design != null)
        {
            string how = CarDevelopment.Correlation(gain, design.MinGain, design.MaxGain);
            bool aero = Enum.TryParse<CarPartType>(design.Type, out var t) && CarDevelopment.UsesTunnel(t);
            verdict = aero
                ? $" Correlación túnel–pista: {how} (esperábamos de +{design.MinGain} a +{design.MaxGain}{(design.TunnelHours > 0 ? $", con {design.TunnelHours} h de túnel" : ", sin horas de túnel")})."
                : $" Ha salido {how} (de +{design.MinGain} a +{design.MaxGain}).";
        }
        var m = Notify(team, "chief", "Departamento de diseño", $"Pieza lista: {name}",
            $"Ha salido de fábrica {(units == 1 ? "una unidad" : $"{units} unidades")} de {name}, con +{gain} de rendimiento sobre la mejor que tenías.{verdict} Ya puedes montarla en el coche.",
            "cars");
        // What the app shows on its own screen when the part arrives.
        if (m != null && design != null)
            m.PartReveal = new PartRevealResponse
            {
                Type = design.Type, Name = name, Units = units, Gain = gain, MinGain = design.MinGain, MaxGain = design.MaxGain,
                TunnelHours = design.TunnelHours, Correlation = CarDevelopment.Correlation(gain, design.MinGain, design.MaxGain),
                Aero = Enum.TryParse<CarPartType>(design.Type, out var pt) && CarDevelopment.UsesTunnel(pt),
            };
    }

    private void NotifyWorksDone(LeagueTeamResponse team, Facility facility, int level) =>
        Notify(team, "hq", "Obras de la sede", $"Obras terminadas: {Eras.Name(facility)}",
            $"{Eras.Name(facility)} ya está en el nivel {level} y sus ventajas cuentan desde hoy. La sede queda libre para empezar otra mejora.{(Specialties.Pending(team.Specialties, facility, level) != null ? " Y ya puedes elegir su especialidad." : "")}",
            "facilities");

    private void NotifySpecialty(LeagueTeamResponse team, Facility facility, int tier)
    {
        if (Specialties.Chosen(team.Specialties, facility, tier) is not { } s) return;
        Notify(team, "hq", "Obras de la sede", $"{Eras.Name(facility)}: nueva especialidad", $"Desde hoy, {s.Name}: {s.What}.", "facilities");
    }

    private void NotifySponsorEnded(LeagueTeamResponse team, SponsorContractResponse c)
    {
        string slot = Enum.TryParse<SponsorSlot>(c.Slot, out var s) ? Sponsors.SlotName(s).ToLowerInvariant() : c.Slot;
        string bonuses = c.BonusesWon == 0 ? "sin ningún bonus" : c.BonusesWon == 1 ? "con un bonus conseguido" : $"con {c.BonusesWon} bonus conseguidos";
        Notify(team, "sponsor", c.Name, $"Fin del contrato con {c.Name}",
            $"Tras {c.Races} carrera{(c.Races == 1 ? "" : "s")}, termina el patrocinio de {c.Name} en el hueco {slot}. Te ha dejado {Ui(c.Paid)} en total, {bonuses}. El hueco queda libre: busca un nuevo patrocinador.",
            "sponsors");
    }

    // ---------- Coming ----------

    /// <summary>Two days before a Grand Prix: the pre-race messages of that round (once).</summary>
    private void MaybePreRaceMessages(LeagueResponse league, int day)
    {
        if (league.Status != LeagueStatus.Season) return;
        int done = RacesOf(league.Id).Count;
        if (done >= league.RaceDays.Count) return;
        int raceDay = league.RaceDays[done];
        if (day < raceDay - PreDays || day > raceDay) return;
        int round = done + 1;
        if (_s.Messages.Any(m => m.Message.LeagueId == league.Id && m.Message.Kind == "pre" && m.Message.Round == round)) return;
        var start = StartOf(league);
        var expires = start.AddDays(raceDay - league.DayOffset).ToDateTime(new TimeOnly(Math.Clamp(league.RaceHour, 0, 23), 0));
        Generate(league, "pre", round, day, expires, null);
    }

    /// <summary>After a Grand Prix: its post-race messages, a day to answer.</summary>
    private void PostRaceMessages(LeagueResponse league, int round, IReadOnlyList<RaceEntry> classification)
    {
        int day = TodayOf(league);
        var expires = StartOf(league).AddDays(day + 2 - league.DayOffset).ToDateTime(TimeOnly.MinValue);
        Generate(league, "post", round, day, expires, classification);
    }

    private void Generate(LeagueResponse league, string kind, int round, int day, DateTime expires, IReadOnlyList<RaceEntry>? race)
    {
        string trackId = round - 1 < league.Calendar.Count ? league.Calendar[round - 1] : "";
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && t.DriverIds.Count > 0).ToList())
        {
            var candidates = new List<(EventTemplate T, Context C, double W)>();
            foreach (var t in Templates.Where(t => t.Enabled && t.Kind == kind && t.Options.Count > 0))
            {
                // Not again too soon to the same team.
                if (_s.Messages.Any(m => m.Message.LeagueTeamId == team.Id && m.Message.TemplateId == t.Id && round - m.Message.Round < Math.Max(1, t.Cooldown) && m.Message.Round != round)) continue;
                if (Trigger(league, team, t.Trigger, round, race) is { } c) candidates.Add((t, c, t.Weight));
            }
            var chosen = new List<(EventTemplate T, Context C)>();
            for (int n = 0; n < MaxPerTeam && candidates.Count > 0; n++)
            {
                double total = candidates.Sum(c => c.W), pick = Roll($"{team.Id}{kind}{round}{n}") * total;
                int i = 0;
                for (; i < candidates.Count - 1; i++) { pick -= candidates[i].W; if (pick <= 0) break; }
                chosen.Add((candidates[i].T, candidates[i].C));
                candidates.RemoveAt(i);
            }
            string? first = null;
            foreach (var (t, c) in chosen)
            {
                var msg = Build(league, team, t, c, kind, round, trackId, day);
                var stored = new StoredMessage { Message = msg, Expires = expires };
                _s.Messages.Add(stored);
                if (IsAiTeam(team))
                {
                    // The AI manager answers straight away (any option, by the league's dice).
                    var opts = t.Options;
                    Resolve(stored, opts[(int)(Roll(msg.Id + "ai") * opts.Count) % opts.Count], expired: false);
                }
                else Publish(league.Id, "MessageReceived", new { leagueTeamId = team.Id, messageId = msg.Id });
                first ??= msg.Id;
            }
            if (first != null)
                Push(team, PushKind.Decisions, chosen.Count == 1 ? "Tu equipo espera una decisión" : $"Tu equipo espera {chosen.Count} decisiones",
                    kind == "pre" ? $"Contesta antes del {LeagueCalendar.Get(trackId).Name}." : $"Tras el {LeagueCalendar.Get(trackId).Name}: tienes un día para contestar.", "messages", first, until: expires);
        }
    }

    /// <summary>Who and what a message is about.</summary>
    private sealed record Context(string Driver, string? Teammate, CarPartResponse? Part, string? Sponsor, int? Position, string? Stat = null);

    /// <summary>Whether a template can come to this team now, and about whom.</summary>
    private Context? Trigger(LeagueResponse league, LeagueTeamResponse team, string trigger, int round, IReadOnlyList<RaceEntry>? race)
    {
        var drivers = team.DriverIds;
        string Pick(string salt) => drivers[(int)(Roll(team.Id + salt + round) * drivers.Count) % drivers.Count];
        string? Mate(string d) => drivers.FirstOrDefault(x => x != d);
        var points = RacesOf(league.Id).SelectMany(r => r.Classification).GroupBy(e => e.DriverId).ToDictionary(g => g.Key, g => g.Sum(e => e.Points));
        int Pts(string d) => points.GetValueOrDefault(d);
        RaceEntry? Entry(string d) => race?.FirstOrDefault(e => e.DriverId == d && e.TeamId == team.TeamId);

        switch (trigger)
        {
            case "always":
                { var d = Pick("a"); return new(d, Mate(d), null, null, null); }
            case "behind_teammate":
                {
                    if (drivers.Count < 2) return null;
                    var behind = drivers.OrderBy(Pts).ThenBy(d => Overall(league.Id, d)).First();
                    return new(behind, Mate(behind), null, null, null);
                }
            case "worn_part":
                {
                    EnsureParts(team);
                    var part = PartsOf(team.Id).Where(p => p.FittedTo != null && p.Condition < 0.35).OrderBy(p => p.Condition).FirstOrDefault();
                    if (part == null) return null;
                    string d = drivers.Count >= part.FittedTo ? drivers[part.FittedTo!.Value - 1] : drivers[0];
                    return new(d, Mate(d), part, null, null);
                }
            case "has_sponsor":
                {
                    var sponsor = ContractsOf(team.Id).OrderByDescending(c => c.PerRace).FirstOrDefault();
                    if (sponsor == null) return null;
                    var d = Pick("s");
                    return new(d, Mate(d), null, sponsor.Name, null);
                }
            case "no_points_streak":
                {
                    var last = RacesOf(league.Id).OrderByDescending(r => r.Round).Take(3).ToList();
                    if (last.Count < 3 || last.Any(r => r.Classification.Any(e => e.TeamId == team.TeamId && e.Points > 0))) return null;
                    var d = Pick("p");
                    return new(d, Mate(d), null, null, null);
                }
            case "retired":
                {
                    var d = drivers.FirstOrDefault(x => Entry(x)?.Retired == true);
                    return d == null ? null : new(d, Mate(d), null, null, null);
                }
            case "podium":
                {
                    var d = drivers.Where(x => Entry(x) is { Retired: false, Position: <= 3 }).OrderBy(x => Entry(x)!.Position).FirstOrDefault();
                    return d == null ? null : new(d, Mate(d), null, null, Entry(d)!.Position);
                }
            case "teammates_close":
                {
                    if (drivers.Count < 2 || Entry(drivers[0]) is not { Retired: false } a || Entry(drivers[1]) is not { Retired: false } b || Math.Abs(a.Position - b.Position) != 1) return null;
                    var ahead = a.Position < b.Position ? drivers[0] : drivers[1];
                    return new(ahead, Mate(ahead), null, null, Math.Min(a.Position, b.Position));
                }
            // ----- From the post-race report: what the engineers saw in the race. -----
            case "weak_stat":
                {
                    // The car's worst gap to the grid where this circuit asked for it most.
                    var a = _s.Analyses.FirstOrDefault(x => x.LeagueId == league.Id && x.Season == league.SeasonNumber && x.Round == round && x.LeagueTeamId == team.Id);
                    if (a == null) return null;
                    var weak = CarDevelopment.Stats
                        .Select(s => (S: s, L: LevelOf(a.Stats.GetValueOrDefault(s.ToString()), a.GridAverage.GetValueOrDefault(s.ToString()), a.GridSpread.GetValueOrDefault(s.ToString())), W: a.Weights.GetValueOrDefault(s.ToString())))
                        .Where(x => x.L < 0 && x.W >= 0.2).OrderBy(x => x.L * x.W).FirstOrDefault();
                    if (weak.W == 0) return null;
                    var d = Pick("w");
                    return new(d, Mate(d), null, null, null, CarDevelopment.Name(weak.S).ToLowerInvariant());
                }
            case "beaten_quali":
                {
                    // Out-qualified by five places or more by the teammate.
                    if (drivers.Count < 2 || Entry(drivers[0]) is not { Grid: > 0 } a || Entry(drivers[1]) is not { Grid: > 0 } b || Math.Abs(a.Grid - b.Grid) < 5) return null;
                    var slow = a.Grid > b.Grid ? drivers[0] : drivers[1];
                    return new(slow, Mate(slow), null, null, Entry(slow)!.Grid);
                }
            case "many_mistakes":
                {
                    var d = drivers.Where(x => Entry(x) is { Mistakes: >= 3 }).OrderByDescending(x => Entry(x)!.Mistakes).FirstOrDefault();
                    return d == null ? null : new(d, Mate(d), null, null, Entry(d)!.Mistakes);
                }
            case "comeback":
                {
                    // Five places or more won from the grid.
                    var d = drivers.Where(x => Entry(x) is { Retired: false, Grid: > 0 } e && e.Grid - e.Position >= 5).OrderByDescending(x => Entry(x)!.Grid - Entry(x)!.Position).FirstOrDefault();
                    return d == null ? null : new(d, Mate(d), null, null, Entry(d)!.Grid - Entry(d)!.Position);
                }
            case "pace_wasted":
                {
                    // The team's race pace was much better than its result.
                    if (race == null || race.All(e => e.BestLapMs == 0)) return null;
                    var teamBest = race.Where(e => e.BestLapMs > 0).GroupBy(e => e.TeamId).Select(g => (T: g.Key, Ms: g.Min(x => x.BestLapMs))).OrderBy(x => x.Ms).ToList();
                    int pace = teamBest.FindIndex(x => x.T == team.TeamId) + 1;
                    var fin = drivers.Select(Entry).Where(e => e is { Retired: false }).ToList();
                    if (pace == 0 || fin.Count == 0 || fin.Min(e => e!.Position) < 2 * pace - 1 + 4) return null;
                    var d = Pick("r");
                    return new(d, Mate(d), null, null, pace);
                }
            case "no_points":
                {
                    if (race == null || drivers.Any(x => Entry(x) is { Points: > 0 })) return null;
                    var d = Pick("n");
                    return new(d, Mate(d), null, null, null);
                }
            default:
                return null;
        }
    }

    private int Overall(string leagueId, string driverKey) =>
        _s.Drivers.FirstOrDefault(d => d.LeagueId == leagueId && d.DriverId == driverKey)?.Overall ?? 0;

    private string DriverName(string leagueId, string? key)
    {
        if (key == null) return "";
        var d = _s.Drivers.FirstOrDefault(x => x.LeagueId == leagueId && x.DriverId == key);
        return d == null ? key : d.Identity.LastName;
    }

    private string FullName(string leagueId, string key)
    {
        var d = _s.Drivers.FirstOrDefault(x => x.LeagueId == leagueId && x.DriverId == key);
        return d == null ? key : $"{d.Identity.FirstName} {d.Identity.LastName}";
    }

    private TeamMessageResponse Build(LeagueResponse league, LeagueTeamResponse team, EventTemplate t, Context c, string kind, int round, string trackId, int day)
    {
        string track = string.IsNullOrEmpty(trackId) ? "" : TrackLibrary.Get(trackId).Name;
        string Fill(string s) => s
            .Replace("{driver}", DriverName(league.Id, c.Driver))
            .Replace("{teammate}", DriverName(league.Id, c.Teammate))
            .Replace("{track}", track)
            .Replace("{part}", c.Part != null ? CarDevelopment.Name(TypeOf(c.Part)) : "")
            .Replace("{condition}", c.Part != null ? ((int)Math.Round(c.Part.Condition * 100)).ToString(CultureInfo.InvariantCulture) : "")
            .Replace("{sponsor}", c.Sponsor ?? "")
            .Replace("{position}", c.Position?.ToString(CultureInfo.InvariantCulture) ?? "")
            .Replace("{stat}", c.Stat ?? "");
        string sender = t.Sender switch
        {
            "driver" => FullName(league.Id, c.Driver),
            "teammate" => c.Teammate != null ? FullName(league.Id, c.Teammate) : "Tu piloto",
            "engineer" => "Ingeniero de carrera",
            "chief" => c.Part != null ? $"Jefe de {CarDevelopment.Department(TypeOf(c.Part)).ToLowerInvariant()}" : "Jefe técnico",
            "crew" => "Jefe de mecánicos",
            "sponsor" => c.Sponsor ?? "Patrocinador",
            "press" => "Prensa",
            _ => t.Sender,
        };
        var msg = new TeamMessageResponse
        {
            Id = NewId(), LeagueId = league.Id, LeagueTeamId = team.Id, TemplateId = t.Id, Kind = kind, Round = round, TrackId = trackId,
            Sender = t.Sender, SenderName = sender, DriverId = c.Driver, TeammateId = c.Teammate, PartId = c.Part?.Id,
            Subject = Fill(t.Subject), Body = Fill(t.Body), Day = day,
        };
        msg.Options = t.Options.Select(o => new TeamMessageOption
        {
            Id = o.Id, Label = Fill(o.Label), Default = o.Default,
            Effects = o.Effects.SelectMany(e => Describe(league.Id, msg, e)).ToList(),
        }).ToList();
        return msg;
    }

    private IEnumerable<TeamMessageEffect> Describe(string leagueId, TeamMessageResponse msg, EventEffect e)
    {
        switch (e.Type)
        {
            case "form":
                foreach (var d in Targets(msg, e.Target))
                    yield return new TeamMessageEffect
                    {
                        Text = $"{DriverName(leagueId, d)} {StatNames.GetValueOrDefault(e.Stat, e.Stat)} {(e.Amount > 0 ? "+" : "−")}{Math.Abs((int)e.Amount)}",
                        Tone = e.Amount > 0 ? "good" : "bad",
                    };
                break;
            case "money":
                yield return new TeamMessageEffect { Text = (e.Amount > 0 ? "+" : "−") + Ui(Math.Abs((long)e.Amount)), Tone = e.Amount > 0 ? "good" : "bad" };
                break;
            case "repair":
                yield return new TeamMessageEffect { Text = $"Pieza como nueva · −{Ui(CarDevelopment.RepairCost)}", Tone = "good" };
                break;
            case "design":
                yield return new TeamMessageEffect { Text = $"Diseños en marcha −{(int)e.Amount} día{((int)e.Amount == 1 ? "" : "s")}", Tone = "good" };
                break;
        }
    }

    private static IEnumerable<string> Targets(TeamMessageResponse msg, string target) => target switch
    {
        "teammate" => msg.TeammateId != null ? new[] { msg.TeammateId } : Array.Empty<string>(),
        "both" => new[] { msg.DriverId, msg.TeammateId }.Where(x => x != null).Cast<string>(),
        _ => msg.DriverId != null ? new[] { msg.DriverId } : Array.Empty<string>(),
    };

    // ---------- Deciding ----------

    private EventOption? TemplateOption(TeamMessageResponse msg, string optionId) =>
        Templates.FirstOrDefault(t => t.Id == msg.TemplateId)?.Options.FirstOrDefault(o => o.Id == optionId)
        ?? EventTemplates.Default.FirstOrDefault(t => t.Id == msg.TemplateId)?.Options.FirstOrDefault(o => o.Id == optionId);

    private void Resolve(StoredMessage stored, EventOption option, bool expired)
    {
        var msg = stored.Message;
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == msg.LeagueTeamId);
        if (team == null) return;
        foreach (var e in option.Effects)
        {
            switch (e.Type)
            {
                case "form":
                    foreach (var key in Targets(msg, e.Target))
                        if (_s.Drivers.FirstOrDefault(d => d.LeagueId == msg.LeagueId && d.DriverId == key) is { } d && StatNames.ContainsKey(e.Stat))
                            d.Form[e.Stat] = Math.Clamp(d.Form.GetValueOrDefault(e.Stat) + (int)e.Amount, -FormCap, FormCap);
                    break;
                case "money":
                    if (e.Amount >= 0) team.Finances.Balance += (long)e.Amount;
                    else if (CanSpend(team, (long)-e.Amount) == null) Spend(team, (long)-e.Amount);
                    break;
                case "repair":
                    if (_s.Parts.FirstOrDefault(p => p.Id == msg.PartId) is { } part && CanSpend(team, CarDevelopment.RepairCost) == null)
                    {
                        Spend(team, CarDevelopment.RepairCost);
                        part.Condition = 1;
                    }
                    break;
                case "design":
                    // The factory's designs in progress come sooner (never below a day).
                    foreach (var p in _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id && p.Public.DaysLeft > 1))
                        p.Public.DaysLeft = Math.Max(1, p.Public.DaysLeft - (int)e.Amount);
                    break;
            }
        }
        msg.AnsweredOptionId = option.Id;
        msg.Expired = expired;
        msg.Reply = expired ? null : option.Reply;
    }

    /// <summary>Messages that ran out unanswered take their default option (before the race reads the form).</summary>
    private void ExpireMessages(LeagueResponse league, bool preOfNextRace = false)
    {
        var now = Clock();
        int next = RacesOf(league.Id).Count + 1;
        foreach (var m in _s.Messages.Where(m => m.Message.LeagueId == league.Id && m.Message.AnsweredOptionId == null).ToList())
        {
            bool due = m.Expires <= now || (preOfNextRace && m.Message.Kind == "pre" && m.Message.Round <= next) || m.Message.Round < next - 1;
            if (!due) continue;
            if (m.Message.Raise != null)
            {
                // Unanswered, a raise request ends as a no: he rescinds.
                if (_s.Drivers.FirstOrDefault(d => d.LeagueId == league.Id && d.DriverId == m.Message.DriverId) is { } driver) Rescind(driver, m.Message);
                else m.Message.AnsweredOptionId = "refused";
                m.Message.Expired = true;
                continue;
            }
            var t = Templates.FirstOrDefault(x => x.Id == m.Message.TemplateId) ?? EventTemplates.Default.FirstOrDefault(x => x.Id == m.Message.TemplateId);
            var option = t?.Options.FirstOrDefault(o => o.Default) ?? t?.Options.FirstOrDefault();
            if (option != null) Resolve(m, option, expired: true);
            else { m.Message.AnsweredOptionId = ""; m.Message.Expired = true; }
        }
    }

    /// <summary>After every race, form eases back one point towards 0 on each stat.</summary>
    private void EaseForm(string leagueId)
    {
        foreach (var d in _s.Drivers.Where(d => d.LeagueId == leagueId))
            foreach (var k in d.Form.Keys.ToList())
                d.Form[k] = d.Form[k] > 0 ? d.Form[k] - 1 : d.Form[k] < 0 ? d.Form[k] + 1 : 0;
    }

    private static TeamMessageResponse View(StoredMessage m, DateTime now)
    {
        m.Message.ExpiresAt = m.Expires.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        m.Message.ExpiresInSeconds = m.Message.AnsweredOptionId == null ? Math.Max(0, (long)(m.Expires - now).TotalSeconds) : 0;
        return m.Message;
    }
}
