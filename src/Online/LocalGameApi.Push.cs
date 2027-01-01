using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>What the phone notifications are about; each can be switched off on its own.</summary>
public static class PushKind
{
    public const string Race = "race";            // race day, the lobby opening, results
    public const string Factory = "factory";      // parts built, headquarters works finished
    public const string Market = "market";        // auctions, contracts, drivers, sponsors
    public const string Decisions = "decisions";  // votes, messages waiting for an answer, the board, the league moving on

    public static readonly IReadOnlyList<(string Id, string Name)> All = new[]
    {
        (Race, "Carreras"), (Factory, "Fábrica y sede"), (Market, "Mercado y pilotos"), (Decisions, "Decisiones y votaciones"),
    };

    /// <summary>What a notice of the inbox is about, by the screen it links to.</summary>
    public static string Of(string? link) => link switch
    {
        "cars" or "facilities" => Factory,
        "report" or "preseason" => Race,
        "drivers" or "contracts" or "academy" or "sponsors" => Market,
        _ => Decisions,
    };
}

/// <summary>POST /push/devices: this phone gets the signed-in manager's notifications.</summary>
public sealed class PushDeviceRequest
{
    public string Token { get; set; } = "";
    public int Build { get; set; }
    /// <summary>The kinds (<see cref="PushKind"/>) switched off on this phone.</summary>
    public List<string> Off { get; set; } = new();
}

/// <summary>GET /push/config: the Firebase project the app asks for its token (public identifiers, not secrets).</summary>
public sealed class PushConfigResponse
{
    public string ProjectId { get; set; } = "";
    public string AppId { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string SenderId { get; set; } = "";
}

/// <summary>
/// Phone notifications (online only): what happens in a league while its managers are not playing. The rules
/// queue them here, in the saved state (a restart loses nothing); every minute the server takes the ones due
/// (<see cref="TakePushes"/>) and sends them through Firebase. League days turn at midnight, so what happens
/// at night waits until the morning and comes as a single notification per league. The race day's own
/// (<see cref="RemindRaces"/>) always come at their time.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>Nothing rings from this hour…</summary>
    public const int PushQuietFrom = 23;
    /// <summary>…to this one, when the night's news and the race day reminder come.</summary>
    public const int PushQuietTo = 9;
    /// <summary>Phones a manager can have registered (the oldest goes).</summary>
    private const int MaxDevices = 5;

    /// <summary>A phone with the game: where its manager's notifications go.</summary>
    public sealed class PushDevice
    {
        public string Token { get; set; } = "";
        public string UserId { get; set; } = "";
        public int Build { get; set; }
        public List<string> Off { get; set; } = new();
        public string Seen { get; set; } = "";
    }

    /// <summary>A notification waiting for its moment.</summary>
    public sealed class QueuedPush
    {
        public string UserId { get; set; } = "";
        public string LeagueId { get; set; } = "";
        public string Kind { get; set; } = PushKind.Decisions;
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public string? Link { get; set; }
        /// <summary>The inbox message it tells of: read before it is sent, it isn't sent.</summary>
        public string? MessageId { get; set; }
        /// <summary>Not before, and pointless after (league clock).</summary>
        public DateTime At { get; set; }
        public DateTime? Until { get; set; }
        /// <summary>It comes alone, not grouped with the rest.</summary>
        public bool Alone { get; set; }
    }

    /// <summary>A notification ready to go to some phones.</summary>
    public sealed record OutgoingPush(List<string> Tokens, string LeagueId, string Kind, string Title, string Body, string? Link, string Tag, DateTime? Until);

    // ---------- Phones ----------

