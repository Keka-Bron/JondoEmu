using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Scaraleaf Dungeon (45, Dofus pour les noobs «Donjon des Scarafeuilles»): the Second Room is
    /// crossed, not fought. Its hole drops to the Basement, whose ladder climbs back, and its door leads on
    /// to the Third Room. Its group stood on the hole: clicking it dropped the player into the Basement,
    /// listed last, and winning there led out of the dungeon.
    /// </summary>
    [Collection("MapManager")]
    public sealed class ScaraleafDungeonTests
    {
        private const int Id = 45;
        private const long First = 94110720, Second = 94111744, Basement = 94111746, Third = 94112768, Boss = 94115840;
        private const int SecondRoomDoor = 472868, BasementLadder = 472837, Hole = 384;

        private static DungeonManager.Dungeon Load()
        {
            if (MapManager.GetMapInfo(First) == null) MapManager.Initialize();
            TeleportManager.Initialize();
            DungeonManager.Initialize();
            MobSpawnManager.EnsureMonsterData();
            // The rooms take their monsters from the zones' lists, which only the seeding reads.
            if (MobSpawnManager.RecomposeDungeonRoom(First) == null) MobSpawnManager.InitializeAndSpawnAll();
            return DungeonManager.Get(Id)!;
        }

        [Fact]
        public void The_second_room_and_the_basement_are_walked_through_without_a_fight()
        {
            var scaras = Load();
            Assert.True(scaras.Authored);
            Assert.Equal(First, scaras.FirstRoom);
            Assert.Equal(Boss, scaras.LastRoom);
            Assert.Equal(Second, DungeonManager.NextRoom(scaras, First));
            Assert.Contains(Second, scaras.EmptyRooms);
            Assert.Contains(Basement, scaras.EmptyRooms);
            Assert.Null(MobSpawnManager.RecomposeDungeonRoom(Second));
            Assert.Null(MobSpawnManager.RecomposeDungeonRoom(Basement));
            Assert.DoesNotContain(Third, scaras.EmptyRooms);
            var fought = new[] { First, Third, 94113792L, 94114816L, Boss };
            Assert.Equal(fought, scaras.Rooms.Where(r => !scaras.EmptyRooms.Contains(r)));
            Assert.All(fought, room => Assert.NotNull(MobSpawnManager.RecomposeDungeonRoom(room)));
        }

        [Fact]
        public void The_second_room_door_leads_on_and_the_basement_ladder_climbs_back()
        {
            Load();
            Assert.True(TeleportManager.TryGet(Second, SecondRoomDoor, out var door));
            Assert.Equal(Third, door.DestinationMapId);
            Assert.True(TeleportManager.TryGet(Basement, BasementLadder, out var ladder));
            Assert.Equal(Second, ladder.DestinationMapId);
            // One of each, also where the catalogue made from a newer client brings the same two.
            Assert.Single(TeleportManager.On(Second));
            Assert.Single(TeleportManager.On(Basement));
            Assert.True(TeleportManager.TryGetCellTrigger(Second, Hole, out var hole));
            Assert.Equal(Basement, hole.DestinationMapId);
            Assert.NotEqual(Hole, ladder.DestinationCellId);
            Assert.True(MapManager.IsCellWalkable(Second, ladder.DestinationCellId));
            Assert.True(MapManager.IsCellWalkable(Third, door.DestinationCellId));
        }

        /// <summary>The room's holes lie between where a win leaves one and the door on: in the middle of the map one
        /// stood beside the door (issue 557). The Royal Tofu House's third room is its twin.</summary>
        [Theory]
        [InlineData(First, Second, Basement, 267, 417)]
        [InlineData(96338950L, 96206854L, 96207876L, 241, 472)]
        public void A_win_leaves_one_across_the_floor_from_the_door_with_the_holes_between(long before, long room, long below, int door, int landing)
        {
            Load();
            Assert.Equal((room, landing), Jondo.Unity.Server.Handlers.DungeonHandler.AfterAWinIn(-1, before));
            int Away(int cell) => Jondo.Unity.World.Maps.MapGeometry.Distance(cell, door);
            var holes = Enumerable.Range(0, 560).Where(c => TeleportManager.TryGetCellTrigger(room, c, out var hole) && hole.DestinationMapId == below).ToList();
            Assert.NotEmpty(holes);
            Assert.True(MapManager.IsCellWalkable(room, landing));
            Assert.All(holes, hole => Assert.InRange(Away(hole), 1, Away(landing) - 1));
            // And one can get across without falling.
            var seen = new System.Collections.Generic.HashSet<int> { landing };
            var open = new System.Collections.Generic.Queue<int>(seen);
            while (open.Count > 0)
                foreach (int next in Jondo.Unity.World.Maps.MapGeometry.GetNeighbors(open.Dequeue()))
                    if (MapManager.IsCellWalkable(room, next) && !holes.Contains(next) && seen.Add(next)) open.Enqueue(next);
            Assert.Contains(seen, cell => Away(cell) == 1);
        }

        /// <summary>The whole grate of the Bworks' pit drops one, not the one cell of it the world graph names.</summary>
        [Fact]
        public void The_grate_of_the_bworks_pit_drops_whoever_stops_on_it()
        {
            Load();
            var grate = Enumerable.Range(0, 560).Where(c => TeleportManager.TryGetCellTrigger(104599041, c, out var way) && way.DestinationMapId == 104599043).ToList();
            Assert.Equal(26, grate.Count);
            Assert.Contains(372, grate);
            Assert.DoesNotContain(312, grate);   // where the ladder and a win in the third room leave one
        }
    }
}
