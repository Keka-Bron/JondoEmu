using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A subarea with no arena of its own still fights on a fight map, never on the roleplay map.
    /// </summary>
    /// <remarks>
    /// Ingalsses' Fields (subarea 3) has 53 maps and none at (0, 0) with the arena flags, so a hemp
    /// harvest's protector on 88084243 ([8,4]) was fought on the field itself, decor and all. The real
    /// game sends such fights to the arenas drawn most like the place: a capture's fight at [-28,-54]
    /// (212602887, subarea 973) was played on 212736260, one of the five «Fight maps» (1036) whose
    /// scenery is the closest to it. datos/open_world_arenas.json holds each such subarea's family,
    /// out of tools/extract_open_world_arenas.py.
    ///
    /// In the MapManager collection because ResolveArenaMapId enumerates MapManager's tables.
    /// </remarks>
    [Collection("MapManager")]
    public class OpenWorldArenaTests
    {
        private const long IngalssesFieldsMap = 88084243;
        private const int IngalssesFields = 3;

        [Fact]
        public void A_subarea_without_arenas_fights_on_the_arenas_drawn_like_it()
        {
            // A world of its own: the field and two of the Amakna fields' arenas (subarea 1021).
            var maps = new Dictionary<long, MapInfo>
            {
                [IngalssesFieldsMap] = new MapInfo { MapId = IngalssesFieldsMap, PosX = 8, PosY = 4, SubAreaId = IngalssesFields, Outdoor = true, Name = "", Flags = 95548671 },
                [88218887] = new MapInfo { MapId = 88218887, SubAreaId = 1021, Outdoor = true, Name = "", Flags = MapManager.ArenaFlags },
                [88218891] = new MapInfo { MapId = 88218891, SubAreaId = 1021, Outdoor = true, Name = "", Flags = MapManager.ArenaFlags },
            };

            long arena = MapManager.ResolveArenaMapId(IngalssesFieldsMap, maps);

            Assert.NotEqual(IngalssesFieldsMap, arena);
            Assert.Contains(arena, new long[] { 88218887, 88218891 });
            Assert.Contains(arena, MapManager.OpenWorldArenasOf(IngalssesFields));
            // The same map, the same arena: a fight and whoever joins it stand on one board.
            Assert.Equal(arena, MapManager.ResolveArenaMapId(IngalssesFieldsMap, maps));
        }

        [Fact]
        public void A_place_with_no_arena_and_no_family_fights_on_the_fight_maps()
        {
            // The Cueva de la conciencia (940): two maps at (0, 0), no monsters, not open world.
            const long cave = 204212224;
            var maps = new Dictionary<long, MapInfo>
            {
                [cave] = new MapInfo { MapId = cave, SubAreaId = 940, Outdoor = false, Name = "", Flags = 68279320 },
                [212736260] = new MapInfo { MapId = 212736260, SubAreaId = MapManager.FightMapsSubArea, Outdoor = true, Name = "", Flags = MapManager.ArenaFlags },
            };

            Assert.Empty(MapManager.OpenWorldArenasOf(940));
            Assert.Equal(212736260, MapManager.ResolveArenaMapId(cave, maps));
        }

        [Fact]
        public void The_hemp_field_of_the_capture_fights_on_an_arena()
        {
            if (!MapManager.WalkableCells.ContainsKey(IngalssesFieldsMap)) MapManager.Initialize();
            if (MapManager.GetMapInfo(IngalssesFieldsMap) == null) return;   // no world data

            long arena = MapManager.ResolveArenaMapId(IngalssesFieldsMap);

            Assert.NotEqual(IngalssesFieldsMap, arena);
            Assert.True(MapManager.IsArena(arena), $"{arena} is not an arena");
            Assert.True(MapManager.GetFightWalkable(arena)?.Count >= 40, $"{arena} has no floor to fight on");
        }

        /// <summary>
        /// A subarea's arenas can be of several places: the ruffians' camp (164102668, [-28,-22]) has
        /// its open air's boards and a mine's, and was fought on the mine's. And its only one can be
        /// another place's: the Cania Fields' (68) is the hall of a house, the Artisans' Outskirts'
        /// (973) was not used in the capture.
        /// </summary>
        [Theory]
        [InlineData(164102668, new long[] { 164498954, 164498956, 164498960, 164498962 })]
        [InlineData(142087181, new long[] { 139593217, 139593219, 139593221, 139593223, 139593225 })]
        [InlineData(212602887, new long[] { 212736000, 212736002, 212736258, 212736260, 212736262 })]
        public void A_map_fights_on_the_family_drawn_like_it(long map, long[] family)
        {
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(map) == null) return;   // no world data

            Assert.Equal(family, MapManager.ArenasDrawnLike(map));
            Assert.Contains(MapManager.ResolveArenaMapId(map), family);
        }

        /// <summary>The arenas of a map's own id block stay its first choice.</summary>
        [Fact]
        public void No_map_with_arenas_of_its_own_block_is_sent_elsewhere()
        {
            if (MapManager.GetMapInfo(IngalssesFieldsMap) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(IngalssesFieldsMap) == null) return;   // no world data

            var arenas = MapManager.Maps.Values.Where(m => MapManager.IsArena(m.MapId) && m.Flags == MapManager.ArenaFlags
                                                               && m.Outdoor == true && string.IsNullOrEmpty(m.Name)).ToLookup(m => (m.SubAreaId, m.MapId >> 16));
            var placed = MapManager.Maps.Values.Where(m => MapManager.ArenasDrawnLike(m.MapId).Count > 0).ToList();
            Assert.True(placed.Count > 3000, $"only {placed.Count} maps have a family");
            Assert.Empty(placed.Where(m => arenas[(m.SubAreaId, m.MapId >> 16)].Any(a => MapManager.GetFightWalkable(a.MapId)?.Count >= 40)).Select(m => m.MapId));
            Assert.Empty(placed.SelectMany(m => MapManager.ArenasDrawnLike(m.MapId)).Distinct().Where(a => !MapManager.IsArena(a)));
        }

        [Fact]
        public void Every_map_of_every_borrowing_subarea_fights_on_an_arena()
        {
            if (MapManager.GetMapInfo(IngalssesFieldsMap) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(IngalssesFieldsMap) == null) return;   // no world data

            var borrowing = MapManager.Maps.Values.Select(m => m.SubAreaId).Distinct()
                                       .Where(s => MapManager.OpenWorldArenasOf(s).Count > 0).ToList();
            Assert.True(borrowing.Count >= 30, $"only {borrowing.Count} subareas borrow arenas");

            var onTheirOwnMap = MapManager.Maps.Values
                .Where(m => borrowing.Contains(m.SubAreaId) && !(m.PosX == 0 && m.PosY == 0))
                // The fight map, not necessarily an (0, 0) arena: the Sanctuary's raid rooms fight
                // on their positioned twins first.
                .Where(m => MapManager.ResolveArenaMapId(m.MapId) == m.MapId)
                .Select(m => m.MapId)
                .ToList();
            Assert.True(onTheirOwnMap.Count == 0, "fought on the roleplay map: " + string.Join(", ", onTheirOwnMap.Take(10)));

            // And every borrowed map is an arena of the world.
            var notArenas = borrowing.SelectMany(MapManager.OpenWorldArenasOf).Where(a => !MapManager.IsArena(a)).ToList();
            Assert.Empty(notArenas);
        }
    }
}
