using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>The name and sex change potions: the change waits for the next connection.</summary>
    [Collection("forgemagic")]
    public sealed class RemodelTests
    {
        private const long Account = 8_900_000_084;
        private const int NamePotion = 10860, ColorPotion = 10861, SexPotion = 10862;

        private static long Give(long character, int template)
        {
            long uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, character, template, 1, Equipment.Bag, ""));
            Equipment.Add(uid, template, 1, Equipment.Bag, "");
            return uid;
        }

        private static async Task AssertSpentAsync(ClientPipe pipe, long uid)
        {
            Assert.Equal(uid, (await pipe.NextEvent<ObjectDeletedEvent>()).ObjectUid);
            await pipe.NextEvent<InventoryWeightEvent>();
            Assert.Null(Equipment.ByUid(uid));
        }

        private static async Task AssertInfoAsync(ClientPipe pipe, TextInformationType type, int id)
        {
            var info = await pipe.NextEvent<TextInformationEvent>();
            Assert.Equal(type, info.MessageType);
            Assert.Equal(id, info.MessageId);
            Assert.Empty(info.Parameters);
        }

        [Fact]
        public async Task A_name_potion_asks_for_the_name_on_the_next_entry()
        {
            long character = DatabaseManager.CreateCharacter(Account, 1, "Remodelo-Uno", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_084, "Remodelo-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    await pipe.DispatchAsync(new CharacterRenameRequest("No-Potion"), entry);
                    Assert.Equal("Remodelo-Uno", DatabaseManager.GetCharacterById(character)!.Name);

                    // Used: spent, popup 41, the change waits.
                    long potion = Give(character, NamePotion);
                    await pipe.DispatchAsync(new ObjectUseRequest(checked((int)potion)), entry);
                    await AssertSpentAsync(pipe, potion);
                    await AssertInfoAsync(pipe, TextInformationType.TextInformationPopup, 41);
                    Assert.Equal(CharacterRemodel.Change.Name, CharacterRemodel.PendingOf(character));

                    // Another change while that one waits: popup 43, the potion stays.
                    long other = Give(character, SexPotion);
                    await pipe.DispatchAsync(new ObjectUseRequest(checked((int)other)), entry);
                    await AssertInfoAsync(pipe, TextInformationType.TextInformationPopup, 43);
                    Assert.NotNull(Equipment.ByUid(other));

                    // The next entry opens the Rename window with the name as it is.
                    var me = DatabaseManager.GetCharacterById(character)!;
                    await RemodelHandler.OnEnterWorldAsync(pipe.Session, me);
                    Assert.Equal("Remodelo-Uno", (await pipe.NextEvent<CharacterNameSuggestionEvent>()).Suggestion);

                    // A badly made name is refused with popup 40; a good one is taken.
                    await pipe.DispatchAsync(new CharacterRenameRequest("no vale"), entry, 23);
                    await AssertInfoAsync(pipe, TextInformationType.TextInformationPopup, 40);
                    Assert.Equal(CharacterRemodel.Change.Name, CharacterRemodel.PendingOf(character));
                    Assert.Equal("Remodelo-Uno", DatabaseManager.GetCharacterById(character)!.Name);
                    await pipe.DispatchAsync(new CharacterRenameRequest(" Remodelo-Dos "), entry, -42);
                    Assert.Equal("Remodelo-Dos", (await pipe.NextResponse<CharacterUpdatedNameEvent>(-42)).Name);
                    Assert.Equal("Remodelo-Dos", pipe.Session.State.CharacterName);
                    Assert.Equal("Remodelo-Dos", DatabaseManager.GetCharacterById(character)!.Name);
                    Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        [Fact]
        public async Task A_sex_potion_changes_sex_and_face_on_the_next_selection()
        {
            const int Sacrier = 11;
            int maleHead = HeadTable.DefaultHeadId(Sacrier, 0);
            long character = DatabaseManager.CreateCharacter(Account + 1, 1, "Remodelo-Tres", Sacrier, 0, maleHead,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account + 1, character, 990_100_084, "Remodelo-Tres");
                using var actor = SessionContext.Push(pipe.Session);
                long potion = Give(character, SexPotion);
                await pipe.DispatchAsync(new ObjectUseRequest(checked((int)potion)), new(pipe.Session, new GameEntryBackend()));
                await AssertSpentAsync(pipe, potion);
                await AssertInfoAsync(pipe, TextInformationType.TextInformationPopup, 44);
                Assert.Equal(CharacterRemodel.Change.Sex, CharacterRemodel.PendingOf(character));
                Assert.True((await pipe.NextEvent<ReloginTokenEvent>()).ValidToken);
                Assert.False(pipe.Session.IsInWorld);
                var offered = CharacterRemodel.SelectionFor(DatabaseManager.GetCharacterById(character)!)!;
                Assert.Equal(CharacterRemodel.SexMask, offered.CharacterToRemodelInformation!.MandatoryChangeMask);
                var remodeled = offered with { Gender = Gender.Female, Head = HeadTable.Counterpart(maleHead, Sacrier, 0), BodyId = BodyTable.BaseOf(Sacrier, 1) };
                Assert.True(CharacterRemodel.Apply(Account + 1, 1, character, remodeled));
                var changed = DatabaseManager.GetCharacterById(character)!;
                Assert.Equal(1, changed.Sex);
                Assert.Equal(HeadTable.Counterpart(maleHead, Sacrier, 0), changed.HeadId);
                Assert.True(HeadTable.Fits(changed.HeadId, Sacrier, 1));
                Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
                Assert.False(CharacterRemodel.Apply(Account + 1, 1, character, remodeled));
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account + 1);
            }
        }

        [Fact]
        public async Task A_colour_potion_opens_the_last_slot_and_the_next_potion_is_kept()
        {
            long character = DatabaseManager.CreateCharacter(Account + 2, 1, "Remodelo-Cuatro", 11, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                for (int i = ColorPaletteManager.StartingSlots; i < ColorPaletteManager.TotalSlots - 1; i++)
                    Assert.True(ColorPaletteManager.UnlockSlot(character));
                await using var pipe = await ClientPipe.OpenAsync(Account + 2, character, 990_100_084, "Remodelo-Cuatro");
                using var actor = SessionContext.Push(pipe.Session);
                var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                long potion = Give(character, ColorPotion);
                await pipe.DispatchAsync(new ObjectUseRequest(checked((int)potion)), entry);
                await AssertSpentAsync(pipe, potion);
                var collection = await pipe.NextEvent<CharacterAppearanceCollectionEvent>();
                Assert.Equal(ColorPaletteManager.TotalSlots, collection.CharacterColors!.SlotsUnlocked);

                long other = Give(character, ColorPotion);
                await pipe.DispatchAsync(new ObjectUseRequest(checked((int)other)), entry);
                await AssertInfoAsync(pipe, TextInformationType.TextInformationError, InfoMessages.RequirementsNotMet);
                Assert.NotNull(Equipment.ByUid(other));
                Assert.Equal(ColorPaletteManager.TotalSlots, ColorPaletteManager.GetSlotsUnlocked(character));
                Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account + 2);
            }
        }
    }
}
