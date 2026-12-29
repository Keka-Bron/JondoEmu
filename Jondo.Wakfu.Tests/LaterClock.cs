namespace Jondo.Wakfu.Tests;

/// <summary>The time it is, and some more.</summary>
internal sealed class LaterClock : TimeProvider
{
    public TimeSpan Later { get; set; }

    private DateTimeOffset? _stopped;

    public override DateTimeOffset GetUtcNow() => (_stopped ?? base.GetUtcNow()) + Later;

    /// <summary>Does something in no time at all, however long it takes: a server that starts, on a machine that has much else to do.</summary>
    public void During(Action what)
    {
        DateTimeOffset at = base.GetUtcNow();
        _stopped = at;
        what();
        Later -= base.GetUtcNow() - at;
        _stopped = null;
    }
}
