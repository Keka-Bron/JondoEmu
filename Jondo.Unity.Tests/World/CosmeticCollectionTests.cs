using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The cosmetics collection, with the messages of «Apariencias/añadir capa objeviva y anillo
    /// objevivo a coleccion cosmeticos» and «Apariencias/retirar varias cosas de coleccion…».
    /// </summary>
    [Collection("forgemagic")]
    public sealed class CosmeticCollectionTests
    {
        private const long Account = 8_900_000_051;

        /// <summary>The capture's living ring, with its level and looks.</summary>
        private const int Ring = 9256;

        [Fact]
        public async Task An_appearance_item_goes_into_the_collection_and_back_out()
        {
            long character = DatabaseManager.CreateCharacter(Account, 1, "Coleccion-Uno", 8, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            CosmeticCollection.Forget(Account);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_051, "Coleccion-Uno");
                await using var observer = await ClientPipe.OpenAsync(Account + 100, character + 100, pipe.Session.MapId);
                var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                using (SessionContext.Push(pipe.Session))
                {
                    const string effects = "[[971,1,0,0],[972,1,0,0]]";
                    int uid = checked((int)DatabaseManager.NextItemUid());
                    Assert.True(DatabaseManager.InsertCharacterItem(uid, character, Ring, 1, Equipment.Bag, effects));
                    Equipment.Add(pipe.Session, uid, Ring, 1, Equipment.Bag, effects);

                    // Into the collection: gone from the bag, kept with a new uid.
                    await pipe.DispatchAsync(new CosmeticInventoryAddObjectsRequest([uid]), entry, -1);
                    Assert.Equal(uid, (await pipe.NextEvent<ObjectDeletedEvent>()).ObjectUid);
                    var added = await pipe.NextEvent<CosmeticInventoryAddedEvent>();
                    Assert.Equal(CosmeticCollectionKind.Cosmetic, added.CollectionKind);
                    Assert.Equal(Ring, Assert.Single(added.AddedIds));
                    Assert.Equal(Ring, added.Object!.Gid);
                    Assert.NotEqual(uid, added.Object.Uid);
                    Assert.NotEmpty(added.Object.Effects);
                    await pipe.NextEvent<InventoryWeightEvent>();
                    var result = await pipe.NextEvent<CosmeticInventoryAddObjectsResponse>();
                    Assert.Equal(CosmeticInventoryAddResult.Success, result.ResultByUid[uid]);
                    Assert.Null(Equipment.ByUid(pipe.Session, uid));
                    Assert.True(CosmeticCollection.Has(Account, Ring));

                    // The entry's lwt carries it, effects and all.
                    var lwt = CosmeticCollectionMessages.Live.ForAccount(Account);
                    Assert.Equal(Ring, Assert.Single(lwt.Objects).Gid);

                    // A second ring of the same template stays in the bag.
                    long second = DatabaseManager.NextItemUid();
                    Assert.True(DatabaseManager.InsertCharacterItem(second, character, Ring, 1, Equipment.Bag, null));
                    Equipment.Add(pipe.Session, second, Ring, 1, Equipment.Bag, null);
                    await pipe.DispatchAsync(new CosmeticInventoryAddObjectsRequest([checked((int)second)]), entry);
                    Assert.NotNull(Equipment.ByUid(pipe.Session, second));

                    // Worn as an appearance, then taken out: back in the bag, and off the character.
                    await pipe.DispatchAsync(new OutfitEquipObjectRequest(ObjectSlot.RingLeft, Ring, null), entry, -2);
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.True((await pipe.NextResponse<OutfitEquipObjectResponse>(-2)).Success);
                    await pipe.DispatchAsync(new OutfitInvisibilityActivationRequest(ObjectSlot.RingLeft, true), entry, -3);
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.True((await pipe.NextResponse<OutfitInvisibilityActivationResponse>(-3)).Success);
                    Assert.Contains(Wardrobe.AppearanceOf(character), w => w.Gid == Ring && w.Hidden);
                    await pipe.DispatchAsync(new CosmeticInventoryPopObjectsRequest([Ring]), entry, -4);
                    Assert.Equal(Ring, (await pipe.NextEvent<ObjectAddedEvent>()).Object.Item.Gid);
                    await pipe.NextEvent<OutfitAuraChangedEvent>();
                    Assert.Equal(TinselSelectError.Already, (await pipe.NextEvent<OrnamentSelectErrorEvent>()).Reason);
                    Assert.Equal(TinselSelectError.Already, (await pipe.NextEvent<TitleSelectionErrorEvent>()).Reason);
                    await pipe.NextEvent<GameRolePlayShowActorsEvent>();
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    await pipe.NextEvent<InventoryWeightEvent>();
                    Assert.Equal(character, (await pipe.NextEvent<ContextRefreshEntityLookEvent>()).EntityId);
                    var removed = await pipe.NextEvent<CosmeticInventoryPopObjectsResponse>();
                    Assert.Equal(Ring, Assert.Single(removed.RemovedByGid[Ring].RemovedIds));
                    Assert.Equal(character, (await observer.NextEvent<ContextRefreshEntityLookEvent>()).EntityId);
                    await observer.Quiet();
                    Assert.False(CosmeticCollection.Has(Account, Ring));
                    Assert.DoesNotContain(Wardrobe.AppearanceOf(character), w => w.Gid == Ring);
                    var back = Equipment.All(pipe.Session).Single(i => i.Template == Ring && i.Uid != second);
                    Assert.Contains(back.Effects, e => e.Effect == 971);
                }
            }
            finally
            {
                CosmeticCollection.Forget(Account);
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }
    }
}
