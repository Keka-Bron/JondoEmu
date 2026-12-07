using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class WorkshopMessages
{
    internal static ObjectItemInventory Stack(Equipment.Item item, int quantity)
        => new(Equipment.Bag, false, InventoryMessages.FromCatalogue.Item(item.Template, item.Effects, quantity, item.Uid));

    internal static ExchangeObjectsAddedEvent Added(ObjectItemInventory stack, bool solo = false, bool remote = false)
#if JONDO_PROTOCOL_3_8_1_2
        => new([stack], remote, 0);
#else
        => new([stack], remote, solo ? 0f : null);
#endif

    internal static ExchangeObjectRemovedEvent Removed(long uid, bool remote = false) => new(checked((int)uid), remote);

    internal static ExchangeCraftResultEvent Impossible() => new(CraftResult.Impossible, new ExchangeCraftResultEventComplementCaseNone());

    internal static ExchangeCraftResultEvent Crafted(int gid, IEnumerable<Equipment.ItemEffect> effects, int count, long uid)
    {
        var item = InventoryMessages.FromCatalogue.Item(gid, count == 1 ? effects : [], count, count == 1 ? uid : 0);
        return new(CraftResult.Success, new ExchangeCraftResultEventComplementCaseObject(new(null, 0, item)));
    }

    internal static ExchangeCraftResultEvent RuneResult(Forgemagic.Result result, Equipment.Item item)
    {
        var status = result.PoolChange switch
        {
            Forgemagic.PoolChange.Same => MagicPoolStatus.NoChange,
            Forgemagic.PoolChange.Up => MagicPoolStatus.Increase,
            Forgemagic.PoolChange.Down => MagicPoolStatus.Loss,
            _ => throw new ArgumentOutOfRangeException(nameof(result))
        };
        return new(result.Succeeded ? CraftResult.Success : CraftResult.Failed,
            new ExchangeCraftResultEventComplementCaseObject(new(status, (float)result.Pool,
                InventoryMessages.FromCatalogue.Item(item.Template, result.Effects, 1, item.Uid))));
    }
}
