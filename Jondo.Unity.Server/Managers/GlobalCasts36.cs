using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers;

// 3.6.10.11 SpellLevels: maxGlobalCastPerTurn and maxGlobalCastPerTarget.
// All grades of each listed spell share the same bounds. These counters
// survive individual turns, unlike the personal casts cleared at turn start.
internal sealed class GlobalCasts36
{
    private static readonly ConditionalWeakTable<FightInstance, GlobalCasts36> Ledgers = new();
    private readonly Dictionary<(int Team, int Spell, long Target), int> counts = new();
    private int round = -1;

    internal static (int Total, int Target) Limits(int spell) => spell switch
    {
        12787 or 12810 => (6, 1),
        32093 => (3, 1),
        23392 => (3, 0),
        13514 or 13670 or 25866 or 32446 => (4, 0),
        13144 or 13524 or 13789 or 14396 or 25881 or 32431 => (2, 0),
        12743 or 12850 or 12986 or 12997 or 13114 or 13246 or 13297 or 13300 or
        13352 or 13353 or 13357 or 13363 or 13368 or 13829 or 13830 or 13831 or
        13859 or 13861 or 13864 or 13869 or 13872 or 14342 or 23396 or 23723 or
        23735 or 23750 or 23834 or 24039 or 25874 or 32450 or 32472 or 32475 => (1, 0),
        _ => default
    };

    internal static GlobalCasts36? For(FightInstance fight, int spell)
        => Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", System.StringComparison.Ordinal)
           && Limits(spell).Total > 0 ? Ledgers.GetValue(fight, _ => new GlobalCasts36()) : null;

    internal bool Allowed(int currentRound, int team, int spell, long target)
    {
        var limit = Limits(spell);
        return round != currentRound || limit.Total == 0 ||
            (counts.GetValueOrDefault((team, spell, 0)) < limit.Total &&
             (target == 0 || limit.Target == 0 || counts.GetValueOrDefault((team, spell, target)) < limit.Target));
    }

    internal void Record(int currentRound, int team, int spell, long target)
    {
        if (round != currentRound)
        {
            counts.Clear();
            round = currentRound;
        }
        var key = (team, spell, 0L);
        counts[key] = counts.GetValueOrDefault(key) + 1;
        if (target != 0 && Limits(spell).Target > 0)
            counts[(team, spell, target)] = counts.GetValueOrDefault((team, spell, target)) + 1;
    }
}
