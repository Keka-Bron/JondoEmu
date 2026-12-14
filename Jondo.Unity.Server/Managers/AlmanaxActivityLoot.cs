namespace Jondo.Unity.Server.Managers
{
    /// <summary>Guaranteed recovered goods in the four Almanax rescue activities.
    /// Each native row retains its level, map and pending-objective criteria. The dump has
    /// ten monster grades but only five percentage columns; rows above level 109 are zero.
    /// Their 100% recovery must therefore follow the player criteria at every grade.</summary>
    internal static class AlmanaxActivityLoot
    {
        internal static bool IsGuaranteed(int monster, int item)
            => monster is >= 3322 and <= 3324 && item is >= 13427 and <= 13430
            || monster is >= 3325 and <= 3327 && item is >= 13431 and <= 13434
            || monster is >= 3374 and <= 3376 && item is >= 13852 and <= 13855
            || monster is >= 3448 and <= 3450 && item is >= 14294 and <= 14297;
    }
}
