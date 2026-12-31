using Jondo.Unity.Server.Database;
using Jondo.Unity.Server.Network.Connection;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.x characters: whose each one is, its name, class, sex, level and colours, where it was left, and the emotes it
/// has learnt. What it has and has done is in the other Dofus2 tables of dofus2.db, by its id. The 3.x characters are
/// other people in another database: a name may be somebody's in both.
/// </summary>
internal static class Dofus2Roster
{
    /// <summary>
    /// Where the ids of the new ones begin, far above those that the worlds of the 3.x versions count up from a million:
    /// a character of each kind may be connected to the same server, and its number must be nobody else's there.
    /// </summary>
    internal const long FirstId = 207_000_000_000;

    private const string Columns = "AccountId INTEGER NOT NULL, Name TEXT NOT NULL COLLATE NOCASE{0}, Breed INTEGER NOT NULL, " +
        "Sex INTEGER NOT NULL DEFAULT 0, Level INTEGER NOT NULL DEFAULT 1, MapId INTEGER NOT NULL DEFAULT 0, CellId INTEGER NOT NULL DEFAULT -1, " +
        "LastConnection TEXT NOT NULL DEFAULT '', Color1 INTEGER, Color2 INTEGER, Color3 INTEGER, Color4 INTEGER, Color5 INTEGER, Color6 INTEGER";

    /// <summary>The deleted ones are kept aside: nothing else of theirs is erased, and nobody gets their id.</summary>
    internal static readonly string Tables =
        "CREATE TABLE IF NOT EXISTS Dofus2Roster (Id INTEGER PRIMARY KEY, " + string.Format(Columns, " UNIQUE") + ");" +
        "CREATE INDEX IF NOT EXISTS Dofus2RosterByAccount ON Dofus2Roster (AccountId);" +
        "CREATE TABLE IF NOT EXISTS Dofus2Deleted (Id INTEGER PRIMARY KEY, " + string.Format(Columns, "") + ", DeletedAt TEXT NOT NULL);" +
        "CREATE TABLE IF NOT EXISTS CharacterEmotes (CharacterId INTEGER NOT NULL, EmoteId INTEGER NOT NULL, PRIMARY KEY (CharacterId, EmoteId));";

    private const string Shown = "SELECT Id, AccountId, Name, Breed, Sex, Level, LastConnection, Color1, Color2, Color3, Color4, Color5, Color6 FROM Dofus2Roster ";

    private static T With<T>(string sql, Func<SqliteCommand, T> run, params (string Name, object Value)[] values)
    {
        using var connection = Dofus2Ledger.Open(Tables);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        return run(command);
    }

    private static int Run(string sql, params (string Name, object Value)[] values) => With(sql, c => c.ExecuteNonQuery(), values);

    private static long Number(string sql, params (string Name, object Value)[] values) => With(sql, c => c.ExecuteScalar() is long n ? n : 0, values);

    private static List<DbCharacter> Read(string where, long value) => With(Shown + where, command =>
    {
        var found = new List<DbCharacter>();
        using var row = command.ExecuteReader();
        while (row.Read())
            found.Add(new DbCharacter
            {
                Id = row.GetInt64(0), AccountId = row.GetInt64(1), ServerId = Dofus2Settings.CharacterServerId, Name = row.GetString(2),
                Breed = row.GetInt32(3), Sex = row.GetInt32(4), Level = row.GetInt32(5), LastConnection = row.GetString(6),
                Colors = CharacterColorStorage.Read(row, 7),
            });
        return found;
    }, ("$v", value));

    /// <summary>The characters of an account.</summary>
    public static List<DbCharacter> Of(long accountId) => accountId <= 0 ? [] : Read("WHERE AccountId = $v ORDER BY Id;", accountId);

    public static DbCharacter? Get(long id) => id <= 0 ? null : Read("WHERE Id = $v;", id).FirstOrDefault();

    /// <summary>Whose a character is, 0 when there is no such character.</summary>
    public static long AccountOf(long id) => Number("SELECT AccountId FROM Dofus2Roster WHERE Id = $i;", ("$i", id));

    /// <summary>The character of that name, connected or not; 0 if nobody has it.</summary>
    public static long IdOfName(string name) => Named("Id", name);

    public static long AccountOfName(string name) => Named("AccountId", name);

    private static long Named(string column, string name) =>
        Number($"SELECT {column} FROM Dofus2Roster WHERE {NameFunctions.Same} ORDER BY Name <> $name COLLATE BINARY;", ("$name", name.Trim()));

    /// <summary>Whether somebody has that name, or one that passes for it.</summary>
    public static bool NameTaken(string name) => Number($"SELECT COUNT(*) FROM Dofus2Roster WHERE {NameFunctions.Alike};", ("$name", name.Trim())) != 0;

