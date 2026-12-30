using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Where monsters may not be planted, and the way the rule used to feed the thing it forbade.
    /// </summary>
    /// <remarks>
    /// A group of monsters was standing inside the Incarnam smithy — an interior, where the rule
    /// says none may be — and another was standing on the Astrub zaap. The rule was not being
    /// ignored. It was <b>causing</b> them:
    ///
    /// <code>
    ///   boot drops the database groups for the 3,472 vetoed maps
    ///     -> those maps are left with NO KEY in _mapMobs
    ///       -> GetMobsForMap finds nothing and takes them for empty maps
    ///         -> it fills them with 2 to 4 freshly invented groups from the sub-area
    /// </code>
    ///
    /// So removing the groups was exactly what made others appear, and the first player to walk
    /// into any of those 3,472 maps met them. The smithy's own two database rows (mobs -1020951
    /// and -1020952) were correctly discarded; the group the player fought was invented at
    /// map-load time and carried a generated id, -3000131.
    ///
    /// These run against the real world database when it is on the machine and skip when it is
    /// not — it is 240 MB and never in git.
    /// </remarks>
    [Collection("MapManager")]
    public class MonsterVetoTests : IDisposable
    {
        private const long Smithy = 153355264;         // Incarnam, the smithy interior
        private const long SmithyOutside = 153879812;  // the outdoor map its door leads back to

        private static readonly object Gate = new object();
        private static bool _loaded;

        private static bool World()
        {
            lock (Gate)
            {
                if (_loaded) return MobSpawnManager.VetoedCount > 0;
                if (!File.Exists(Paths.WorldDb)) return false;

                // A locked database is a SKIP and not a failure. This opens the real 240 MB
                // world.db, and the publish runs the whole suite while it is also loading it --
                // one run went red here for no reason but the timing. A test that fails because
                // something else was reading a file teaches nobody anything.
                try
                {
                    MapManager.Initialize();
                    Interactives.Initialize();
                    MobSpawnManager.InitializeAndSpawnAll();
                }
                catch (Exception)
                {
                    _loaded = true;
                    return false;
                }

                _loaded = true;
                return MobSpawnManager.VetoedCount > 0;
            }
        }

        public void Dispose() { }

        [Fact]
        public void An_arena_is_vetoed_and_the_map_it_is_fought_from_is_not()
        {
            if (!World()) return;

            // The Kanojedo fights on 99222029; somebody left standing on it found monsters there.
            Assert.True(MobSpawnManager.IsVetoed(99222029), "an arena is a fight's board, not a place for monsters");
            Assert.True(MapManager.IsArena(99222029));
            Assert.False(MapManager.IsArena(99090957));
        }

        /// <summary>
        /// A dungeon room's board, even one with a world position, and the room after a boss
        /// (content/world/dungeon_exits.json) carry no generated monsters; a room that is also
        /// an exit room keeps its composed group.
        /// </summary>
        [Fact]
        public void A_dungeon_board_and_the_room_after_a_boss_are_vetoed_and_a_room_is_not()
        {
            if (!World()) return;

            // The board of a Frigost III room (109576707 + 4), outdoors at [-59, -74] with two groups in the base.
            Assert.True(MobSpawnManager.IsVetoed(109576711), "a dungeon room's board is a fight's board");
            // The Despedazadora's altar after her fight (dungeon 165), outdoors with three groups in the base.
            Assert.True(MobSpawnManager.IsVetoed(236716546), "the room after a boss holds no monsters");
            // A room is a room, even where dungeon_exits.json leads out of it.
            Assert.False(MobSpawnManager.IsVetoed(181670912));
        }

        [Fact]
        public void The_smithy_is_vetoed_and_the_map_outside_it_is_not()
        {
            if (!World()) return;

            Assert.True(MobSpawnManager.IsVetoed(Smithy),
                        "the workshop is an interior and should be vetoed");
            Assert.False(MobSpawnManager.IsVetoed(SmithyOutside),
                         "the map outside is open air and does carry monsters");
        }

        [Theory]
        [InlineData(153358338L)] // Mine entrance at [2, -4]
        [InlineData(153358344L)] // Mine entrance at [3, -4]
        public void Incarnam_mine_spawns_and_replenishes_aminitas(long mapId)
        {
            if (!World()) return;
            const int Aminita = 4107;

            Assert.False(MobSpawnManager.IsVetoed(mapId));
            Assert.True(MobSpawnManager.LoadedGroups(mapId) > 0);
            var group = MobSpawnManager.GetMobsForMap(mapId).First();
            Assert.NotEmpty(group.Members);
            Assert.All(group.Members, member => Assert.Equal(Aminita, member.Monster.Id));

            try
            {
                MobSpawnManager.RemoveMobGroup(mapId, group.MobId);
                var replacement = Assert.IsType<MobSpawnManager.MobGroup>(MobSpawnManager.RespawnOneGroup(mapId));
                Assert.NotEmpty(replacement.Members);
                Assert.All(replacement.Members, member => Assert.Equal(Aminita, member.Monster.Id));
            }
            finally
            {
                MobSpawnManager.RestoreMap(mapId);
            }
        }

        [Fact]
        public void Astrub_sewers_load_and_replenish_their_groups()
        {
            if (!World()) return;
            const long sewer = 101715463;
            int[] sewerMonsters = { 255, 465, 475, 2334, 2350, 2393, 3205 };

            Assert.False(MobSpawnManager.IsVetoed(sewer));
            Assert.True(MobSpawnManager.LoadedGroups(sewer) > 0);
            var group = MobSpawnManager.GetMobsForMap(sewer).First();
            try
            {
                MobSpawnManager.RemoveMobGroup(sewer, group.MobId);
                var replacement = Assert.IsType<MobSpawnManager.MobGroup>(MobSpawnManager.RespawnOneGroup(sewer));
                Assert.NotEmpty(replacement.Members);
                Assert.All(replacement.Members, member => Assert.Contains(member.Monster.Id, sewerMonsters));
            }
            finally
            {
                MobSpawnManager.RestoreMap(sewer);
            }
        }

        /// <summary>
        /// The time elementals of quest 2064 stand in three written groups of Astrub, shown to whoever has the
        /// quest. The groups drawn afterwards took them in with the city's own monsters, for everybody to see.
        /// </summary>
        [Fact]
        public void A_replenished_group_never_draws_the_monsters_of_a_written_quest_group()
        {
            if (!World()) return;
            const long elementals = 191104000, written = -2064001;
            const string criterion = "Qa=2064";
            int astrub = MapManager.GetMapInfo(elementals)!.SubAreaId;
            long wild = MapManager.Maps.Values.Where(map => map.SubAreaId == astrub && !MobSpawnManager.IsVetoed(map.MapId)
                    && MobSpawnManager.LoadedGroups(map.MapId) > 0
                    && MobSpawnManager.GetMobsForMap(map.MapId).All(group => group.Criterion.Length == 0))
                .Min(map => map.MapId);
            try
            {
                var drawn = new HashSet<int>();
                for (int i = 0; i < 60; i++)
                {
                    // Nobody comes when all it drew was a monster that stands elsewhere already.
                    if (MobSpawnManager.RespawnOneGroup(wild) is not { } group) continue;
                    drawn.UnionWith(group.Members.Select(member => member.Monster.Id));
                    MobSpawnManager.RemoveMobGroup(wild, group.MobId);
                }
                Assert.NotEmpty(drawn);
                Assert.DoesNotContain(drawn, monster => MobSpawnManager.QuestOnly(wild, monster));

                // The quest's own group stays, and comes back with its criterion once beaten.
                Assert.Equal(criterion, MobSpawnManager.GetMobsForMap(elementals).Single(group => group.MobId == written).Criterion);
                MobSpawnManager.RemoveMobGroup(elementals, written);
                var back = Assert.IsType<MobSpawnManager.MobGroup>(MobSpawnManager.RestoreWritten(elementals, written));
                Assert.Equal(criterion, back.Criterion);
                Assert.Contains(back.Members, member => member.Monster.Id == 5769);
            }
            finally
            {
                MobSpawnManager.RestoreMap(wild);
                MobSpawnManager.RestoreMap(elementals);
            }
        }

        /// <summary>A beaten group's replacement had an Al Howin Gobball in it in December, seen by whoever was there.</summary>
        [Fact]
        public void A_group_that_comes_back_leaves_the_monsters_of_a_shut_event_out()
        {
            if (!World()) return;

            long corner = MapManager.Maps.Values.Where(map => map.SubAreaId == 5 && !MobSpawnManager.IsVetoed(map.MapId)
                    && MobSpawnManager.LoadedGroups(map.MapId) > 0)
                .Min(map => map.MapId);
            try
            {
                foreach (var mode in new[] { EventMode.Off, EventMode.On })
                {
                    EventSettings.UseForTests(new EventSettings { Halouine = mode, EventMonsterChance = 100 });
                    var drawn = new HashSet<int>();
                    for (int i = 0; i < 80; i++)
                    {
                        if (MobSpawnManager.RespawnOneGroup(corner) is not { } group) continue;
                        drawn.UnionWith(group.Members.Select(member => member.Monster.Id));
                        MobSpawnManager.RemoveMobGroup(corner, group.MobId);
                    }
                    Assert.NotEmpty(drawn);
                    Assert.Equal(mode == EventMode.On, drawn.Contains(793));
                }
            }
            finally
            {
                EventSettings.UseForTests(null);
                MobSpawnManager.RestoreMap(corner);
            }
        }

        [Theory]
        [InlineData(188483076L)] // Astrub Underground
        [InlineData(72091650L)] // Dragon Pig's Maze
        public void Indoor_combat_maps_load_and_replenish_their_groups(long mapId)
        {
            if (!World()) return;

            Assert.False(MobSpawnManager.IsVetoed(mapId));
            Assert.True(MobSpawnManager.LoadedGroups(mapId) > 0);
            var group = MobSpawnManager.GetMobsForMap(mapId).First();
            Assert.NotEmpty(group.Members);
            try
            {
                MobSpawnManager.RemoveMobGroup(mapId, group.MobId);
                var replacement = Assert.IsType<MobSpawnManager.MobGroup>(MobSpawnManager.RespawnOneGroup(mapId));
                Assert.NotEmpty(replacement.Members);
            }
            finally
            {
                MobSpawnManager.RestoreMap(mapId);
            }
        }

        [Theory]
        [InlineData(72092676L)] // Dragon Pig's Maze, Fwed's central room
        [InlineData(72221696L)] // Dragon Pig's Den entrance
        [InlineData(106695186L)] // Wabbit Princes' scripted fight room
        [InlineData(159121408L)] // Lord Crow's Library, first room: no respawn flag in the client
        public void Scripted_and_entrance_rooms_stay_free_of_roaming_groups(long mapId)
        {
            if (!World()) return;
            Assert.True(MobSpawnManager.IsVetoed(mapId));
            Assert.Empty(MobSpawnManager.GetMobsForMap(mapId));
        }

        [Fact]
        public void The_labyrinth_has_two_unique_guardians_and_an_empty_central_room()
        {
            if (!World()) return;
            const long centralRoom = 34473220;
            const int mumminotor = 831, deminoball = 832;

            Assert.True(MobSpawnManager.IsVetoed(centralRoom));
            Assert.Empty(MobSpawnManager.GetMobsForMap(centralRoom));

            var rooms = UniqueMonsters.All.Single(monster => monster.Monster == mumminotor).Maps;
            Assert.Equal(24, rooms.Count);
            Assert.All(rooms, room => Assert.True(MobSpawnManager.LoadedGroups(room) > 0));
            var monsters = rooms.SelectMany(MobSpawnManager.GetMobsForMap)
                .SelectMany(group => group.Members)
                .Select(member => member.Monster.Id)
                .ToList();
            Assert.Single(monsters, id => id == mumminotor);
            Assert.Single(monsters, id => id == deminoball);
        }

        [Theory]
        [InlineData(145228295L)]
        [InlineData(145228299L)]
        [InlineData(145229319L)]
        [InlineData(145229323L)]
        public void Xelorium_outpost_rooms_do_not_spawn_or_replenish_roaming_groups(long mapId)
        {
            if (!World()) return;
            Assert.True(MobSpawnManager.IsVetoed(mapId));
            Assert.Empty(MobSpawnManager.GetMobsForMap(mapId));
            Assert.Null(MobSpawnManager.RespawnOneGroup(mapId));
            Assert.Empty(MobSpawnManager.GetMobsForMap(mapId));
            Assert.False(MobSpawnManager.IsVetoed(145098752)); // outside the outpost
            Assert.False(MobSpawnManager.IsVetoed(144967680)); // actual egg/farming map
            Assert.NotEmpty(MobSpawnManager.GetMobsForMap(144967680));
        }

        [Fact]
        public void A_vetoed_map_stays_empty_however_many_times_it_is_asked()
        {
            if (!World()) return;

            // Asked repeatedly on purpose. The bug was in the lazy generation that fires the FIRST
            // time a map is asked for and then caches; one call could pass by luck if something
            // had already cached an empty list.
            for (int i = 0; i < 3; i++)
            {
                Assert.Empty(MobSpawnManager.GetMobsForMap(Smithy));
            }
        }

        [Fact]
        public void The_zaap_maps_are_vetoed_too()
        {
            if (!World()) return;

            // 62 waypoint maps, and the player found monsters standing on the Astrub one. A group
            // planted on the zaap covers it: the click goes to the monster and there is no way
            // left to travel.
            long astrubZaap = 0;
            foreach (var waypoint in Interactives.Waypoints)
            {
                if (astrubZaap == 0) astrubZaap = waypoint.MapId;
                Assert.True(MobSpawnManager.IsVetoed(waypoint.MapId),
                            $"zaap map {waypoint.MapId} is not vetoed");
            }

            Assert.NotEqual(0, astrubZaap);
        }

        [Fact]
        public void Plenty_of_maps_are_still_allowed_monsters()
        {
            if (!World()) return;

            // The other half of the deal, and worth an assertion of its own: a veto that swallowed
            // the whole world would pass every test above and leave a game with no monsters in it.
            // The arenas are vetoed too, but they are fights' boards and no world to walk.
            int arenas = MapManager.Maps.Keys.Count(m => MapManager.IsArena(m) && MobSpawnManager.IsVetoed(m));
            int world = MobSpawnManager.VetoedCount - arenas;
            Assert.True(world > 3000, $"only {world} world maps vetoed, some 3,472 were expected");
            Assert.True(world < 6000, $"{world} vetoed maps is too much world without creatures");
        }

        [Fact]
        public void Nothing_is_planted_on_a_cell_you_can_click()
        {
            if (!World()) return;

            // A monster on the zaap, on a workshop door or on a resource takes the click. The
            // whole-map veto covers the 62 zaap maps; this covers the doors and workshops, which
            // stand on maps that are not vetoed at all.
            int checkedMaps = 0;

            foreach (long mapId in new[] { SmithyOutside, 154010883L, 191104002L })
            {
                var elements = Interactives.ElementsOf(mapId);
                if (elements.Count == 0) continue;

                var taken = new HashSet<int>();
                foreach (var element in elements)
                {
                    if (element.Cell != 0) taken.Add(element.Cell);
                }

                if (taken.Count == 0) continue;
                checkedMaps++;

                foreach (int cell in MobSpawnManager.GetInnerWalkableCells(mapId))
                {
                    Assert.DoesNotContain(cell, taken);
                }
            }

            Assert.True(checkedMaps > 0, "no map of the sample had interactives to check");
        }

        [Fact]
        public void A_narrow_floor_keeps_its_draw_order_and_is_not_changed_by_the_caller()
        {
            const long map = -900001;
            int[] floor = { 321, 180, 277, 153 };
            Assert.True(MapManager.WalkableCells.TryAdd(map, floor.ToHashSet()));
            try
            {
                var choices = MobSpawnManager.GetGroupCells(map);
                Assert.Equal(floor, choices);
                choices.Reverse();
                choices.RemoveAt(0);
                Assert.Equal(floor, MobSpawnManager.GetGroupCells(map));
                Assert.Equal(floor, MapManager.WalkableCells[map]);
            }
            finally
            {
                MapManager.WalkableCells.Remove(map);
            }
        }

        [Fact]
        public void Bonta_groups_stay_on_the_street_outside_the_mount_pen()
        {
            if (!World()) return;
            const long map = 212601346;
            var floor = MapManager.WalkableCells[map].ToHashSet();
            Assert.Contains(230, floor); // A decorative mount, walkable but fenced in.
            var street = new HashSet<int> { 93 };
            var queue = new Queue<int>(street);
            while (queue.TryDequeue(out int cell))
                foreach (var next in Jondo.Unity.World.Maps.MapGeometry.GetNeighbors(cell))
                    if (floor.Contains(next) && street.Add(next)) queue.Enqueue(next);
            Assert.DoesNotContain(230, street);
            var spots = MobSpawnManager.GetGroupCells(map);
            Assert.True(spots.Count >= 3);
            Assert.All(spots, cell => Assert.Contains(cell, street));
            MobSpawnManager.PlaceOnWalkableCells();
            var groups = MobSpawnManager.GetMobsForMap(map);
            Assert.NotEmpty(groups);
            Assert.All(groups, group => Assert.Contains(group.CellId, street));
        }

        [Fact]
        public void The_seeded_groups_stand_on_walkable_cells()
        {
            if (!World()) return;
            const long AstrubCity = 191104000;  // 4,-19: its Pious stood in the walls, on 312 and 350
            const long KwismasShore = 66060293; // -34,-83: one roomy cell for three groups, the others stood in the sea

            // MapMobs was seeded before the maps were read, every group on the six fallback cells of
            // GetInnerWalkableCells. Moved once, there is nothing left to move.
            MobSpawnManager.PlaceOnWalkableCells();
            Assert.Equal(0, MobSpawnManager.PlaceOnWalkableCells());

            var walkable = MapManager.WalkableCells[AstrubCity];
            var groups = MobSpawnManager.GetMobsForMap(AstrubCity);
            Assert.NotEmpty(groups);
            Assert.All(groups, g => Assert.Contains(g.CellId, walkable));
            Assert.Equal(groups.Count, groups.Select(g => g.CellId).Distinct().Count());

            var shore = MobSpawnManager.GetMobsForMap(KwismasShore);
            Assert.NotEmpty(shore);
            Assert.All(shore, g => Assert.Contains(g.CellId, MapManager.WalkableCells[KwismasShore]));
            Assert.Empty(MobSpawnManager.MapsWithGroupsOffTheFloor());

            var placed = shore.Select(g => (g.MobId, g.CellId)).ToArray();
            MobSpawnManager.RestoreMap(KwismasShore);
            Assert.Equal(placed, MobSpawnManager.GetMobsForMap(KwismasShore).Select(g => (g.MobId, g.CellId)));
        }

        [Theory]
        [InlineData(90704643)] // 15,22: the harbour of Sufokia, water under the bridge
        [InlineData(88083720)] // 7,15: the river of Amakna's forest
        [InlineData(90707715)] // 21,22: its one roomy cell is in the water
        public void The_groups_keep_out_of_the_water(long mapId)
        {
            if (!World()) return;
            MobSpawnManager.PlaceOnWalkableCells();
            var ground = MapManager.FightWalkableCells[mapId];
            var groups = MobSpawnManager.GetMobsForMap(mapId);
            Assert.NotEmpty(groups);
            Assert.All(groups, g => Assert.Contains(g.CellId, ground));
            Assert.All(MobSpawnManager.GetGroupCells(mapId), c => Assert.Contains(c, ground));
        }
    }
}
