using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    [Collection("MapManager")]
    public class DestroyItemTests
    {
        /// <summary>
        /// Part of a stack destroyed: the client is told the stack's new total (ivj). An iua would be
        /// added to the stack it shows, ten destroyed down to seven showing seventeen.
        /// </summary>
        [Fact]
        public async Task Part_of_a_stack_tells_the_new_total_and_the_rest_tells_it_is_gone()
        {
            const int character = 990000016, uid = 990000017;
            await using var pipe = await ClientPipe.OpenAsync(990000015, character, 1);
            using (SessionContext.Push(pipe.Session))
            {
                Assert.True(DatabaseManager.InsertCharacterItem(uid, character, 999999, 10, Equipment.Bag, null));
                try
                {
                    Equipment.Add(pipe.Session, uid, 999999, 10, Equipment.Bag, null);

                    await DestroyItemHandler.DestroyAsync(pipe.Session, new(new(uid, 3)));
                    Assert.Equal(new ObjectUidWithQuantity(uid, 7), (await pipe.NextEvent<ObjectQuantityEvent>()).Object);
                    await pipe.NextEvent<InventoryWeightEvent>();
                    Assert.Equal(7, Equipment.ByUid(pipe.Session, uid)?.Quantity ?? 0);

                    await DestroyItemHandler.DestroyAsync(pipe.Session, new(new(uid, 7)));
                    Assert.Equal(uid, (await pipe.NextEvent<ObjectDeletedEvent>()).ObjectUid);
                    await pipe.NextEvent<InventoryWeightEvent>();
                    Assert.Null(Equipment.ByUid(pipe.Session, uid));
                    Assert.DoesNotContain(DatabaseManager.LoadInventory(character), i => i.Uid == uid);
                }
                finally { DatabaseManager.DestroyCharacterItem(character, uid, 0); }
            }
        }
    }
}
