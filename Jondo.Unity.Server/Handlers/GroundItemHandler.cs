#if !JONDO_MODERN_PROTOCOL
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>
/// An item dragged out of the bag onto the map: it lies on the nearest free cell, everybody there
/// sees it, and whoever stops on the cell takes it.
/// </summary>
internal static class GroundItemHandler
{
    internal static async Task DropAsync(GameSession session, ObjectDropRequest request)
    {
        using var context = SessionContext.Push(session);
        var state = session.State;
        var (uid, quantity) = request.Object;
        var item = Equipment.ByUid(session, uid);
        if (item == null || quantity <= 0 || quantity > item.Quantity || state.IsInFight
            || state.Trade != null || state.Commission != null || state.Barter != null || !GroundItems.MayDrop(item))
        {
            await session.SendAsync(new ObjectErrorEvent(ObjectError.CannotDrop));
            return;
        }

        var map = MapAudienceScope.Capture(state);
        var laid = GroundItems.Lay(map, state.CellId, item.Template, quantity, Forgemagic.Serialize(item.Effects));
        if (laid == null)
        {
            await session.SendAsync(new ObjectErrorEvent(ObjectError.CannotDropNoPlace));
            return;
        }
        int remaining = item.Quantity - quantity;
        if (!DatabaseManager.DestroyCharacterItem(session.CharacterId, uid, quantity))
        {
            GroundItems.Take(map, laid);
            await session.SendAsync(new ObjectErrorEvent(ObjectError.CannotDrop));
            return;
        }
        Equipment.Remove(session, uid, quantity);
        await session.SendAsync(InventoryMessages.StackRemaining(uid, remaining));
        await session.Map.SendAsync(new ObjectGroundAddedEvent(new(laid.Gid, laid.CellId)));
        Console.WriteLine($"[Inventory] {quantity} x item {laid.Gid} dropped on map {map.MapId}, cell {laid.CellId}.");
    }

    /// <summary>What already lies on the map, for who comes in.</summary>
    internal static async Task ShowAsync(GameSession session)
    {
        if (session.State.IsInFight) return;
        var lying = GroundItems.On(MapAudienceScope.Capture(session.State));
        if (lying.Count > 0)
            await session.SendAsync(new ObjectsGroundListEvent(lying.Select(i => new ObjectOnGround(i.Gid, i.CellId)).ToArray()));
    }

    /// <summary>A character stopped on a cell: what lies there goes into its bag, if it can carry it.</summary>
    internal static async Task PickUpAsync(GameSession session, int cellId)
    {
        var map = MapAudienceScope.Capture(session.State);
        var item = GroundItems.On(map).FirstOrDefault(i => i.CellId == cellId);
        if (item == null) return;
        long weight = (long)DatabaseManager.GetItemRealWeight(item.Gid) * item.Quantity;
        if (ConnectionProtocol.Carried(session.State) + weight > ConnectionProtocol.Capacity(session.State))
        {
            await session.SendAsync(new ObjectErrorEvent(ObjectError.InventoryFull));
            return;
        }
        if (!GroundItems.Take(map, item)) return;
        if (await Equipment.GrantWithEffectsAsync(session, item.Gid, item.Quantity, item.Effects) == null)
        {
            GroundItems.PutBack(map, item);
            return;
        }
        await session.Map.SendAsync(new ObjectGroundRemovedEvent(cellId));
        await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, item.Quantity, item.Gid));
        Console.WriteLine($"[Inventory] {item.Quantity} x item {item.Gid} picked up on map {map.MapId}, cell {cellId}.");
    }
}
#endif
