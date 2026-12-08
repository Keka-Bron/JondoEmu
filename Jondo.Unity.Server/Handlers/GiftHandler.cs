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
            using var actor = SessionContext.Push(session);
            long account = session.AccountId;
            var gift = giftId > 0 && character > 0 && DatabaseManager.CharacterBelongsToAccount(character, account)
                ? Gifts.Take(account, giftId) : null;
            await session.SendAsync(new GameActionItemConsumedEvent(giftId));
            if (gift == null) return;
            bool playing = session.IsInWorld && session.CharacterId == character;
            if (playing)
            {
                await WorkshopHandler.GiveAsync(session.Stream!, gift.Gid, gift.Quantity);
                await InventoryMessages.WeighAsync(session);
            }
            else
            {
                Store(character, gift.Gid, gift.Quantity);
            }
            Console.WriteLine($"[Gifts] Gift {gift.Id} ({gift.Quantity} x {gift.Gid}) handed to character {character}.");
        }

        /// <summary>A gift for a character who is not playing: straight into his bag, rolled as the drops are.</summary>
        private static void Store(long character, int gid, int quantity)
        {
            var template = Forgemagic.TemplateOf(gid);
            if (template == null) return;
            var dice = new Random();
            int rows = Forgemagic.Stacks(template) ? 1 : quantity;
            int each = Forgemagic.Stacks(template) ? quantity : 1;
            for (int i = 0; i < rows; i++)
            {
                string effects = Forgemagic.Serialize(Forgemagic.Roll(template, dice));
                DatabaseManager.InsertCharacterItem(DatabaseManager.NextItemUid(), character, gid, each, Equipment.Bag, effects);
            }
        }

    }
}
