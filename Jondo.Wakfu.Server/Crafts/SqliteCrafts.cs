using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>The experience of each account in each craft.</summary>
public interface IWakfuCrafts
{
    IReadOnlyDictionary<int, long> Of(long accountId);

    /// <returns>All it has now.</returns>
    long Add(long accountId, int craft, long experience);
}

public sealed class SqliteCrafts : IWakfuCrafts
{
    private readonly string _connection;

    public SqliteCrafts(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuCrafts (Account INTEGER NOT NULL, Craft INTEGER NOT NULL, Experience INTEGER NOT NULL, PRIMARY KEY (Account, Craft))";
        command.ExecuteNonQuery();
    }

    public IReadOnlyDictionary<int, long> Of(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Craft, Experience FROM WakfuCrafts WHERE Account = $account";
        command.Parameters.AddWithValue("$account", accountId);
        using SqliteDataReader row = command.ExecuteReader();
        Dictionary<int, long> crafts = [];
        while (row.Read())
            crafts[row.GetInt32(0)] = row.GetInt64(1);
        return crafts;
    }

    public long Add(long accountId, int craft, long experience)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO WakfuCrafts VALUES ($account, $craft, $experience)
            ON CONFLICT DO UPDATE SET Experience = Experience + $experience RETURNING Experience
            """;
        command.Parameters.AddWithValue("$account", accountId);
        command.Parameters.AddWithValue("$craft", craft);
        command.Parameters.AddWithValue("$experience", experience);
        return (long)command.ExecuteScalar()!;
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
