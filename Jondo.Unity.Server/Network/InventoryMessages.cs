using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal sealed class InventoryMessages(ItemEffectMessages effects)
{
    internal static InventoryMessages FromCatalogue { get; } = new(ItemEffectMessages.FromCatalogue);

    internal InventoryContentEvent Snapshot(SessionState state)
        // The invisible items (type 203) are in the bag but not in the list: the client would show them.
        => new(state.Kamas, state.EquipmentItems.Values.Where(item => !InvisibleItems.Conceal(item.Template, item.Uid))
            .Select(item => InventoryItem(item, state.Language)).ToArray());

    internal ObjectItemInventory InventoryItem(Equipment.Item item, string? language = null)
        => new(item.Position, false, new ObjectItem(item.Template,
                effects.Effects(item.Effects, language, item.Template),
                Math.Max(1, item.Quantity), checked((int)item.Uid), []));

    internal Task SendAsync(GameSession session) => session.SendAsync(Snapshot(session.State));

    internal static GameEvent StackRemaining(long uid, int remaining) => remaining == 0
        ? new ObjectDeletedEvent(checked((int)uid))
        : new ObjectQuantityEvent(ObjectOrigin.OriginUndefined, new(checked((int)uid), remaining));

    internal static Task WeighAsync(GameSession session) => session.SendAsync(new InventoryWeightEvent(
        checked((int)ConnectionProtocol.Carried(session.State)), checked((int)ConnectionProtocol.Capacity(session.State))));

    internal ObjectItemInventory StoredItem(HavenBagStore.StoredItem item)
        => new(Equipment.Bag, false, new(item.Gid, Equipment.ParseEffects(item.Effects)
            .Select(effects.Effect).OfType<ObjectEffect>().ToArray(), Math.Max(1, item.Quantity), checked((int)item.Uid), []));

    internal StorageInventoryContentEvent Storage(IEnumerable<HavenBagStore.StoredItem> items, long kamas = 0)
        => new(items.Where(i => !InvisibleItems.Conceal(i.Gid, i.Uid)).Select(StoredItem).ToArray(), kamas);
}
