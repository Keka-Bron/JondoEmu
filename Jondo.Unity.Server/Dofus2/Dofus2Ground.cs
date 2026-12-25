using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Items lying on the maps, one to a cell, for whoever stops there. They are kept in the same table as the
/// characters' items, under the map's number made negative, their cell as the position.
/// </summary>
internal static class Dofus2Ground
{
    public const int CellCount = 560;

    // ObjectErrorEnum
    private const int InventoryFull = 1, CannotDrop = 4, NoPlace = 5;

    private const int QuestSuperType = 14;

    private static readonly ConcurrentDictionary<long, Dofus2Bag> Maps = new();

    private static Dofus2Bag On(long mapId) => Maps.GetOrAdd(mapId, id => Dofus2Items.Load(-id));

    /// <summary>The nearest free cell around one, up to two steps away, or -1.</summary>
    public static int FreeCellNear(long mapId, int cell)
    {
        var taken = On(mapId).Select(i => i.Position).ToHashSet();
        return Enumerable.Range(0, CellCount)
            .Where(c => c != cell && Dofus2Maps.Distance(c, cell) <= 2 && Dofus2Maps.IsWalkable(mapId, c)
                        && !Dofus2Maps.IsMapChange(mapId, c) && !taken.Contains(c))
            .OrderBy(c => Dofus2Maps.Distance(c, cell)).ThenBy(c => c).FirstOrDefault(-1);
    }

    /// <summary>Quest objects, objects linked to their owner and running boosts stay with the character.</summary>
    private static bool CanDropItem(Dofus2Item item) =>
        Dofus2Items.Template(item.Gid) is { } template && template.SuperType != QuestSuperType && !Dofus2Boosts.IsSlot(item.Position)
        && !Dofus2ItemEffects.IsLinked(item);

    public static async Task DropAsync(Dofus2Player player, long uid, int quantity)
    {
        var item = player.Inventory.FirstOrDefault(i => i.Uid == uid);
        if (item is null || quantity <= 0 || quantity > item.Quantity || player.Fight is not null || Dofus2Trades.Busy(player)
            || !CanDropItem(item))
        {
            await player.Connection.SendAsync(new ObjectErrorMessage { Reason = CannotDrop });
            return;
        }
        // The cell is taken as it is found: two characters may drop at once.
        var lying = On(player.MapId);
        bool worn = item.Position != Dofus2Items.Bag;
        var before = Dofus2Inventory.Worn(player);
        var messages = new List<NetworkMessage>();
        int cell = Dofus2Ledger.Together(() =>
        {
            int free = FreeCellNear(player.MapId, player.CellId);
            if (free < 0) return free;
            Dofus2Ledger.Keep(lying);
            lying.Add(Dofus2Items.Insert(-player.MapId, item.Gid, quantity, free, [.. item.Effects]));
            Dofus2Inventory.Take(player, item, quantity, messages);
            return free;
        }, player);
        if (cell < 0)
        {
            await player.Connection.SendAsync(new ObjectErrorMessage { Reason = NoPlace });
            return;
        }
        await Dofus2Inventory.LostAsync(player, item, worn, before, messages);
        await Dofus2World.BroadcastAsync(player.MapId, new ObjectGroundAddedMessage { CellId = (uint)cell, ObjectGID = (uint)item.Gid });
        Dofus2Log.Info("items", $"character {player.Character.Id} drops item {item.Gid} x{quantity} on {player.MapId} @ {cell}");
    }

    /// <summary>What lies on a map, for who comes in.</summary>
    public static ObjectGroundListAddedMessage? ListOf(long mapId)
    {
        var lying = On(mapId).ToList();
        return lying.Count == 0 ? null : new ObjectGroundListAddedMessage
        {
            Cells = lying.Select(i => (uint)i.Position).ToList(), ReferenceIds = lying.Select(i => (uint)i.Gid).ToList(),
        };
    }

    /// <summary>A character stopped on a cell: what lies there goes to its bag, if it can carry it.</summary>
    public static async Task PickUpAsync(Dofus2Player player)
    {
        var lying = On(player.MapId);
        // Most steps end where nothing lies.
        if (lying.All(i => i.Position != player.CellId)) return;
        bool heavy = false;
        var got = Dofus2Ledger.Together<(Dofus2Item Item, bool Created)?>(() =>
        {
            if (lying.FirstOrDefault(i => i.Position == player.CellId) is not { } found) return null;
            heavy = Dofus2Items.Weight(player.Inventory) + Dofus2Items.Weight([found]) > player.WeightMax;
            if (heavy) return null;
            Dofus2Ledger.Keep(lying);
            lying.Remove(found);
            var received = Dofus2Items.Receive(player.Character.Id, player.Inventory, found, found.Quantity);
            Dofus2Items.Consume(found);
            return received;
        }, player);
        if (heavy) await player.Connection.SendAsync(new ObjectErrorMessage { Reason = InventoryFull });
        if (got is not var (item, created)) return;
        await Dofus2World.BroadcastAsync(player.MapId, new ObjectGroundRemovedMessage { Cell = (uint)player.CellId });
        await player.Connection.SendAsync([
            created
                ? new ObjectAddedMessage { Object = item.ToObjectItem() }
                : new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity },
            Dofus2World.WeightOf(player), .. Dofus2ShortcutBars.Follow(player)]);
    }
}
