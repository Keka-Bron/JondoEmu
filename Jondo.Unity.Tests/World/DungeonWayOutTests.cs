using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    // The room theories read the same catalogues. Keep the load scoped to this class,
    // not the whole MapManager collection, whose other tests replace server tables.
    public sealed class DungeonWayOutFixture
    {
        private bool _dungeonsLoaded;
        private bool _routesLoaded;

        internal void Load(long map)
        {
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            if (_dungeonsLoaded) return;
            DungeonManager.Initialize();
            _dungeonsLoaded = true;
        }

        // Door and boss-room checks can run on their own without importing teleports.
        internal void LoadRoutes()
        {
            if (_routesLoaded) return;
            Interactives.Initialize();
            TeleportManager.Initialize();
            _routesLoaded = true;
        }
    }

    /// <summary>
    /// The rooms some dungeons leave their winners in have a way out the player can take: the NPC's
    /// reply, the map panel where the client offers it, or a door to walk through.
    /// </summary>
    [Collection("MapManager")]
    public sealed class DungeonWayOutTests(DungeonWayOutFixture world) : IClassFixture<DungeonWayOutFixture>
    {
        public static IEnumerable<object[]> Rooms()
        {
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Paths.ContentFile(DungeonExitRooms.File)));
            return doc.RootElement.GetProperty("exits").EnumerateArray()
                      .Select(row => row.GetProperty("room").GetInt64()).Distinct()
                      .Select(room => new object[] { room }).ToList();
        }

        [Theory]
        [MemberData(nameof(Rooms))]
        public void A_room_after_a_boss_has_a_way_out(long room)
        {
            world.Load(room);
            bool Leaves(long map) => DungeonExitRooms.At(map)?.Replies.Count > 0
                                     || DungeonExitRooms.DoorsOf(map).Length > 0
                                     || DungeonManager.OfRoom(map) != null;   // the client's list: the map panel

            bool written = NpcDialogues.For(DungeonExitRooms.At(room)!.Npc, room)?.Lines
                               .Any(line => line.Choices.Any(choice => choice.TeleportsTo != 0)) == true;
            world.LoadRoutes();
            // Some verified exits take two holes rather than one: Tengu alone lands on the
            // forest path, then the exit chamber, then outdoors. Follow actual catalogue
            // routes, with a visited set so a loop can never pass the test.
            var seen = new HashSet<long> { room };
            bool Through(long map)
            {
                foreach (var route in TeleportManager.On(map))
                {
                    long next = route.DestinationMapId;
                    if (!seen.Add(next)) continue;
                    if (Leaves(next) || (DungeonManager.OfRoom(next) == null &&
                        MapManager.GetMapInfo(next)?.Outdoor == true) || Through(next)) return true;
                }
                return false;
            }
            bool through = Through(room);

            Assert.True(Leaves(room) || written || through, $"nobody can leave {room}");
        }

        /// <summary>The room whose win leads there is where the dungeon's boss stands: one before it
        /// would show the winners out without having met him.</summary>
        [Fact]
        public void The_rooms_come_after_the_boss_and_not_before()
        {
            world.Load(121373185);
            var early = new List<string>();
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Paths.ContentFile(DungeonExitRooms.File)));
            foreach (var row in doc.RootElement.GetProperty("exits").EnumerateArray())
            {
                long room = row.GetProperty("bossRoom").GetInt64();
                var dungeon = DungeonManager.Get(row.GetProperty("dungeon").GetInt32());
                if (dungeon != null && dungeon.Bosses.Count > 0 && dungeon.LastRoom != room)
                    early.Add($"{dungeon.Id}: {room}, the boss is in {dungeon.LastRoom}");
            }
            Assert.True(early.Count == 0, string.Join("\n", early));
        }

        [Theory]
        [InlineData("right", 235, 249)]
        [InlineData("top", 6, 20)]
        [InlineData("bottom", 537, 552)]
        [InlineData("left", 280, 294)]
        public void The_notice_names_the_side_the_door_is_on(string side, params int[] cells)
        {
            Assert.Equal(side, DungeonHandler.SideOf(cells));
            foreach (string language in new[] { "es", "en", "fr" })
                Assert.NotEqual("dungeon.door." + side, CommandTexts.Get(language, "dungeon.door." + side));
        }

        [Theory]
        [InlineData(102761987, 365, 44)]
        [InlineData(89393154, 291, 51)]
        [InlineData(87297539, 483, 21)]
        [InlineData(87297539, 552, 21)]
        [InlineData(98568705, 240, 9009)]
        public async Task Walking_through_the_door_of_the_room_leaves_the_dungeon(long room, int cell, int dungeon)
        {
            world.Load(room);
            long outside = DungeonManager.WayOut(DungeonManager.Get(dungeon)!);
            Assert.NotEqual(0, outside);

            await using var pipe = await ClientPipe.OpenAsync(8_920_000_031, 8_920_100_031, room, "Sale-Andando");
            using (SessionContext.Push(pipe.Session))
            {
                Assert.False(await DungeonHandler.WalkedOutAsync(pipe.Session, room, 300));
                Assert.Equal(room, pipe.Session.State.MapId);
                Assert.True(await DungeonHandler.WalkedOutAsync(pipe.Session, room, cell));
                Assert.Equal(outside, pipe.Session.State.MapId);
            }
        }
    }
}