    public Task<ApiResult<bool>> RegisterDevice(string userId, PushDeviceRequest req)
    {
        if (req.Token.Length is < 20 or > 4096) return Done(Invalid<bool>("Falta el identificador del móvil"));
        var off = req.Off.Where(k => PushKind.All.Any(x => x.Id == k)).Distinct().ToList();
        string today = Iso(DateOnly.FromDateTime(Clock()));
        var d = _s.Devices.FirstOrDefault(x => x.Token == req.Token);
        // (Every start of the app says it again: nothing to save when nothing changed.)
        if (d != null && d.UserId == userId && d.Build == req.Build && d.Seen == today && d.Off.SequenceEqual(off)) return Done(ApiResult<bool>.Ok(true));
        if (d != null) _s.Devices.Remove(d);
        _s.Devices.Add(new PushDevice { Token = req.Token, UserId = userId, Build = req.Build, Off = off, Seen = today });
        var mine = _s.Devices.Where(x => x.UserId == userId).ToList();
        foreach (var old in mine.Take(Math.Max(0, mine.Count - MaxDevices))) _s.Devices.Remove(old);
        Commit();
        return Done(ApiResult<bool>.Ok(true));
    }

    /// <summary>That phone gets no more (signed out, or switched off there). Only its own manager can say so.</summary>
    public Task<ApiResult<bool>> RemoveDevice(string userId, string token)
    {
        if (_s.Devices.RemoveAll(d => d.Token == token && d.UserId == userId) > 0) Commit();
        return Done(ApiResult<bool>.Ok(true));
    }

    /// <summary>Firebase no longer knows those phones (the game was uninstalled).</summary>
    public void ForgetDevices(IEnumerable<string> tokens)
    {
        var gone = tokens.ToHashSet();
        if (gone.Count > 0 && _s.Devices.RemoveAll(d => gone.Contains(d.Token)) > 0) Commit();
    }

    public List<string> DevicesOf(string userId) => _s.Devices.Where(d => d.UserId == userId).Select(d => d.Token).ToList();

    // ---------- Queue ----------

    /// <summary>The first sentences of a long notice: what fits in a notification (the rest is in the game).</summary>
    private static string Brief(string body)
    {
        const int room = 170;
        if (body.Length <= room) return body;
        int end = body.LastIndexOf(". ", room, StringComparison.Ordinal);
        return end > 30 ? body[..(end + 1)] : body[..body.LastIndexOf(' ', room)] + "…";
    }

    private static DateTime AfterQuiet(DateTime t) =>
        t.Hour >= PushQuietFrom ? t.Date.AddDays(1).AddHours(PushQuietTo) : t.Hour < PushQuietTo ? t.Date.AddHours(PushQuietTo) : t;

    /// <summary>Something happened to a manager's team: a notification for his phones, if he has any (the AI has none).</summary>
    private void Push(LeagueTeamResponse team, string kind, string title, string body, string? link, string? messageId = null, bool now = false, DateTime? until = null)
    {
        if (!Online || IsAiTeam(team) || team.AssignedPlayerId is not { } user) return;
        if (!_s.Devices.Any(d => d.UserId == user && !d.Off.Contains(kind))) return;
        _s.Pushes.Add(new QueuedPush
        {
            UserId = user, LeagueId = team.LeagueId, Kind = kind, Title = title, Body = Brief(body), Link = link, MessageId = messageId,
            At = now ? Clock() : AfterQuiet(Clock()), Until = until, Alone = now,
        });
        // (Nobody is taking them: the oldest go.)
        if (_s.Pushes.Count > 500) _s.Pushes.RemoveRange(0, _s.Pushes.Count - 500);
    }

    private void PushAll(LeagueResponse league, string kind, string title, Func<LeagueTeamResponse, string> body, string? link = null)
    {
        foreach (var t in _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList()) Push(t, kind, title, body(t), link);
    }

