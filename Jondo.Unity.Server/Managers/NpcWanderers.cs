using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The NPCs of a quest that stand on one map out of several, a different one for each character
    /// (content/npcs/wanderers.json), and those who only come out once the monsters of the drawn map
    /// have been beaten: Pandala's spirits of «Terres sacrées» (2157).
    /// </summary>
    /// <remarks>
    /// The draw comes from the quest's run, so it holds through a logout; a «daily» row draws again
    /// every day. A spawn of the NPC on a map outside the row's list is left alone, which is how a
    /// map is drawn to be cleared while the NPC waits at a fixed place.
    /// </remarks>
    public static class NpcWanderers
    {
        public const string File = "npcs/wanderers.json";

        /// <param name="Npc">The NPC.</param>
        /// <param name="Quest">The quest whose run decides the draw.</param>
        /// <param name="Maps">The maps one is drawn from.</param>
        /// <param name="Daily">Whether another one is drawn every day.</param>
        /// <param name="Criterion">What must hold for a win on the drawn map to count.</param>
        /// <param name="Cleared">Whether the drawn map has to be emptied of its groups.</param>
        /// <param name="Monsters">The monsters to beat on the drawn map.</param>
        /// <param name="Count">How many of them.</param>
        /// <param name="Marks">The mark left once it is done, or zero when the row only draws.</param>
        public sealed record Row(int Npc, int Quest, long[] Maps, bool Daily, string Criterion,
                                 bool Cleared, int[] Monsters, int Count, int Marks);

        private static Row[]? _rows;
        private static readonly object _lock = new object();
        private static readonly ConcurrentDictionary<(long Character, int Npc, long Map), int> _beaten = new();

        private static Row[] Rows()
        {
            lock (_lock) return _rows ??= Read();
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_lock) _rows = null;
        }

        /// <summary>The map drawn for the character, or zero without a run of the quest under way.</summary>
        public static long Drawn(Row row, long character, QuestRun? run, DateTime now)
        {
            if (run == null || run.Finished || row.Maps.Length == 0) return 0;
            int seed = run.Seed;
            if (row.Daily) seed ^= (int)(now.Date - DateTime.UnixEpoch).TotalDays;
            return long.Parse(QuestPicks.Draw(row.Maps.Select(QuestPicks.MapKey), 1, character,
                row.Quest, seed, "wanderer/" + row.Npc).Single());
        }

        /// <summary>Whether the draw lets this placement be seen. Its own criterion is asked for apart.</summary>
        public static bool Visible(int npc, long map, long character)
        {
            foreach (var row in Rows())
                if (row.Npc == npc && row.Maps.Contains(map))
                    return Drawn(row, character, Managers.Quests.Log?.Run(row.Quest), Now) == map;
            return true;
        }

        /// <summary>Whether somebody's quest asks for this map to be emptied, so its groups are not put back.</summary>
        public static bool ToClear(long map, long character)
            => Rows().Any(r => r.Cleared && Asks(r) && Here(r, map, character));

        /// <summary>
        /// A won fight on the map: the mark of every row it settles for the character, to be noted.
        /// </summary>
        public static IReadOnlyList<int> Won(long map, long character, IEnumerable<int> beaten)
        {
            var marks = new List<int>();
            var monsters = beaten.ToArray();
            foreach (var row in Rows())
            {
                if (row.Marks == 0 || !Here(row, map, character) || !Asks(row)) continue;
                if (row.Cleared && MobSpawnManager.HasGroups(map)) continue;
                if (row.Monsters.Length > 0)
                {
                    int now = monsters.Count(row.Monsters.Contains);
                    int total = _beaten.AddOrUpdate((character, row.Npc, map), now, (_, had) => had + now);
                    Program.LogDebug($"[Wanderers] NPC {row.Npc}: {total}/{row.Count} beaten on map {map}.");
                    if (total < row.Count) continue;
                    _beaten.TryRemove((character, row.Npc, map), out _);
                }
                marks.Add(row.Marks);
            }
            return marks;
        }

        private static DateTime Now => QuestCriterion.OnParisClock(Almanax.Clock());

        private static bool Here(Row row, long map, long character)
            => row.Maps.Contains(map) && Drawn(row, character, Managers.Quests.Log?.Run(row.Quest), Now) == map;

        private static bool Asks(Row row)
        {
            if (row.Criterion.Length == 0) return true;
            var log = Managers.Quests.Log;
            if (log == null) return false;
            var verdict = QuestCriterion.Judge(row.Criterion, log);
            return !verdict.Broke && verdict.Met;
        }

        private static Row[] Read()
        {
            string path = Paths.ContentFile(File);
            try
            {
                return System.IO.File.Exists(path) ? Parse(System.IO.File.ReadAllText(path)) : [];
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Wanderers] Could not read {File}: {ex.Message}");
                return [];
            }
        }

        /// <summary>The rows of the file's text; one without NPC, quest or maps is left out.</summary>
        public static Row[] Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("wanderers", out var list) || list.ValueKind != JsonValueKind.Array) return [];
            var rows = new List<Row>();
            foreach (var row in list.EnumerateArray())
            {
                int Number(string name) => row.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : 0;
                bool Flag(string name) => row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
                long[] List(string name) => row.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Select(x => x.GetInt64()).ToArray() : [];
                var read = new Row(Number("npc"), Number("quest"), List("maps"), Flag("daily"),
                    row.TryGetProperty("criterion", out var c) ? c.GetString() ?? "" : "",
                    Flag("cleared"), List("monsters").Select(m => (int)m).ToArray(), Number("count"), Number("marks"));
                if (read.Npc > 0 && read.Quest > 0 && read.Maps.Length > 0) rows.Add(read);
            }
            return rows.ToArray();
        }
    }
}
