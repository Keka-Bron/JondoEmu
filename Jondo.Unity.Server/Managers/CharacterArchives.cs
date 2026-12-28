using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>Only real player deletions create archives, in the same transaction as the deletion.</summary>
internal static class CharacterArchives
{
    internal const int MaximumListed = 500;
    private const int MaximumPayloadBytes = 32 * 1024 * 1024;
    private static readonly Regex Identifier = new(@"^[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant);
    internal sealed record Value(string Kind, string? Text);
    internal sealed record Table(string Name, string[] Columns, List<Value[]> Rows);
    internal sealed record Snapshot(int Format, long CharacterId, long AccountId, int ServerId, List<Table> Tables);
    internal sealed record Metadata(long CharacterId, string Name, int Level, int Breed, int Sex, int ServerId, long DeletedUtc);
    internal sealed record Archive(long CharacterId, long AccountId, int ServerId, string Generation,
        string Name, int Level, int Breed, int Sex, long DeletedUtc, string Hash, string Payload, long? RestoredUtc);

    internal static void EnsureSchema(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // The name deliberately does not start with Character: normal owned-row cleanup must not erase it.
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS DeletedCharacterArchives(
                CharacterId INTEGER PRIMARY KEY,AccountId INTEGER NOT NULL,ServerId INTEGER NOT NULL,
                Generation TEXT NOT NULL,Name TEXT NOT NULL,Level INTEGER NOT NULL,Breed INTEGER NOT NULL,Sex INTEGER NOT NULL,
                DeletedUtc INTEGER NOT NULL,Hash TEXT NOT NULL,Payload TEXT NOT NULL,
                MaximumItemUid INTEGER NOT NULL DEFAULT 0,RestoredUtc INTEGER,RestorationReceiptId TEXT);
            CREATE INDEX IF NOT EXISTS IX_DeletedCharacterArchives_Account ON DeletedCharacterArchives(AccountId,RestoredUtc);
            """;
        command.ExecuteNonQuery();
    }

    internal static void Capture(SqliteConnection connection, SqliteTransaction transaction,
        long characterId, long accountId, IEnumerable<string> ownedTables, DateTimeOffset now)
    {
        EnsureSchema(connection, transaction);
        var tables = new List<Table> { ReadTable(connection, transaction, "Characters", "Id", characterId) };
        var character = tables[0];
        if (character.Rows.Count != 1 || Number(character, "AccountId") != accountId)
            throw new ShopException(403, "character_not_owned");
        int server = checked((int)Number(character, "ServerId", 1));
        foreach (string name in ownedTables.Distinct(StringComparer.Ordinal))
        {
            if (!Owned(name) || !Exists(connection, transaction, name)) continue;
            var table = ReadTable(connection, transaction, name, "CharacterId", characterId);
            if (table.Rows.Count > 0) tables.Add(table);
        }
        var snapshot = new Snapshot(1, characterId, accountId, server, tables);
        string payload = JsonSerializer.Serialize(snapshot);
        if (Encoding.UTF8.GetByteCount(payload) > MaximumPayloadBytes)
            throw new ShopException(409, "restoration_unavailable");
        long highest = tables.SelectMany(t => t.Rows.Select(r => (t, r)))
            .Where(x => Array.IndexOf(x.t.Columns, "Uid") >= 0)
            .Select(x => ParseLong(x.r[Array.IndexOf(x.t.Columns, "Uid")]))
            .Where(uid => uid > 0 && uid <= DatabaseManager.MaxClientItemUid).DefaultIfEmpty().Max();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO DeletedCharacterArchives(CharacterId,AccountId,ServerId,Generation,Name,Level,Breed,Sex,
                DeletedUtc,Hash,Payload,MaximumItemUid)
            VALUES($id,$account,$server,$generation,$name,$level,$breed,$sex,$deleted,$hash,$payload,$maximum)
            ON CONFLICT(CharacterId) DO UPDATE SET AccountId=excluded.AccountId,ServerId=excluded.ServerId,
                Generation=excluded.Generation,Name=excluded.Name,Level=excluded.Level,Breed=excluded.Breed,Sex=excluded.Sex,
                DeletedUtc=excluded.DeletedUtc,Hash=excluded.Hash,Payload=excluded.Payload,
                MaximumItemUid=excluded.MaximumItemUid,RestoredUtc=NULL,RestorationReceiptId=NULL;
            """;
        command.Parameters.AddWithValue("$id", characterId);
        command.Parameters.AddWithValue("$account", accountId);
        command.Parameters.AddWithValue("$server", server);
        command.Parameters.AddWithValue("$generation", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$name", Text(character, "Name"));
        command.Parameters.AddWithValue("$level", Number(character, "Level"));
        command.Parameters.AddWithValue("$breed", Number(character, "Breed"));
        command.Parameters.AddWithValue("$sex", Number(character, "Sex"));
        command.Parameters.AddWithValue("$deleted", now.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$hash", Hash(payload));
        command.Parameters.AddWithValue("$payload", payload);
        command.Parameters.AddWithValue("$maximum", highest);
        command.ExecuteNonQuery();
    }

    internal static IReadOnlyList<Metadata> ListMetadata(SqliteConnection connection, SqliteTransaction? transaction, long account)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CharacterId,Name,Level,Breed,Sex,ServerId,DeletedUtc "
            + "FROM DeletedCharacterArchives WHERE AccountId=$account AND RestoredUtc IS NULL "
            + $"AND {DatabaseManager.NotOf2x} "
            + "ORDER BY DeletedUtc DESC,CharacterId DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$account", account);
        command.Parameters.AddWithValue("$limit", MaximumListed + 1);
        using var reader = command.ExecuteReader();
        var values = new List<Metadata>();
        while (reader.Read()) values.Add(new(reader.GetInt64(0),reader.GetString(1),reader.GetInt32(2),
            reader.GetInt32(3),reader.GetInt32(4),reader.GetInt32(5),reader.GetInt64(6)));
        return values;
    }

    internal static Archive Read(SqliteConnection connection, SqliteTransaction? transaction, long account, long character)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CharacterId,AccountId,ServerId,Generation,Name,Level,Breed,Sex,DeletedUtc,Hash,Payload,RestoredUtc "
            + "FROM DeletedCharacterArchives WHERE AccountId=$account AND CharacterId=$character "
            + $"AND {DatabaseManager.NotOf2x};";
        command.Parameters.AddWithValue("$account", account);
        command.Parameters.AddWithValue("$character", character);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new ShopException(404, "deleted_character_not_found");
        return Row(reader);
    }

