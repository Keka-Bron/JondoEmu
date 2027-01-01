using Jondo.Unity.Core;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>The characters in a table of their own of whatever SQLite database the server is given.</summary>
public sealed class SqliteCharacters : IWakfuCharacters
{
    private const int UniqueBroken = 2067;
    private const string Columns =
        "Id, AccountId, Name, Breed, Appearance, World, X, Y, Altitude, Direction, Experience, Nation, SortOrder, IsNew, Change";

    private readonly string _connection;

    /// <summary>
    /// Characters are written one after another. The database would have who finds it busy look again every tenth of a second while others slip in, and with many people walking some
    /// waited for seconds.
    /// </summary>
    private readonly Lock _writing = new();

    public SqliteCharacters(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS WakfuCharacters (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                AccountId INTEGER NOT NULL,
                Name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                Breed INTEGER NOT NULL,
                Appearance BLOB NOT NULL,
                World INTEGER NOT NULL,
                X INTEGER NOT NULL,
                Y INTEGER NOT NULL,
                Altitude INTEGER NOT NULL,
                Direction INTEGER NOT NULL,
                Experience INTEGER NOT NULL,
                Nation INTEGER NOT NULL,
                SortOrder INTEGER NOT NULL,
                IsNew INTEGER NOT NULL,
                Change INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS WakfuCharactersByAccount ON WakfuCharacters (AccountId);
            CREATE TABLE IF NOT EXISTS WakfuPlayed (Character INTEGER PRIMARY KEY, Milliseconds INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('WakfuCharacters') WHERE name = 'Change'";
        if (command.ExecuteScalar() is not 0L)
            return;
        command.CommandText = "ALTER TABLE WakfuCharacters ADD COLUMN Change INTEGER NOT NULL DEFAULT 0";
        command.ExecuteNonQuery();
    }

    public WakfuCharacter? Find(long id) => Where("Id = $value", id).FirstOrDefault();

    public TimeSpan Played(long id)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Milliseconds FROM WakfuPlayed WHERE Character = $id";
        command.Parameters.AddWithValue("$id", id);
        return TimeSpan.FromMilliseconds(command.ExecuteScalar() is long before ? before : 0);
    }

    public void Play(long id, TimeSpan more)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT INTO WakfuPlayed VALUES ($id, $more) ON CONFLICT (Character) DO UPDATE SET Milliseconds = Milliseconds + $more";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$more", (long)more.TotalMilliseconds);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<WakfuCharacter> Of(long accountId) => Where("AccountId = $value ORDER BY SortOrder, Id", accountId);

