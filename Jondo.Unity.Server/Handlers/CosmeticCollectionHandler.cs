using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The cosmetics collection (CosmeticCollection), measured in «Apariencias/añadir capa objeviva
    /// y anillo objevivo a coleccion cosmeticos» and «Apariencias/retirar varias cosas de coleccion
    /// de cosmeticos…»:
    /// <code>
    ///   C lyn { 2 [uids] }       into the collection
    ///   S ium { 1 uid }          gone from the bag
    ///   S lyb { 1 [template], 3 the item, with a new uid }
    ///   S iun                    the weight
    ///   S lyg { 1 { 1 uid, 2 2 } }
    ///
    ///   C lxh { 1 [templates] }  out of the collection
    ///   S iua { 3 { 1 63, 5 the item, with a new uid } }
    ///     (lym, hie, hii, jsn, lxc when it was worn as an appearance: it is not any more)
    ///   S iun, kmb
    ///   S lya { 1 { 1 template, 2 { 1 [template] } } }
    /// </code>
    /// The collection is the account's; the entry's lwt carries it (<see cref="SendAsync"/>).
    /// </summary>
    public static class CosmeticCollectionHandler
    {
        /// <summary>The account's collection and unlocked heads, idles and bodies; empty lists replace state.</summary>
        public static Task SendAsync(GameSession owner)
            => owner.SendAsync(CosmeticCollectionMessages.Live.ForAccount(owner.AccountId));

        /// <summary>lyn: the bag's appearance items into the collection, one of each template.</summary>
        public static async Task AddAsync(GameSession owner, CosmeticInventoryAddObjectsRequest request)
        {
#if !JONDO_PROTOCOL_DECEMBER
            if (request.CollectionKind != CosmeticCollectionKind.Cosmetic) return;
#endif
            long account = owner.AccountId, character = owner.CharacterId;

            foreach (int uid in request.Uids)
            {
                var item = Equipment.ByUid(owner, uid);
                if (item == null || item.Position != Equipment.Bag || !CosmeticCollection.Takes(item.Template)
                    || CosmeticCollection.Has(account, item.Template))
                {
                    Console.WriteLine($"[Cosmetics] Item {uid} does not go into the collection.");
                    continue;
                }

                string effects = Forgemagic.Serialize(item.Effects);
                bool whole = item.Quantity <= 1;
                if (!DatabaseManager.DestroyCharacterItem(character, uid, 1)) continue;
                Equipment.Remove(owner, uid, 1);
                var entry = CosmeticCollection.Add(account, item.Template, effects);
                if (entry == null) continue;

                if (whole)
                {
                    await owner.SendAsync(InventoryMessages.StackRemaining(uid, 0));
                }
                else if (HavenBagStore.FromInventory(character, uid) is { } rest)
                {
                    // The stack's new total: an iua's quantity is added to the stack the client shows.
                    await owner.SendAsync(InventoryMessages.StackRemaining(uid, rest.Quantity));
                }
                await owner.SendAsync(CosmeticCollectionMessages.Live.Added(entry));
                await InventoryMessages.WeighAsync(owner);
                await owner.SendAsync(new CosmeticInventoryAddObjectsResponse(
                    new Dictionary<int, CosmeticInventoryAddResult> { [uid] = CosmeticInventoryAddResult.Success }));
                Console.WriteLine($"[Cosmetics] {owner.State.CharacterName} keeps {entry.Gid} in the collection ({entry.Uid}).");
            }
        }

        /// <summary>
        /// lxh: templates out of the collection, back into the bag. One worn as an appearance by
        /// any of the account's characters comes off them: the real window greys it out and stops
        /// drawing it, and here the slot is emptied.
        /// </summary>
        public static async Task RemoveAsync(GameSession owner, CosmeticInventoryPopObjectsRequest request)
        {
            if (request.CollectionKind != CosmeticCollectionKind.Cosmetic) return;
            long account = owner.AccountId, character = owner.CharacterId;

            foreach (int gid in request.Gids)
            {
                // A mimisymbic's appearance stays for good: «il n'est pas possible de retirer de votre
                // collection une apparence issue d'un mimibiote».
                if (!CosmeticCollection.Takes(gid)) continue;
                var entry = CosmeticCollection.Take(account, gid);
                if (entry == null) continue;

                long uid = DatabaseManager.NextItemUid();
                if (!DatabaseManager.InsertCharacterItem(uid, character, gid, entry.Quantity, Equipment.Bag, entry.Effects))
                {
                    CosmeticCollection.Add(account, gid, entry.Effects);
                    continue;
                }
                Equipment.Add(owner, uid, gid, entry.Quantity, Equipment.Bag, entry.Effects);
                var item = InventoryMessages.FromCatalogue.Item(gid, Equipment.ParseEffects(entry.Effects), entry.Quantity, uid);
                await owner.SendAsync(new ObjectAddedEvent(ObjectOrigin.OriginUndefined, new(Equipment.Bag, false, item)));

                var wearer = TakeOffEverywhere(account, gid, character) ? DatabaseManager.GetCharacterById(character) : null;
                if (wearer != null)
                {
                    await WardrobeStateService.RefreshSelectionsAsync(owner);
                    await MapPresenceService.Live.RefreshAsync(owner, wearer, includeMap: false);
                    await owner.SendAsync(WardrobeMessages.LookChanged(owner, wearer));
                }
                await InventoryMessages.WeighAsync(owner);
                if (wearer != null)
                {
                    var audience = owner.Map;
                    var refresh = new ContextRefreshEntityLookEvent(CharacterLookBuilder.SemanticMapLook(owner, wearer), character);
                    await owner.SendAsync(refresh);
                    await audience.SendAsync(refresh, exceptSessionId: owner.Id);
                }
                await owner.SendAsync(new CosmeticInventoryPopObjectsResponse(
                    new Dictionary<int, CosmeticRemoval> { [gid] = new([gid]) }));
                Console.WriteLine($"[Cosmetics] {owner.State.CharacterName} takes {gid} out of the collection ({uid}).");
            }
        }

        /// <summary>Empties every appearance slot of the account's characters that holds the template.
        /// Whether the playing character had it on.</summary>
        private static bool TakeOffEverywhere(long account, int gid, long playing)
        {
            bool here = false;
            var characters = DatabaseManager.GetCharactersByAccountId(account).Select(c => c.Id).ToHashSet();
            characters.Add(playing);
            foreach (long id in characters)
                foreach (var worn in Wardrobe.AppearanceOf(id).Where(w => w.Gid == gid))
                {
                    Wardrobe.TakeOff(id, worn.Slot);
                    if (id == playing) here = true;
                }
            return here;
        }
    }
}