    internal static Snapshot Validate(SqliteConnection connection, SqliteTransaction? transaction, Archive archive)
    {
        if (archive.RestoredUtc is not null) throw new ShopException(409, "restoration_unavailable");
        if (archive.Level <= 20) throw new ShopException(409, "restoration_level_too_low");
        if (Encoding.UTF8.GetByteCount(archive.Payload) > MaximumPayloadBytes || Hash(archive.Payload) != archive.Hash)
            throw new ShopException(409, "restoration_unavailable");
        Snapshot snapshot;
        try { snapshot = JsonSerializer.Deserialize<Snapshot>(archive.Payload) ?? throw new JsonException(); }
        catch (JsonException) { throw new ShopException(409, "restoration_unavailable"); }
        if (snapshot.Format != 1 || snapshot.CharacterId != archive.CharacterId || snapshot.AccountId != archive.AccountId
            || snapshot.ServerId != archive.ServerId || snapshot.Tables.Count is < 1 or > 200
            || snapshot.Tables[0].Name != "Characters" || snapshot.Tables[0].Rows.Count != 1
            || Number(snapshot.Tables[0], "Id") != archive.CharacterId
            || Number(snapshot.Tables[0], "AccountId") != archive.AccountId
            || Number(snapshot.Tables[0], "Level") != archive.Level
            || Number(snapshot.Tables[0], "Breed") != archive.Breed
            || Number(snapshot.Tables[0], "Sex") != archive.Sex
            || Text(snapshot.Tables[0], "Name") != archive.Name
            || Number(snapshot.Tables[0], "ServerId", 1) != archive.ServerId
            || snapshot.Tables.Select(t => t.Name).Distinct(StringComparer.Ordinal).Count() != snapshot.Tables.Count)
            throw new ShopException(409, "restoration_unavailable");
        foreach (var table in snapshot.Tables)
        {
            if (table.Name != "Characters" && !Owned(table.Name)) throw new ShopException(409, "restoration_unavailable");
            if (!Exists(connection, transaction, table.Name) || table.Columns.Length == 0
                || table.Columns.Distinct(StringComparer.Ordinal).Count() != table.Columns.Length)
                throw new ShopException(409, "restoration_unavailable");
            var columns = Columns(connection, transaction, table.Name);
            if (table.Columns.Any(c => !Identifier.IsMatch(c) || !columns.Contains(c)))
                throw new ShopException(409, "restoration_unavailable");
            int key = Array.IndexOf(table.Columns, table.Name == "Characters" ? "Id" : "CharacterId");
            if (key < 0 || table.Rows.Any(r => r.Length != table.Columns.Length || ParseLong(r[key]) != archive.CharacterId))
                throw new ShopException(409, "restoration_unavailable");
            using var count = connection.CreateCommand();
            count.Transaction = transaction;
            count.CommandText = $"SELECT COUNT(*) FROM {Quote(table.Name)} WHERE {Quote(table.Columns[key])}=$id;";
            count.Parameters.AddWithValue("$id", archive.CharacterId);
            if (Convert.ToInt64(count.ExecuteScalar()) != 0) throw new ShopException(409, "restoration_unavailable");
        }
        return snapshot;
    }

