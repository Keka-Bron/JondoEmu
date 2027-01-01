using System.Reflection;
using System.Runtime.CompilerServices;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// Looks over all that every test sends to a client whose clock is of another year, and breaks the sending of any date that was not written as one
/// (ClientTime). From 11 January to the end of December that is every client; with JONDO_TEST_DAYS all the tests are played so many days from now.
/// </summary>
internal static class ClockWatch
{
    /// <summary>What goes by another clock: the ping is measured from one end to the other, and the session of the shop is of ours.</summary>
    internal static bool IsApart(Type message) => message == typeof(PingResult) || message == typeof(CatalogSession);

    /// <summary>What has been found, for whoever waits in vain for what was not sent.</summary>
    internal static System.Collections.Concurrent.ConcurrentQueue<string> Found { get; } = new();

    internal static TimeSpan Moved { get; } = TimeSpan.FromDays(int.TryParse(Environment.GetEnvironmentVariable("JONDO_TEST_DAYS"), out int days) ? days : 0);

    private sealed class MovedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Moved;
    }

    /// <summary>All that there is in a message that could be a real date of these months, whatever it is called.</summary>
    private static IEnumerable<DateTimeOffset> DatesOf(object? thing, DateTimeOffset now, int deep)
    {
        if (thing is long number)
            thing = number is > 0 and < 99_999_999_999_999 ? DateTimeOffset.FromUnixTimeMilliseconds(number) : null;
        if (thing is DateTimeOffset date)
            return date > now.AddDays(-180) && date < now.AddDays(180) ? [date] : [];
        if (thing is null or string or byte[] || deep > 9 || thing.GetType() is { IsPrimitive: true } or { IsEnum: true })
            return [];
        if (thing is System.Collections.IEnumerable all)
            return all.Cast<object?>().SelectMany(each => DatesOf(each, now, deep + 1));
        return thing.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SelectMany(each => DatesOf(each.GetValue(thing), now, deep + 1));
    }

    [ModuleInitializer]
    internal static void Begin()
    {
        ClientTime.IsStrict = true;
        if (Moved != TimeSpan.Zero)
            WakfuServer.DefaultClock = new MovedClock();
        WakfuConnection.Watch = (message, body, ahead, from) =>
        {
            if (Math.Abs(ahead) > TimeSpan.FromDays(200).TotalMilliseconds && !IsApart(message.GetType()) && DateTests.HasAny(body, from.AddDays(-400), from.AddDays(200)) && DatesOf(message, from, 0).FirstOrDefault(each => DateTests.Has(body, each.ToUnixTimeMilliseconds())) is { Year: > 1 } date)
            {
                string wrong = $"{message.GetType().Name} tells {date:yyyy-MM-dd HH:mm:ss.fff}, a date by the real clock, and not by that of its client: write it with Moment";
                Found.Enqueue(wrong);
                throw new InvalidOperationException(wrong);
            }
        };
    }
}
