namespace Jondo.Wakfu.Protocol.Wire;

/// <summary>
/// The time of each client. It goes by the clock it was given, and by no other: what is left of a turn, since when a pet has not eaten or until
/// when something is sold, all of it is counted from there. And that clock may be of another year than the real one (YearOfEvents), so every
/// date that is sent goes through here, by <c>Moment</c> of the writers, and comes back by that of the reader.
/// </summary>
public static class ClientTime
{
    /// <summary>How many milliseconds the clock of the client that is being written to is ahead of the real one; below zero, behind.</summary>
    [ThreadStatic]
    private static long? _ahead;

    /// <summary>In the tests: that a date is written for nobody, before it is known to whom it goes, is a fault.</summary>
    public static bool IsStrict { get; set; }

    private static long Ahead => _ahead ?? (IsStrict ? throw new InvalidOperationException("a date is written and it is not known for whom: do it within ClientTime.For, or Kept") : 0);

    /// <summary>Writes for a client whose clock is so far ahead.</summary>
    public static void For(long ahead, Action what)
    {
        long? before = _ahead;
        _ahead = ahead;
        try
        {
            what();
        }
        finally
        {
            _ahead = before;
        }
    }

    /// <summary>What is written to be kept here, by the real time.</summary>
    public static T Kept<T>(Func<T> written)
    {
        T all = default!;
        For(0, () => all = written());
        return all;
    }

    /// <summary>A real month as the clock of the client says it.</summary>
    internal static DateTime Shown(DateOnly month) => new DateTime(month.Year, month.Month, 15).AddMilliseconds(Ahead);

    /// <summary>Nothing of ours is from before 2020: what is less is no moment, but that there is none, or a mark of something done who knows when.</summary>
    internal const long First = 1_577_836_800_000;

    /// <summary>A real moment as the clock of the client says it.</summary>
    internal static long Shown(long moment) => moment > First ? moment + Ahead : moment;
}
