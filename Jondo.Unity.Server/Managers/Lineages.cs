using Jondo.Unity.Launcher;
using Microsoft.Data.Sqlite;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The lineages a Beliade picks from (client 3.8): what each one is, out of the client's table
    /// (datos/breed_lineages.json), and which one each character follows with what each has earned.
    /// </summary>
    /// <remarks>
    /// "Chaque lignée dispose de sa propre progression, du niveau 1 au niveau 6. C'est la lignée active
    /// au moment du combat remporté qui obtient de l'expérience" (Dofus pour les noobs). The first
    /// level gives the belaura, cast at the start of the fight; the second a spell, which the next ones
    /// make cheaper and shorter to wait for. A client without lineages (3.6) has an empty table, and
    /// then no class has any and nothing of this is ever sent or stored.
    /// </remarks>
    public static class Lineages
    {
        /// <param name="Kept">Held at the levels above too; otherwise the next level's takes its place.</param>
        /// <param name="Starting">Cast at the start of the fight instead of being one to cast.</param>
        public sealed record SpellAt(int Level, int Spell, int Grade, bool Kept, bool Starting);

        /// <param name="Experience">What each level asks for, from the first.</param>
        public sealed record Info(int Id, int Breed, string Name, int MaxLevel, int Bones, int Skin,
            IReadOnlyList<int> Colors, IReadOnlyList<long> Experience, IReadOnlyList<SpellAt> Spells)
        {
            public int LevelAt(long experience)
            {
                int level = 1;
                while (level < MaxLevel && level < Experience.Count && experience >= Experience[level]) level++;
                return level;
            }

            /// <summary>The spells it gives at a level.</summary>
            public IEnumerable<SpellAt> At(int level) => Spells.Where(s => s.Level == level || (s.Kept && s.Level < level));
        }

        /// <summary>The lineage a character follows and what each of them has earned.</summary>
        public sealed record Progress(Info Current, IReadOnlyDictionary<int, long> Experience)
        {
            public long ExperienceOf(int lineage) => Experience.GetValueOrDefault(lineage);
            public int Level => Current.LevelAt(ExperienceOf(Current.Id));
        }

        // ------------------------------------------------------------------------------------------
        // The table
        // ------------------------------------------------------------------------------------------

        private static Dictionary<int, Info> _lineages;
        private static readonly object _lock = new();

        private static IReadOnlyDictionary<int, Info> All
        {
            get
            {
                lock (_lock) return _lineages ??= Load();
            }
        }

        public static Info Of(int lineage) => All.GetValueOrDefault(lineage);

        /// <summary>A class's lineages, none for nearly all of them.</summary>
        public static IReadOnlyList<Info> OfBreed(int breed) => All.Values.Where(l => l.Breed == breed).OrderBy(l => l.Id).ToList();

        /// <summary>Every spell a lineage gives, for telling the players' spells from the monsters'.</summary>
        public static IEnumerable<int> EverySpell => All.Values.SelectMany(l => l.Spells).Select(s => s.Spell).Distinct();

        private static Dictionary<int, Info> Load()
        {
            var lineages = new Dictionary<int, Info>();
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.BreedLineagesJson));
                foreach (var entry in doc.RootElement.EnumerateObject())
                {
                    var row = entry.Value;
                    var (bones, skin) = Look(row.GetProperty("look").GetString());
                    var info = new Info(int.Parse(entry.Name), row.GetProperty("breed").GetInt32(), row.GetProperty("name").GetString(),
                        row.GetProperty("maxLevel").GetInt32(), bones, skin, Colors(row.GetProperty("colors").GetString()),
                        row.GetProperty("experience").EnumerateArray().Select(x => x.GetInt64()).ToArray(),
                        row.GetProperty("spells").EnumerateArray().Select(s => new SpellAt(
                            s.GetProperty("level").GetInt32(), s.GetProperty("spell").GetInt32(), s.GetProperty("grade").GetInt32(),
                            s.GetProperty("kept").GetInt32() != 0, s.GetProperty("starting").GetInt32() != 0)).ToArray());
                    lineages[info.Id] = info;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Lineages] Could not read {Path.GetFileName(Paths.BreedLineagesJson)}: {ex.Message}");
            }
            return lineages;
        }

        /// <summary>"15@0={9894|6272}": the bones and the skin of the dragon.</summary>
        private static (int Bones, int Skin) Look(string text)
        {
            int open = text.IndexOf('{'), close = text.IndexOf('}');
            var parts = open >= 0 && close > open ? text[(open + 1)..close].Split('|') : [];
            return (parts.Length > 0 && int.TryParse(parts[0], out int bones) ? bones : 0,
                    parts.Length > 1 && int.TryParse(parts[1], out int skin) ? skin : 0);
        }

        /// <summary>"15=#717e58": the colours by number, packed as a look carries them.</summary>
        private static int[] Colors(string text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(one => one.Split("=#")).Where(pair => pair.Length == 2)
            .Select(pair => (int.Parse(pair[0]) << 24) | int.Parse(pair[1], NumberStyles.HexNumber)).ToArray();

        // ------------------------------------------------------------------------------------------
        // A character's
        // ------------------------------------------------------------------------------------------

        private static readonly ConcurrentDictionary<long, Progress> _known = new();

        /// <summary>The lineage a character follows and what they have all earned, or null for a class without them.</summary>
        public static Progress For(long characterId, int breed)
        {
            var his = OfBreed(breed);
            if (characterId == 0 || his.Count == 0) return null;
            if (_known.TryGetValue(characterId, out var known) && known.Current.Breed == breed) return known;
            return _known[characterId] = Read(characterId, his);
        }

        /// <summary>
        /// The id of the lineage a character follows, what the criterion «BL» compares; 0 for a class
        /// without lineages, and for every class on a client without them (3.6).
        /// </summary>
        public static int FollowedBy(long characterId, int breed) => For(characterId, breed)?.Current?.Id ?? 0;

        /// <summary>The spells a character can cast for his lineage.</summary>
        public static IReadOnlyList<(int Spell, int Grade)> CastableBy(long characterId, int breed)
            => For(characterId, breed) is { } his ? CastableAt(his.Current, his.Level) : [];

        public static IReadOnlyList<(int Spell, int Grade)> CastableAt(Info lineage, int level)
            => lineage.At(level).Where(s => !s.Starting).Select(s => (s.Spell, s.Grade)).ToList();

        /// <summary>What a lineage casts on its own as the fight begins: its belaura.</summary>
        public static IReadOnlyList<(int Spell, int Grade)> StartingAt(Info lineage, int level)
            => lineage.At(level).Where(s => s.Starting).Select(s => (s.Spell, s.Grade)).ToList();

        /// <summary>Changes the lineage a character follows. False for one that is not of his class.</summary>
        public static bool Follow(long characterId, int breed, int lineage)
        {
            var his = For(characterId, breed);
            var wanted = Of(lineage);
            if (his == null || wanted == null || wanted.Breed != breed) return false;
            _known[characterId] = his with { Current = wanted };
            Execute("INSERT INTO CharacterLineages (CharacterId, LineageId, Experience, Followed) VALUES ($c, $l, 0, 1) " +
                    "ON CONFLICT(CharacterId, LineageId) DO UPDATE SET Followed = 1; " +
                    "UPDATE CharacterLineages SET Followed = 0 WHERE CharacterId = $c AND LineageId <> $l;", characterId, lineage, 0);
            return true;
        }

        /// <summary>
        /// Gives the lineage a character follows the experience of a fight, on top of his own and up to
        /// what its last level asks for.
        /// </summary>
        /// <returns>What it had and what it has, or null when there was nothing to earn.</returns>
        public static (Info Lineage, long Before, long After)? Earn(long characterId, int breed, long experience)
        {
            var his = For(characterId, breed);
            if (his == null || experience <= 0 || his.Current.Experience.Count == 0) return null;
            long before = his.ExperienceOf(his.Current.Id);
            long after = Math.Min(before + experience, Math.Max(before, his.Current.Experience[^1]));
            if (after == before) return (his.Current, before, after);
            _known[characterId] = his with { Experience = new Dictionary<int, long>(his.Experience) { [his.Current.Id] = after } };
            Execute("INSERT INTO CharacterLineages (CharacterId, LineageId, Experience, Followed) VALUES ($c, $l, $x, 1) " +
                    "ON CONFLICT(CharacterId, LineageId) DO UPDATE SET Experience = $x;", characterId, his.Current.Id, after);
            return (his.Current, before, after);
        }

        /// <summary>For the tests: forget what was read, so the next read goes to the base.</summary>
        internal static void Forget(long characterId) => _known.TryRemove(characterId, out _);

        private static Progress Read(long characterId, IReadOnlyList<Info> his)
        {
            var experience = new Dictionary<int, long>();
            Info followed = null;
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT LineageId, Experience, Followed FROM CharacterLineages WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var lineage = his.FirstOrDefault(l => l.Id == reader.GetInt32(0));
                    if (lineage == null) continue;
                    experience[lineage.Id] = reader.GetInt64(1);
                    if (reader.GetInt32(2) != 0) followed = lineage;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Lineages] Could not read the lineages of {characterId}: {ex.Message}");
            }
            // One is always followed: a character made before there were lineages, the first.
            return new Progress(followed ?? his[0], experience);
        }

        private static void Execute(string sql, long characterId, int lineage, long experience)
        {
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$l", lineage);
                command.Parameters.AddWithValue("$x", experience);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Lineages] Could not store the lineage of {characterId}: {ex.Message}");
            }
        }

        private static SqliteConnection Open()
        {
            var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            EnsureSchema(connection);
            return connection;
        }

        internal static void EnsureSchema(SqliteConnection connection)
        {
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "PRAGMA table_info(CharacterLineages);";
            var columns = new List<string>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) columns.Add(reader.GetString(1));
            bool legacy = columns.Count > 0 && !columns.Contains("Experience");
            if (legacy)
            {
                command.CommandText = "ALTER TABLE CharacterLineages RENAME TO CharacterLineagesLegacy38;";
                command.ExecuteNonQuery();
            }
            command.CommandText = "CREATE TABLE IF NOT EXISTS CharacterLineages (CharacterId INTEGER NOT NULL, " +
                "LineageId INTEGER NOT NULL, Experience INTEGER NOT NULL DEFAULT 0, Followed INTEGER NOT NULL DEFAULT 0, " +
                "PRIMARY KEY (CharacterId, LineageId));";
            command.ExecuteNonQuery();
            if (legacy)
            {
                command.CommandText = "INSERT INTO CharacterLineages (CharacterId,LineageId,Experience,Followed) " +
                    "SELECT CharacterId,LineageId,0,1 FROM CharacterLineagesLegacy38;";
                command.ExecuteNonQuery();
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='CharacterLineageExperience';";
                if (Convert.ToInt64(command.ExecuteScalar()) > 0)
                {
                    command.CommandText = "INSERT INTO CharacterLineages (CharacterId,LineageId,Experience,Followed) " +
                        "SELECT CharacterId,LineageId,Experience,0 FROM CharacterLineageExperience WHERE 1 " +
                        "ON CONFLICT(CharacterId,LineageId) DO UPDATE SET Experience=excluded.Experience;";
                    command.ExecuteNonQuery();
                }
            }
            transaction.Commit();
        }
    }
}
