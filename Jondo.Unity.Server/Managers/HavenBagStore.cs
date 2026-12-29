using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What the haven bag keeps from one session to another: the chosen theme, the furniture that has been
    /// placed and what is inside the chest.
    ///
    /// The theme and the furniture are per character; the chest is the account's on that server. Furniture is stored per theme, because each one has its own
    /// room and its own cells: switching theme and coming back has to give back the room just as it
    /// was left.
    ///
    /// The chest stores items just like CharacterItems, with their uid, their quantity and their effects, so
    /// that an item stored and taken out comes back identical. What goes into the chest is DELETED from the
    /// inventory and vice versa: an item is in one place or the other, never in both.
    ///
    /// Moving items in and out is <see cref="StorageStacks"/>'s, as for every other storage: a
    /// stack changes uid when it changes side, and the highest uid in the chest is kept out of the
    /// uid dispenser's way at start, so it is never handed out again after a restart.
    /// </summary>
    public static class HavenBagStore
    {
        public sealed class Furniture
        {
            public int Cell { get; init; }
            public long TypeId { get; init; }
            public int Orientation { get; init; }
        }

        public sealed class StoredItem
        {
            public long Uid { get; init; }
            public int Gid { get; init; }
            public int Quantity { get; init; }
            public string Effects { get; init; } = "";
        }

        public static void Initialize()
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = @"
                    CREATE TABLE IF NOT EXISTS HavenBag (
                        CharacterId INTEGER PRIMARY KEY,
                        ThemeId     INTEGER NOT NULL DEFAULT 1);

                    CREATE TABLE IF NOT EXISTS HavenBagFurniture (
                        CharacterId INTEGER NOT NULL,
                        ThemeId     INTEGER NOT NULL,
                        Cell        INTEGER NOT NULL,
                        TypeId      INTEGER NOT NULL,
                        Orientation INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (CharacterId, ThemeId, Cell));

                    CREATE TABLE IF NOT EXISTS HavenBagChest (
                        Uid         INTEGER PRIMARY KEY,
                        CharacterId INTEGER NOT NULL,
                        Gid         INTEGER NOT NULL,
                        Quantity    INTEGER NOT NULL DEFAULT 1,
                        Effects     TEXT);

                    CREATE TABLE IF NOT EXISTS HavenBagRooms (
                        CharacterId INTEGER NOT NULL,
                        RoomId      INTEGER NOT NULL,
                        ThemeId     INTEGER NOT NULL,
                        PRIMARY KEY (CharacterId, RoomId));";
                command.ExecuteNonQuery();

                // The room one is in, beside the theme of the bag's first days, and where one came in
                // from: kept across sessions, or whoever logged in inside left to the starting point.
                foreach (var (column, type) in new[] { ("RoomId", "INTEGER NOT NULL DEFAULT 0"),
                                                       ("EntryMapId", "INTEGER NOT NULL DEFAULT 0"),
                                                       ("EntryCell", "INTEGER NOT NULL DEFAULT 0"),
                                                       ("Shared", "INTEGER NOT NULL DEFAULT 0") })
                {
                    var columns = connection.CreateCommand();
                    columns.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('HavenBag') WHERE name = '{column}';";
                    if (Convert.ToInt64(columns.ExecuteScalar()) != 0) continue;
                    var add = connection.CreateCommand();
                    add.CommandText = $"ALTER TABLE HavenBag ADD COLUMN {column} {type};";
                    add.ExecuteNonQuery();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not create the tables: {ex.Message}");
            }

            // The chest's uids above the dispenser, as the bank's: see StorageStacks.EnsureTables.
            StorageStacks.EnsureTables();
        }

        // ─── The rooms ──────────────────────────────────────────────────────────

        /// <summary>
        /// This account's unlocked rooms, each character keeping its own theme and decoration. The
        /// missing ones are made on reading: room 0 in the theme the bag had before it had rooms,
        /// the others in the usual one.
        /// </summary>
        public static List<(int Room, int Theme)> RoomsOf(long characterId)
        {
            var rooms = new SortedDictionary<int, int>();
            int roomCount = HavenBagAccess.RoomsFor(characterId);
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();

                var read = connection.CreateCommand();
                read.CommandText = "SELECT RoomId, ThemeId FROM HavenBagRooms WHERE CharacterId = $id;";
                read.Parameters.AddWithValue("$id", characterId);
                using (var reader = read.ExecuteReader())
                {
                    while (reader.Read()) rooms[reader.GetInt32(0)] = reader.GetInt32(1);
                }

                for (int room = 0; room < roomCount; room++)
                {
                    if (rooms.ContainsKey(room)) continue;
                    rooms[room] = room == 0 ? ThemeOf(characterId) : Merkasako.DefaultTheme;
                    var write = connection.CreateCommand();
                    write.CommandText = "INSERT OR IGNORE INTO HavenBagRooms (CharacterId, RoomId, ThemeId) VALUES ($id, $r, $t);";
                    write.Parameters.AddWithValue("$id", characterId);
                    write.Parameters.AddWithValue("$r", room);
                    write.Parameters.AddWithValue("$t", rooms[room]);
                    write.ExecuteNonQuery();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read the rooms: {ex.Message}");
            }

            var list = new List<(int, int)>();
            foreach (var pair in rooms)
                if (pair.Key >= 0 && pair.Key < roomCount) list.Add((pair.Key, pair.Value));
            return list;
        }

        /// <summary>The theme of one of this character's rooms.</summary>
        public static int ThemeOfRoom(long characterId, int room)
        {
            foreach (var (r, theme) in RoomsOf(characterId))
                if (r == room) return theme;
            return Merkasako.DefaultTheme;
        }

        public static void SetRoomTheme(long characterId, int room, int theme)
        {
            RoomsOf(characterId);
            Execute("UPDATE HavenBagRooms SET ThemeId = $t WHERE CharacterId = $id AND RoomId = $r;",
                    ("$id", characterId), ("$r", room), ("$t", theme));
        }

        /// <summary>The room this character was in last, which the bag opens on.</summary>
        public static int CurrentRoom(long characterId)
        {
            int roomCount = HavenBagAccess.RoomsFor(characterId);
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT RoomId FROM HavenBag WHERE CharacterId = $id;";
                command.Parameters.AddWithValue("$id", characterId);
                if (command.ExecuteScalar() is long room && room >= 0 && room < roomCount) return (int)room;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read the room: {ex.Message}");
            }
            return 0;
        }

        /// <summary>Where this character came into the bag from, or (0, 0) when it is not known.</summary>
        public static (long MapId, int Cell) EntryOf(long characterId)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT EntryMapId, EntryCell FROM HavenBag WHERE CharacterId = $id;";
                command.Parameters.AddWithValue("$id", characterId);
                using var reader = command.ExecuteReader();
                if (reader.Read()) return (reader.GetInt64(0), reader.GetInt32(1));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read where it came in from: {ex.Message}");
            }
            return (0, 0);
        }

        public static void SetEntry(long characterId, long mapId, int cell)
            => Execute("INSERT INTO HavenBag (CharacterId, EntryMapId, EntryCell) VALUES ($id, $m, $c) " +
                       "ON CONFLICT(CharacterId) DO UPDATE SET EntryMapId = $m, EntryCell = $c;",
                       ("$id", characterId), ("$m", mapId), ("$c", cell));

        // ─── Who may come in ────────────────────────────────────────────────────

        /// <summary>The bag open to the owner's mutual friends: bit 1 of the jau/jaz.</summary>
        public const int SharedWithFriends = 1;

        /// <summary>The bag open to the owner's guild: bit 2.</summary>
        public const int SharedWithGuild = 2;

        /// <summary>
        /// Whom the bag is open to (HavenbagManagerUI.ChangeShare: friends + 2 × guild), as the menu
        /// last left it; 0, nobody, at first.
        /// </summary>
        public static int SharedOf(long characterId)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Shared FROM HavenBag WHERE CharacterId = $id;";
                command.Parameters.AddWithValue("$id", characterId);
                return command.ExecuteScalar() is long shared ? (int)shared : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read whom the bag is open to: {ex.Message}");
                return 0;
            }
        }

        public static void SetShared(long characterId, int shared)
            => Execute("INSERT INTO HavenBag (CharacterId, Shared) VALUES ($id, $s) " +
                       "ON CONFLICT(CharacterId) DO UPDATE SET Shared = $s;",
                       ("$id", characterId), ("$s", shared & (SharedWithFriends | SharedWithGuild)));

        public static void SetCurrentRoom(long characterId, int room)
            => Execute("INSERT INTO HavenBag (CharacterId, RoomId) VALUES ($id, $r) " +
                       "ON CONFLICT(CharacterId) DO UPDATE SET RoomId = $r;",
                       ("$id", characterId), ("$r", room));

        private static void Execute(string sql, params (string Name, object Value)[] parameters)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = sql;
                foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not write: {ex.Message}");
            }
        }

        // ─── The theme ──────────────────────────────────────────────────────────

        public static int ThemeOf(long characterId)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT ThemeId FROM HavenBag WHERE CharacterId = $id;";
                command.Parameters.AddWithValue("$id", characterId);
                if (command.ExecuteScalar() is long theme) return (int)theme;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read the theme: {ex.Message}");
            }
            return Merkasako.DefaultTheme;
        }

        public static void SaveTheme(long characterId, int theme)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "INSERT INTO HavenBag (CharacterId, ThemeId) VALUES ($id, $t) " +
                                      "ON CONFLICT(CharacterId) DO UPDATE SET ThemeId = $t;";
                command.Parameters.AddWithValue("$id", characterId);
                command.Parameters.AddWithValue("$t", theme);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not save the theme: {ex.Message}");
            }
        }

        // ─── The furniture ──────────────────────────────────────────────────────

        public static List<Furniture> FurnitureOf(long characterId, int theme)
        {
            var salida = new List<Furniture>();
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT Cell, TypeId, Orientation FROM HavenBagFurniture " +
                                      "WHERE CharacterId = $id AND ThemeId = $t ORDER BY Cell;";
                command.Parameters.AddWithValue("$id", characterId);
                command.Parameters.AddWithValue("$t", theme);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    salida.Add(new Furniture
                    {
                        Cell = reader.GetInt32(0),
                        TypeId = reader.GetInt64(1),
                        Orientation = reader.GetInt32(2),
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read the furniture: {ex.Message}");
            }
            return salida;
        }

        /// <summary>
        /// Stores the whole room. The client ALWAYS sends the complete list on accepting, not
        /// the differences, so whatever that theme had is deleted and the new one written: if
        /// not, a removed piece of furniture would never go away.
        /// </summary>
        public static void SaveFurniture(long characterId, int theme, IEnumerable<Furniture> pieces)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var transaction = connection.BeginTransaction();

                var borrar = connection.CreateCommand();
                borrar.CommandText = "DELETE FROM HavenBagFurniture WHERE CharacterId = $id AND ThemeId = $t;";
                borrar.Parameters.AddWithValue("$id", characterId);
                borrar.Parameters.AddWithValue("$t", theme);
                borrar.ExecuteNonQuery();

                foreach (var piece in pieces)
                {
                    var insertar = connection.CreateCommand();
                    insertar.CommandText = "INSERT OR REPLACE INTO HavenBagFurniture " +
                                           "(CharacterId, ThemeId, Cell, TypeId, Orientation) " +
                                           "VALUES ($id, $t, $c, $f, $o);";
                    insertar.Parameters.AddWithValue("$id", characterId);
                    insertar.Parameters.AddWithValue("$t", theme);
                    insertar.Parameters.AddWithValue("$c", piece.Cell);
                    insertar.Parameters.AddWithValue("$f", piece.TypeId);
                    insertar.Parameters.AddWithValue("$o", piece.Orientation);
                    insertar.ExecuteNonQuery();
                }

                transaction.Commit();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not save the furniture: {ex.Message}");
            }
        }

        // ─── The chest ──────────────────────────────────────────────────────────

        /// <summary>What is in the chest of this character's account, oldest uid first.</summary>
        public static List<StoredItem> ChestOf(long characterId)
            => StorageStacks.ItemsOf(StorageStacks.HavenBag(characterId));

        /// <summary>An inventory item, read just like the chest's.</summary>
        public static StoredItem? FromInventory(long characterId, long uid)
        {
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT Gid, Quantity, Effects FROM CharacterItems " +
                                      "WHERE Uid = $uid AND CharacterId = $id;";
                command.Parameters.AddWithValue("$uid", uid);
                command.Parameters.AddWithValue("$id", characterId);

                using var reader = command.ExecuteReader();
                if (!reader.Read()) return null;

                return new StoredItem
                {
                    Uid = uid,
                    Gid = reader.GetInt32(0),
                    Quantity = reader.IsDBNull(1) ? 1 : reader.GetInt32(1),
                    Effects = reader.IsDBNull(2) ? "" : reader.GetString(2),
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Merkasako] Could not read item {uid}: {ex.Message}");
                return null;
            }
        }
    }
}
