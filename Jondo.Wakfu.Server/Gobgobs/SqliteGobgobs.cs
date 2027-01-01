using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Gobgobs;

/// <summary>Where the creatures of each Gobgob are kept.</summary>
public interface IWakfuGobgobs
{
    Gobgob Of(long characterId);
    void Save(long characterId, IReadOnlyList<Captive> creatures, int chosen);
}

public sealed class SqliteGobgobs : IWakfuGobgobs
{
    private readonly string _connection;

    public SqliteGobgobs(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        Run(db, "CREATE TABLE IF NOT EXISTS WakfuGobgobs (Character INTEGER NOT NULL, Place INTEGER NOT NULL, Kind INTEGER NOT NULL, Name TEXT NOT NULL, Chosen INTEGER NOT NULL, PRIMARY KEY (Character, Place))");
    }

    public Gobgob Of(long characterId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Place, Kind, Name, Chosen FROM WakfuGobgobs WHERE Character = $0 ORDER BY Place";
        command.Parameters.AddWithValue("$0", characterId);
        using SqliteDataReader row = command.ExecuteReader();
        List<Captive> creatures = [];
        int chosen = 0;
        while (row.Read())
        {
            creatures.Add(new Captive(row.GetInt32(0), row.GetInt32(1), row.GetString(2)));
            if (row.GetBoolean(3))
                chosen = row.GetInt32(0);
        }

        return new Gobgob(characterId, creatures, chosen, this);
    }

    public void Save(long characterId, IReadOnlyList<Captive> creatures, int chosen)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        Run(db, "DELETE FROM WakfuGobgobs WHERE Character = $0", characterId);
        foreach (Captive each in creatures)
            Run(db, "INSERT INTO WakfuGobgobs (Character, Place, Kind, Name, Chosen) VALUES ($0, $1, $2, $3, $4)", characterId, each.Place, each.Kind, each.Name, each.Place == chosen);
        all.Commit();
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
        for (int at = 0; at < values.Length; at++)
            command.Parameters.AddWithValue($"${at}", values[at]);
        command.ExecuteNonQuery();
    }
}
