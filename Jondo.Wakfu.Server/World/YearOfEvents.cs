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

    /// <summary>The date the world goes by.</summary>
    public static DateTime At(DateTime now, WakfuCalendar held)
    {
        DateTime day = InTheYear(now);
        switch (held)
        {
            case WakfuCalendar.Kwismas:
                return day >= LastPresent.AddDays(1) && day < EndOfPresents ? day : LastPresent.AddDays(2) + now.TimeOfDay;
            case WakfuCalendar.WithoutKwismas:
                return day >= FirstPresent && day < EndOfPresents ? Seasons[5].Date.AddDays(12) + now.TimeOfDay : day;
            case >= WakfuCalendar.Season1 and <= WakfuCalendar.Season6:
                int season = held - WakfuCalendar.Season1;
                DateTime from = Seasons[season], until = season == 5 ? LastOfSeasons : Seasons[season + 1];
                return day >= from && day < until ? day : from.Date.AddDays(7) + now.TimeOfDay;
            default:
                return day;
        }
    }

    /// <summary>The same day of the year that the client knows, once that one is over.</summary>
    private static DateTime InTheYear(DateTime now)
    {
        if (now < EndOfPresents)
            return now;
        int day = now is { Month: 2, Day: 29 } ? 28 : now.Day;
        var same = new DateTime(2026, now.Month, day) + now.TimeOfDay;
        return same < EndOfPresents.AddYears(-1) ? same.AddYears(1) : same;
    }
}
