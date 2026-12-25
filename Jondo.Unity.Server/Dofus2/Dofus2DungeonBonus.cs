using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What the challenges won in a dungeon run add up to, told after each won room (ChallengeDungeonStackedBonusMessage).
/// The 2.07 client takes the message and shows nothing, and no source says the sum was ever paid, so it is only told:
/// each room keeps paying its own challenges.
/// </summary>
internal static class Dofus2DungeonBonus
{
    private static readonly ConcurrentDictionary<long, (int Dungeon, int Percent)> Runs = new();

    /// <summary>A room was won with these challenges: what the run has so far, or null when it has nothing.</summary>
    public static ChallengeDungeonStackedBonusMessage? Won(long characterId, int dungeonId, int roomIndex, int percent)
    {
        // The first room begins a run, whatever an abandoned one left.
        int before = roomIndex != 0 && Runs.TryGetValue(characterId, out var run) && run.Dungeon == dungeonId ? run.Percent : 0;
        int total = before + percent;
        Runs[characterId] = (dungeonId, total);
        return total == 0 ? null : new() { DungeonId = (uint)dungeonId, XpBonus = (uint)total, DropBonus = (uint)total };
    }

    /// <summary>The run is over: finished, left or lost.</summary>
    public static void Over(long characterId) => Runs.TryRemove(characterId, out _);
}
