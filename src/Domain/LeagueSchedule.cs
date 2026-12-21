using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <summary>
/// The league's calendar runs on real days: day 0 is the day the league starts, and each real day is one
/// day of the game (the season's 1 January, 2 January…). The creator picks the weekdays with a Grand Prix
/// and its time; the first season opens with the driver auction and the staff market, every season with a
/// preseason; after the last race a short winter break leads to the next season. Pure rules.
/// </summary>
public static class LeagueSchedule
{
    public const int DefaultRaceHour = 21;
    public const int DefaultAuctionDays = 4;
    public const int DefaultStaffDays = 3;
    /// <summary>The preseason always lasts this: three test days, the car launch, the board meeting.</summary>
    public const int DefaultPreseasonDays = 5;
    public const int DefaultContractDays = 5;

    /// <summary>Sponsor events are held on Wednesdays (the next day without a race if Wednesday has one).</summary>
    public const DayOfWeek SponsorWeekday = DayOfWeek.Wednesday;
    /// <summary>Staff wages are paid every Monday.</summary>
    public const DayOfWeek PayrollWeekday = DayOfWeek.Monday;

    public static DateOnly RealDate(DateOnly start, int day) => start.AddDays(day);

    public static int DayIndex(DateOnly start, DateOnly today) => today.DayNumber - start.DayNumber;

    public static bool IsRaceWeekday(DateOnly start, int day, IReadOnlyCollection<int> raceWeekdays) =>
        raceWeekdays.Contains((int)RealDate(start, day).DayOfWeek);

    /// <summary>First day of the racing part of a season (after its auction, market and preseason).</summary>
    public static int Opening(int seasonStartDay, bool firstSeason, int auctionDays, int staffDays, int preseasonDays) =>
        seasonStartDay + (firstSeason ? auctionDays + staffDays : 0) + preseasonDays;

    /// <summary>The <paramref name="rounds"/> race days of a season: the first days from <paramref name="opening"/> that fall on a race weekday.</summary>
    public static List<int> RaceDays(DateOnly start, int opening, int rounds, IReadOnlyCollection<int> raceWeekdays)
    {
        var days = new List<int>();
        if (raceWeekdays.Count == 0) raceWeekdays = new[] { (int)DayOfWeek.Sunday };
        for (int d = opening; days.Count < rounds; d++)
            if (IsRaceWeekday(start, d, raceWeekdays)) days.Add(d);
        return days;
    }

    /// <summary>The game's date for a day: the season's 1 January plus the days since the season started.</summary>
    public static DateOnly GameDate(int season, int seasonStartDay, int day) =>
        new DateOnly(LeagueCalendar.FirstYear + season - 1, 1, 1).AddDays(Math.Max(0, day - seasonStartDay));

    /// <summary>Whether the day holds the week's sponsor event.</summary>
    public static bool IsSponsorDay(DateOnly start, int day, IReadOnlyCollection<int> raceWeekdays)
    {
        var date = RealDate(start, day);
        if (IsRaceWeekday(start, day, raceWeekdays)) return false;
        // Wednesday, or the first day after it without a race when Wednesday has one.
        for (int back = 0; back < 7; back++)
        {
            var d = date.AddDays(-back);
            if (d.DayOfWeek == SponsorWeekday) return back == 0 || Enumerable.Range(0, back).All(i => raceWeekdays.Contains((int)d.AddDays(i).DayOfWeek));
        }
        return false;
    }

    public static readonly string[] WeekdayShort = { "D", "L", "M", "X", "J", "V", "S" };
    public static readonly string[] WeekdayNames = { "domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado" };
}