    internal static void Restore(SqliteConnection connection, SqliteTransaction transaction, Archive archive,
        Snapshot snapshot, string name, string receiptId, DateTimeOffset now)
    {
        using (var defer = connection.CreateCommand())
        { defer.Transaction = transaction; defer.CommandText = "PRAGMA defer_foreign_keys=ON;"; defer.ExecuteNonQuery(); }
        foreach (var table in snapshot.Tables)
        {
            foreach (var row in table.Rows)
            {
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = $"INSERT INTO {Quote(table.Name)} ({string.Join(",", table.Columns.Select(Quote))}) "
                    + $"VALUES ({string.Join(",", Enumerable.Range(0, row.Length).Select(i => "$v" + i))});";
                for (int i = 0; i < row.Length; i++)
                {
                    object value = table.Name == "Characters" && table.Columns[i] == "Name" ? name : Decode(row[i]);
                    insert.Parameters.AddWithValue("$v" + i, value);
                }
                insert.ExecuteNonQuery();
            }
        }
        using var mark = connection.CreateCommand();
        mark.Transaction = transaction;
        mark.CommandText = "UPDATE DeletedCharacterArchives SET RestoredUtc=$now,RestorationReceiptId=$receipt "
            + "WHERE CharacterId=$id AND AccountId=$account AND Generation=$generation AND RestoredUtc IS NULL;";
        mark.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
        mark.Parameters.AddWithValue("$receipt", receiptId);
        mark.Parameters.AddWithValue("$id", archive.CharacterId);
        mark.Parameters.AddWithValue("$account", archive.AccountId);
        mark.Parameters.AddWithValue("$generation", archive.Generation);
        if (mark.ExecuteNonQuery() != 1) throw new ShopException(409, "restoration_unavailable");
    }

    internal static long MaximumReservedUid(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        if (!Exists(connection, transaction, "DeletedCharacterArchives")) return 0;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(MAX(MaximumItemUid),0) FROM DeletedCharacterArchives;";
        return Convert.ToInt64(command.ExecuteScalar());
    }

    internal static void MigrateServer(SqliteConnection connection, SqliteTransaction transaction, int oldId, int newId)
    {
        if (!Exists(connection, transaction, "DeletedCharacterArchives")) return;
        var archives = new List<Archive>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT CharacterId,AccountId,ServerId,Generation,Name,Level,Breed,Sex,DeletedUtc,Hash,Payload,RestoredUtc "
                + "FROM DeletedCharacterArchives WHERE ServerId=$old;";
            read.Parameters.AddWithValue("$old", oldId);
            using var reader = read.ExecuteReader();
            while (reader.Read()) archives.Add(Row(reader));
        }

