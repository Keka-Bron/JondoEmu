using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// Whole alliance rank lists, including the custom names, rights and icons measured
/// in the «E X A M P L E» capture. Stored order and meaningful empty blocks survive.
/// </summary>
internal static class AllianceRankMessages
{
    internal static AllianceRanksEvent Snapshot(IEnumerable<AllianceStore.Rank> ranks)
        => new(ranks.Select(Information).ToArray());

    internal static RankInformation Information(AllianceStore.Rank rank)
        => new(rank.Name, new(rank.Flag, rank.Rights.ToArray()), new(rank.Icon, rank.Order), rank.Id);
}
