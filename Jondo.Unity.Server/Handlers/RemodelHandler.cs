using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Service potions: name waits for the rename window; class and sex wait for the native
    /// selection-screen remodeling flow. Color potions keep unlocking additional palettes.
    /// </summary>
    public static class RemodelHandler
    {
        public const int NameEffect = 850, ColorsEffect = 851, SexEffect = 852, ClassEffect = 854;

        private const int NameNextTime = 41, SexNextTime = 44, ClassNextTime = 63, ChangeAlreadyWaiting = 43, NameNotAvailable = 40;

        private static Task PopupAsync(GameSession session, int messageId)
            => session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationPopup, messageId, []));

        /// <summary>A name, colour, sex or class change potion used: false when the item is no such thing.</summary>
        public static async Task<bool> TryUseAsync(GameSession session, Equipment.Item item)
        {
            var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template));
            bool colors = effects.Any(e => e.EffectId == ColorsEffect);
            var change = effects.Any(e => e.EffectId == ClassEffect) ? CharacterRemodel.Change.Class
                       : effects.Any(e => e.EffectId == NameEffect) ? CharacterRemodel.Change.Name
                       : effects.Any(e => e.EffectId == SexEffect) ? CharacterRemodel.Change.Sex
                       : CharacterRemodel.Change.None;
            if (change == CharacterRemodel.Change.None && !colors) return false;
            if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;

            long character = session.CharacterId;
            if (change == CharacterRemodel.Change.None) return await UnlockPaletteAsync(session, item);

            if (CharacterRemodel.PendingOf(character) != CharacterRemodel.Change.None)
            {
                await PopupAsync(session, ChangeAlreadyWaiting);
                return true;
            }
            int maximumLevel = change == CharacterRemodel.Change.Class ? MaximumClassLevel(item.Template) : 0;
            if (!session.IsAuthenticated || session.State.IsInFight || item.Quantity < 1
                || !CharacterRemodel.RequestAndSpend(session.AccountId, character, item.Uid, item.Template, change, maximumLevel))
            {
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError, InfoMessages.RequirementsNotMet, []));
                return true;
            }
            int left = item.Quantity - 1;
            Equipment.Remove(item.Uid, 1);
            await ItemUseHandler.ReportSpendAsync(session, item.Template, item.Uid, left, 1, weigh: true);
            await PopupAsync(session, change switch
            {
                CharacterRemodel.Change.Name => NameNextTime,
                CharacterRemodel.Change.Class => ClassNextTime,
                _ => SexNextTime,
            });
            Console.WriteLine($"[Remodel] {session.State.CharacterName} will change {change} on the next connection.");
            return true;
        }

        // The native tiered class potions carry PL<41, PL<61, ... PL<200. Recheck the
        // persisted level in the same transaction that spends the potion, not only session state.
        internal static int MaximumClassLevel(int template)
        {
            string criterion = DatabaseManager.GetItemTemplateCriterion(template).Trim();
            return criterion.StartsWith("PL<", StringComparison.Ordinal)
                && int.TryParse(criterion.AsSpan(3), out int exclusive) && exclusive > 0
                ? exclusive - 1 : 0;
        }

        /// <summary>
        /// A colour change potion: one more palette slot for the appearance window. With every slot
        /// open the potion is refused and kept. The session's turn keeps two uses from racing.
        /// </summary>
        private static async Task<bool> UnlockPaletteAsync(GameSession session, Equipment.Item item)
        {
            long character = session.CharacterId;
            if (ColorPaletteManager.GetSlotsUnlocked(character) >= ColorPaletteManager.TotalSlots)
            {
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError, InfoMessages.RequirementsNotMet, []));
                return true;
            }
            if (!await ItemUseHandler.SpendOneAsync(session, item.Uid)) return true;
            if (!ColorPaletteManager.UnlockSlot(character))
                Console.WriteLine($"[Remodel] {session.State.CharacterName} spent potion {item.Template} but no slot was unlocked.");

            if (DatabaseManager.GetCharacterById(character) is { } dbCharacter)
                await session.SendAsync(ColorPaletteManager.BuildAppearanceEvent(dbCharacter));
            Console.WriteLine($"[Remodel] {session.State.CharacterName} has {ColorPaletteManager.GetSlotsUnlocked(character)} palette slots (potion {item.Template}).");
            return true;
        }

        /// <summary>Entering the world with a name change waiting: the Rename window, with the name as it is.</summary>
        public static async Task OnEnterWorldAsync(GameSession session, DbCharacter character)
        {
            if (CharacterRemodel.PendingOf(character.Id) != CharacterRemodel.Change.Name) return;
            await session.SendAsync(new CharacterNameSuggestionEvent(character.Name));
        }

        /// <summary>Accepts a rename only when a change is waiting and the name is valid and available.</summary>
        public static async Task RenameAsync(GameSession session, CharacterRenameRequest request, int uid)
        {
            var state = session.State;
            if (CharacterRemodel.PendingOf(state.CharacterId) != CharacterRemodel.Change.Name) return;
            string name = request.NewName.Trim();
            if (!CharacterNames.IsValid(name) || !DatabaseManager.RenameCharacter(state.CharacterId, name))
            {
                await PopupAsync(session, NameNotAvailable);
                Console.WriteLine($"[Remodel] {state.CharacterName} cannot be called «{name}».");
                return;
            }

            string before = state.CharacterName;
            CharacterRemodel.Clear(state.CharacterId);
            state.CharacterName = name;
            await session.SendAsync(new CharacterUpdatedNameEvent(name), uid);
            await SlotLookHandler.RedrawAsync(session);
            Console.WriteLine($"[Remodel] {before} is now called {name}.");
        }
    }
}
