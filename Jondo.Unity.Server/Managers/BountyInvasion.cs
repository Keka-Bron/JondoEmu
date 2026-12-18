using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// A roaming bounty sustains an invasion in another subarea. The spawner owns
/// this state under its group lock. A quest, an arena copy or an empty cave at
/// startup cannot cause a retreat. The wanted poster owns the return timer.
/// </summary>
internal sealed class BountyInvasion(int leader, int home, int area, int[] invaders, TimeSpan delay)
{
    internal int Leader { get; } = leader;
    internal int Home { get; } = home;
    internal int Area { get; } = area;
    internal IReadOnlyList<int> Invaders { get; } = invaders;
    internal long? RetreatAt { get; private set; }
    private readonly HashSet<long> _cleared = new();

    internal bool Defeated(int subarea, IEnumerable<int> beaten, long now, Func<int, bool> reserveAbsence)
    {
        if (subarea != Home || RetreatAt.HasValue || !beaten.Contains(Leader) || !reserveAbsence(Leader))
            return false;
        RetreatAt = now + (long)delay.TotalMilliseconds;
        return true;
    }

    internal bool Withholding(int subarea) => RetreatAt.HasValue && subarea == Area;
    internal bool Withdrawing(long now) => RetreatAt is long due && now >= due;

    internal bool Cleared(int subarea, long map, IEnumerable<int> members)
    {
        if (!Withholding(subarea) || !members.Any(Invaders.Contains)) return false;
        _cleared.Add(map);
        return true;
    }

    internal long[] Returned(int monster)
    {
        if (monster != Leader || !RetreatAt.HasValue) return [];
        var maps = _cleared.ToArray();
        _cleared.Clear();
        RetreatAt = null;
        return maps;
    }
}
