namespace Jondo.Unity.Tests;

/// <summary>A clock moved by hand; whatever waits on it goes on when its time comes.</summary>
internal sealed class HandClock : TimeProvider
{
    private readonly List<Alarm> _alarms = [];
    private long _now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _now;

    /// <summary>How far its date is from today's.</summary>
    public TimeSpan Ahead { get; set; }
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;

    public void Advance(TimeSpan time)
    {
        Alarm[] due;
        lock (_alarms)
        {
            _now += time.Ticks;
            due = [.. _alarms.Where(alarm => alarm.At <= _now)];
            _alarms.RemoveAll(due.Contains);
        }

        foreach (Alarm alarm in due)
            alarm.Ring();
    }

    /// <summary>Goes on, a while at a time, until something comes of it.</summary>
    public async Task<T> UntilAsync<T>(Task<T> what, TimeSpan each)
    {
        while (!what.IsCompleted)
        {
            Advance(each);
            await Task.Delay(20);
        }

        return await what;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan due, TimeSpan period)
    {
        var alarm = new Alarm(this, callback, state);
        alarm.Change(due, period);
        return alarm;
    }

    private sealed class Alarm(HandClock clock, TimerCallback callback, object? state) : ITimer
    {
        public long At { get; private set; }
        private TimeSpan _every = Timeout.InfiniteTimeSpan;

        public void Ring()
        {
            if (_every > TimeSpan.Zero)
                Change(_every, _every);
            callback(state);
        }

        public bool Change(TimeSpan due, TimeSpan period)
        {
            lock (clock._alarms)
            {
                clock._alarms.Remove(this);
                _every = period;
                if (due >= TimeSpan.Zero)
                {
                    At = clock._now + due.Ticks;
                    clock._alarms.Add(this);
                }
            }

            return true;
        }

        public void Dispose()
        {
            lock (clock._alarms)
                clock._alarms.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
