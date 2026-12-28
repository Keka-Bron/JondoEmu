using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Pacts;

/// <summary>The pact of an account and what it has given.</summary>
public sealed record PactLedger(long Account)
{
    public Pact Pact { get; init; }
    public DateTimeOffset Since { get; init; }
    public Dictionary<int, int> Secured { get; init; } = [];
    public Dictionary<int, int> Items { get; init; } = [];
}

/// <summary>What a character has done against others.</summary>
public sealed record MeritRecord(long Character)
{
    public int Merit { get; init; }
    public int Best { get; init; }
    public short Streak { get; init; }
    public short BestStreak { get; init; }

    /// <summary>All of them, and by how many there were in each side.</summary>
    public int[] Won { get; init; } = new int[MeritEntry.Sizes];
    public int[] Lost { get; init; } = new int[MeritEntry.Sizes];
    public DateTimeOffset Last { get; init; }

    /// <summary>Who it was then, for the ladder.</summary>
    public string Name { get; init; } = "";
    public int Breed { get; init; }
    public int Sex { get; init; }
    public int Nation { get; init; }
    public int Level { get; init; }
}

public interface IWakfuPacts
{
    PactLedger Of(long account);
    void Save(PactLedger ledger);
    IReadOnlyList<MeritRecord> Ladder();
    void Save(MeritRecord record);
}

public sealed class SqlitePacts : IWakfuPacts
{
    private readonly string _connection;

    public SqlitePacts(string connectionString)
    {
        _connection = connectionString;
        Run("""
            CREATE TABLE IF NOT EXISTS WakfuPacts (Account INTEGER PRIMARY KEY, Pact INTEGER NOT NULL, Since INTEGER NOT NULL, Items TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuSecured (Account INTEGER PRIMARY KEY, Items TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuMerits (Character INTEGER PRIMARY KEY, Record TEXT NOT NULL);
            """);
    }

    public PactLedger Of(long account)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, "SELECT Pact, Since, p.Items, COALESCE(s.Items, '{}') FROM WakfuPacts p LEFT JOIN WakfuSecured s USING(Account) WHERE p.Account = $0", account);
        using SqliteDataReader row = command.ExecuteReader();
        return !row.Read() ? new PactLedger(account) : new PactLedger(account)
        {
            Pact = (Pact)row.GetInt32(0), Since = DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(1)),
            Secured = JsonSerializer.Deserialize<Dictionary<int, int>>(row.GetString(3)) ?? [],
            Items = JsonSerializer.Deserialize<Dictionary<int, int>>(row.GetString(2)) ?? [],
        };
    }

    public void Save(PactLedger ledger)
    {
        using SqliteConnection db = Open();
        using var transaction = db.BeginTransaction();
        using var command = Command(db, """
            INSERT OR REPLACE INTO WakfuPacts VALUES ($0, $1, $2, $3);
            INSERT OR REPLACE INTO WakfuSecured VALUES ($0, $4);
            """, ledger.Account, (int)ledger.Pact, ledger.Since.ToUnixTimeMilliseconds(),
            JsonSerializer.Serialize(ledger.Items), JsonSerializer.Serialize(ledger.Secured));
        command.Transaction = transaction;
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public IReadOnlyList<MeritRecord> Ladder()
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, "SELECT Record FROM WakfuMerits");
        using SqliteDataReader row = command.ExecuteReader();
        List<MeritRecord> all = [];
        while (row.Read())
            all.Add(JsonSerializer.Deserialize<MeritRecord>(row.GetString(0))!);
        return [.. all.OrderByDescending(each => each.Merit).ThenBy(each => each.Last)];
    }

    public void Save(MeritRecord record) => Run("INSERT OR REPLACE INTO WakfuMerits VALUES ($0, $1)", record.Character, JsonSerializer.Serialize(record));

    private void Run(string text, params object[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, text, values);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private static SqliteCommand Command(SqliteConnection db, string text, params object[] values)
    {
        SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        for (int i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue("$" + i, values[i]);
        return command;
    }
}