    /// <summary>A new character at level 1; 0 when it cannot be, its name taken meanwhile or the account full.</summary>
    public static long Create(long accountId, string name, int breed, int sex, IReadOnlyList<long> colors, (long MapId, int CellId) start) =>
        Dofus2Ledger.Together(() =>
        {
            if (NameTaken(name) || Of(accountId).Count >= Dofus2Rules.Current.CharactersPerAccount) return 0;
            long id = NextId();
            Run("INSERT INTO Dofus2Roster (Id, AccountId, Name, Breed, Sex, Level, MapId, CellId, LastConnection) VALUES ($i, $a, $n, $b, $s, 1, $m, $c, $t);",
                ("$i", id), ("$a", accountId), ("$n", name), ("$b", breed), ("$s", sex), ("$m", start.MapId), ("$c", start.CellId), ("$t", Now()));
            SetColors(id, CharacterColors.FromRgb(colors));
            return id;
        });

    private static long NextId()
    {
        using var connection = Dofus2Ledger.Open(Tables);
        return NextId(connection);
    }

    /// <summary>Past every id there has been, of those deleted as well.</summary>
    internal static long NextId(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT MAX($f, (SELECT COALESCE(MAX(Id), 0) FROM Dofus2Roster), (SELECT COALESCE(MAX(Id), 0) FROM Dofus2Deleted)) + 1;";
        command.Parameters.AddWithValue("$f", FirstId);
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>Takes a character off its account, and frees its name.</summary>
    public static bool Delete(long id, long accountId) => Dofus2Ledger.Together(() =>
    {
        const string kept = "Id, AccountId, Name, Breed, Sex, Level, MapId, CellId, LastConnection, Color1, Color2, Color3, Color4, Color5, Color6";
        return Run($"INSERT OR REPLACE INTO Dofus2Deleted ({kept}, DeletedAt) SELECT {kept}, $t FROM Dofus2Roster WHERE Id = $i AND AccountId = $a;",
                   ("$i", id), ("$a", accountId), ("$t", Now())) == 1
               && Run("DELETE FROM Dofus2Roster WHERE Id = $i;", ("$i", id)) == 1;
    });

    /// <summary>False when the name, or one that passes for it, is somebody else's.</summary>
    public static bool Rename(long id, string name) =>
        Run($"UPDATE Dofus2Roster SET Name = $name WHERE Id = $i AND NOT EXISTS (SELECT 1 FROM Dofus2Roster WHERE {NameFunctions.Alike} AND Id <> $i);", ("$i", id), ("$name", name)) > 0;

    public static bool SetSex(long id, int sex) => Run("UPDATE Dofus2Roster SET Sex = $s WHERE Id = $i;", ("$i", id), ("$s", sex)) > 0;

    public static void SetLevel(long id, int level) => Run("UPDATE Dofus2Roster SET Level = $l WHERE Id = $i;", ("$i", id), ("$l", level));

    public static void SetColors(long id, CharacterColors colors) => With(
        "UPDATE Dofus2Roster SET Color1 = $color1, Color2 = $color2, Color3 = $color3, Color4 = $color4, Color5 = $color5, Color6 = $color6 WHERE Id = $i;",
        command =>
        {
            CharacterColorStorage.Bind(command, colors);
            return command.ExecuteNonQuery();
        }, ("$i", id));

    /// <summary>It comes into the world now: the last one to do so is the first of its account's list.</summary>
    public static void Entered(long id) => Run("UPDATE Dofus2Roster SET LastConnection = $t WHERE Id = $i;", ("$i", id), ("$t", Now()));

    private static string Now() => DateTimeOffset.Now.ToString(ConnectionAccountProjection.DateFormat);

    /// <summary>The map and cell it was left on; (0, -1) if there is no such character.</summary>
    public static (long MapId, int CellId) PlaceOf(long id) => With("SELECT MapId, CellId FROM Dofus2Roster WHERE Id = $i;", command =>
    {
        using var row = command.ExecuteReader();
        return row.Read() ? (row.GetInt64(0), row.GetInt32(1)) : (0, -1);
    }, ("$i", id));

    public static void SetPlace(long id, long mapId, int cellId) =>
        Run("UPDATE Dofus2Roster SET MapId = $m, CellId = $c WHERE Id = $i;", ("$i", id), ("$m", mapId), ("$c", cellId));

    /// <summary>The emotes it has learnt, beyond those everybody starts with.</summary>
    public static HashSet<int> EmotesOf(long id) => With("SELECT EmoteId FROM CharacterEmotes WHERE CharacterId = $i;", command =>
    {
        var emotes = new HashSet<int>();
        using var row = command.ExecuteReader();
        while (row.Read()) emotes.Add(row.GetInt32(0));
        return emotes;
    }, ("$i", id));

    public static void Learn(long id, int emote) =>
        Run("INSERT OR IGNORE INTO CharacterEmotes (CharacterId, EmoteId) VALUES ($i, $e);", ("$i", id), ("$e", emote));
}
