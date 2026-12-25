namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The life a character has out of a fight and how it comes back by itself: one point every <see cref="Rate"/>
/// tenths of a second, which is also how the client counts it between LifePointsRegenBegin and LifePointsRegenEnd.
/// </summary>
internal sealed class Dofus2Rest
{
    /// <summary>A life point every two seconds standing, every second sitting or lying.</summary>
    public const int Standing = 20, Sitting = 10;

    private readonly object _gate = new();
    private int _value, _gained, _ceiling, _rate;
    private long _since;

    /// <summary>Milliseconds; tests move it by hand.</summary>
    internal Func<long> Clock { get; set; } = () => Environment.TickCount64;

    /// <summary>Tenths of a second per life point, 0 when nothing comes back.</summary>
    public int Rate { get { lock (_gate) { Settle(); return _rate; } } }

    /// <summary>The life the regeneration goes up to.</summary>
    public int Ceiling { get { lock (_gate) return _ceiling; } }

    /// <summary>The client has been told that it began and not that it ended.</summary>
    public bool Told { get; private set; }

    public int Life
    {
        get { lock (_gate) { Settle(); return _value; } }
        set { lock (_gate) { Settle(); _value = value; } }
    }

    public void Begin(int rate, int ceiling)
    {
        lock (_gate)
        {
            Settle();
            (_rate, _ceiling, _since, _gained, Told) = (rate, ceiling, Clock(), 0, true);
        }
    }

    /// <summary>The most life changed while it rests: it goes up to the new one, not to the one it began with.</summary>
    public void Fit(int ceiling)
    {
        lock (_gate)
        {
            Settle();
            if (_rate != 0) _ceiling = ceiling;
        }
    }

    /// <summary>Stops it, and returns the life that came back since it began.</summary>
    public int End()
    {
        lock (_gate)
        {
            Settle();
            int gained = _gained;
            (_rate, _gained, Told) = (0, 0, false);
            return gained;
        }
    }

    private void Settle()
    {
        if (_rate == 0) return;
        long step = _rate * 100L, points = (Clock() - _since) / step;
        _since += points * step;
        int back = (int)Math.Min(points, Math.Max(0, _ceiling - _value));
        _value += back;
        _gained += back;
        if (_value >= _ceiling) _rate = 0;
    }
}
