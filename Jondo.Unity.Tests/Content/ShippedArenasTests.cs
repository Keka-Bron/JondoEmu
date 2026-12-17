using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>The file that ships: well formed, and what it says is what the resolver does.</summary>
    [Collection("MapManager")]
    public class ShippedArenasTests
    {
        public ShippedArenasTests()
        {
            MeasuredArenas.FileOverride = null;
            MeasuredArenas.Forget();
        }

        private static List<JsonElement> Entries(JsonDocument doc)
            => doc.RootElement.GetProperty("arenas").EnumerateArray()
                  .Where(e => e.TryGetProperty("arenas", out _)).ToList();

        private static JsonDocument Shipped()
            => JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(MeasuredArenas.AuthoredFile)));

        private static long[] Longs(JsonElement entry, string name)
            => entry.TryGetProperty(name, out var list)
                ? list.EnumerateArray().Select(n => n.GetInt64()).ToArray()
                : new long[0];

        private static bool WorldLoaded()
        {
            if (MapManager.GetMapInfo(99090957) == null) MapManager.Initialize();
            return MapManager.GetMapInfo(99090957) != null;
        }

        [Fact]
        public void Every_entry_has_a_name_maps_and_boards_that_are_ids()
        {
            using var doc = Shipped();
            foreach (var entry in Entries(doc))
            {
                string name = entry.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                Assert.False(string.IsNullOrWhiteSpace(name), "an entry has no name: " + entry);
                Assert.NotEmpty(Longs(entry, "arenas"));
                Assert.All(Longs(entry, "arenas"), b => Assert.True(b > 0, $"{name}: board {b}"));
                Assert.All(Longs(entry, "maps"), m => Assert.True(m > 0, $"{name}: map {m}"));
            }
        }

        /// <summary>
        /// A map in two entries would silently take the later one, and a board in two would be
        /// two places' own.
        /// </summary>
        [Fact]
        public void No_map_and_no_board_is_in_two_entries()
        {
            using var doc = Shipped();
            var entries = Entries(doc);

            var twice = entries.SelectMany(e => Longs(e, "maps")).GroupBy(m => m).Where(g => g.Count() > 1).Select(g => g.Key);
            Assert.Empty(twice);

            var shared = entries.SelectMany(e => Longs(e, "arenas")).GroupBy(b => b).Where(g => g.Count() > 1).Select(g => g.Key);
            Assert.Empty(shared);
        }

        [Fact]
        public void The_captures_and_the_pools_are_read()
        {
            Assert.Equal(99222029, MeasuredArenas.Of(99090957));    // the Kanojedo
            Assert.Equal(146804996, MeasuredArenas.Of(146802688));  // Hall of Champions
            Assert.True(MeasuredArenas.Count >= 8);

            Assert.Equal(new long[] { 185992192, 185992194, 185992196, 185992198, 185992200 }, MeasuredArenas.PoolOf(2));
            Assert.Equal(5, MeasuredArenas.PoolOf(10).Count);
        }

        /// <summary>The underground maps of Amakna fell back to the delta rule: they have five boards.</summary>
        [Fact]
        public void A_place_with_five_boards_is_a_list_and_not_a_single_arena()
        {
            Assert.Equal(0, MeasuredArenas.Of(99357706));
            Assert.Equal(5, MeasuredArenas.ArenasOf(99357706).Count);
            Assert.Contains(99358724L, MeasuredArenas.ArenasOf(99357706));
        }

        [Fact]
        public void A_temples_board_is_reserved_and_an_official_outdoor_one_is_not()
        {
            Assert.True(MeasuredArenas.IsReserved(106168322));   // Guild Temple
            Assert.True(MeasuredArenas.IsReserved(69207043));    // Zobal Temple
            Assert.True(MeasuredArenas.IsReserved(4588545));     // a Crackler Mountain mine board
            Assert.False(MeasuredArenas.IsReserved(185992192));  // the C-shaped outdoor board
        }

        [Fact]
        public void Every_board_the_file_names_is_a_map_of_the_world()
        {
            if (!WorldLoaded()) return;   // no world data

            using var doc = Shipped();
            var named = new List<long>();
            named.AddRange(Entries(doc).SelectMany(e => Longs(e, "arenas")));
            foreach (var pool in doc.RootElement.GetProperty("pools").EnumerateArray()) named.AddRange(Longs(pool, "arenas"));
            foreach (string key in new[] { "seen", "twins" })
                if (doc.RootElement.TryGetProperty(key, out var rows))
                    foreach (var row in rows.EnumerateArray()) named.Add(row.GetProperty("arena").GetInt64());
            named = named.Distinct().ToList();

            var missing = named.Where(b => MapManager.GetMapInfo(b) == null).ToList();
            Assert.True(missing.Count == 0, "not maps of the world: " + string.Join(", ", missing));
        }

        /// <summary>Whatever an entry lists fights on one of its own boards, in the real world.</summary>
        [Fact]
        public void Every_listed_map_fights_on_one_of_its_boards()
        {
            if (!WorldLoaded()) return;

            using var doc = Shipped();
            foreach (var entry in Entries(doc))
            {
                var boards = Longs(entry, "arenas").Where(b => MapManager.GetMapInfo(b) != null).ToList();
                if (boards.Count == 0) continue;
                foreach (long map in Longs(entry, "maps").Where(m => MapManager.GetMapInfo(m) != null))
                {
                    long arena = MapManager.ResolveArenaMapId(map);
                    Assert.True(boards.Contains(arena),
                        $"{entry.GetProperty("name").GetString()}: map {map} fights on {arena}, not on {string.Join("/", boards)}");
                }
            }
        }

        /// <summary>
        /// Crackler Mountain's temples and mines keep their boards: any other map of the subarea
        /// fights on the five official ones and never on a reserved board.
        /// </summary>
        [Fact]
        public void The_other_maps_of_Crackler_Mountain_fight_on_the_five_outdoor_boards()
        {
            if (!WorldLoaded()) return;

            var pool = MeasuredArenas.PoolOf(2);
            var unlisted = MapManager.Maps.Values
                .Where(m => m.SubAreaId == 2 && !(m.PosX == 0 && m.PosY == 0) && string.IsNullOrEmpty(m.Name) && MeasuredArenas.ArenasOf(m.MapId).Count == 0)
                .ToList();
            Assert.NotEmpty(unlisted);

            foreach (var map in unlisted)
            {
                long arena = MapManager.ResolveArenaMapId(map.MapId);
                Assert.Contains(arena, pool);
                Assert.False(MeasuredArenas.IsReserved(arena), $"{map.MapId} fights on a reserved board {arena}");
            }
        }

        /// <summary>
        /// Amakna Village's houses and workshops keep their boards: any other map of the subarea
        /// fights on the five official ones and never on a reserved board.
        /// </summary>
        [Fact]
        public void The_other_maps_of_Amakna_Village_fight_on_the_five_outdoor_boards()
        {
            if (!WorldLoaded()) return;

            var pool = MeasuredArenas.PoolOf(10);
            var unlisted = MapManager.Maps.Values
                .Where(m => m.SubAreaId == 10 && !(m.PosX == 0 && m.PosY == 0) && string.IsNullOrEmpty(m.Name) && MeasuredArenas.ArenasOf(m.MapId).Count == 0)
                .ToList();
            Assert.NotEmpty(unlisted);

            foreach (var map in unlisted)
            {
                long arena = MapManager.ResolveArenaMapId(map.MapId);
                Assert.Contains(arena, pool);
                Assert.False(MeasuredArenas.IsReserved(arena), $"{map.MapId} fights on a reserved board {arena}");
            }
        }
    }
}