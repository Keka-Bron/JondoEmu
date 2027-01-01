using System.Text.Json.Nodes;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Items;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server;

/// <summary>
/// Brings the Wakfu players out of the world of a Dofus version, where they used to be kept, into a database of
/// their own that every version opens. Each version had its own, so the same account may have characters in two:
/// the second to come is added to the first, with other numbers. What it was brought from is left as it was.
/// </summary>
public static class WakfuMove
{
    private const string Characters = "WakfuCharacters", Moved = "WakfuMoved";

    /// <summary>Tables of the characters alone, by the column that says whose the row is.</summary>
    private static readonly (string Table, string Whose)[] OfCharacters =
    [
        ("WakfuPlayed", "Character"), ("WakfuBuilds", "Owner"), ("WakfuTraits", "Character"), ("WakfuQuests", "Owner"),
        ("WakfuShortcuts", "Character"), ("WakfuGobgobs", "Character"), ("WakfuHavenBags", "Owner"), ("WakfuPresetsInUse", "Character"),
        ("WakfuPrizes", "Character"), ("WakfuMerits", "Character"), ("WakfuOrbs", "Character"), ("WakfuCitizens", "Character"), ("WakfuSeasonAwards", "Character"),
    ];

    /// <summary>Tables of the accounts, where what is already there stays.</summary>
    private static readonly string[] OfAccounts =
        ["WakfuCrafts", "WakfuArtisans", "WakfuCraftFees", "WakfuChestTabs", "WakfuContacts", "WakfuContactNotes", "WakfuLessons", "WakfuUnseen", "WakfuPresets", "WakfuPacts", "WakfuSecured", "WakfuRanches"];

    /// <returns>How many characters came; none when that world had been brought before or had nobody.</returns>
    public static int Bring(string fromConnection, string toConnection)
    {
        using SqliteConnection from = Open(fromConnection), to = Open(toConnection);
        if (!Tables(from).Contains(Characters) || Number(from, $"SELECT COUNT(*) FROM {Characters}") == 0)
            return 0;

        // Written there before anything is brought: with it, a world is known wherever its folder goes.
        Run(from, $"CREATE TABLE IF NOT EXISTS {Moved} (World TEXT PRIMARY KEY)");
        Run(from, $"INSERT INTO {Moved} SELECT $0 WHERE NOT EXISTS (SELECT 1 FROM {Moved})", Guid.NewGuid().ToString("N"));
        string world = Rows(from, $"SELECT World FROM {Moved}").Select(row => (string)row["World"]!).First();

        using SqliteTransaction all = to.BeginTransaction();
        Run(to, $"CREATE TABLE IF NOT EXISTS {Moved} (World TEXT PRIMARY KEY)");
        if (Number(to, $"SELECT COUNT(*) FROM {Moved} WHERE World = $0", world) > 0)
            return 0;
        bool alone = !Tables(to).Contains(Characters) || Number(to, $"SELECT COUNT(*) FROM {Characters} WHERE AccountId < {SimulatedAccounts.First}") == 0;
        int came = alone ? CopyAll(from, to) : new Joining(from, to).Run();
        Run(to, $"INSERT INTO {Moved} VALUES ($0)", world);
        all.Commit();
        return came;
    }