    /// <summary>The next Grand Prix on the phone: in the morning of its day, and when its lobby opens (to those not in it).</summary>
    private void RemindRaces()
    {
        if (_s.Devices.Count == 0) return;
        var now = Clock();
        foreach (var league in _s.Leagues.Where(l => l.Status == LeagueStatus.Season).ToList())
        {
            var tl = Timeline(league, null);
            if (tl is not { RaceToday: true, LiveNow: false, RaceStartsIn: > 0 and var left, NextGpRound: { } round }) continue;
            var extra = Extra(league.Id);
            int mark = league.SeasonNumber * 1000 + round;
            string gp = LeagueCalendar.Get(league.Calendar[round - 1]).Name;
            var start = now.AddSeconds(left);
            var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
            if (tl.LobbyOpen)
            {
                if (extra.PushedLobby == mark) continue;
                extra.PushedLobby = extra.PushedRaceDay = mark;
                var room = _lobbies.TryGetValue(league.Id, out var l) && l.Round == round ? l.Teams : new();
                foreach (var t in teams.Where(t => !room.TryGetValue(t.Id, out var seat) || now - seat.Seen > LobbyPresence))
                    Push(t, PushKind.Race, $"{gp}: sala previa abierta", $"{league.Name} · Sale a las {tl.RaceStartsAt}. Entra para llevar tus coches; si no estás, los lleva la IA.", "race", now: true, until: start);
                Commit();
            }
            else if (now.Hour >= PushQuietTo && extra.PushedRaceDay != mark)
            {
                extra.PushedRaceDay = mark;
                foreach (var t in teams)
                    Push(t, PushKind.Race, $"Hoy se corre el {gp}", $"{league.Name} · Ronda {round} de {league.Calendar.Count}, a las {tl.RaceStartsAt}. La sala previa abre {LobbyMinutes} minutos antes.", "race", now: true, until: start);
                Commit();
            }
        }
    }

    // ---------- Sending ----------

    /// <summary>The notifications due now, out of the queue: one per manager and league with everything that waited, and the ones that come alone.</summary>
    public List<OutgoingPush> TakePushes()
    {
        var ready = new List<OutgoingPush>();
        if (!Online) return ready;
        RemindRaces();
        var now = Clock();
        var due = _s.Pushes.Where(p => p.At <= now).ToList();
        if (due.Count == 0) return ready;
        _s.Pushes.RemoveAll(p => p.At <= now);
        bool Pending(QueuedPush p) => (p.Until == null || p.Until > now) && _s.Leagues.Any(l => l.Id == p.LeagueId)
            && (p.MessageId == null || _s.Messages.FirstOrDefault(m => m.Message.Id == p.MessageId)?.Message is { } m && (m.Notice ? !m.Read : m.AnsweredOptionId == null));
        foreach (var mine in due.Where(Pending).GroupBy(p => (p.UserId, p.LeagueId)))
        {
            string league = _s.Leagues.First(l => l.Id == mine.Key.LeagueId).Name;
            // Each phone hears of what it has on.
            foreach (var phones in _s.Devices.Where(d => d.UserId == mine.Key.UserId).GroupBy(d => string.Join(",", d.Off.OrderBy(k => k))))
            {
                var off = phones.First().Off;
                var tokens = phones.Select(d => d.Token).ToList();
                var on = mine.Where(p => !off.Contains(p.Kind)).ToList();
                foreach (var p in on.Where(p => p.Alone)) ready.Add(new(tokens, p.LeagueId, p.Kind, p.Title, p.Body, p.Link, $"{p.LeagueId}:{p.Kind}", p.Until));
                var rest = on.Where(p => !p.Alone).ToList();
                if (rest.Count == 1) ready.Add(new(tokens, rest[0].LeagueId, rest[0].Kind, rest[0].Title, rest[0].Title.Contains(league) ? rest[0].Body : $"{league} · {rest[0].Body}", rest[0].Link, $"{rest[0].LeagueId}:news", null));
                else if (rest.Count > 1)
                {
                    var titles = rest.Select(p => p.Title).Distinct().ToList();
                    string body = string.Join("\n", titles.Take(5).Select(t => "• " + t)) + (titles.Count > 5 ? $"\n• y {titles.Count - 5} más" : "");
                    // To the screen they are all about, or to the Paddock, where everything is.
                    string? link = rest.Select(p => p.Link).Distinct().Count() == 1 ? rest[0].Link : null;
                    string kind = rest.Select(p => p.Kind).Distinct().Count() == 1 ? rest[0].Kind : PushKind.Decisions;
                    ready.Add(new(tokens, mine.Key.LeagueId, kind, $"{league}: {titles.Count} novedades", body, link, $"{mine.Key.LeagueId}:news", null));
                }
            }
        }
        Commit();
        return ready;
    }
}
