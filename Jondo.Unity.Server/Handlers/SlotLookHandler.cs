using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The disguises and followers of the bonus slots (<see cref="SlotLooks"/>) coming and going:
    /// the character drawn again for him and his map, and the items that end on their own terms.
    /// </summary>
    /// <remarks>
    /// The ends are the items' own words. «Desaparece al desplazarse» (760, the «Basuraje» and the
    /// rest of the decor camouflages) goes with the first step. The «Camuflaje» lasts «hasta que
    /// entres en algún combate»: a roleplay buffer's item that does not count fights (811) is taken
    /// off as the fight is built, and the client is told with the fight's end. One that counts them
    /// goes down with them as every bonus slot does (AlterationHandler).
    /// </remarks>
    public static class SlotLookHandler
    {
        /// <summary>The uids taken off for a fight, by character, to tell the client when it ends.</summary>
        private static readonly ConcurrentDictionary<long, List<long>> _takenOff = new();

        /// <summary>The character drawn again (jsn), for him and for whoever shares his map.</summary>
        public static async Task RedrawAsync(GameSession session)
        {
            var character = DatabaseManager.GetCharacterById(session.CharacterId);
            if (character == null) return;

            await MapPresenceService.Live.RefreshAsync(session, character);
        }

        /// <summary>A step about to be taken: what disappears on moving goes first.</summary>
        public static async Task OnMovingAsync(GameSession session)
        {
            var gone = session.State.EquipmentItems.Values.Where(i => BonusSlots.IsBonusSlot(i.Position)
                && i.Effects.Any(e => e.Effect == SlotLooks.DisappearsOnMoving)).ToList();

            // And an aura shown from the attitudes: the step takes it off, as in the capture.
            bool auraGone = Wardrobe.StopShowing(session.CharacterId);
            if (gone.Count == 0 && !auraGone) return;

            foreach (var item in gone) await AlterationHandler.RemoveSlotItemAsync(session, item);
            await RedrawAsync(session);
        }

        /// <summary>
        /// A fight being built for the character in session: the roleplay buffer's item that does
        /// not count fights is taken off, quietly; <see cref="TellTakenOffAsync"/> says so at its end.
        /// </summary>
        public static void TakeOffForFight(GameSession session)
        {
            var item = session.State.EquipmentItems.Values.FirstOrDefault(i => i.Position == SlotLooks.RoleplayBuffer);
            if (item == null || item.Effects.Any(e => e.Effect == AlterationCatalogue.FightsLeft)) return;
            if (!AlterationHandler.TakeSlotItem(session, item)) return;
            _takenOff.AddOrUpdate(session.CharacterId, _ => new List<long> { item.Uid }, (_, list) => { lock (list) list.Add(item.Uid); return list; });
        }

        /// <summary>The items <see cref="TakeOffForFight"/> took off, gone from the client's inventory (ium).</summary>
        public static async Task TellTakenOffAsync(GameSession session)
        {
            if (!_takenOff.TryRemove(session.CharacterId, out var uids)) return;
            List<long> copy;
            lock (uids) copy = uids.ToList();
            foreach (long uid in copy)
                await session.SendAsync(InventoryMessages.StackRemaining(uid, 0));
        }
    }
}
