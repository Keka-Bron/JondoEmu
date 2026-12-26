using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>Somebody who stands for governor, and how many have voted for it.</summary>
public sealed record Standing(long CharacterId, string Slogan, int Votes);

/// <summary>Who governs a nation since when, and what it says.</summary>
public sealed record InOffice(long CharacterId, DateTimeOffset Since, string Speech, int Title);

/// <summary>What the nations keep: what each citizen has done, who stands, who has voted and who governs.</summary>
public interface IWakfuNations
{
    IReadOnlyDictionary<int, int> ScoresOf(long characterId);

    void AddScore(long characterId, int nation, int points);

    /// <summary>Those who stand at an election, the first one first.</summary>
    IReadOnlyList<Standing> Candidates(int nation, DateTimeOffset election);

    /// <summary>False when it stands already.</summary>
    bool Stand(int nation, DateTimeOffset election, long characterId, string slogan);

    /// <summary>False when the account has voted already.</summary>
    bool Vote(int nation, DateTimeOffset election, long accountId, long candidate);

    InOffice? Governor(int nation);

    void Govern(int nation, InOffice? governor);

    /// <summary>The laws of a nation; null when nobody has changed those it began with.</summary>
    IReadOnlyList<long>? Laws(int nation);

    void SetLaws(int nation, IReadOnlyCollection<long> laws);
}

public sealed class SqliteNations : IWakfuNations
{
    private readonly string _connection;

    public SqliteNations(string connectionString)
    {
        _connection = connectionString;
        Run("""
            CREATE TABLE IF NOT EXISTS WakfuCitizens (Character INTEGER NOT NULL, Nation INTEGER NOT NULL, Score INTEGER NOT NULL, PRIMARY KEY (Character, Nation));
            CREATE TABLE IF NOT EXISTS WakfuCandidates (Nation INTEGER NOT NULL, Election INTEGER NOT NULL, Character INTEGER NOT NULL, Slogan TEXT NOT NULL, Votes INTEGER NOT NULL, PRIMARY KEY (Nation, Election, Character));
            CREATE TABLE IF NOT EXISTS WakfuBallots (Nation INTEGER NOT NULL, Election INTEGER NOT NULL, Account INTEGER NOT NULL, PRIMARY KEY (Nation, Election, Account));
            CREATE TABLE IF NOT EXISTS WakfuGovernors (Nation INTEGER PRIMARY KEY, Character INTEGER NOT NULL, Since INTEGER NOT NULL, Speech TEXT NOT NULL, Title INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuLaws (Nation INTEGER PRIMARY KEY, Laws TEXT NOT NULL)
            """);
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private int Run(string text, params (string Name, object Value)[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Prepare(db, text, values);
        return command.ExecuteNonQuery();
    }

    private static SqliteCommand Prepare(SqliteConnection db, string text, (string Name, object Value)[] values)
    {
        SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    private List<T> Read<T>(string text, Func<SqliteDataReader, T> read, params (string Name, object Value)[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Prepare(db, text, values);
        using SqliteDataReader row = command.ExecuteReader();
        List<T> all = [];
        while (row.Read())
            all.Add(read(row));
        return all;
    }

    public IReadOnlyDictionary<int, int> ScoresOf(long characterId) =>
        Read("SELECT Nation, Score FROM WakfuCitizens WHERE Character = $character", row => (row.GetInt32(0), row.GetInt32(1)), ("$character", characterId)).ToDictionary();

    public void AddScore(long characterId, int nation, int points) => Run(
        "INSERT INTO WakfuCitizens VALUES ($character, $nation, $points) ON CONFLICT DO UPDATE SET Score = Score + $points",
        ("$character", characterId), ("$nation", nation), ("$points", points));

    public IReadOnlyList<Standing> Candidates(int nation, DateTimeOffset election) =>
        Read("SELECT Character, Slogan, Votes FROM WakfuCandidates WHERE Nation = $nation AND Election = $election ORDER BY Votes DESC, rowid",
            row => new Standing(row.GetInt64(0), row.GetString(1), row.GetInt32(2)), ("$nation", nation), ("$election", election.ToUnixTimeSeconds()));

    public bool Stand(int nation, DateTimeOffset election, long characterId, string slogan) => Run(
        "INSERT OR IGNORE INTO WakfuCandidates VALUES ($nation, $election, $character, $slogan, 0)",
        ("$nation", nation), ("$election", election.ToUnixTimeSeconds()), ("$character", characterId), ("$slogan", slogan)) > 0;

    public bool Vote(int nation, DateTimeOffset election, long accountId, long candidate)
    {
        long when = election.ToUnixTimeSeconds();
        if (Run("INSERT OR IGNORE INTO WakfuBallots SELECT $nation, $election, $account WHERE EXISTS (SELECT 1 FROM WakfuCandidates WHERE Nation = $nation AND Election = $election AND Character = $candidate)",
                ("$nation", nation), ("$election", when), ("$account", accountId), ("$candidate", candidate)) == 0)
            return false;
        return Run("UPDATE WakfuCandidates SET Votes = Votes + 1 WHERE Nation = $nation AND Election = $election AND Character = $candidate",
            ("$nation", nation), ("$election", when), ("$candidate", candidate)) > 0;
    }

    public InOffice? Governor(int nation) => Read("SELECT Character, Since, Speech, Title FROM WakfuGovernors WHERE Nation = $nation",
        row => new InOffice(row.GetInt64(0), DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(1)), row.GetString(2), row.GetInt32(3)), ("$nation", nation)).FirstOrDefault();

    public void Govern(int nation, InOffice? governor)
    {
        if (governor is null)
            Run("DELETE FROM WakfuGovernors WHERE Nation = $nation", ("$nation", nation));
        else
            Run("INSERT OR REPLACE INTO WakfuGovernors VALUES ($nation, $character, $since, $speech, $title)", ("$nation", nation), ("$character", governor.CharacterId),
                ("$since", governor.Since.ToUnixTimeSeconds()), ("$speech", governor.Speech), ("$title", governor.Title));
    }

    public IReadOnlyList<long>? Laws(int nation) => Read("SELECT Laws FROM WakfuLaws WHERE Nation = $nation", row => row.GetString(0), ("$nation", nation)).FirstOrDefault() is { } text
        ? [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse)] : null;

    public void SetLaws(int nation, IReadOnlyCollection<long> laws) =>
        Run("INSERT OR REPLACE INTO WakfuLaws VALUES ($nation, $laws)", ("$nation", nation), ("$laws", string.Join(' ', laws.Order())));
}
