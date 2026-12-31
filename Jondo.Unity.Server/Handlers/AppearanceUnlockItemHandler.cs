using System;
using System.Threading.Tasks;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The items that unlock a face, a body or a pose for the appearance window
    /// (<see cref="AppearanceUnlocks"/>): used, the account keeps what they carry and the item is
    /// spent; lyb { f1: the ids, f3: the item, f4: their kind } puts the ids in the client's list,
    /// so the tab offers them. An item whose every id is already the account's stays.
    /// INFERRED from the client (eqq::bbhc): no capture uses one.
    /// </summary>
    public static class AppearanceUnlockItemHandler
    {
        /// <summary>An unlocking item used: false when the item is no such thing.</summary>
        public static async Task<bool> TryUseAsync(GameSession session, Equipment.Item item)
        {
            var unlocks = AppearanceUnlocks.Of(
                DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template)));
            if (unlocks is not { } unlock) return false;
            if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;

            long account = session.AccountId;
            var added = AppearanceUnlocks.Add(account, unlock.Kind, unlock.Ids);
            if (added.Count == 0)
            {
                // An empty insert result can also be a storage failure. Only report
                // ownership after reading every id back from the account.
                var owned = AppearanceUnlocks.All(account, unlock.Kind);
                if (!unlock.Ids.All(owned.Contains)) return true;
                await CosmeticCollectionHandler.SendAsync(session);
                await session.SendAsync(InfoMessages.Notice(session.State.Language switch
                {
                    "fr" => "Cette apparence est déjà débloquée sur ton compte. Retrouve-la dans Apparences. Ton objet est conservé.",
                    "es" => "Esta apariencia ya está desbloqueada en tu cuenta. Búscala en Apariencias. Conservas el objeto.",
                    "pt" => "Esta aparência já foi desbloqueada na sua conta. Confira em Aparências. O item foi mantido.",
                    "ru" => "Этот облик уже открыт на вашей учетной записи. Загляните в раздел обликов. Предмет остался у вас.",
                    "de" => "Dieses Aussehen ist für dein Konto bereits freigeschaltet. Der Gegenstand bleibt im Inventar.",
                    _ => "This appearance is already unlocked on your account. Check Appearances. Your item was kept."
                }));
                Console.WriteLine($"[Appearances] {SessionContext.State.CharacterName} already has what {item.Template} unlocks.");
                return true;
            }

            var entry = new CosmeticCollection.Entry
            {
                Uid = item.Uid, Gid = item.Template, Quantity = 1, Effects = Forgemagic.Serialize(item.Effects),
            };
            if (!await ItemUseHandler.SpendOneAsync(session, item.Uid)) return true;
            await session.SendAsync(CosmeticCollectionMessages.Live.Unlocked(entry, unlock.Kind, added));

            Console.WriteLine($"[Appearances] {SessionContext.State.CharacterName} unlocks {unlock.Kind} " +
                              $"{string.Join(", ", added)} with {item.Template}.");
            return true;
        }
    }
}
