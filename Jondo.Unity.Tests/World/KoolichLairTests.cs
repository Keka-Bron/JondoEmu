using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Koolich's Lair, six rooms of dungeon 30 in a subarea of their own (808) that lists an archmonster and has no
    /// fight board: the archmonster was in all six at once, and half of them were fought on a board of the open
    /// world (issue 557).
    /// </summary>
    [Collection("WrittenGroupsReload")]
    public sealed class KoolichLairTests
    {
        private static readonly long[] Lair = [107218944, 107219968, 107220992, 107222016, 107223040, 107224064];
        private const int Archmonster = 2442, Ordinary = 747;

        [Fact]
        public void An_archmonster_stands_in_one_room_of_a_dungeon_at_most()
        {
            MobSpawnManager.InitializeAndSpawnAll();
            Assert.True(Archimonsters.Is(Archmonster));
            var rooms = DungeonManager.All.Values.SelectMany(d => d.Rooms).Distinct()
                .SelectMany(room => MobSpawnManager.GetMobsForMap(room).SelectMany(g => g.Members).Select(m => m.Monster?.Id ?? 0)
                                                  .Where(Archimonsters.Is).Select(monster => (room, monster))).ToList();
            Assert.All(rooms.GroupBy(r => r.monster), found => Assert.Single(found));
            Assert.All(Lair, room => Assert.Contains(MobSpawnManager.GetMobsForMap(room).SelectMany(g => g.Members),
                                                     m => m.Monster?.Id is Ordinary or Archmonster));
        }

        [Fact]
        public void The_zone_s_archmonster_may_come_into_one_room_while_it_stands_nowhere_else()
        {
            try
            {
                MobSpawnManager.InitializeAndSpawnAll();
                bool Comes(long room) => MobSpawnManager.RecomposeDungeonRoom(room)!.Members.Any(m => m.Monster?.Id == Archmonster);
                // It stands out in the koalaks' mountains most of the time, and then in no room.
                Archimonsters.Thin(Lair[1], 1, [Archmonster], draw: false);
                Assert.False(Archimonsters.IsUp(Archmonster));
                Assert.DoesNotContain(Enumerable.Range(0, 100), _ => Comes(Lair[0]));

                foreach (long map in MapManager.Maps.Keys) Archimonsters.Release(map, [Archmonster], beaten: false);
                Assert.True(Archimonsters.IsUp(Archmonster));
                Assert.Contains(Enumerable.Range(0, 300), _ => Comes(Lair[0]));       // one group in ten
                Assert.DoesNotContain(Enumerable.Range(0, 100), _ => Comes(Lair[2]));
            }
            finally { MobSpawnManager.InitializeAndSpawnAll(); }
        }

        [Fact]
        public void The_lair_is_fought_on_the_boards_of_its_cave()
        {
            MapManager.Initialize();
            Assert.All(Lair, room => Assert.Equal(223, MapManager.GetMapInfo(MapManager.ResolveArenaMapId(room))!.SubAreaId));
        }
    }
}
