using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// Keep live character Kamas and the BaK buffer in sync under the same game
/// session turn. A plain HTTP request cannot name a different paying character.
/// </summary>
internal static class BakExchangeService
{
    internal static async Task<BakBufferSnapshot> TransferAsync(long account, long server, long amount, bool deposit,
        BakExchangeStore? store = null)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        if (amount <= 0 || amount > BakExchangeStore.MaximumKamas)
            throw new ShopException(400, "invalid_kamas");
        var session = ShopService.ActiveCharacter(account)
            ?? throw new ShopException(409, "active_character_required");
        using var turn = await session.EnterTurnAsync();
        using var context = SessionContext.Push(session);
        if (!session.IsInWorld || session.AccountId != account || session.ServerId != server
            || !session.HasTransport || !SessionRegistry.TryGet(session.Id, out var current)
            || !ReferenceEquals(current, session))
            throw new ShopException(409, "active_character_changed");
        if (session.State.Trade is not null || session.State.Commission is not null
            || session.State.Barter is not null)
            throw new ShopException(409, "inventory_busy");
        long old = session.State.Kamas;
        if (deposit && old < amount) throw new ShopException(402, "insufficient_kamas");
        if (!deposit && old > BakExchangeStore.MaximumKamas - amount)
            throw new ShopException(409, "kamas_limit");
        // Persist pending quest/gameplay Kama awards before debiting the saved row.
        DatabaseManager.SaveCurrentCharacter();
        var result = (store ?? BakExchangeStore.Live)
            .TransferKamas(account, server, session.CharacterId, amount, deposit);
        try
        {
            session.State.Kamas = deposit ? old - amount : checked(old + amount);
            await session.SendAsync(new KamasUpdateEvent(session.State.Kamas));
        }
        catch
        {
            // The durable DB+buffer transaction has committed. Disallow the stale
            // in-memory snapshot from overwriting it when the session is disposed.
            session.Stream?.Dispose();
            throw new ShopException(503, "transfer_committed_reconnect_required");
        }
        return result;
    }
}
