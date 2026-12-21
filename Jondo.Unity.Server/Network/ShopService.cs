using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>HTTP purchases share the game session's inventory turn with native packets.</summary>
internal static class ShopService
{
    internal static GameSession? ActiveCharacter(long account)
    {
        if (account <= 0) return null;
        var sessions = SessionRegistry.All().Where(s => s.AccountId == account
            && s.IsInWorld && s.HasCharacter && s.HasTransport).Take(2).ToArray();
        return sessions.Length == 1 ? sessions[0] : null;
    }

    internal static async Task<ShopWallet> WalletAsync(long account)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        var session = ActiveCharacter(account);
        if (session is null) return ShopStore.Live.GetWallet(account);
        using var turn = await session.EnterTurnAsync();
        if (!IsCurrent(session, account)) return ShopStore.Live.GetWallet(account);
        return ShopStore.Live.GetWallet(account, session.CharacterId);
    }

    internal static async Task<ShopCart> CreateCartAsync(long account, IEnumerable<ShopLine> lines,
        ShopCatalog? catalog = null)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        var session = ActiveCharacter(account) ?? throw new ShopException(409, "active_character_required");
        using var turn = await session.EnterTurnAsync();
        if (!IsCurrent(session, account)) throw new ShopException(409, "active_character_changed");
        return ShopStore.Live.CreateCart(account, session.CharacterId, lines, catalog);
    }

    internal static async Task<ShopOrder> CheckoutAsync(long account, ShopCart expectedCart, ShopCurrency currency,
        long expectedAmount, ShopCatalog? catalog = null)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        var session = ActiveCharacter(account) ?? throw new ShopException(409, "active_character_required");
        ShopOrder order;
        using (await session.EnterTurnAsync())
        {
            if (!IsCurrent(session, account)) throw new ShopException(409, "active_character_changed");
            if (session.State.Trade is not null || session.State.Commission is not null || session.State.Barter is not null)
                throw new ShopException(409, "inventory_busy");
            var before = Equipment.All(session).Where(i => i.Template == JondoCoin.TemplateId && i.Position == Equipment.Bag)
                .ToDictionary(i => i.Uid, i => i.Quantity);
            order = ShopStore.Live.Purchase(account, session.CharacterId, expectedCart.Id, currency, catalog,
                expectedCart, expectedAmount);
            // Commit precedes every socket write. A dropped response can only replay this receipt.
            // Synchronize both caches before releasing the turn, otherwise a native inventory write
            // could save the old stack over the already debited database quantity.
            try
            {
                var inventory = DatabaseManager.LoadInventory(session.CharacterId);
                session.State.SetInventory(inventory);
                foreach (long uid in before.Keys) Equipment.Remove(session, uid, 0);
                foreach (var item in inventory.Where(i => i.ItemId == JondoCoin.TemplateId && i.Position == Equipment.Bag))
                    Equipment.Add(session, item.Uid, item.ItemId, item.Quantity, item.Position, item.RawEffects);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Shop] Order {order.Id} committed; inventory refresh failed ({ex.GetType().Name}).");
                // Stop a stale session from persisting its old coin balance. The receipt and gifts
                // remain committed and are recovered from the database on the next connection.
                session.Stream?.Dispose();
                return order;
            }
            try
            {
                foreach (var (uid, previous) in before)
                {
                    var current = Equipment.ByUid(session, uid);
                    if (current is null)
                        await session.SendAsync(new ObjectDeletedEvent(checked((int)uid)));
                    else if (current.Quantity != previous)
                        await session.SendAsync(new ObjectQuantityEvent(ObjectOrigin.OriginUndefined,
                            new(checked((int)uid), current.Quantity), []));
                }
                foreach (var item in Equipment.All(session).Where(i => i.Template == JondoCoin.TemplateId
                    && i.Position == Equipment.Bag && !before.ContainsKey(i.Uid)).ToArray())
                    await session.SendAsync(new ObjectAddedEvent(ObjectOrigin.OriginUndefined,
                        InventoryMessages.FromCatalogue.InventoryItem(item, session.State.Language)));
                if (order.Lines.Any(line => line.Deliveries.Any(d => d.Kind is "havenbagTheme" or "havenbagRooms")))
                    await HavenBagAccess.RefreshAsync(session);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Shop] Order {order.Id} committed; client notification failed ({ex.GetType().Name}).");
            }
        }
        try { await GiftService.Live.BroadcastAsync(account); }
        catch (Exception ex)
        {
            Console.WriteLine($"[Shop] Order {order.Id} committed; gift refresh failed ({ex.GetType().Name}).");
        }
        return order;
    }

    private static bool IsCurrent(GameSession session, long account) => session.AccountId == account
        && session.IsInWorld && session.HasCharacter
        && SessionRegistry.TryGet(session.Id, out var current) && ReferenceEquals(current, session);
}
