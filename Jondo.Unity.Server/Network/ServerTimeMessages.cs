using Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Network;

/// <summary>The shared welcome and map-entry clock policy.</summary>
internal static class ServerTimeMessages
{
    private static readonly TimeZoneInfo Paris = FindParis();

    /// <summary>
    /// The server's offset from UTC at that moment, in minutes: Paris's clock, the one Ankama's servers
    /// keep (every real capture, all taken in summer, says 120). The client shows the dates it gets as
    /// UTC milliseconds (the guild journal's f19, among others) shifted by this offset, so a fixed 120
    /// put them an hour ahead all winter.
    /// </summary>
    internal static int TimezoneOffsetMinutes(DateTimeOffset at) => (int)Paris.GetUtcOffset(at).TotalMinutes;

    internal static TimeEvent Snapshot(TimeProvider? clock = null)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        return new(TimezoneOffsetMinutes(now), now.ToUnixTimeMilliseconds());
    }

    private static TimeZoneInfo FindParis()
    {
        foreach (string id in new[] { "Europe/Paris", "Romance Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.Local;
    }
}
