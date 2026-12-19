using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The rooms some dungeons leave their winners in after the boss, before the way out: a room
    /// with no fight, where an NPC offers to leave (content/world/dungeon_exits.json).
    /// </summary>
    /// <remarks>
    /// They are not the dungeon's rooms (DungeonRooms): they hold no fight and are no boss room.
    /// What makes one is the content file, so another dungeon with such a room is a row, not code.
    ///
    /// The map panel's «leave the dungeon» does not serve in them: the client offers it only on the
    /// maps of its own dungeon list (MapInfoUI.UpdateContextualOptions), and these are not there. So
    /// a room whose NPC does not see the winners out has a door: cells that lead outside.
    /// </remarks>
    public static class DungeonExitRooms
    {
        public const string File = "world/dungeon_exits.json";

        public sealed class ExitRoom
        {
            public int Dungeon { get; init; }
            public long BossRoom { get; init; }
            public long MapId { get; init; }
            public int Cell { get; init; }
            public int Npc { get; init; }
            public HashSet<long> Replies { get; init; } = new();
        }

        /// <summary>What the file says, read whole and swapped in whole: a reader holds one table for its
        /// question, so a content reload on another thread never shows it a half-read or emptied one.</summary>
        private sealed class Table
        {
            public readonly Dictionary<long, ExitRoom> AfterBoss = new();
            public readonly Dictionary<long, ExitRoom> ByRoom = new();
            public readonly Dictionary<(long Map, int Cell), int> Doors = new();
        }

        private static volatile Table? _table;
        private static readonly object _lock = new object();

        /// <summary>Reads the file once, at boot, with its log line.</summary>
        public static void Load() => Ensure();

        /// <summary>Drops what was read, so the next question reads the file again (the content reload).</summary>
        public static void Forget() => _table = null;

        /// <summary>The post-boss room a win in that boss room leads to; null for any other room.</summary>
        public static ExitRoom? AfterBoss(long bossRoomMapId)
            => Ensure().AfterBoss.TryGetValue(bossRoomMapId, out var room) ? room : null;

        /// <summary>The post-boss room that map is; null when it is none.</summary>
        public static ExitRoom? At(long mapId)
            => Ensure().ByRoom.TryGetValue(mapId, out var room) ? room : null;

        /// <summary>Every post-boss room: no place for a monster group (MobSpawnManager's veto).</summary>
        public static IReadOnlyCollection<long> Rooms => Ensure().ByRoom.Keys.ToArray();

        /// <summary>The dungeon whose way out that cell is; zero when it is no door.</summary>
        public static int DoorAt(long mapId, int cell)
            => Ensure().Doors.TryGetValue((mapId, cell), out int dungeon) ? dungeon : 0;

        /// <summary>The cells of that map that lead out of its dungeon.</summary>
        public static int[] DoorsOf(long mapId)
            => Ensure().Doors.Keys.Where(door => door.Map == mapId).Select(door => door.Cell).ToArray();

        private static Table Ensure()
        {
            if (_table is { } table) return table;
            lock (_lock)
            {
                if (_table is { } read) return read;
                var fresh = new Table();
                Read(fresh);   // a missing or broken file counts as tried: an empty table
                _table = fresh;
                return fresh;
            }
        }

        private static void Read(Table table)
        {
            string path = Paths.ContentFile(File);
            if (!System.IO.File.Exists(path))
            {
                Console.WriteLine($"[Dungeons] {File} is not there: no dungeon has a room after its boss.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("exits", out var list) || list.ValueKind != JsonValueKind.Array) return;

                foreach (var row in list.EnumerateArray())
                {
                    var exit = new ExitRoom
                    {
                        Dungeon = (int)Number(row, "dungeon"),
                        BossRoom = Number(row, "bossRoom"),
                        MapId = Number(row, "room"),
                        Cell = (int)Number(row, "cell"),
                        Npc = (int)Number(row, "npc"),
                        Replies = row.TryGetProperty("replies", out var replies) && replies.ValueKind == JsonValueKind.Array
                            ? replies.EnumerateArray().Where(r => r.TryGetInt64(out _)).Select(r => r.GetInt64()).ToHashSet()
                            : new HashSet<long>(),
                    };
                    if (exit.Dungeon == 0 || exit.BossRoom == 0 || exit.MapId == 0) continue;
                    table.AfterBoss[exit.BossRoom] = exit;
                    table.ByRoom[exit.MapId] = exit;
                }

                if (doc.RootElement.TryGetProperty("doors", out var doors) && doors.ValueKind == JsonValueKind.Array)
                {
                    foreach (var row in doors.EnumerateArray())
                    {
                        long map = Number(row, "map");
                        int dungeon = (int)Number(row, "dungeon");
                        if (map == 0 || dungeon == 0 || !row.TryGetProperty("cells", out var cells) ||
                            cells.ValueKind != JsonValueKind.Array) continue;
                        foreach (var cell in cells.EnumerateArray())
                            if (cell.TryGetInt32(out int number)) table.Doors[(map, number)] = dungeon;
                    }
                }
                Console.WriteLine($"[Dungeons] {table.ByRoom.Count} room(s) after a boss, {table.Doors.Count} cell(s) that lead out.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Dungeons] Could not read {File}: {ex.Message}");
            }
        }

        private static long Number(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;
    }
}
