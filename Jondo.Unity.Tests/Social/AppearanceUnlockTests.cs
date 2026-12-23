using System;
using System.Linq;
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
    /// <summary>An item that unlocks a face: used, the account keeps it and the faces tab takes it.</summary>
    [Collection("forgemagic")]
    public sealed class AppearanceUnlockTests
    {
        private const long Account = 8_900_000_083;

        /// <summary>«Ocra - Cara vanguardista»: heads 616 (male) and 617 (female), both payable.</summary>
        private const int OcraFace = 34138, Male = 616, Female = 617, Ocra = 9;

        private static long Give(long character, int template)
        {
            long uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, character, template, 1, Equipment.Bag, ""));
            Equipment.Add(SessionContext.Current, uid, template, 1, Equipment.Bag, "");
            return uid;
        }

        [Fact]
        public async Task A_face_item_unlocks_its_faces_for_the_tab()
        {
            AppearanceUnlocks.Forget(Account);
            long character = DatabaseManager.CreateCharacter(Account, 1, "Desbloqueo-Uno", Ocra, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_083, "Desbloqueo-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());

                    // This face is payable in 3.6, but the 3.8 catalogue offers it at creation.
                    bool available = AppearanceCatalogue.CreationHead(Male);
                    await pipe.DispatchAsync(new OutfitEquipFaceRequest(Male), entry);
                    if (available) await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.Equal(available, (await pipe.NextResponse<OutfitEquipFaceResponse>(0)).Success);

                    // Used: spent, and lyb puts both heads in the faces' list (kind 1).
                    long uid = Give(character, OcraFace);
                    await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));
                    await pipe.NextEvent<ObjectDeletedEvent>();
                    await pipe.NextEvent<InventoryWeightEvent>();
                    var added = await pipe.NextEvent<CosmeticInventoryAddedEvent>();
                    Assert.Equal(CosmeticCollectionKind.Head, added.CollectionKind);
                    Assert.Equal(new[] { Male, Female }, added.AddedIds.OrderBy(x => x));
                    Assert.Equal(uid, added.Object!.Uid);
                    Assert.Null(Equipment.ByUid(pipe.Session, uid));
                    Assert.Equal(new long[] { Male, Female },
                                 CosmeticCollectionMessages.Live.ForAccount(Account).Heads.Select(id => (long)id).OrderBy(x => x));

                    // The tab takes the male head now; the female one is not this character's sex.
                    await pipe.DispatchAsync(new OutfitEquipFaceRequest(Male), entry);
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.True((await pipe.NextResponse<OutfitEquipFaceResponse>(0)).Success);
                    await pipe.DispatchAsync(new OutfitEquipFaceRequest(Female), entry);
                    Assert.False((await pipe.NextResponse<OutfitEquipFaceResponse>(0)).Success);

                    // A second one unlocks nothing new: it stays in the bag.
                    long again = Give(character, OcraFace);
                    await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)again)));
                    await pipe.Quiet();
                    Assert.NotNull(Equipment.ByUid(pipe.Session, again));
                }
            }
            finally
            {
                AppearanceUnlocks.Forget(Account);
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }
    }
}
