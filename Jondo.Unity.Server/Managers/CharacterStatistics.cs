using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// A character's lifetime statistics: fights won and lost, knock-outs, time played, damage records.
    /// What <c>.statistics</c> shows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Kept in world.db, in a table of its own created at first use. A row per figure, so a new one
    /// needs no migration; the name begins with "Character", which is what a deletion goes by.
    /// </para>
    /// <code>
    ///   CharacterStatistics (CharacterId, Kind, Key, Value)
    /// </code>
    /// <para>
    /// Only characters in Characters have any: the bots that fight under made-up ids would otherwise
    /// push the next character's id past theirs. Simulated players are left out too.
    /// Monsters beaten and items crafted are not here: CharacterAchievementCounters counts them.
    /// </para>
    /// </remarks>
    public static class CharacterStatistics
    {
        // Key: a FightKind.
        public const string Wins = "Wins", Losses = "Losses", Abandons = "Abandons";
        public const string Streak = "Streak", BestStreak = "BestStreak";
        /// <summary>Times knocked out, whoever won the fight.</summary>
        public const string KnockOuts = "KnockOuts";
        /// <summary>Key: the monster that did it.</summary>
        public const string KnockedOutBy = "KnockedOutBy";
        public const string DamageDealt = "DamageDealt", DamageTaken = "DamageTaken", HealingDone = "HealingDone";
        /// <summary>The biggest single blow. Key: the spell, or the weapon's template (0 bare-handed).</summary>
        public const string SpellHit = "SpellHit", WeaponHit = "WeaponHit";
        public const string SecondsPlayed = "SecondsPlayed", SecondsInFight = "SecondsInFight", LongestFight = "LongestFight";
        public const string FightKamas = "FightKamas";
        public const string Sales = "Sales", SalesKamas = "SalesKamas", Purchases = "Purchases", PurchasesKamas = "PurchasesKamas";
        public const string Harvested = "Harvested", MapsEntered = "MapsEntered", ZaapsTaken = "ZaapsTaken";
        /// <summary>When it was made, in Unix seconds. Characters older than this table have none.</summary>
        public const string CreatedAt = "CreatedAt";

        public enum FightKind { Monsters = 1, Players = 2, Koliseo = 3, Duel = 4, Dream = 5 }

        public enum FightOutcome { Won, Lost, Abandoned }

        /// <summary>One figure to write: added to what there is, or kept only if larger.</summary>
        public readonly record struct Change(string Kind, long Key, long Value, bool Largest = false);

        private static readonly object _tableLock = new object();
        private static volatile bool _tableReady;

        public static void Add(long characterId, string kind, long by = 1, long key = 0)
            => Write(characterId, new[] { new Change(kind, key, by) });

        /// <summary>Writes several figures at once. A failure is logged and never reaches the game.</summary>
        /// <param name="streak">Whether the fight behind them goes on with the run of wins, or ends it.</param>
        public static void Write(long characterId, IEnumerable<Change> changes, bool? streak = null)
        {
            var rows = changes.Where(c => c.Value > 0).ToList();
            if (characterId <= 0 || (rows.Count == 0 && streak == null)) return;
            try
            {
                EnsureTable();
                using var connection = Open();
                if (!Counts(connection, characterId)) return;
                using var transaction = connection.BeginTransaction();
                foreach (var row in rows) Upsert(connection, transaction, characterId, row);
                if (streak is { } won) RunOfWins(connection, transaction, characterId, won);
                transaction.Commit();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Statistics] Could not write those of {characterId}: {ex.Message}");
            }
        }

        /// <summary>Every figure of a character, by kind and key.</summary>
        public static Dictionary<(string Kind, long Key), long> Of(long characterId)
        {
            var figures = new Dictionary<(string, long), long>();
            try
            {
                EnsureTable();
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Kind, Key, Value FROM CharacterStatistics WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read()) figures[(reader.GetString(0), reader.GetInt64(1))] = reader.GetInt64(2);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Statistics] Could not read those of {characterId}: {ex.Message}");
            }
            return figures;
        }

        public static string SpellName(long id) => Name("Spells", id);
        public static string MonsterName(long id) => Name("Monsters", id);

        public static string ItemName(long id)
            => Scalar("SELECT t.Text FROM ItemTemplates i JOIN Translations t " +
                      "ON t.Key = CAST(json_extract(i.Data, '$.nameId') AS TEXT) WHERE i.Id = $id;", id) ?? $"#{id}";

        private static string Name(string table, long id)
            => Scalar($"SELECT t.Text FROM {table} n JOIN Translations t ON t.Key = CAST(n.NameId AS TEXT) WHERE n.Id = $id;", id)
               ?? $"#{id}";

        private static string? Scalar(string sql, long id)
        {
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.Parameters.AddWithValue("$id", id);
                return command.ExecuteScalar() is string { Length: > 0 } name ? name : null;
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[Statistics] Could not read the name of {id}: {ex.Message}");
                return null;
            }
        }

        private static bool Counts(SqliteConnection connection, long characterId)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT AccountId FROM Characters WHERE Id = $c;";
            command.Parameters.AddWithValue("$c", characterId);
            return command.ExecuteScalar() is long account && !Bots.SimulatedPlayers.IsSimulated(account);
        }

        private static void Upsert(SqliteConnection connection, SqliteTransaction transaction, long characterId, Change row)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                "INSERT INTO CharacterStatistics (CharacterId, Kind, Key, Value) VALUES ($c, $k, $key, $v) " +
                "ON CONFLICT(CharacterId, Kind, Key) DO UPDATE SET Value = " +
                (row.Largest ? "MAX(Value, excluded.Value);" : "Value + excluded.Value;");
            command.Parameters.AddWithValue("$c", characterId);
            command.Parameters.AddWithValue("$k", row.Kind);
            command.Parameters.AddWithValue("$key", row.Key);
            command.Parameters.AddWithValue("$v", row.Value);
            command.ExecuteNonQuery();
        }

        private static void RunOfWins(SqliteConnection connection, SqliteTransaction transaction, long characterId, bool won)
        {
            if (won) Upsert(connection, transaction, characterId, new Change(Streak, 0, 1));
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = won
                ? "INSERT INTO CharacterStatistics (CharacterId, Kind, Key, Value) " +
                  $"SELECT CharacterId, '{BestStreak}', 0, Value FROM CharacterStatistics " +
                  $"WHERE CharacterId = $c AND Kind = '{Streak}' AND Key = 0 " +
                  "ON CONFLICT(CharacterId, Kind, Key) DO UPDATE SET Value = MAX(Value, excluded.Value);"
                : $"DELETE FROM CharacterStatistics WHERE CharacterId = $c AND Kind = '{Streak}';";
            command.Parameters.AddWithValue("$c", characterId);
            command.ExecuteNonQuery();
        }

        private static void EnsureTable()
        {
            if (_tableReady) return;
            lock (_tableLock)
            {
                if (_tableReady) return;
                using var connection = Open();
                using var create = connection.CreateCommand();
                create.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterStatistics (
                        CharacterId INTEGER NOT NULL,
                        Kind        TEXT    NOT NULL,
                        Key         INTEGER NOT NULL,
                        Value       INTEGER NOT NULL,
                        PRIMARY KEY (CharacterId, Kind, Key)
                    );";
                create.ExecuteNonQuery();
                _tableReady = true;
            }
        }

        private static SqliteConnection Open()
        {
            var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            return connection;
        }
    }
}
