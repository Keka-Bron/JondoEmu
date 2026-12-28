namespace Jondo.Wakfu.Server.World;

/// <summary>Calendar boundaries for the French server. Elapsed durations still use UTC.</summary>
internal static class GameCalendar
{
    internal static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    public static DateOnly Day(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Paris).DateTime);

    public static int Week(DateTimeOffset now)
    {
        var date = Day(now);
        return date.DayNumber - ((int)date.DayOfWeek + 6) % 7;
    }
}
