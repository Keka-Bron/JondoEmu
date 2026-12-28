using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Which spells a character has, and which one of each pair.
    ///
    /// Spells do not go loose: they go in PAIRS of base and variant, and the character carries ONE of
    /// each pair, the one he has chosen. There are 22 pairs per breed plus 13 common ones —weapon mastery,
    /// zanahowia, the scroll summons— that do not depend on the breed, and that a character only has
    /// once a scroll has taught them (<see cref="LearnedSpells"/>).
    ///
    /// That was read from the capture's hms, which is what settled the matter: a level 154 sacrier
    /// received 36 spells, not the 44 his breed has recorded, and the 22 missing ones were
    /// exactly the other half of each pair. Sending both halves is what left the spell bar
    /// empty.
    ///
    ///   spell_variants.json   { breedId, id, spellIds: [base, variant] }
    ///   SpellLevels           one row per spell and grade, with the level it asks for
    ///   CharacterSpellChoices what the player has chosen, which is the only thing not from the client
    ///
    /// A pair unlocks when the level reaches the first grade of either of its two spells.
    /// The variant always asks for more level than the base, so until it is reached what
    /// travels is the base, whatever has been chosen.
    /// </summary>
    public static class SpellTable
    {
        /// <summary>The breed that holds the common spells, the ones that belong to no class.</summary>
        private const int CommonBreed = 19;

        public sealed class Pair
        {
            public int Id { get; init; }
            public int BreedId { get; init; }
            public int Base { get; init; }
            public int Variant { get; init; }

            public bool Holds(int spellId) => spellId == Base || spellId == Variant;
        }

        /// <summary>Each breed's pairs, in the order the client declares them.</summary>
        private static readonly Dictionary<int, List<Pair>> _pairsByBreed = new Dictionary<int, List<Pair>>();

        /// <summary>The common ones, which a scroll teaches.</summary>
        private static readonly List<Pair> _common = new List<Pair>();

        /// <summary>spell id -> (grade -> level it asks for).</summary>
        private static readonly Dictionary<int, SortedDictionary<int, int>> _grades =
            new Dictionary<int, SortedDictionary<int, int>>();

        private static readonly Dictionary<int, Pair> _pairsById = new Dictionary<int, Pair>();

        /// <summary>
        /// Whether the tables are read in and safe to use. Volatile because the fast path in
        /// <see cref="Ensure"/> reads it outside the lock, and raised LAST so a reader never
        /// catches the four collections part-built.
        /// </summary>
        private static volatile bool _loaded;
        private static readonly object _lock = new object();

        public static bool IsLoaded { get { Ensure(); return _pairsByBreed.Count > 0; } }

        /// <summary>
        /// Reads the spell tables, once per run. Kept as a separate call so the server pays for
        /// it at boot, with its log line, and not on the first spell list somebody opens.
        /// </summary>
        public static void Initialize() => Ensure();

        private static void Ensure()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                try
                {
                    Load();
                }
                finally
                {
                    _loaded = true;   // in a finally so a missing file counts as tried
                }
            }
        }

        private static void Load()
        {
            LoadGrades();
            LoadPairs();

            Console.WriteLine($"[SpellTable] {_pairsById.Count} spell pairs " +
                              $"({_pairsByBreed.Count} breeds and {_common.Count} common), " +
                              $"{_grades.Count} spells with their levels.");
        }

        private static void LoadGrades()
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();

                var levels = connection.CreateCommand();
                levels.CommandText = "SELECT SpellId, Grade, MinPlayerLevel FROM SpellLevels;";
                using var reader = levels.ExecuteReader();
                while (reader.Read())
                {
                    int spell = reader.GetInt32(0);
                    int grade = reader.GetInt32(1);
                    int level = reader.IsDBNull(2) ? 1 : reader.GetInt32(2);

                    if (!_grades.TryGetValue(spell, out var map))
                    {
                        map = new SortedDictionary<int, int>();
                        _grades[spell] = map;
                    }
                    map[grade] = level;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SpellTable] Could not read the spell levels: {ex.Message}");
            }
        }

        /// <summary>
        /// The pairs, from spell_variants.json. The ones the client itself marks with
        /// "[!]" in the name are discarded, which are the ones not in the game.
        /// </summary>
        private static void LoadPairs()
        {
            string path = Paths.SpellVariantsJson;
            if (!File.Exists(path))
            {
                Console.WriteLine($"[SpellTable] {Path.GetFileName(path)} is missing: without it there is no knowing " +
                                  "which spells pair up and the bar comes out empty.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("references", out var references) ||
                    !references.TryGetProperty("RefIds", out var refIds))
                {
                    Console.WriteLine("[SpellTable] spell_variants.json does not have the references block.");
                    return;
                }

                var names = SpellNames(refIds);
                foreach (var entry in refIds.EnumerateArray())
                {
                    if (!entry.TryGetProperty("data", out var data) ||
                        data.ValueKind != JsonValueKind.Object) continue;
                    if (!data.TryGetProperty("id", out var id) ||
                        !data.TryGetProperty("breedId", out var breed) ||
                        !data.TryGetProperty("spellIds", out var spellIds) ||
                        !spellIds.TryGetProperty("Array", out var array)) continue;

                    var ids = new List<int>();
                    foreach (var value in array.EnumerateArray())
                    {
                        if (value.TryGetInt32(out int spell)) ids.Add(spell);
                    }
                    if (ids.Count != 2) continue;

                    if (Unreleased(names, ids[0]) || Unreleased(names, ids[1])) continue;

                    var pair = new Pair
                    {
                        Id = id.GetInt32(),
                        BreedId = breed.GetInt32(),
                        Base = ids[0],
                        Variant = ids[1],
                    };
                    _pairsById[pair.Id] = pair;

                    if (pair.BreedId == CommonBreed)
                    {
                        _common.Add(pair);
                    }
                    else
                    {
                        if (!_pairsByBreed.TryGetValue(pair.BreedId, out var list))
                        {
                            list = new List<Pair>();
                            _pairsByBreed[pair.BreedId] = list;
                        }
                        list.Add(pair);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SpellTable] Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        private static bool Unreleased(Dictionary<int, string> names, int spellId)
            => names.TryGetValue(spellId, out string? name) && name.StartsWith("[!]", StringComparison.Ordinal);

        private static Dictionary<int, string> SpellNames(JsonElement refIds)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                return ReadSpellNames(connection, refIds);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SpellTable] Could not read the spell names: {ex.Message}");
                return new();
            }
        }

        // Only the two spells of each pair need the [!] check. Collect IDs without
        // interpreting pair metadata: LoadPairs still processes the file in order.
        internal static Dictionary<int, string> ReadSpellNames(SqliteConnection connection, JsonElement refIds)
        {
            var ids = new List<int>();
            foreach (var entry in refIds.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object ||
                    !entry.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                    !data.TryGetProperty("spellIds", out var spells) || spells.ValueKind != JsonValueKind.Object ||
                    !spells.TryGetProperty("Array", out var array) || array.ValueKind != JsonValueKind.Array) continue;

                foreach (var value in array.EnumerateArray())
                    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int id)) ids.Add(id);
            }

            var names = new Dictionary<int, string>();
            if (ids.Count == 0) return names;
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT s.Id, t.Text FROM Spells s
                JOIN Translations t ON t.Key = CAST(s.NameId AS TEXT)
                WHERE s.Id IN (SELECT value FROM json_each($ids));
                """;
            command.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
            using var reader = command.ExecuteReader();
            while (reader.Read())
                if (!reader.IsDBNull(1)) names[reader.GetInt32(0)] = reader.GetString(1);
            return names;
        }

        /// <summary>A spell the character has, with the grade his level unlocks.</summary>
        public readonly struct KnownSpell
        {
            public KnownSpell(int pairId, int spellId, int grade, bool special = false)
            {
                PairId = pairId; SpellId = spellId; Grade = grade; Special = special;
            }

            public int PairId { get; }
            public int SpellId { get; }
            public int Grade { get; }

            /// <summary>A special spell, learnt and not of the class: the hms carries it with origin 2.</summary>
            public bool Special { get; }
        }

        /// <summary>
        /// The character's spells: one per pair, at the highest grade his level reaches.
        ///
        /// First those of his breed and then the special ones, which is the order of the capture's hms.
        /// A pair of which no grade is reached does not travel: that is what makes a level 50's panel
        /// shorter than a level 200's.
        /// </summary>
        /// <param name="learned">
        /// The special spells learnt (<see cref="LearnedSpells"/>): a common pair goes when either of
        /// its two is there, and a learnt spell of no pair -- Captura de Almas -- goes on its own. Null
        /// gives every common pair, which is what the koliseo's bots carry.
        /// </param>
        public static List<KnownSpell> KnownFor(int breed, int level, IReadOnlyDictionary<int, int>? chosen = null,
                                                IReadOnlyCollection<int>? learned = null)
        {
            Ensure();
            var known = new List<KnownSpell>();

            _pairsByBreed.TryGetValue(breed, out var own);
            foreach (var pair in own ?? new List<Pair>()) Add(known, pair, level, chosen, special: false);
            foreach (var pair in _common)
            {
                if (learned == null || learned.Contains(pair.Base) || learned.Contains(pair.Variant))
                    Add(known, pair, level, chosen, special: true);
            }
            if (learned != null)
            {
                foreach (int spell in learned.OrderBy(s => s))
                {
                    if (PairOf(spell) != null) continue;
                    int grade = HighestGrade(spell, level);
                    // Its pair id is its own, negated: it has no pair, and must not share one.
                    if (grade > 0) known.Add(new KnownSpell(-spell, spell, grade, special: true));
                }
            }

            return known;
        }

        private static void Add(List<KnownSpell> into, Pair pair, int level, IReadOnlyDictionary<int, int>? chosen,
                                bool special)
        {
            // What is chosen rules, and if nothing is chosen the base goes. If the level does not yet reach
            // the chosen one —the variant always asks for more— the other one travels: the pair is open and the
            // character has to be able to cast something from it.
            int wanted = pair.Base;
            if (chosen != null && chosen.TryGetValue(pair.Id, out int picked) && pair.Holds(picked))
            {
                wanted = picked;
            }

            int grade = HighestGrade(wanted, level);
            if (grade == 0)
            {
                wanted = wanted == pair.Base ? pair.Variant : pair.Base;
                grade = HighestGrade(wanted, level);
            }
            if (grade > 0) into.Add(new KnownSpell(pair.Id, wanted, grade, special));
        }

        /// <summary>The common pairs, the special spells' -- the ones a scroll teaches.</summary>
        public static IReadOnlyList<Pair> CommonPairs
        {
            get
            {
                Ensure();
                return _common;
            }
        }

        /// <summary>The common pair a spell belongs to, or null if it is in none.</summary>
        public static Pair? CommonPairOf(int spellId)
        {
            Ensure();
            return _common.FirstOrDefault(pair => pair.Holds(spellId));
        }

        /// <summary>The classes with spells of their own: every breed but the common spells' one.</summary>
        public static IReadOnlyList<int> ClassBreeds
        {
            get
            {
                Ensure();
                return _pairsByBreed.Keys.Where(b => b != CommonBreed).OrderBy(b => b).ToList();
            }
        }

        /// <summary>A class's pairs of spells, base and variant, in the client's order.</summary>
        public static IReadOnlyList<Pair> PairsOf(int breed)
        {
            Ensure();
            return _pairsByBreed.TryGetValue(breed, out var pairs) ? pairs : new List<Pair>();
        }

        /// <summary>The grade of this spell this level unlocks, or 0 if it unlocks none.</summary>
        public static int GradeFor(int spellId, int level) => HighestGrade(spellId, level);

        private static int HighestGrade(int spellId, int level)
        {
            Ensure();
            if (!_grades.TryGetValue(spellId, out var grades)) return 0;

            int best = 0;
            foreach (var pair in grades)
            {
                if (pair.Value <= level && pair.Key > best) best = pair.Key;
            }
            return best;
        }

        /// <summary>
        /// A class passive's grade at a level: the level's when its grades are spread over
        /// levels (the Pandawa's 12830, grade 6 from level 187; the Xelor's 24941, thirteen),
        /// one when they all open at the same level -- then they are the spell's own hooks, not
        /// ranks: the Sram's 21978 holds its "on showing again" on grade 1 and its "on a kill"
        /// on grade 2, and put at grade 2 his critical bonus never came.
        /// </summary>
        public static int PassiveGrade(int spellId, int level)
            => GradesSpreadOverLevels(spellId) ? Math.Max(1, HighestGrade(spellId, level)) : 1;

        /// <summary>Whether a spell's grades open at levels of their own, each after the one before.</summary>
        public static bool GradesSpreadOverLevels(int spellId)
        {
            Ensure();
            if (!_grades.TryGetValue(spellId, out var grades) || grades.Count < 2) return false;
            return grades.TryGetValue(1, out int first) && grades.Where(g => g.Key > 1).All(g => g.Value > first);
        }

        /// <summary>The pair a spell belongs to, or null if it belongs to none.</summary>
        public static Pair? PairOf(int spellId)
        {
            Ensure();
            foreach (var pair in _pairsById.Values)
            {
                if (pair.Holds(spellId)) return pair;
            }
            return null;
        }
    }
}
