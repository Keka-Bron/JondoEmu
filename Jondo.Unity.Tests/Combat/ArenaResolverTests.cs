using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Which arena a map fights on: what is written in arenas.json first (a capture, a place, a
    /// twin), then a subarea's pool, then the subarea's own boards -- without the boards a place
    /// keeps for itself --, then the borrowed ones.
    /// </summary>
    /// <remarks>
    /// In the MapManager collection because the resolver reads MapManager's tables and the
    /// authored file is static. The worlds are made up: ids from 900,000,000 up never meet a real map.
    /// </remarks>
    [Collection("MapManager")]
    public class ArenaResolverTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(),
                                                     "jondo-resolver-" + Guid.NewGuid().ToString("N") + ".json");
        private readonly List<long> _seeded = new();

        public ArenaResolverTests()
        {
            MeasuredArenas.FileOverride = _path;
            Write("{ \"arenas\": [] }");
        }

        public void Dispose()
        {
            MeasuredArenas.FileOverride = null;
            MeasuredArenas.Forget();
            foreach (long id in _seeded) MapManager.WalkableCells.Remove(id);
            try { File.Delete(_path); } catch (IOException) { }
        }

        // ─── Building a world ────────────────────────────────────────────────────

        private void Write(string json)
        {
            File.WriteAllText(_path, json);
            MeasuredArenas.Forget();
        }

        private static string Ids(params long[] ids) => "[" + string.Join(", ", ids) + "]";

        private static string Entry(string name, long[] maps, params long[] boards)
            => $"{{ \"name\": \"{name}\", \"maps\": {Ids(maps)}, \"arenas\": {Ids(boards)}, \"why\": \"test\" }}";

        private static string Pool(int subArea, params long[] boards)
            => $"{{ \"subArea\": {subArea}, \"arenas\": {Ids(boards)}, \"why\": \"test\" }}";

        private static string Document(string arenas = "", string seen = "", string twins = "", string pools = "")
            => $"{{ \"arenas\": [{arenas}], \"seen\": [{seen}], \"twins\": [{twins}], \"pools\": [{pools}] }}";

        /// <summary>A roleplay map: a position, no arena flags.</summary>
        private static MapInfo Room(long id, int subArea, string name = "")
            => new MapInfo { MapId = id, PosX = 3, PosY = 3, SubAreaId = subArea, Outdoor = true, Name = name, Flags = 0 };

        /// <summary>An arena the general rule can pick: (0,0), the arena flags, forty cells to stand on.</summary>
        private MapInfo Board(long id, int subArea, string name = "")
        {
            MapManager.WalkableCells[id] = Enumerable.Range(0, 50).ToHashSet();
            _seeded.Add(id);
            return new MapInfo { MapId = id, SubAreaId = subArea, Outdoor = true, Name = name, Flags = MapManager.ArenaFlags };
        }

        private static Dictionary<long, MapInfo> World(params MapInfo[] maps) => maps.ToDictionary(m => m.MapId);

        private static long Resolve(long map, Dictionary<long, MapInfo> world)
            => MapManager.ResolveArenaMapId(map, world);

        // ─── What is written wins ────────────────────────────────────────────────

        [Fact]
        public void A_single_board_entry_rules_over_the_pool_and_the_subareas_own_boards()
        {
            var room = Room(900_100_010, 7001);
            var own = Board(900_100_001, 7001);
            var written = Board(900_100_002, 7001);
            var pooled = Board(900_100_003, 7001);
            Write(Document(arenas: Entry("Capture", new[] { room.MapId }, written.MapId),
                           pools: Pool(7001, pooled.MapId)));
            var world = World(room, own, written, pooled);

            Assert.Equal(written.MapId, Resolve(room.MapId, world));

            // And a map nobody wrote down goes to the pool, not to the subarea's own boards.
            var other = Room(900_100_011, 7001);
            world[other.MapId] = other;
            Assert.Equal(pooled.MapId, Resolve(other.MapId, world));
        }

        [Fact]
        public void A_written_board_the_world_does_not_have_is_not_returned()
        {
            var room = Room(900_110_010, 7002);
            var own = Board(900_110_001, 7002);
            const long ghost = 900_110_099;
            Write(Document(arenas: Entry("Ghost", new[] { room.MapId }, ghost)));

            Assert.Equal(own.MapId, Resolve(room.MapId, World(room, own)));
        }

        /// <summary>
        /// «Amakna Village underground maps»: one room, five boards. It fell back to the delta rule
        /// while the resolver only asked for a single board.
        /// </summary>
        [Fact]
        public void A_place_with_several_boards_fights_on_one_of_them_and_the_same_one_each_time()
        {
            long[] boards = { 900_120_001, 900_120_002, 900_120_003, 900_120_004, 900_120_005 };
            var world = new Dictionary<long, MapInfo>();
            foreach (long b in boards) world[b] = Board(b, MapManager.FightMapsSubArea);

            // Five consecutive ids: the hash goes through all five.
            long[] rooms = Enumerable.Range(0, 5).Select(i => 900_120_100L + i).ToArray();
            foreach (long r in rooms) world[r] = Room(r, 7003);
            Write(Document(arenas: Entry("Underground", rooms, boards)));

            var picked = rooms.Select(r => Resolve(r, world)).ToList();
            Assert.All(picked, p => Assert.Contains(p, boards));
            Assert.Equal(5, picked.Distinct().Count());
            Assert.Equal(picked, rooms.Select(r => Resolve(r, world)).ToList());
        }

        [Fact]
        public void A_seen_fight_and_a_twin_get_their_board_and_an_entry_goes_before_a_twin()
        {
            var seenRoom = Room(900_130_001, 7004);
            var twinRoom = Room(900_130_002, 7004);
            var both = Room(900_130_003, 7004);
            var own = Board(900_130_101, 7004);
            var seenBoard = Board(900_130_102, MapManager.FightMapsSubArea);
            var twinBoard = Board(900_130_103, MapManager.FightMapsSubArea);
            var entryBoard = Board(900_130_104, MapManager.FightMapsSubArea);
            Write(Document(
                arenas: Entry("Entry", new[] { both.MapId }, entryBoard.MapId),
                seen: $"{{ \"map\": {seenRoom.MapId}, \"arena\": {seenBoard.MapId}, \"seen\": \"t\" }}",
                twins: $"{{ \"map\": {twinRoom.MapId}, \"arena\": {twinBoard.MapId}, \"why\": \"t\" }}, " +
                       $"{{ \"map\": {both.MapId}, \"arena\": {twinBoard.MapId}, \"why\": \"t\" }}"));
            var world = World(seenRoom, twinRoom, both, own, seenBoard, twinBoard, entryBoard);

            Assert.Equal(seenBoard.MapId, Resolve(seenRoom.MapId, world));
            Assert.Equal(twinBoard.MapId, Resolve(twinRoom.MapId, world));
            Assert.Equal(entryBoard.MapId, Resolve(both.MapId, world));
        }

        // ─── Pools ───────────────────────────────────────────────────────────────

        [Fact]
        public void A_subareas_pool_rules_over_its_own_boards_and_leaves_out_boards_the_world_lacks()
        {
            var own = Board(900_200_001, 7006);
            var pooled = Board(900_200_002, MapManager.FightMapsSubArea);
            const long ghost = 900_200_099;
            Write(Document(pools: Pool(7006, pooled.MapId, ghost)));

            var world = World(own, pooled);
            for (int i = 0; i < 10; i++)
            {
                var room = Room(900_200_010 + i, 7006);
                world[room.MapId] = room;
                Assert.Equal(pooled.MapId, Resolve(room.MapId, world));
            }
        }

        // ─── Places keep their boards ────────────────────────────────────────────

        /// <summary>
        /// The Crackler Mountain case: the boards of a temple are the temple's, so another map of
        /// the subarea never fights on them.
        /// </summary>
        [Fact]
        public void The_boards_of_a_place_leave_the_general_pool_of_the_subarea()
        {
            const int sub = 7007;
            var temple = Room(900_300_001, sub);
            var templeBoard = Board(900_300_101, sub);
            var general = Board(900_300_102, sub);
            Write(Document(arenas: Entry("Temple", new[] { temple.MapId }, templeBoard.MapId)));
            var world = World(temple, templeBoard, general);

            Assert.Equal(templeBoard.MapId, Resolve(temple.MapId, world));
            for (int i = 0; i < 10; i++)
            {
                var room = Room(900_300_010 + i, sub);
                world[room.MapId] = room;
                Assert.Equal(general.MapId, Resolve(room.MapId, world));
            }
        }

        [Fact]
        public void A_subarea_whose_boards_are_all_a_places_borrows_the_fight_maps()
        {
            const int sub = 7008;
            var temple = Room(900_310_001, sub);
            var templeBoard = Board(900_310_101, sub);
            var fightMap = Board(900_310_201, MapManager.FightMapsSubArea);
            var street = Room(900_310_002, sub);
            Write(Document(arenas: Entry("Temple", new[] { temple.MapId }, templeBoard.MapId)));

            Assert.Equal(fightMap.MapId, Resolve(street.MapId, World(temple, templeBoard, fightMap, street)));
        }

        /// <summary>
        /// A reserved board is only kept from the general pool: a place's own entry and a named
        /// room's same-name board are settled before it.
        /// </summary>
        [Fact]
        public void A_named_room_fights_on_the_board_of_its_name_and_the_named_board_is_nobody_elses()
        {
            const int sub = 7009;
            var cave = Room(900_320_001, sub, name: "Cave");
            var namedBoard = Board(900_320_101, sub, name: "Cave");
            var plainBoard = Board(900_320_102, sub);
            var street = Room(900_320_002, sub);
            var world = World(cave, namedBoard, plainBoard, street);

            Assert.Equal(namedBoard.MapId, Resolve(cave.MapId, world));
            Assert.Equal(plainBoard.MapId, Resolve(street.MapId, world));
        }

        // ─── What was there before ───────────────────────────────────────────────

        [Fact]
        public void With_nothing_written_the_delta_rule_still_pairs_a_map_with_its_board()
        {
            const long x = 900_601_000;
            var room = Room(x, 7010);
            var near = Board(x + 6, 7010);
            var far = Board(x + 50, 7010);

            Assert.Equal(near.MapId, Resolve(x, World(room, near, far)));
        }

        [Fact]
        public void A_broken_file_leaves_the_general_rules_alone()
        {
            const long x = 900_602_000;
            var room = Room(x, 7011);
            var near = Board(x + 6, 7011);
            Write("{ not json");

            Assert.Equal(near.MapId, Resolve(x, World(room, near)));
        }

        [Fact]
        public void Separator_rows_in_the_file_do_not_stop_the_entries_after_them()
        {
            var room = Room(900_603_001, 7012);
            var own = Board(900_603_101, 7012);
            var written = Board(900_603_102, 7012);
            Write("{ \"arenas\": [ {\"_\": \"group\"}, {}, " +
                  Entry("After the separators", new[] { room.MapId }, written.MapId) + " ] }");

            Assert.Equal(written.MapId, Resolve(room.MapId, World(room, own, written)));
        }
    }
}
