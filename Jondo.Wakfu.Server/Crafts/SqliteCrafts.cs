using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>The experience of each account in each craft.</summary>
public interface IWakfuCrafts
{
    IReadOnlyDictionary<int, long> Of(long accountId);

    /// <returns>All it has now.</returns>
    long Add(long accountId, int craft, long experience);

    /// <summary>What the account has said of working for others, by the craft; under 0, whether it does at all.</summary>
    IReadOnlyDictionary<int, ArtisanRule> RulesOf(long accountId);

    void SetRule(long accountId, int craft, ArtisanRule rule);

    /// <summary>What the account asks of those who have things made at its tables.</summary>
    CraftFees FeesOf(long accountId);
    void SetFees(long accountId, CraftFees fees);
}

public sealed class SqliteCrafts : IWakfuCrafts
{
    private readonly string _connection;

    public SqliteCrafts(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuCrafts (Account INTEGER NOT NULL, Craft INTEGER NOT NULL, Experience INTEGER NOT NULL, PRIMARY KEY (Account, Craft));"
            + "CREATE TABLE IF NOT EXISTS WakfuArtisans (Account INTEGER NOT NULL, Craft INTEGER NOT NULL, Works INTEGER NOT NULL, FromLevel INTEGER NOT NULL, PRIMARY KEY (Account, Craft));"
            + "CREATE TABLE IF NOT EXISTS WakfuCraftFees (Account INTEGER PRIMARY KEY, Fees BLOB NOT NULL)";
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
        return (long)command.WriteAndRead()!;
    }

    public IReadOnlyDictionary<int, ArtisanRule> RulesOf(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Craft, Works, FromLevel FROM WakfuArtisans WHERE Account = $account";
        command.Parameters.AddWithValue("$account", accountId);
        using SqliteDataReader row = command.ExecuteReader();
        Dictionary<int, ArtisanRule> rules = [];
        while (row.Read())
            rules[row.GetInt32(0)] = new ArtisanRule(row.GetBoolean(1), row.GetInt32(2));
        return rules;
    }

    public void SetRule(long accountId, int craft, ArtisanRule rule)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO WakfuArtisans VALUES ($account, $craft, $works, $level)";
        command.Parameters.AddWithValue("$account", accountId);
        command.Parameters.AddWithValue("$craft", craft);
        command.Parameters.AddWithValue("$works", rule.Works);
        command.Parameters.AddWithValue("$level", rule.FromLevel);
        command.ExecuteNonQuery();
    }

    public CraftFees FeesOf(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Fees FROM WakfuCraftFees WHERE Account = $account";
        command.Parameters.AddWithValue("$account", accountId);
        return command.ExecuteScalar() is byte[] fees ? CraftFees.Read(fees) : CraftFees.None;
    }

    public void SetFees(long accountId, CraftFees fees)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO WakfuCraftFees VALUES ($account, $fees)";
        command.Parameters.AddWithValue("$account", accountId);
        command.Parameters.AddWithValue("$fees", fees.Pack());
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
