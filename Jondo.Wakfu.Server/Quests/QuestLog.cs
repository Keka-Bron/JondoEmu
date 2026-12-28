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

    public HashSet<int> Followed { get; init; } = [];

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
}

/// <summary>The logs, each whole, in the same database as the characters.</summary>
public sealed class SqliteQuests : IWakfuQuests
{
    private readonly string _connection;

    public SqliteQuests(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuQuests (Owner INTEGER PRIMARY KEY, Log TEXT NOT NULL)";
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

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
