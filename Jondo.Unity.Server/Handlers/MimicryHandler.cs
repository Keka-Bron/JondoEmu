using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The mimisymbic: a real item turned into an appearance one, kept in the account's cosmetics
    /// collection. «L'équipement sera détruit. Votre Mimibiote sera consommé.»
    /// <code>
    ///   C iuu { 3 mimisymbic uid }          the double click
    ///   S hgg { 1 3, 2 mimisymbic uid }      opens the client's MimicryUi
    ///   C hmj { 1 mimisymbic uid, 2 host }   its Validate button
    ///   S ivj/ium, ium, lyb, iun            one mimisymbic spent, the host gone, kept in the collection
    ///   S hmh { 2 5 }                       success; any other value is an error
    /// </code>
    /// Not captured: read off the 3.6.10.11 client. hgg { f1, f2 } becomes the event cml, and
    /// fwy::biwi opens MimicryUi when its f1 is 3; the Validate button sends hmj with the window's
    /// m_mimicryUid and m_hostUid, in that order (eql::bbav); and eqq::bbfv reads hmh's f2: 5
    /// is the success, 1 and 4 two named errors and the rest the generic one.
    /// </summary>
    public static class MimicryHandler
    {
        private const int MimisymbicType = 166;

        /// <summary>The double click on a mimisymbic: its window opens.</summary>
        public static async Task<bool> TryOpenAsync(GameSession owner, Equipment.Item item)
        {
            if (DatabaseManager.GetItemTemplateType(item.Template) != MimisymbicType) return false;
            await owner.SendAsync(new ClientUIOpenedEvent(ClientUIType.ObjectMimicry, checked((int)item.Uid)));
            return true;
        }

        /// <summary>hmj: the host goes into the collection, for one mimisymbic.</summary>
        public static async Task CreateAsync(GameSession owner, MimicryRequest request)
        {
            var (mimicryUid, hostUid) = request;
            var mimicry = Equipment.ByUid(owner, mimicryUid);
            var host = Equipment.ByUid(owner, hostUid);
            if (mimicry == null || host == null || host.Position != Equipment.Bag
                || DatabaseManager.GetItemTemplateType(mimicry.Template) != MimisymbicType
                || Cosmetics.MimicrySlotOf(host.Template) < 0)
            {
                Console.WriteLine($"[Mimicry] {mimicryUid} cannot take {hostUid} as host.");
                await owner.SendAsync(new MimicryResponse(MimicryResult.Error));
                return;
            }

            // Spent before anything is kept, so a failure halfway loses nothing that was not paid for.
            if (!await ItemUseHandler.SpendOneAsync(owner, mimicryUid, weigh: false)
                || !await ItemUseHandler.SpendOneAsync(owner, hostUid, weigh: false))
            {
                await owner.SendAsync(new MimicryResponse(MimicryResult.Error));
                return;
            }

            // Already in the collection: the duplicate is lost, as the client warns.
            var entry = CosmeticCollection.Add(owner.AccountId, host.Template, "");
            if (entry != null)
                await owner.SendAsync(CosmeticCollectionMessages.Live.Added(entry));
            await InventoryMessages.WeighAsync(owner);
            await owner.SendAsync(new MimicryResponse(MimicryResult.Success));
            Console.WriteLine($"[Mimicry] {owner.State.CharacterName} turns {host.Template} into an appearance.");
        }
    }
}
