using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>
    /// The mimisymbic (PR #73): a real item spent into the cosmetics collection, worn from there and
    /// never given back; only what the collection holds is worn; and a hidden empty slot kept.
    /// </summary>
    public sealed class MimicryTests
    {
        private const long Account = 8_900_112_075;
        // This test checks the exact order of the owner's frames. Other sessions on the
        // starting map can broadcast actor updates between the request and its replies.
        private const long Map = 990_112_075;
        private const int Mimobionte = 14485, RealHat = 629;

        [Fact]
        public async Task A_mimisymbic_keeps_a_real_item_s_look_for_good()
        {
            Wardrobe.Initialize();
            CosmeticCollection.Initialize();
            CosmeticCollection.Take(Account, RealHat);
            long me = DatabaseManager.CreateCharacter(Account, 1, "Mimo-Uno", 5, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, Map, 100, 0, 0, Array.Empty<(int, int)>());
            Assert.True(me > 0);
            try
            {
                var mimic = DatabaseManager.AddItemToInventory(me, Mimobionte, 1);
                var hat = DatabaseManager.AddItemToInventory(me, RealHat, 1);
                await using var pipe = await ClientPipe.OpenAsync(Account, me, Map, "Mimo-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.SetInventory(DatabaseManager.LoadInventory(me));
                    Equipment.LoadFrom(pipe.Session);

                    // A real hat is worn by nobody before the mimisymbic: it is not in the collection.
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    var wear = new OutfitEquipObjectBestSlotRequest(RealHat, null);
                    await pipe.DispatchAsync(wear, entry);
                    int symbiont = checked((int)mimic.Uid), host = checked((int)hat.Uid);
                    await pipe.DispatchAsync(new ObjectUseRequest(symbiont), entry);
                    Assert.Equal(new ClientUIOpenedEvent(ClientUIType.ObjectMimicry, symbiont), await pipe.NextEvent<ClientUIOpenedEvent>());
                    await pipe.DispatchAsync(new MimicryRequest(symbiont, host), entry, -41);
                    Assert.Equal(symbiont, (await pipe.NextEvent<ObjectDeletedEvent>()).ObjectUid);
                    Assert.Equal(host, (await pipe.NextEvent<ObjectDeletedEvent>()).ObjectUid);
                    Assert.Equal(RealHat, Assert.Single((await pipe.NextEvent<CosmeticInventoryAddedEvent>()).AddedIds));
                    await pipe.NextEvent<InventoryWeightEvent>();
                    Assert.Equal(MimicryResult.Success, (await pipe.NextEvent<MimicryResponse>()).Result);
                    Assert.True(CosmeticCollection.Has(Account, RealHat));
                    Assert.Null(Equipment.ByUid(pipe.Session, mimic.Uid));
                    Assert.Null(Equipment.ByUid(pipe.Session, hat.Uid));

                    // Now it is worn, in the hat's slot.
                    await pipe.DispatchAsync(wear, entry, -42);
                    await pipe.NextEvent<OutfitLookUpdatedEvent>();
                    Assert.Equal(new OutfitEquipObjectBestSlotResponse(true, ObjectSlot.Hat),
                        await pipe.NextResponse<OutfitEquipObjectBestSlotResponse>(-42));

                    // And it stays in the collection: taking it out is not heard.
                    await pipe.DispatchAsync(new CosmeticInventoryPopObjectsRequest([RealHat]), entry);
                    Assert.True(CosmeticCollection.Has(Account, RealHat));
                    await pipe.Quiet();
                }
            }
            finally
            {
                CosmeticCollection.Take(Account, RealHat);
                DatabaseManager.DeleteCharacter(me, Account);
            }
        }

        [Fact]
        public void A_hidden_empty_slot_is_kept_until_it_is_shown_again()
        {
            Wardrobe.Initialize();
            const long character = 8_900_100_075;
            Wardrobe.SetHidden(character, Cosmetics.SlotShield, true);
            Assert.Contains(Wardrobe.AppearanceOf(character), w => w.Slot == Cosmetics.SlotShield && w.Gid == 0 && w.Hidden);

            Wardrobe.SetHidden(character, Cosmetics.SlotShield, false);
            Assert.DoesNotContain(Wardrobe.AppearanceOf(character), w => w.Slot == Cosmetics.SlotShield);
        }
    }
}