    /// <summary>Nobody is there yet: everything goes as it is, politics and guilds too.</summary>
    private static int CopyAll(SqliteConnection from, SqliteConnection to)
    {
        foreach (string table in Tables(from).Where(table => table != Moved))
        {
            Run(to, $"DROP TABLE IF EXISTS {table}");
            Run(to, (string)Rows(from, $"SELECT sql FROM sqlite_master WHERE name = '{table}'").Single()["sql"]!);
            foreach (Dictionary<string, object?> row in Rows(from, $"SELECT * FROM {table}"))
                Insert(to, table, row, "INSERT");
        }

        if (Number(from, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_sequence'") > 0)
            foreach (Dictionary<string, object?> row in Rows(from, "SELECT name, seq FROM sqlite_sequence WHERE name LIKE 'Wakfu%'"))
            {
                Run(to, "DELETE FROM sqlite_sequence WHERE name = $0", row["name"]);
                Run(to, "INSERT INTO sqlite_sequence (name, seq) VALUES ($0, $1)", row["name"], row["seq"]);
            }

        return (int)Number(to, $"SELECT COUNT(*) FROM {Characters} WHERE AccountId < {SimulatedAccounts.First}");
    }

    /// <summary>
    /// The players of a world added to those of another: characters, what they carry, what they have done and what
    /// their account has. Not its guilds, politics, market, dungeon records nor simulated players.
    /// </summary>
    private sealed class Joining(SqliteConnection from, SqliteConnection to)
    {
        private readonly HashSet<string> _there = [.. Tables(from)], _here = [.. Tables(to)];
        private readonly Dictionary<long, long> _characters = [], _companions = [], _firstOf = [];

        /// <summary>What is added to the numbers of the things, clear too of those that are put in ranches and bags.</summary>
        private readonly long _uids = Clear + Number(to, "SELECT COALESCE(MAX(Uid), 0) FROM WakfuItems WHERE Uid < 1000000000000");
        private const long Clear = 1_000_000;

        public int Run()
        {
            foreach (Dictionary<string, object?> row in Rows(from, $"SELECT * FROM {Characters} WHERE AccountId < {SimulatedAccounts.First} ORDER BY SortOrder, Id"))
            {
                long before = (long)row["Id"]!;
                row.Remove("Id");
                row["Name"] = FreeName((string)row["Name"]!);
                _characters[before] = Insert(to, Characters, row, "INSERT");
                _firstOf.TryAdd((long)row["AccountId"]!, _characters[before]);
            }

            foreach (Dictionary<string, object?> row in Both("WakfuCompanions"))
            {
                long before = (long)row["Uid"]!;
                row.Remove("Uid");
                _companions[before] = Insert(to, "WakfuCompanions", row, "INSERT");
            }

            foreach (Dictionary<string, object?> row in Both("WakfuItems"))
                Bring(row);
            foreach ((string table, string whose) in OfCharacters)
                foreach (Dictionary<string, object?> row in Both(table))
                    if (_characters.TryGetValue((long)row[whose]!, out long now))
                    {
                        row[whose] = now;
                        Renumber(table, row, now);
                        Insert(to, table, row, "INSERT OR REPLACE");
                    }

            foreach (Dictionary<string, object?> row in Both("WakfuPurses"))
                Execute("INSERT INTO WakfuPurses (AccountId, Kamas) VALUES ($0, $1) ON CONFLICT (AccountId) DO UPDATE SET Kamas = Kamas + $1", row["AccountId"], row["Kamas"]);
            foreach (Dictionary<string, object?> row in Both("WakfuCrafts"))
                Execute("INSERT INTO WakfuCrafts (Account, Craft, Experience) VALUES ($0, $1, $2) ON CONFLICT (Account, Craft) DO UPDATE SET Experience = MAX(Experience, $2)", row["Account"], row["Craft"], row["Experience"]);
            foreach (string table in OfAccounts)
                foreach (Dictionary<string, object?> row in Both(table))
                {
                    Renumber(table, row, 0);
                    Insert(to, table, row, "INSERT OR IGNORE");
                }

            foreach (Dictionary<string, object?> row in Both("WakfuFurniture"))
            {
                if ((long)row["World"]! == HavenBag.World)
                {
                    if (!_characters.TryGetValue(-(long)row["Copy"]!, out long owner))
                        continue;
                    row["Copy"] = HavenBag.CopyOf(owner);
                }

                row["Data"] = Shifted((string)row["Data"]!);
                Insert(to, "WakfuFurniture", row, "INSERT OR IGNORE");
            }

            return _characters.Count;
        }

        /// <summary>What both know of a table; one of an older server may lack it, or some of its columns.</summary>
        private List<Dictionary<string, object?>> Both(string table)
        {
            if (!_there.Contains(table) || !_here.Contains(table))
                return [];
            string columns = string.Join(", ", Columns(from, table).Intersect(Columns(to, table), StringComparer.OrdinalIgnoreCase));
            return [.. Rows(from, $"SELECT {columns} FROM {table}")];
        }

        private static List<string> Columns(SqliteConnection db, string table) =>
            [.. Rows(db, $"SELECT name FROM pragma_table_info('{table}')").Select(row => (string)row["name"]!)];

        /// <summary>An item to whose it is now. What finds its place in the chest of the account taken waits for a character.</summary>
        private void Bring(Dictionary<string, object?> item)
        {
            long owner = (long)item["Owner"]!, bag = (long)item["Bag"]!;
            item["Uid"] = (long)item["Uid"]! + _uids;
            if (_characters.TryGetValue(owner, out long character))
            {
                item["Owner"] = character;
                if (bag > 0)
                    item["Bag"] = bag + _uids;
            }
            else if (_companions.TryGetValue(-owner, out long companion))
                item["Owner"] = -companion;
            else if (_firstOf.TryGetValue(-owner, out long first))
            {
                if (Number(to, "SELECT COUNT(*) FROM WakfuItems WHERE Owner = $0 AND Bag = $1 AND Place = $2", owner, bag, item["Place"]) > 0)
                    (item["Owner"], item["Bag"], item["Place"]) = (first, OwnedItem.Pending, 0L);
            }
            else if (!_firstOf.Keys.Any(account => OwnedItem.OwnerOfShared(account) == owner)
                || Number(to, "SELECT COUNT(*) FROM WakfuItems WHERE Owner = $0 AND Kind = $1", owner, item["Kind"]) > 0)
                return;

            Insert(to, "WakfuItems", item, "INSERT");
        }

        /// <summary>The numbers that a row carries inside.</summary>
        private void Renumber(string table, Dictionary<string, object?> row, long owner)
        {
            switch (table)
            {
                case "WakfuPrizes":
                    row.Remove("Id");
                    break;
                case "WakfuBuilds":
                    row["Worn"] = string.Join(',', ((string)row["Worn"]!).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split(':'))
                        .Select(pair => $"{pair[0]}:{Shifted(long.Parse(pair[1]))}"));
                    break;
                case "WakfuShortcuts":
                    row["Uid"] = Shifted((long)row["Uid"]!);
                    break;
                case "WakfuHavenBags" or "WakfuMerits":
                    string column = table == "WakfuMerits" ? "Record" : "Data";
                    JsonNode data = JsonNode.Parse((string)row[column]!)!;
                    data[table == "WakfuMerits" ? "Character" : "Owner"] = owner;
                    row[column] = data.ToJsonString();
                    break;
                case "WakfuRanches":
                    row["Data"] = Shifted((string)row["Data"]!);
                    break;
            }
        }

        private long Shifted(long uid) => uid > 0 ? uid + _uids : uid;

        /// <summary>Data with the number of each thing in it as they are now.</summary>
        private string Shifted(string data)
        {
            JsonNode all = JsonNode.Parse(data)!;
            Shift(all);
            return all.ToJsonString();
        }

        private void Shift(JsonNode? node)
        {
            switch (node)
            {
                case JsonArray many:
                    foreach (JsonNode? each in many)
                        Shift(each);
                    break;
                case JsonObject one:
                    if (one["Uid"] is JsonValue uid)
                        one["Uid"] = Shifted(uid.GetValue<long>());
                    foreach (JsonNode? each in one.Select(pair => pair.Value).ToList())
                        Shift(each);
                    break;
            }
        }

        /// <summary>A name is of one only, and has no digits: Name, Name-b, Name-c.</summary>
        private string FreeName(string name)
        {
            string free = name;
            for (char last = 'b'; Number(to, $"SELECT COUNT(*) FROM {Characters} WHERE Name = $0", free) > 0; last++)
                free = $"{name}-{last}";
            return free;
        }

        private void Execute(string sql, params object?[] values) => WakfuMove.Run(to, sql, values);
    }

    private static SqliteConnection Open(string connection)
    {
        SqliteConnection db = WakfuDatabase.Open(connection);
        return db;
    }

    private static List<string> Tables(SqliteConnection db) =>
        [.. Rows(db, "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'Wakfu%'").Select(row => (string)row["name"]!)];

    private static IEnumerable<Dictionary<string, object?>> Rows(SqliteConnection db, string sql)
    {
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader row = command.ExecuteReader();
        while (row.Read())
            yield return Enumerable.Range(0, row.FieldCount).ToDictionary(row.GetName, at => row.IsDBNull(at) ? null : row.GetValue(at), StringComparer.OrdinalIgnoreCase);
    }

    /// <returns>The number of the row.</returns>
    private static long Insert(SqliteConnection db, string table, Dictionary<string, object?> row, string how)
    {
        string[] columns = [.. row.Keys];
        Run(db, $"{how} INTO {table} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", columns.Select((_, at) => $"${at}"))})", [.. row.Values]);
        return Number(db, "SELECT last_insert_rowid()");
    }

    private static long Number(SqliteConnection db, string sql, params object?[] values)
    {
        using SqliteCommand command = Command(db, sql, values);
        return command.ExecuteScalar() is long number ? number : 0;
    }

    private static void Run(SqliteConnection db, string sql, params object?[] values)
    {
        using SqliteCommand command = Command(db, sql, values);
        command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, object?[] values)
    {
        SqliteCommand command = db.CreateCommand();
        command.CommandText = sql;
        for (int at = 0; at < values.Length; at++)
            command.Parameters.AddWithValue($"${at}", values[at] ?? DBNull.Value);
        return command;
    }
}
