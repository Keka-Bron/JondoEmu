using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// Something given twice, the way a quest's reply hands out one larva at a time: the second
    /// joined no stack and the bag showed six rows of one larva each.
    /// </summary>
    [Collection("forgemagic")]
    public class GrantOntoAStackTests
    {
        private const int Larva = 15128;
        private const long Character = 8_940_100_021, Account = 8_940_000_021;

        [Fact]
        public async Task The_second_one_joins_the_first()
        {
            RecyclingTests.ClearBag(Character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, 191105026, "Larva");
                var other = GameSession.SinSocket();
                using (SessionContext.Push(other))
                {
                    Equipment.LoadFrom(pipe.Session);
                    var first = await Equipment.GrantAsync(pipe.Session, Larva, 1);
                    if (first == null) return;   // no item data
                    Assert.Equal(Op.Iua, (await pipe.NextAny()).Opcode);

                    var second = await Equipment.GrantAsync(pipe.Session, Larva, 1);

                    // The same item, told to the client as its new count: an iua would be added on
                    // top of the stack the client already shows.
                    Assert.Equal(first.Uid, second!.Uid);
                    Assert.Equal(Op.Ivj, (await pipe.NextAny()).Opcode);
                    Assert.Equal(2, Equipment.HowMany(pipe.Session, Larva));
                    Assert.Equal(1, RowsOf(Larva));
                    Assert.Equal(2, pipe.Session.State.GetInventoryItem(first.Uid)!.Quantity);
                    Assert.Contains(Larva, pipe.Session.State.ItemsArrived.Keys);

                    Assert.True(await Equipment.TakeAsync(pipe.Session, Larva, 1));
                    // Its new count, for the same reason, and the weight the client redraws its bag on.
                    Assert.Equal(Op.Ivj, (await pipe.NextAny()).Opcode);
                    Assert.Equal(Op.Iun, (await pipe.NextAny()).Opcode);
                    Assert.Equal(1, Equipment.HowMany(pipe.Session, Larva));
                    Assert.True(await Equipment.TakeAsync(pipe.Session, Larva, 1));
                    Assert.Equal(Op.Ium, (await pipe.NextAny()).Opcode);
                    Assert.Equal(Op.Iun, (await pipe.NextAny()).Opcode);
                    Assert.Empty(Equipment.All(pipe.Session));
                    Assert.Equal(0, RowsOf(Larva));
                    Assert.Empty(Equipment.All(other));
                    Assert.Empty(other.State.GetInventoryCopy());
                    Assert.Empty(other.State.ItemsArrived);
                    Assert.Same(other, SessionContext.Actual);
                }
            }
            finally
            {
                RecyclingTests.ClearBag(Character);
            }
        }

        private static long RowsOf(int gid)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId = $c AND Gid = $g;";
            command.Parameters.AddWithValue("$c", Character);
            command.Parameters.AddWithValue("$g", gid);
            return (long)command.ExecuteScalar()!;
        }
    }
}
