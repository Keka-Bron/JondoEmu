using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// A follower a quest hands over or takes back -- an item of type 32 whose «148» names the NPC --
    /// put in the follower's slot, so the map draws him walking behind the character: Manzanillo
    /// escorted to the Sadida temple («Infusión de Manzanillo», «Escolta a Manzanillo hasta el
    /// templo de Sadida»), the way a caught criminal walks behind his captor (WantedHandler). And
    /// the roleplay disguises (type 31, «149» a look) the same way, in theirs: Uba Teseo's wabbit
    /// transformation, lost in the first fight («attention de ne pas lancer de combats afin de ne
    /// pas perdre l'apparence», Dofus pour les noobs). And the curses a conversation casts (type
    /// 30) to theirs: the Kama Baraka's «Fiebre del juego» for whoever wins («vous obtiendrez un lot
    /// et la malédiction la Fièvre du Jeu», Dofus pour les noobs). And the blessings (type 29) a quest
    /// hands over to theirs, where each fight counts one off: the big fumerole's «Souffle d'airgile»,
    /// good for four fights («dure 4 combats», Dofus pour les noobs, «Jusqu'à leur dernier soupir»).
    /// </summary>
    /// <remarks>
    /// Anything else goes through <see cref="Equipment"/> as it always did. A follower the player
    /// already walks with is not thrown out: the new one goes to the bag.
    /// </remarks>
    public static class QuestFollowers
    {
        /// <summary>Whether the item is a follower, a roleplay disguise, a curse or a blessing.</summary>
        public static bool IsFollower(int template)
            => Forgemagic.TemplateOf(template)?.Type is BonusSlots.FollowerType or BonusSlots.RoleplayBuffType
                                                      or BonusSlots.CurseType or BonusSlots.BlessingType;

        /// <summary>The item handed over: a follower to his slot when it is free, anything else to the bag.</summary>
        public static async Task<bool> GiveAsync(NetworkStream stream, int template, int count)
        {
            var session = SessionContext.Current;
            if (count == 1 && IsFollower(template) && Equipment.HowMany(session, template) == 0)
            {
                var slots = BonusSlots.SlotsFor(Forgemagic.TemplateOf(template)!.Type);
                bool free = slots.Any(s => Equipment.InSlot(session, s) == null);
                var placed = free ? await BonusItemHandler.PlaceAsync(session, template, slots) : null;
                if (placed != null)
                {
                    // What using it from the bag sends too (BonusItemHandler): the new look on the
                    // map, the sheet -- which carries the buff the client draws up top, «1 combate»
                    // -- and the weight. The official server, Papai Fusão's gift (2026-11-20): iqx
                    // into slot 26, jns with the light ball, lof 21, iqq, kjm, krg.
                    if (SlotLooks.ChangesTheLook(placed.Effects)) await SlotLookHandler.RedrawAsync(session);
                    await CharacteristicsMessages.Live.SendAsync(session);
                    await ItemUseHandler.WeighAsync(stream);
                    await RefreshFollowerActorsAsync(template);
                    return true;
                }
                Console.WriteLine($"[QuestFollowers] Item {template}: its slot is {(free ? "refused" : "taken")}, to the bag.");
            }
            bool given = await Equipment.GiveAsync(session, template, count);
            // A quest item that walks behind whoever carries it (CarriedFollowers): drawn with him now.
            if (given && CarriedFollowers.IsCarried(template)) await SlotLookHandler.RedrawAsync(session);
            if (given) await RefreshFollowerActorsAsync(template);
            return given;
        }

        // Quest completion may show a recovery NPC while the follower is not owned yet.
        // Its PO! criterion becomes false only after the actual item delivery. Rejudge
        // just actors naming this follower, without map-entry hooks or quest progress.
        private static Task RefreshFollowerActorsAsync(int template)
        {
            var session = SessionContext.Actual;
            bool walking = Forgemagic.TemplateOf(template)?.Type == BonusSlots.FollowerType
                || CarriedFollowers.IsCarried(template);
            return walking && session != null && session.IsInWorld && SessionRegistry.StandsOnTheMap(session)
                ? CriterionActors.RefreshAsync(session, new[] { template })
                : Task.CompletedTask;
        }

        /// <summary>The item taken back: a follower out of his slot and the character drawn without him.</summary>
        public static async Task<bool> TakeAsync(NetworkStream stream, int template, int count)
        {
            var session = SessionContext.Current;
            if (IsFollower(template))
            {
                var walking = Equipment.All(session).FirstOrDefault(i => i.Template == template && BonusSlots.IsBonusSlot(i.Position));
                if (walking != null)
                {
                    await AlterationHandler.RemoveSlotItemAsync(session, walking);
                    await SlotLookHandler.RedrawAsync(session);
                    // And the sheet: a blessing or a curse taken back takes what it gave with it.
                    await CharacteristicsMessages.Live.SendAsync(session);
                    return true;
                }
            }
            bool taken = await Equipment.TakeAsync(session, template, count);
            if (taken && CarriedFollowers.IsCarried(template)) await SlotLookHandler.RedrawAsync(session);
            return taken;
        }
    }
}
