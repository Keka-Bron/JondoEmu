#if !JONDO_MODERN_PROTOCOL
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Items dropped on the ground: the stack loses them, everybody on the map sees them lie on a cell,
    /// and whoever stops there has them.
    /// </summary>
    [Collection("MapManager")]
    public class GroundItemTests
    {
        private const long Map = 191105028, Me = 8_998_201, Other = 8_998_202;
        private const int Resource = 13729;

        [Fact]
        public async Task A_dropped_item_lies_on_the_map_until_somebody_stops_on_it()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            Jondo.Unity.Server.MapManager.Initialize();
            var (me, mine) = Player(Me);
            var (other, theirs) = Player(Other);
            try
            {
                using (SessionContext.Push(me)) Assert.True(await Equipment.GiveAsync(me, Resource, 5));
                mine.Clear();
                int uid = (int)Equipment.All(me).Single().Uid;

                await GroundItemHandler.DropAsync(me, new ObjectDropRequest(new(uid, 3)));
                Assert.Equal(2, Equipment.HowMany(me, Resource));
                Assert.Contains(mine, m => m is ObjectQuantityEvent { Object: { Quantity: 2 } });
                Assert.True(me.OwesWeight);
                var seen = Assert.Single(theirs.OfType<ObjectGroundAddedEvent>());
                Assert.Equal(Resource, seen.Object.Gid);

                // Who comes in later is told what lies there.
                await GroundItemHandler.ShowAsync(other);
                Assert.Equal(seen.Object, Assert.Single(Assert.Single(theirs.OfType<ObjectsGroundListEvent>()).Objects));

                await GroundItemHandler.PickUpAsync(other, seen.Object.CellId);
                Assert.Equal(3, Equipment.HowMany(other, Resource));
                Assert.Equal(seen.Object.CellId, Assert.Single(mine.OfType<ObjectGroundRemovedEvent>()).CellId);
                await GroundItemHandler.PickUpAsync(me, seen.Object.CellId);
                Assert.Equal(2, Equipment.HowMany(me, Resource));
            }
            finally { Clean(me, other); }
        }

        /// <summary>More than the stack holds, or an item that is not there: nothing leaves the bag.</summary>
        [Fact]
        public async Task What_cannot_be_dropped_stays_in_the_bag()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            var (me, mine) = Player(Me);
            try
            {
                using (SessionContext.Push(me)) Assert.True(await Equipment.GiveAsync(me, Resource, 1));
                var item = Equipment.All(me).Single();
                await GroundItemHandler.DropAsync(me, new ObjectDropRequest(new((int)item.Uid, 2)));
                Assert.Equal(1, Equipment.HowMany(me, Resource));
                Assert.Equal(ObjectError.CannotDrop, Assert.Single(mine.OfType<ObjectErrorEvent>()).Reason);
                Assert.True(GroundItems.MayDrop(item));

                item.Effects.Add(new Equipment.ItemEffect(ItemBinding.Character, 0, 0, 0));
                Assert.False(GroundItems.MayDrop(item));
            }
            finally { Clean(me); }
        }

        /// <summary>In a haven bag the ground is the account's, and nobody else's.</summary>
        [Fact]
        public void The_ground_of_a_haven_bag_is_shared_by_the_account_on_its_server()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            const long account = 8_998_210;
            Merkasako.Initialize();
            long bag = Merkasako.MapOfTheme(1);
            Assert.True(Merkasako.IsHavenBag(bag));
            long first = Create(account), second = Create(account), stranger = Create(account + 1), elsewhere = Create(account, 2);
            try
            {
                Assert.Equal(Under(first, bag), Under(second, bag));
                Assert.NotEqual(Under(first, bag), Under(stranger, bag));
                Assert.NotEqual(Under(first, bag), Under(elsewhere, bag));
                Assert.Equal(Under(first, Map), Under(stranger, Map));
            }
            finally
            {
                DatabaseManager.DeleteCharacter(first, account);
                DatabaseManager.DeleteCharacter(second, account);
                DatabaseManager.DeleteCharacter(stranger, account + 1);
                DatabaseManager.DeleteCharacter(elsewhere, account);
            }

            static GroundItems.Ground Under(long id, long map) => GroundItems.Under(new SessionState { CharacterId = id, MapId = map });
            static long Create(long account, int server = 1) => DatabaseManager.CreateCharacter(account, server, "Suelo-" + Guid.NewGuid().ToString("N")[..8],
                8, 0, 1, new long[] { -1, -1, -1, -1, -1 }, Map, 282, 0, 0, Array.Empty<(int, int)>());
        }

        private static (GameSession, List<GamePayload>) Player(long id)
        {
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            var tap = new List<GamePayload>();
            var session = new GameSession(codec, packet => { tap.Add(codec.Decode(packet).Content); return Task.CompletedTask; });
            session.BindAccount(id, 1);
            session.State.CharacterId = id;
            session.State.MapId = Map;
            session.State.CellId = 282;
            session.EnterWorld();
            Assert.True(SessionRegistry.Register(session));
            return (session, tap);
        }

        private static void Clean(params GameSession[] sessions)
        {
            foreach (var session in sessions)
            {
                SessionRegistry.Unregister(session);
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var clean = connection.CreateCommand();
                clean.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $me;";
                clean.Parameters.AddWithValue("$me", session.CharacterId);
                clean.ExecuteNonQuery();
            }
        }
    }
}
#endif
