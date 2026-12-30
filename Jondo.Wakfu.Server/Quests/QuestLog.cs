using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>What one character has done of its quests.</summary>
public sealed class QuestLog
{
    /// <summary>When each quest was given, in milliseconds.</summary>
    public Dictionary<int, long> Started { get; init; } = [];
    public Dictionary<int, long> GuildAtStart { get; init; } = [];
    public Dictionary<int, long> Finished { get; init; } = [];
    public HashSet<int> Goals { get; init; } = [];

    /// <summary>How far it is in the goals that take several times.</summary>
    public Dictionary<int, int> Progress { get; init; } = [];

    /// <summary>What it remembers by name; the client's conditions do not mind capitals.</summary>
    public Dictionary<string, long> Variables
    {
        get;
        init => field = value.GroupBy(each => each.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(each => each.Key, each => each.Last().Value, StringComparer.OrdinalIgnoreCase);
    } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Boss victories witnessed before accepting the Disciple's list (dialog 2406).</summary>
    public HashSet<int> DiscipleVictories { get; init; } = [];

    /// <summary>No client shows more of them at the side of the screen (bfK.Bl); the oldest goes when another comes.</summary>
    public const int MostFollowed = 4;

    /// <summary>The ones shown at the side of the screen, the oldest first.</summary>
    public List<int> Followed { get; init => field = [.. value.Distinct().TakeLast(MostFollowed)]; } = [];

    /// <summary>Shows a quest at the side of the screen.</summary>
    /// <returns>Those that had to go for it; null when it was there already.</returns>
    public IReadOnlyList<int>? Follow(int quest)
    {
        if (Followed.Contains(quest))
            return null;
        int[] gone = [.. Followed.Take(Math.Max(0, Followed.Count - MostFollowed + 1))];
        Followed.RemoveRange(0, gone.Length);
        Followed.Add(quest);
        return gone;
    }

    /// <summary>Forgets all of a quest.</summary>
    public void Forget(Data.Quest quest)
    {
        Started.Remove(quest.Id);
        GuildAtStart.Remove(quest.Id);
        Finished.Remove(quest.Id);
        Followed.Remove(quest.Id);
        foreach (int goal in quest.Goals.Select(goal => goal.Id))
        {
            Goals.Remove(goal);
            Progress.Remove(goal);
        }

        foreach (string name in quest.Goals.SelectMany(goal => goal.Names))
            Variables.Remove(name);
    }
}

/// <summary>Where the logs are kept.</summary>
public interface IWakfuQuests
{
    QuestLog Of(long characterId);
    void Save(long characterId, QuestLog log);
    long? Renounce(Characters.WakfuCharacter citizen, long started, long now);

    /// <summary>What an account has had of what it gets only once; the names are not kept here. Null when nobody has looked yet.</summary>
    IReadOnlyList<AccountReward>? RewardsOf(long accountId);

    /// <returns>False when it had it already.</returns>
    bool Give(long accountId, AccountReward reward);
}

/// <summary>The logs, each whole, in the same database as the characters.</summary>
public sealed partial class SqliteQuests : IWakfuQuests
{
    private readonly string _connection;

    public SqliteQuests(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS WakfuQuests (Owner INTEGER PRIMARY KEY, Log TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuAccountRewards (Account INTEGER NOT NULL, Reward INTEGER NOT NULL, Character INTEGER NOT NULL, At INTEGER NOT NULL, PRIMARY KEY (Account, Reward))
            """;
        command.ExecuteNonQuery();
    }

    public QuestLog Of(long characterId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Log FROM WakfuQuests WHERE Owner = $owner";
        command.Parameters.AddWithValue("$owner", characterId);
        return command.ExecuteScalar() is string text ? JsonSerializer.Deserialize<QuestLog>(text) ?? new QuestLog() : new QuestLog();
    }

    public void Save(long characterId, QuestLog log)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO WakfuQuests VALUES ($owner, $log)";
        command.Parameters.AddWithValue("$owner", characterId);
        command.Parameters.AddWithValue("$log", JsonSerializer.Serialize(log));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<AccountReward>? RewardsOf(long accountId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Reward, Character, At FROM WakfuAccountRewards WHERE Account = $account";
        command.Parameters.AddWithValue("$account", accountId);
        List<AccountReward> all = [];
        using SqliteDataReader rows = command.ExecuteReader();
        while (rows.Read())
            all.Add(new AccountReward(rows.GetInt32(0), rows.GetInt64(1), "", rows.GetInt64(2)));
        return all.Count == 0 ? null : [.. all.Where(each => each.Reward != Looked)];
    }

    /// <summary>The row that says that somebody has looked at what its characters had done before; no reward has that number.</summary>
    internal const int Looked = 0;

    public bool Give(long accountId, AccountReward reward)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO WakfuAccountRewards VALUES ($account, $reward, $character, $at)";
        command.Parameters.AddWithValue("$account", accountId);
        command.Parameters.AddWithValue("$reward", reward.Reward);
        command.Parameters.AddWithValue("$character", reward.CharacterId);
        command.Parameters.AddWithValue("$at", reward.At);
        return command.ExecuteNonQuery() > 0;
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
