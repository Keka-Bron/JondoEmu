using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Which arena a map's fights are held on, where somebody has settled it: a capture, a place
    /// of its own, a twin, or a whole subarea's pool. All of it in content/fights/arenas.json.
    /// </summary>
    /// <remarks>
    /// <see cref="MapManager.ResolveArenaMapId"/> works an arena out from the map's subarea and a
    /// small id offset, and it is right where it was checked. It is wrong for the kanojedos: the
    /// Amakna one fights on a map 131,072 ids away, which no small-offset rule finds, so it fell
    /// back to an arena picked by hash. What is written here wins over the rule.
    ///
    /// The file has three lists, most specific first:
    ///   arenas: { name, maps, arenas, why }. The maps fight on those arenas: one board
    ///           is that board, several are picked by the map's id
    ///   twins:  { name, map, arena, why }: a room with no capture whose own board is plain to see;
    ///   pools:  { subArea, arenas, why }: the arenas every other map of a subarea fights on.
    /// </remarks>
    public static class MeasuredArenas
    {
        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "fights/arenas.json";

        private static Dictionary<long, long[]>? _arenas;
        private static Dictionary<int, long[]> _pools = new();
        private static HashSet<long> _reserved = new();
        private static int _measured;
        private static int _twins;
        private static readonly object _lock = new();

        /// <summary>
        /// The arena of a map that has just one, or zero: a map with several arenas (a place) is
        /// answered by <see cref="PlaceOf"/>.
        /// </summary>
        public static long Of(long roleplayMapId)
        {
            Load();
            return _arenas!.TryGetValue(roleplayMapId, out var arenas) && arenas.Length == 1 ? arenas[0] : 0;
        }

        /// <summary>
        /// Every arena the entry naming this map lists (one for a capture, several for a place); empty
        /// when no list names it.
        /// </summary>
        public static IReadOnlyList<long> ArenasOf(long roleplayMapId)
        {
            Load();
            return _arenas!.TryGetValue(roleplayMapId, out var arenas) ? arenas : Array.Empty<long>();
        }

        /// <summary>The authored pool of a subarea; empty when there is none.</summary>
        public static IReadOnlyList<long> PoolOf(int subAreaId)
        {
            Load();
            return _pools.TryGetValue(subAreaId, out var poolArenas) ? poolArenas : Array.Empty<long>();
        }

        /// <summary>Whether a board belongs to an exclusive place, and so to nobody else's pool.</summary>
        public static bool IsReserved(long arenaMapId)
        {
            Load();
            return _reserved.Contains(arenaMapId);
        }

        /// <summary>
        /// The roleplay map a board is fought from -- the lowest, should several share it --, or
        /// zero: where to put back somebody left standing on it.
        /// </summary>
        public static long MapOf(long arenaMapId)
        {
            Load();
            long found = 0;
            foreach (var pair in _arenas!)
                if (pair.Value.Contains(arenaMapId) && (found == 0 || pair.Key < found)) found = pair.Key;
            return found;
        }

        /// <summary>How many maps the non-exclusive entries of «arenas» settle: the captures.</summary>
        public static int Count
        {
            get
            {
                Load();
                return _measured;
            }
        }

        /// <summary>
        /// How many arenas no capture measured: the ones seen in a video (<c>seen</c>) and the
        /// twins (<c>twins</c>).
        /// </summary>
        public static int Twins
        {
            get
            {
                Load();
                return _twins;
            }
        }

        /// <summary>For the tests: read the file again.</summary>
        internal static void Forget()
        {
            lock (_lock) _arenas = null;
        }

        /// <summary>For the tests: read this file instead of the shipped one (null: the shipped one).</summary>
        internal static string? FileOverride { get; set; }

        private static void Load()
        {
            lock (_lock)
            {
                if (_arenas != null) return;

                var arenas = new Dictionary<long, long[]>();
                var pools = new Dictionary<int, long[]>();
                var reserved = new HashSet<long>();
                int measured = 0, twinCount = 0;
                try
                {
                    string path = FileOverride ?? Paths.ContentFile(AuthoredFile);
                    if (File.Exists(path))
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(path));
                        var root = doc.RootElement;

                        foreach (var entry in root.GetProperty("arenas").EnumerateArray())
                        {
                            long[] list = Numbers(entry, "arenas");
                            if (list.Length == 0) continue;
                            foreach (long board in list) reserved.Add(board);

                            foreach (long map in Numbers(entry, "maps"))
                            {
                                if (map <= 0) continue;
                                arenas[map] = list;
                                measured++;
                            }
                        }
                        
                        // A fight a video of the official game shows, with no capture («seen»),
                        // then a quest room's own board, drawn with the same scenery, where the
                        // rule takes another («twins»): what a capture measured goes first.
                        foreach (string list in new[] { "seen", "twins" })
                        {
                            if (!doc.RootElement.TryGetProperty(list, out var rows)) continue;
                            foreach (var entry in rows.EnumerateArray())
                            {
                                long map = entry.GetProperty("map").GetInt64();
                                long arena = entry.GetProperty("arena").GetInt64();
                                if (map > 0 && arena > 0 && arenas.TryAdd(map, new[] { arena })) twinCount++;
                            }
                        }

                        if (root.TryGetProperty("pools", out var poolList))
                        {
                            foreach (var pool in poolList.EnumerateArray())
                            {
                                if (!pool.TryGetProperty("subArea", out var sub) || !sub.TryGetInt32(out int subArea)) continue;
                                long[] list = Numbers(pool, "arenas");
                                if (list.Length > 0) pools[subArea] = list;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Arenas] Could not read {AuthoredFile}: {ex.Message}");
                }

                _measured = measured;
                _twins = twinCount;
                _pools = pools;
                _reserved = reserved;
                _arenas = arenas;
            }
        }

        private static long[] Numbers(JsonElement element, string name)
            => element.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.Number).Select(n => n.GetInt64()).ToArray()
                : Array.Empty<long>();
    }
}