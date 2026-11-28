using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Snapshot the stacks before the first move changes either side of the window.</summary>
internal static class StorageTransfers
{
    internal static List<(long Uid, int Quantity)> Plan(GameSession actor, GameRequest request,
        Func<IReadOnlyList<HavenBagStore.StoredItem>> readStorage, IReadOnlyList<long> quantities)
    {
        var bag = actor.State.EquipmentItems.Values.Where(i => i.Position == Equipment.Bag);
        switch (request)
        {
            case ExchangeObjectTransferAllFromInventoryRequest:
                return bag.Select(i => (i.Uid, i.Quantity)).ToList();
            case ExchangeObjectTransferExistingFromInventoryRequest:
                var existing = readStorage().Select(i => i.Gid).ToHashSet();
                return bag.Where(i => existing.Contains(i.Template)).Select(i => (i.Uid, i.Quantity)).ToList();
            case ExchangeObjectTransferListFromInventoryRequest from:
                return SelectedFromBag(actor, from.ObjectsUid, quantities);
            case ExchangeObjectTransferAllToInventoryRequest:
                return readStorage().Select(i => (i.Uid, -i.Quantity)).ToList();
            case ExchangeObjectTransferExistingToInventoryRequest:
                var carried = bag.Select(i => i.Template).ToHashSet();
                return readStorage().Where(i => carried.Contains(i.Gid)).Select(i => (i.Uid, -i.Quantity)).ToList();
            case ExchangeObjectTransferListToInventoryRequest to:
                var selected = to.ObjectsUid.Select(uid => (long)uid).ToHashSet();
                return readStorage().Where(i => selected.Contains(i.Uid)).Select(i => (i.Uid, -i.Quantity)).ToList();
            default: throw new ArgumentOutOfRangeException(nameof(request));
        }
    }

    internal static List<(long Uid, int Quantity)> SelectedFromBag(GameSession actor, IReadOnlyList<int> uids,
        IReadOnlyList<long> quantities)
    {
        var moves = new List<(long, int)>();
        var seen = new HashSet<int>();
        for (int i = 0; i < uids.Count; i++)
        {
            if (!seen.Add(uids[i]) || !actor.State.EquipmentItems.TryGetValue(uids[i], out var item)
                || item.Position != Equipment.Bag) continue;
            int count = i < quantities.Count && quantities[i] > 0 ? (int)Math.Min(quantities[i], item.Quantity) : item.Quantity;
            moves.Add((item.Uid, count));
        }
        return moves;
    }
}