    private List<WakfuCharacter> Where(string condition, long value)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM WakfuCharacters WHERE {condition}";
        command.Parameters.AddWithValue("$value", value);
        using SqliteDataReader row = command.ExecuteReader();
        List<WakfuCharacter> characters = [];
        while (row.Read())
            characters.Add(new WakfuCharacter(
                row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetInt32(3), row.GetFieldValue<byte[]>(4),
                new Place(row.GetInt64(5), row.GetInt32(6), row.GetInt32(7), row.GetInt16(8)))
            {
                Direction = row.GetInt32(9),
                Experience = row.GetInt64(10),
                Nation = row.GetInt32(11),
                Order = row.GetInt32(12),
                IsNew = row.GetBoolean(13),
                Change = row.GetInt32(14),
            });
        return characters;
    }

    public WakfuCharacter? Add(WakfuCharacter character)
    {
        using SqliteConnection db = Open();
        // Waits for its turn to write before it begins: a row that gives its number back finds out too late that another is writing.
        using SqliteTransaction all = db.BeginTransaction();
        if (IsTaken(db, all, character.Name, 0))
            return null;
        using SqliteCommand command = db.CreateCommand();
        command.Transaction = all;
        command.CommandText =
            """
            INSERT INTO WakfuCharacters (AccountId, Name, Breed, Appearance, World, X, Y, Altitude, Direction, Experience, Nation, SortOrder, IsNew)
            SELECT $account, $name, $breed, $appearance, $world, $x, $y, $altitude, $direction, $experience, $nation,
                   COALESCE(MAX(SortOrder) + 1, 0), $new
            FROM WakfuCharacters WHERE AccountId = $account
            RETURNING Id, SortOrder
            """;
        Bind(command, character);
        command.Parameters.AddWithValue("$account", character.AccountId);
        command.Parameters.AddWithValue("$breed", character.Breed);
        try
        {
            using (SqliteDataReader row = command.ExecuteReader())
            {
                row.Read();
                character = character with { Id = row.GetInt64(0), Order = row.GetInt32(1) };
            }

            all.Commit();
            return character;
        }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode == UniqueBroken)
        {
            return null;
        }
    }

    public void Save(WakfuCharacter character) => Write(character, whole: true);

    public void Keep(WakfuCharacter character) => Write(character, whole: false);

    public long? Earn(long id, long experience)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "UPDATE WakfuCharacters SET Experience = Experience + $earned WHERE Id = $id RETURNING Experience";
        command.Parameters.AddWithValue("$earned", experience);
        command.Parameters.AddWithValue("$id", id);
        lock (_writing)
            return command.WriteAndRead() as long?;
    }

    private void Write(WakfuCharacter character, bool whole)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText =
            """
            UPDATE WakfuCharacters SET Name = $name, Breed = $breed, Change = $change, Appearance = $appearance, World = $world, X = $x, Y = $y,
                Altitude = $altitude, Direction = $direction, Experience = CASE WHEN $whole THEN $experience ELSE Experience END, Nation = $nation, IsNew = $new
            WHERE Id = $id
            """;
        Bind(command, character);
        command.Parameters.AddWithValue("$id", character.Id);
        command.Parameters.AddWithValue("$breed", character.Breed);
        command.Parameters.AddWithValue("$change", character.Change);
        command.Parameters.AddWithValue("$whole", whole);
        lock (_writing)
            command.ExecuteNonQuery();
    }

    public WakfuCharacter? Called(string name)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Id FROM WakfuCharacters WHERE name_fold(Name) = name_fold($name) ORDER BY Name <> $name COLLATE BINARY";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is long id ? Find(id) : null;
    }

    public bool IsTaken(string name, long except = 0)
    {
        using SqliteConnection db = Open();
        return IsTaken(db, null, name, except);
    }

    private static bool IsTaken(SqliteConnection db, SqliteTransaction? all, string name, long except)
    {
        using SqliteCommand command = db.CreateCommand();
        command.Transaction = all;
        command.CommandText = "SELECT COUNT(*) FROM WakfuCharacters WHERE Id <> $except AND (name_fold(Name) = name_fold($name) OR name_look(Name) = name_look($name))";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$except", except);
        return command.ExecuteScalar() is > 0L;
    }

    public bool Delete(long accountId, long characterId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "DELETE FROM WakfuCharacters WHERE Id = $id AND AccountId = $account";
        command.Parameters.AddWithValue("$id", characterId);
        command.Parameters.AddWithValue("$account", accountId);
        return command.ExecuteNonQuery() == 1;
    }

    public void Sort(long accountId, IReadOnlyList<long> characterIds)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        for (int order = 0; order < characterIds.Count; order++)
        {
            using SqliteCommand command = db.CreateCommand();
            command.Transaction = all;
            command.CommandText = "UPDATE WakfuCharacters SET SortOrder = $order WHERE Id = $id AND AccountId = $account";
            command.Parameters.AddWithValue("$order", order);
            command.Parameters.AddWithValue("$id", characterIds[order]);
            command.Parameters.AddWithValue("$account", accountId);
            command.ExecuteNonQuery();
        }

        all.Commit();
    }

    public IReadOnlyDictionary<int, int> Citizens()
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Nation, COUNT(*) FROM WakfuCharacters GROUP BY Nation";
        using SqliteDataReader row = command.ExecuteReader();
        Dictionary<int, int> all = [];
        while (row.Read())
            all[row.GetInt32(0)] = row.GetInt32(1);
        return all;
    }

    private static void Bind(SqliteCommand command, WakfuCharacter character)
    {
        command.Parameters.AddWithValue("$name", character.Name);
        command.Parameters.AddWithValue("$appearance", character.Appearance);
        command.Parameters.AddWithValue("$world", character.Place.World);
        command.Parameters.AddWithValue("$x", character.Place.X);
        command.Parameters.AddWithValue("$y", character.Place.Y);
        command.Parameters.AddWithValue("$altitude", character.Place.Altitude);
        command.Parameters.AddWithValue("$direction", character.Direction);
        command.Parameters.AddWithValue("$experience", character.Experience);
        command.Parameters.AddWithValue("$nation", character.Nation);
        command.Parameters.AddWithValue("$new", character.IsNew);
    }

    private SqliteConnection Open()
    {
        SqliteConnection db = WakfuDatabase.Open(_connection);
        // The table's own NOCASE knows the cases of A to Z alone.
        db.CreateFunction("name_fold", (string name) => NameLetters.Fold(name), isDeterministic: true);
        db.CreateFunction("name_look", (string name) => NameLetters.Look(name), isDeterministic: true);
        return db;
    }
}
