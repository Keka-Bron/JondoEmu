using Jondo.Wakfu.Server.Data;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Companions;

/// <summary>Where the companions of each account are kept.</summary>
public interface IWakfuCompanions
{
    IReadOnlyList<Companion> Of(long accountId);
    Companion Add(long accountId, int kind, long experience, string name);
    void Save(Companion companion);

    /// <summary>Changes only its name.</summary>
    void Name(long uid, string name);

    /// <summary>Adds to what it knows, and never past so much.</summary>
    /// <returns>What it knew, and what it knows now.</returns>
    (long Knew, long Knows) Earn(long uid, long experience, long most);
    void Drop(long uid);
}

public sealed class SqliteCompanions : IWakfuCompanions
{
    /// <summary>Their numbers start far from those of monsters and characters.</summary>
    private const long First = 7_000_000_000;

    private readonly string _connection;

    public SqliteCompanions(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        Run(db, """
            CREATE TABLE IF NOT EXISTS WakfuCompanions (Uid INTEGER PRIMARY KEY AUTOINCREMENT, Account INTEGER NOT NULL, Kind INTEGER NOT NULL, Experience INTEGER NOT NULL, Name TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS WakfuCompanionsByAccount ON WakfuCompanions (Account);
            """);
        Run(db, "INSERT INTO sqlite_sequence (name, seq) SELECT 'WakfuCompanions', $0 WHERE NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = 'WakfuCompanions')", First);
    }

    public IReadOnlyList<Companion> Of(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Uid, Kind, Experience, Name FROM WakfuCompanions WHERE Account = $account ORDER BY Uid";
        command.Parameters.AddWithValue("$account", accountId);
        using SqliteDataReader row = command.ExecuteReader();
        List<Companion> all = [];
        while (row.Read())
            all.Add(new Companion(row.GetInt64(0), accountId, row.GetInt32(1), row.GetInt64(2), row.GetString(3)));
        return all;
    }

    public Companion Add(long accountId, int kind, long experience, string name)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT INTO WakfuCompanions (Account, Kind, Experience, Name) VALUES ($0, $1, $2, $3) RETURNING Uid";
        Give(command, [accountId, kind, experience, name]);
        return new Companion((long)command.WriteAndRead()!, accountId, kind, experience, name);
    }

    public void Save(Companion companion)
    {
        using SqliteConnection db = Open();
        Run(db, "UPDATE WakfuCompanions SET Experience = $0, Name = $1 WHERE Uid = $2", companion.Experience, companion.Name, companion.Uid);
    }

    public void Name(long uid, string name)
    {
        using SqliteConnection db = Open();
        Run(db, "UPDATE WakfuCompanions SET Name = $0 WHERE Uid = $1", name, uid);
    }

    public (long Knew, long Knows) Earn(long uid, long experience, long most)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        using SqliteCommand look = db.CreateCommand();
        look.Transaction = all;
        look.CommandText = "SELECT Experience FROM WakfuCompanions WHERE Uid = $0";
        Give(look, [uid]);
        if (look.ExecuteScalar() is not long knew)
            return (0, 0);
        long knows = Math.Max(knew, Math.Min(most, knew + Math.Max(0, experience)));
        using SqliteCommand add = db.CreateCommand();
        add.Transaction = all;
        add.CommandText = "UPDATE WakfuCompanions SET Experience = $0 WHERE Uid = $1";
        Give(add, [knows, uid]);
        add.ExecuteNonQuery();
        all.Commit();
        return (knew, knows);
    }

    public void Drop(long uid)
    {
        using SqliteConnection db = Open();
        Run(db, "DELETE FROM WakfuCompanions WHERE Uid = $0", uid);
    }

    private SqliteConnection Open()
    {
        SqliteConnection db = WakfuDatabase.Open(_connection);
        return db;
    }

    private static void Run(SqliteConnection db, string text, params object[] values)
    {
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        Give(command, values);
        command.ExecuteNonQuery();
    }

    private static void Give(SqliteCommand command, object[] values)
    {
        for (int at = 0; at < values.Length; at++)
            command.Parameters.AddWithValue($"${at}", values[at]);
    }
}
