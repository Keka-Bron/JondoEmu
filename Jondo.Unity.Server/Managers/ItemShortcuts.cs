using System;
using System.Collections.Generic;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>The general bar. All profiles persist its slots in the original CharacterItemShortcuts format.</summary>
    public static class ItemShortcuts
    {
        private static readonly object _gate = new object();
        private static volatile bool _tableReady;

        /// <summary>Strict ordered read: a failed query or invalid row must not advertise an empty or partial bar.</summary>
        public static SortedDictionary<int, Shortcut> Of(long characterId)
        {
            var slots = new SortedDictionary<int, Shortcut>();
            if (characterId <= 0) return slots;
            EnsureTable();
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Slot, Shortcut FROM CharacterItemShortcuts WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", characterId);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                int slot = reader.GetInt32(0);
                var shortcut = ShortcutStorageCodec.Decode((byte[])reader.GetValue(1));
                if (slot != shortcut.SlotId) throw new GameConversionException($"Stored shortcut slot {shortcut.SlotId} differs from row slot {slot}.");
                slots.Add(slot, shortcut);
            }
            return slots;
        }

        /// <summary>Keeps a shortcut in its slot, the one it says.</summary>
        public static void Put(long characterId, Shortcut shortcut)
        {
            if (characterId <= 0 || shortcut.SlotId < 0) return;
            Run(characterId, "INSERT OR REPLACE INTO CharacterItemShortcuts (CharacterId, Slot, Shortcut) VALUES ($c, $s, $b);",
                ("$s", shortcut.SlotId), ("$b", ShortcutStorageCodec.Encode(shortcut)));
        }

        /// <summary>Empties a slot.</summary>
        public static void Remove(long characterId, int slot)
            => Run(characterId, "DELETE FROM CharacterItemShortcuts WHERE CharacterId = $c AND Slot = $s;", ("$s", slot));

        /// <summary>Swaps two slots, either may be empty. What each ends up holding, or null for empty.</summary>
        public static (Shortcut? First, Shortcut? Second) Swap(long characterId, int first, int second)
        {
            var slots = Of(characterId);
            slots.TryGetValue(first, out var atFirst);
            slots.TryGetValue(second, out var atSecond);
            Remove(characterId, first);
            Remove(characterId, second);
            if (atSecond != null) Put(characterId, atSecond = atSecond with { SlotId = first });
            if (atFirst != null) Put(characterId, atFirst = atFirst with { SlotId = second });
            return (atSecond, atFirst);
        }

        /// <summary>Forgets a character's bar, for the tests.</summary>
        internal static void Forget(long characterId)
            => Run(characterId, "DELETE FROM CharacterItemShortcuts WHERE CharacterId = $c;");

        private static void Run(long characterId, string sql, params (string Name, object Value)[] parameters)
        {
            try
            {
                EnsureTable();
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.Parameters.AddWithValue("$c", characterId);
                foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Item bar] Could not write {characterId}'s bar: {ex.Message}");
            }
        }

        private static void EnsureTable()
        {
            if (_tableReady) return;
            lock (_gate)
            {
                if (_tableReady) return;
                using var connection = Open();
                using var create = connection.CreateCommand();
                create.CommandText = "CREATE TABLE IF NOT EXISTS CharacterItemShortcuts (" +
                                     "CharacterId INTEGER NOT NULL, Slot INTEGER NOT NULL, Shortcut BLOB NOT NULL, " +
                                     "PRIMARY KEY (CharacterId, Slot));";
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
