namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The year in which what the game gives by dates happens. The client has them written with their year, from January of
/// 2026 to January of 2027: the six seasons of two months, each with its quests, its shop and its wanted ones, and the
/// presents of Kwismas, one more each day. Later on the same year goes round again.
/// </summary>
public static class YearOfEvents
{
    /// <summary>When each season begins; the sixth ends with <see cref="LastOfSeasons"/>.</summary>
    private static readonly DateTime[] Seasons =
    [
        new(2026, 1, 6, 10, 0, 0), new(2026, 3, 3, 9, 0, 0), new(2026, 5, 5, 9, 0, 0), new(2026, 7, 7, 9, 0, 0), new(2026, 9, 8, 9, 0, 0), new(2026, 11, 3, 9, 0, 0),
    ];

    private static readonly DateTime LastOfSeasons = new(2027, 1, 5, 9, 0, 0);

    /// <summary>The first present of Kwismas, the last one, and until when they can be taken.</summary>
    private static readonly DateTime FirstPresent = new(2026, 12, 1), LastPresent = new(2026, 12, 24), EndOfPresents = new(2027, 1, 11);

    /// <summary>
    /// What the client dates in the year after that one: La Mädrague, the beach of the summer. From then on the world goes by that year on those
    /// days, for the client has one clock for everything; the season of 2026 that they fall in has some weeks of its own before and after.
    /// </summary>
    private static readonly (DateTime From, DateTime Until)[] OfTheNextYear = [(new(2027, 7, 27, 10, 0, 0), new(2027, 8, 31, 10, 0, 0))];

    /// <summary>The date the world goes by. Where it is held days go by too, round and round, for much changes every day.</summary>
    public static DateTime At(DateTime now, WakfuCalendar held)
    {
        DateTime day = InTheYear(now);
        switch (held)
        {
            case WakfuCalendar.Kwismas:
                return Within(LastPresent.AddDays(1), EndOfPresents);
            case WakfuCalendar.WithoutKwismas:
                return day >= FirstPresent && day < EndOfPresents ? Round(Seasons[5], FirstPresent) : day;
            case >= WakfuCalendar.Season1 and <= WakfuCalendar.Season6:
                int season = held - WakfuCalendar.Season1;
                return Within(Seasons[season], season == 5 ? LastOfSeasons : Seasons[season + 1]);
            default:
                return day;
        }

        DateTime Within(DateTime from, DateTime until) => day >= from && day < until ? day : Round(from, until);

        // The whole days between both: they begin and end at some hour.
        DateTime Round(DateTime from, DateTime until)
        {
            DateTime first = from.TimeOfDay == TimeSpan.Zero ? from : from.Date.AddDays(1);
            return first.AddDays((now.Date - DateTime.UnixEpoch).Days % (until.Date - first).Days) + now.TimeOfDay;
        }
    }

    /// <summary>How far the date the world goes by is ahead of the real one; below zero, behind.</summary>
    public static TimeSpan Ahead(DateTimeOffset now, WakfuCalendar held) => At(now.UtcDateTime, held) - now.UtcDateTime;

    /// <summary>The same day of the year that the client knows, once that one is over.</summary>
    private static DateTime InTheYear(DateTime now)
    {
        if (now < EndOfPresents)
            return now;
        int day = now is { Month: 2, Day: 29 } ? 28 : now.Day;
        var same = new DateTime(2026, now.Month, day) + now.TimeOfDay;
        foreach (var (from, until) in OfTheNextYear)
            if (new DateTime(from.Year, now.Month, day) + now.TimeOfDay is var there && there >= from && there <= until)
                return there;
        return same < EndOfPresents.AddYears(-1) ? same.AddYears(1) : same;
    }
}
