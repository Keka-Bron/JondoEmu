using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Configured rare monsters remain group members only when their per-group chance passes
    /// (content/monsters/rare_monsters.json).
    /// </summary>
    public static class RareMonsters
    {
        public const string File = "monsters/rare_monsters.json";

        public sealed class Rare
        {
            public int Monster { get; init; }

            /// <summary>Chance, in percent, that this monster appears in a group.</summary>
            public double SpawnChances { get; init; }

            public string Why { get; init; } = "";
        }

        private static readonly object _gate = new object();
        private static readonly Dictionary<int, Rare> _rares = new Dictionary<int, Rare>();
        private static bool _loaded;

        public static void Load() => Ensure();

        public static IReadOnlyCollection<Rare> All
        {
            get
            {
                Ensure();
                lock (_gate) return _rares.Values.ToList();
            }
        }

        /// <summary>
        /// Returns the member indices to keep for one group. Each rare monster gets one chance
        /// per group, and duplicate copies of a kept rare are collapsed to one.
        /// </summary>
        public static List<int> FilterGroupMemberIndices(IReadOnlyList<int> monsterIds, Func<double> nextDouble)
        {
            Ensure();
            Dictionary<int, double> chances;
            lock (_gate) chances = _rares.ToDictionary(pair => pair.Key, pair => pair.Value.SpawnChances);

            var passed = new Dictionary<int, bool>();
            var keptRare = new HashSet<int>();
            var indices = new List<int>(monsterIds.Count);
            for (int i = 0; i < monsterIds.Count; i++)
            {
                int monster = monsterIds[i];
                if (!chances.TryGetValue(monster, out double chance))
                {
                    indices.Add(i);
                    continue;
                }

                if (!passed.TryGetValue(monster, out bool mayAppear))
                {
                    mayAppear = nextDouble() * 100 < chance;
                    passed[monster] = mayAppear;
                }
                if (mayAppear && keptRare.Add(monster)) indices.Add(i);
            }
            return indices;
        }

        internal static void Use(IEnumerable<Rare> rares)
        {
            lock (_gate)
            {
                _rares.Clear();
                foreach (var rare in rares)
                    _rares[rare.Monster] = rare;
                _loaded = true;
            }
        }

        private static void Ensure()
        {
            if (_loaded) return;
            lock (_gate)
            {
                if (_loaded) return;
                try
                {
                    string path = Paths.ContentFile(File);
                    if (System.IO.File.Exists(path))
                    {
                        foreach (var rare in Parse(System.IO.File.ReadAllText(path)))
                            _rares[rare.Monster] = rare;
                        Console.WriteLine($"[Rare monsters] {_rares.Count} rare monster(s) loaded.");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Rare monsters] Could not read {File}: {ex.Message}");
                }
                finally
                {
                    _loaded = true;
                }
            }
        }

        public static List<Rare> Parse(string json)
        {
            var rares = new List<Rare>();
            var seen = new HashSet<int>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("rare_monsters", out var list)
                || list.ValueKind != JsonValueKind.Array)
                return rares;

            foreach (var row in list.EnumerateArray())
            {
                long monsterId = Number(row, "monster");
                double chance = Chance(row);
                if (monsterId <= 0 || monsterId > int.MaxValue || chance < 0 || chance > 100)
                    continue;

                int monster = (int)monsterId;
                if (!seen.Add(monster)) continue;
                rares.Add(new Rare
                {
                    Monster = monster,
                    SpawnChances = chance,
                    Why = Text(row, "why"),
                });
            }
            return rares;
        }

        private static long Number(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;

        private static double Chance(JsonElement row)
            => row.TryGetProperty("spawn_chances", out var value) && value.TryGetDouble(out double chance)
                ? chance
                : -1;

        private static string Text(JsonElement row, string name)
            => row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : "";
    }
}
