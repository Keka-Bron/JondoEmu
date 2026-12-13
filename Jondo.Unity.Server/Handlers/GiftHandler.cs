using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The shop's gifts: the list, and handing one or all of them to a character.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The list (jtg) closes the character list in every capture, and the real server sends it
    /// again in the world. f3 is one gift each:
    /// </para>
    /// <code>
    ///   jtg { f3 [ { f1 { f2 title, f3 [ { 2 quantity, 3 item, 4 effects } ], f6 description },
    ///               f2 [ id ] } ] }
    /// </code>
    /// <para>
    /// The gifts window (WebGiftUi) hands one out with jwm { 1 id, 2 character } and all of them
    /// with jth { 2 character }. «abrir tienda-navegar-obtener recompensas de una en una-luego de
    /// golpe en boton» does both: each gift is answered jwj { 2 id, 3 true }, the item's iua and
    /// the bag's weight, in that order, and the client takes the gift off its list by the id.
    /// </para>
    /// </remarks>
    public static class GiftHandler
    {
        /// <summary>jwm: one gift to one of the account's characters.</summary>
        public static Task ClaimAsync(GameSession session, int giftId, long character)
            => HandOutAsync(session, giftId, character);

        /// <summary>jth: every gift to one of the account's characters.</summary>
        public static async Task ClaimAllAsync(GameSession session, long character)
        {
            foreach (var gift in Gifts.Of(session.AccountId))
                await HandOutAsync(session, gift.Id, character);
        }

        /// <summary>
        /// The account's characters that are playing get the list again: a gift just granted shows
        /// in the window without logging out.
        /// </summary>
        public static Task TellAsync(long accountId) => GiftService.Live.BroadcastAsync(accountId);

        private static async Task HandOutAsync(GameSession session, int giftId, long character)
        {
            long account = session.AccountId;
            if (giftId <= 0 || character <= 0 || !DatabaseManager.CharacterBelongsToAccount(character, account))
            {
                // The client waits for an answer: the list again, with the gift still pending.
                await session.SendAsync(GiftService.Live.Snapshot(account));
                return;
            }
            var target = session.CharacterId == character ? session
                : SessionRegistry.All().FirstOrDefault(s => s.CharacterId == character && s.AccountId == account);
            bool held = false;
            if (target is not null && !ReferenceEquals(target, session))
            {
                // A native request already owns the requesting session's turn. Never wait for a
                // second character while holding it: simultaneous cross-character claims could
                // otherwise deadlock. A busy destination keeps its gift pending for the next try.
                held = await target.UnoCadaVez.WaitAsync(0);
                if (!held)
                {
                    await session.SendAsync(GiftService.Live.Snapshot(account));
                    return;
                }
            }
            try
            {
                var delivered = Gifts.Claim(account, giftId, character);
                if (delivered is null)
                {
                    // Failure is not a successful consumption. Keep the pending gift visible.
                    await session.SendAsync(GiftService.Live.Snapshot(account));
                    return;
                }
                if (!delivered.Replayed && target is not null && target.CharacterId == character)
                {
                    using var owner = SessionContext.Push(target);
                    try
                    {
                        foreach (var item in delivered.Items)
                            Equipment.Add(item.Uid, item.Gid, item.Quantity, Equipment.Bag, item.Effects);
                        GameState.SetInventory(DatabaseManager.LoadInventory(character));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Gifts] Claim {giftId} committed; cache refresh failed ({ex.GetType().Name}).");
                        target.Stream?.Dispose();
                        return;
                    }
                }
                // The receipt and all items exist durably before any socket acknowledgement.
                await session.SendAsync(new GameActionItemConsumedEvent(giftId));
                if (!delivered.Replayed && target is not null && target.IsInWorld && target.CharacterId == character)
                {
                    using var owner = SessionContext.Push(target);
                    foreach (var item in delivered.Items)
                        await target.SendAsync(new ObjectAddedEvent(ObjectOrigin.OriginUndefined,
                            InventoryMessages.FromCatalogue.InventoryItem(Equipment.ByUid(item.Uid)!)));
                    await InventoryMessages.WeighAsync(target);
                }
                Console.WriteLine($"[Gifts] Gift {giftId} committed to character {delivered.CharacterId}.");
            }
            finally
            {
                if (held) target!.UnoCadaVez.Release();
            }
        }

    }
}