        bool quotesExist = Exists(connection, transaction, "AccountServiceQuotes");
        foreach (var archive in archives)
        {
            if (Encoding.UTF8.GetByteCount(archive.Payload) > MaximumPayloadBytes || Hash(archive.Payload) != archive.Hash)
                throw new InvalidDataException($"Cannot migrate character archive {archive.CharacterId}: invalid payload hash.");
            var snapshot = JsonSerializer.Deserialize<Snapshot>(archive.Payload)
                ?? throw new InvalidDataException($"Cannot migrate character archive {archive.CharacterId}: empty payload.");
            if (snapshot.Format != 1 || snapshot.CharacterId != archive.CharacterId || snapshot.AccountId != archive.AccountId
                || snapshot.ServerId != oldId || snapshot.Tables.Count == 0 || snapshot.Tables[0].Name != "Characters"
                || snapshot.Tables[0].Rows.Count != 1 || Number(snapshot.Tables[0], "Id") != archive.CharacterId
                || Number(snapshot.Tables[0], "AccountId") != archive.AccountId || Number(snapshot.Tables[0], "ServerId") != oldId)
                throw new InvalidDataException($"Cannot migrate character archive {archive.CharacterId}: inconsistent payload.");

            int column = Array.IndexOf(snapshot.Tables[0].Columns, "ServerId");
            JsonNode payload = JsonNode.Parse(archive.Payload)
                ?? throw new InvalidDataException($"Cannot migrate character archive {archive.CharacterId}: empty payload.");
            payload["ServerId"] = newId;
            payload["Tables"]![0]!["Rows"]![0]![column]!["Text"] = newId.ToString(CultureInfo.InvariantCulture);
            string migrated = payload.ToJsonString();
            if (Encoding.UTF8.GetByteCount(migrated) > MaximumPayloadBytes)
                throw new InvalidDataException($"Cannot migrate character archive {archive.CharacterId}: migrated payload is too large.");
            string hash = Hash(migrated);
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE DeletedCharacterArchives SET Payload=$payload, Hash=$hash WHERE CharacterId=$id AND ServerId=$old;";
            update.Parameters.AddWithValue("$payload", migrated);
            update.Parameters.AddWithValue("$hash", hash);
            update.Parameters.AddWithValue("$id", archive.CharacterId);
            update.Parameters.AddWithValue("$old", oldId);
            if (update.ExecuteNonQuery() != 1) throw new InvalidOperationException("Character archive changed during server migration.");

            if (!quotesExist) continue;
            using var quotes = connection.CreateCommand();
            quotes.Transaction = transaction;
            quotes.CommandText = """
                UPDATE AccountServiceQuotes SET Parameters=json_set(Parameters, '$.ArchiveHash', $newHash)
                WHERE AccountId=$account AND Kind='restoreCharacter' AND ReceiptId IS NULL
                  AND json_valid(Parameters)
                  AND json_extract(Parameters, '$.CharacterId')=$character
                  AND json_extract(Parameters, '$.Generation')=$generation
                  AND json_extract(Parameters, '$.ArchiveHash')=$oldHash;
                """;
            quotes.Parameters.AddWithValue("$newHash", hash);
            quotes.Parameters.AddWithValue("$account", archive.AccountId);
            quotes.Parameters.AddWithValue("$character", archive.CharacterId);
            quotes.Parameters.AddWithValue("$generation", archive.Generation);
            quotes.Parameters.AddWithValue("$oldHash", archive.Hash);
            quotes.ExecuteNonQuery();
        }
    }

    private static Archive Row(SqliteDataReader reader) => new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2),
        reader.GetString(3), reader.GetString(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7),
        reader.GetInt64(8), reader.GetString(9), reader.GetString(10), reader.IsDBNull(11) ? null : reader.GetInt64(11));
    private static bool Owned(string name) => Identifier.IsMatch(name)
        && (name.StartsWith("Character", StringComparison.Ordinal) || name.StartsWith("HavenBag", StringComparison.Ordinal) || name == "Jail");
    private static string Quote(string value) => Identifier.IsMatch(value) ? "\"" + value + "\""
        : throw new ShopException(409, "restoration_unavailable");
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static long ParseLong(Value value) => value.Kind == "I" && long.TryParse(value.Text, NumberStyles.Integer,
        CultureInfo.InvariantCulture, out long number) ? number : 0;
    private static long Number(Table table, string column, long fallback = 0)
    { int i = Array.IndexOf(table.Columns, column); return i < 0 ? fallback : ParseLong(table.Rows[0][i]); }
    private static string Text(Table table, string column)
    { int i = Array.IndexOf(table.Columns, column); return i < 0 ? "" : table.Rows[0][i].Text ?? ""; }
    private static Value Encode(object value) => value switch
    {
        DBNull => new("N", null), long n => new("I", n.ToString(CultureInfo.InvariantCulture)),
        int n => new("I", n.ToString(CultureInfo.InvariantCulture)), double n => new("R", n.ToString("R", CultureInfo.InvariantCulture)),
        byte[] bytes => new("B", Convert.ToBase64String(bytes)), string s => new("T", s),
        _ => throw new ShopException(409, "restoration_unavailable")
    };
    private static object Decode(Value value) => value.Kind switch
    {
        "N" => DBNull.Value, "I" => long.Parse(value.Text!, CultureInfo.InvariantCulture),
        "R" => double.Parse(value.Text!, CultureInfo.InvariantCulture), "B" => Convert.FromBase64String(value.Text!),
        "T" => value.Text ?? "", _ => throw new ShopException(409, "restoration_unavailable")
    };
    private static bool Exists(SqliteConnection connection, SqliteTransaction? transaction, string table)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name;";
        command.Parameters.AddWithValue("$name", table); return command.ExecuteScalar() is not null;
    }
    private static HashSet<string> Columns(SqliteConnection connection, SqliteTransaction? transaction, string table)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info({Quote(table)});";
        using var reader = command.ExecuteReader(); var columns = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read()) columns.Add(reader.GetString(1)); return columns;
    }
    private static Table ReadTable(SqliteConnection connection, SqliteTransaction transaction, string table, string key, long character)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = $"SELECT * FROM {Quote(table)} WHERE {Quote(key)}=$id;";
        command.Parameters.AddWithValue("$id", character);
        using var reader = command.ExecuteReader(); var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        var rows = new List<Value[]>();
        while (reader.Read()) rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => Encode(reader.GetValue(i))).ToArray());
        return new(table, columns, rows);
    }
}
