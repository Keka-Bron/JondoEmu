namespace Jondo.Wakfu.Server.World;

/// <summary>Calendar boundaries for the French server. Elapsed durations still use UTC.</summary>
internal static class GameCalendar
{
    internal static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    public static DateOnly Day(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Paris).DateTime);

    /// <summary>The first day of the month of a moment: the season of the ladders.</summary>
    public static DateOnly Month(DateTimeOffset now) => Day(now) is var day ? day.AddDays(1 - day.Day) : default;

    /// <summary>When a day begins there.</summary>
    public static DateTimeOffset StartOf(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), Paris);

    public static int Week(DateTimeOffset now)
    {
        var date = Day(now);
        return date.DayNumber - ((int)date.DayOfWeek + 6) % 7;
    }
}
