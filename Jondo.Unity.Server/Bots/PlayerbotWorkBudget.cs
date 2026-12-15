using System;
using System.Diagnostics;
using System.Threading;

namespace Jondo.Unity.Server.Bots;

/// <summary>
/// Shared activity admission. Background work uses the base slots; the additional slots are reserved
/// for human groups. Both classes check the same total so arrival order cannot exceed the limit.
/// </summary>
internal sealed class PlayerbotWorkBudget : IDisposable
{
    private readonly object _gate = new();
    private readonly TimeProvider _clock;
    private long _last;
    private int _rate, _concurrent;
    private int _busy, _backgroundBusy;
    private double _tokens, _priorityTokens;
    private long _admitted, _deferred;
    private bool _closed;

    internal PlayerbotWorkBudget(int decisionsPerSecond, int concurrentActivities, TimeProvider? clock = null)
    {
        Check(decisionsPerSecond, concurrentActivities);
        _clock = clock ?? TimeProvider.System;
        _last = _clock.GetTimestamp();
        _rate = decisionsPerSecond;
        _concurrent = concurrentActivities;
        _tokens = decisionsPerSecond;
        _priorityTokens = PriorityRate;
    }

    private int PriorityRate => Math.Max(8, _rate / 2);
    private int TotalLimit => _concurrent + Math.Max(8, _concurrent / 2);
    internal int Busy => Volatile.Read(ref _busy);
    internal int BackgroundBusy => Volatile.Read(ref _backgroundBusy);
    internal long Admitted => Interlocked.Read(ref _admitted);
    internal long Deferred => Interlocked.Read(ref _deferred);

    internal void Configure(int decisionsPerSecond, int concurrentActivities)
    {
        Check(decisionsPerSecond, concurrentActivities);
        lock (_gate)
        {
            Refill();
            _rate = decisionsPerSecond;
            _concurrent = concurrentActivities;
            _tokens = Math.Min(_tokens, _rate);
            _priorityTokens = Math.Min(_priorityTokens, PriorityRate);
        }
    }

    internal IDisposable? TryAcquire(bool priority)
    {
        lock (_gate)
        {
            if (_closed) return null;
            Refill();
            bool room = _busy < (priority ? TotalLimit : _concurrent);
            if (!room || (priority ? _priorityTokens : _tokens) < 1)
            {
                Interlocked.Increment(ref _deferred);
                return null;
            }
            if (priority) _priorityTokens--; else { _tokens--; _backgroundBusy++; }
            _busy++;
            Interlocked.Increment(ref _admitted);
            return new Lease(this, priority);
        }
    }

    private void Refill()
    {
        long now = _clock.GetTimestamp();
        double elapsed = Math.Clamp(_clock.GetElapsedTime(_last, now).TotalSeconds, 0d, 60d);
        if (now > _last) _last = now;
        _tokens = Math.Min(_rate, _tokens + elapsed * _rate);
        _priorityTokens = Math.Min(PriorityRate, _priorityTokens + elapsed * PriorityRate);
    }

    private static void Check(int rate, int concurrent)
    {
        if (rate is < 1 or > 500 || concurrent is < 1 or > 256)
            throw new ArgumentOutOfRangeException(nameof(rate), "Invalid Playerbots activity budget.");
    }

    private sealed class Lease(PlayerbotWorkBudget owner, bool priority) : IDisposable
    {
        private int _released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0) return;
            lock (owner._gate)
            {
                owner._busy--;
                if (!priority) owner._backgroundBusy--;
            }
        }
    }

    public void Dispose() { lock (_gate) _closed = true; }
}
