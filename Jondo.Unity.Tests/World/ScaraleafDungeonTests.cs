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
    }
}
