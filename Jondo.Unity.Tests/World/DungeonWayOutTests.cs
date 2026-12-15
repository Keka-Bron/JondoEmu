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
    /// <summary>
    /// The rooms some dungeons leave their winners in have a way out the player can take: the NPC's
    /// reply, the map panel where the client offers it, or a door to walk through.
    /// </summary>
    [Collection("MapManager")]
    public sealed class DungeonWayOutTests
    {
        private static void Load(long map)
        {
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            DungeonManager.Initialize();
        }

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
            Load(room);
            bool Leaves(long map) => DungeonExitRooms.At(map)?.Replies.Count > 0
                                     || DungeonExitRooms.DoorsOf(map).Length > 0
                                     || DungeonManager.OfRoom(map) != null;   // the client's list: the map panel

            bool written = NpcDialogues.For(DungeonExitRooms.At(room)!.Npc, room)?.Lines
                               .Any(line => line.Choices.Any(choice => choice.TeleportsTo != 0)) == true;
            Interactives.Initialize();
            TeleportManager.Initialize();
            bool through = TeleportManager.On(room).Any(route => Leaves(route.DestinationMapId) ||
                DungeonManager.OfRoom(route.DestinationMapId) == null && MapManager.GetMapInfo(route.DestinationMapId)?.Outdoor == true);

            Assert.True(Leaves(room) || written || through, $"nobody can leave {room}");
        }

        [Theory]
        [InlineData(102761987, 365, 44)]
        [InlineData(89393154, 291, 51)]
        [InlineData(87297539, 552, 21)]
        [InlineData(98568705, 240, 9009)]
        public async Task Walking_through_the_door_of_the_room_leaves_the_dungeon(long room, int cell, int dungeon)
        {
            Load(room);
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
