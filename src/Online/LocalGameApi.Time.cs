using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// The league's calendar in days (as F1's My Team): the managers advance time event by event; each round
/// has its sponsor event on the Wednesday and its Grand Prix on the Sunday, where time stops until it is
/// raced; designs, works, the era vote and the season's end land on the Monday after their race.
/// </summary>
public sealed partial class LocalGameApi
{
    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DateOnly ParseDate(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Ten days before the first Grand Prix: the season's first week.</summary>
    private static DateOnly SeasonStart(LeagueResponse l) =>
        LeagueCalendar.Date(l.Calendar.FirstOrDefault() ?? LeagueCalendar.DefaultOrder[0], l.SeasonNumber).AddDays(-10);

    /// <summary>For leagues saved before the calendar had days.</summary>
    private DateOnly DefaultDate(LeagueResponse l)
    {
        if (l.Status != LeagueStatus.Season) return LeagueCalendar.Winter(l.SeasonNumber);
        var last = RacesOf(l.Id).LastOrDefault();
        return last == null ? SeasonStart(l) : LeagueCalendar.Date(last.TrackId, l.SeasonNumber).AddDays(1);
    }

    private void PaySponsors(LeagueResponse league, int round)
    {
        foreach (var t in _s.LeagueTeams.Where(t => t.LeagueId == league.Id)) t.Finances.Balance += LeagueCalendar.SponsorEventFee;
        league.LastSponsorRound = round;
    }

    public Task<ApiResult<TimelineResponse>> GetTimeline(string leagueId, string? leagueTeamId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<TimelineResponse>("Liga"));
        return Done(ApiResult<TimelineResponse>.Ok(Timeline(league, leagueTeamId)));
    }

    private TimelineResponse Timeline(LeagueResponse league, string? leagueTeamId)
    {
        var today = ParseDate(league.CurrentDate);
        var r = new TimelineResponse { LeagueId = league.Id, Today = league.CurrentDate };
        int done = RacesOf(league.Id).Count, n = league.Calendar.Count;
        var entries = new List<(DateOnly Date, TimelineEntry Entry)>();
        void Add(DateOnly d, string kind, string title, string detail = "") =>
            entries.Add((d, new TimelineEntry { Date = Iso(d), Kind = kind, Title = title, Detail = detail }));

        if (league.Status is LeagueStatus.Season or LeagueStatus.Preseason && done < n)
        {
            var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId);
            var vote = VoteOf(league);
            for (int round = done + 1; round <= Math.Min(n, done + 2); round++)
            {
                string track = league.Calendar[round - 1];
                var gp = LeagueCalendar.Date(track, league.SeasonNumber);
                if (round > league.LastSponsorRound) Add(LeagueCalendar.SponsorDay(gp), TimelineKind.Sponsor, "Acto de patrocinador", $"+{LeagueCalendar.SponsorEventFee / 1000} K para cada equipo");
                Add(gp, TimelineKind.GrandPrix, LeagueCalendar.Get(track).Name.ToUpperInvariant(), $"Ronda {round} de {n}");
                var after = gp.AddDays(1);
                if (team != null)
                {
                    foreach (var p in _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id && p.Public.RacesLeft == round - done))
                        Add(after, TimelineKind.Design, $"Llega: {CarDevelopment.Name(Enum.Parse<CarPartType>(p.Public.Type)).ToLowerInvariant()}", $"{p.Public.Units} unidad{(p.Public.Units > 1 ? "es" : "")}");
                    if (team.Works is { } w && w.RacesLeft == round - done)
                        Add(after, TimelineKind.Works, $"Terminan las obras: {Eras.Name(Enum.Parse<Facility>(w.Facility)).ToLowerInvariant()}", $"Nivel {w.TargetLevel}");
                }
                if (vote is { Winner: null } && vote.ClosesAfterRound == round) Add(after, TimelineKind.Vote, "Se cierra la votación de la era");
                if (round == n) Add(after, TimelineKind.SeasonEnd, "Fin de temporada", "Premios de constructores");
            }
            var nextGp = LeagueCalendar.Date(league.Calendar[done], league.SeasonNumber);
            r.NextGpDate = Iso(nextGp);
            r.NextGpRound = done + 1;
            r.AtGrandPrix = league.Status == LeagueStatus.Season && today >= nextGp;
        }
        r.Entries = entries.Where(e => e.Date >= today).OrderBy(e => e.Date).ThenBy(e => e.Entry.Kind == TimelineKind.GrandPrix ? 0 : 1)
            .Take(6).Select(e => e.Entry).ToList();
        return r;
    }

    /// <summary>Moves the calendar to the next event (the sponsor event, then the Grand Prix, where it stops).</summary>
    public Task<ApiResult<TimelineResponse>> AdvanceTime(string leagueId, string? leagueTeamId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<TimelineResponse>("Liga"));
        if (league.Status != LeagueStatus.Season) return Done(Conflict<TimelineResponse>("El calendario avanza durante la temporada"));
        int done = RacesOf(leagueId).Count;
        if (done >= league.Calendar.Count) return Done(Conflict<TimelineResponse>("La temporada ha terminado"));
        var today = ParseDate(league.CurrentDate);
        var gp = LeagueCalendar.Date(league.Calendar[done], league.SeasonNumber);
        if (today >= gp) return Done(Conflict<TimelineResponse>("Hoy hay Gran Premio: córrelo para seguir"));
        var sponsor = LeagueCalendar.SponsorDay(gp);
        if (league.LastSponsorRound < done + 1 && today < sponsor)
        {
            league.CurrentDate = Iso(sponsor);
            PaySponsors(league, done + 1);
            Publish(leagueId, "SponsorEvent", new { round = done + 1, fee = LeagueCalendar.SponsorEventFee });
        }
        else league.CurrentDate = Iso(gp);
        Commit();
        return Done(ApiResult<TimelineResponse>.Ok(Timeline(league, leagueTeamId)));
    }
}
