using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Looks;

/// <summary>What an account has learnt for good, besides the experience of its crafts.</summary>
public enum Lesson
{
    /// <summary>A cosmetic: the kind of it is added to this.</summary>
    Cosmetic = 0,
    Emote = 100,
    Recipe = 101,
    Furniture = 102,

    /// <summary>A guide that has come up on the screen: from then on it is in the list, and does not come up again.</summary>
    GuideShown = 103,
    GuideRead = 104,
}

/// <summary>The cosmetics, emotes and recipes of each account, and the looks it has put together.</summary>
public interface IWakfuLooks
{
    IReadOnlyList<int> Learnt(long accountId, Lesson lesson);

    /// <returns>False when it knew it already.</returns>
    bool Learn(long accountId, Lesson lesson, int id);

    /// <summary>What of it the player has not looked at yet.</summary>
    IReadOnlyList<(Lesson Lesson, int Id)> Unseen(long accountId);
    void MarkUnseen(long accountId, Lesson lesson, int id);
    void MarkSeen(long accountId, Lesson lesson, int id);

    IReadOnlyList<CosmeticPreset> Presets(long accountId);
    void Save(long accountId, CosmeticPreset preset);
    void Drop(long accountId, int preset);

    /// <summary>The preset each character of the account has on.</summary>
    IReadOnlyDictionary<long, int> InUse(long accountId);

    /// <param name="preset">Null is none.</param>
    void Use(long accountId, long characterId, int? preset);
}

public sealed class SqliteLooks : IWakfuLooks
{
    private readonly string _connection;

    public SqliteLooks(string connectionString)
    {
        _connection = connectionString;
        Run("""
            CREATE TABLE IF NOT EXISTS WakfuLessons (Account INTEGER NOT NULL, Lesson INTEGER NOT NULL, Id INTEGER NOT NULL, PRIMARY KEY (Account, Lesson, Id));
            CREATE TABLE IF NOT EXISTS WakfuUnseen (Account INTEGER NOT NULL, Lesson INTEGER NOT NULL, Id INTEGER NOT NULL, PRIMARY KEY (Account, Lesson, Id));
            CREATE TABLE IF NOT EXISTS WakfuPresets (Account INTEGER NOT NULL, Id INTEGER NOT NULL, Preset BLOB NOT NULL, PRIMARY KEY (Account, Id));
            CREATE TABLE IF NOT EXISTS WakfuPresetsInUse (Character INTEGER PRIMARY KEY, Account INTEGER NOT NULL, Preset INTEGER NOT NULL)
            """);
    }

    public IReadOnlyList<int> Learnt(long accountId, Lesson lesson) =>
        All("SELECT Id FROM WakfuLessons WHERE Account = $0 AND Lesson = $1 ORDER BY rowid", row => row.GetInt32(0), accountId, (int)lesson);

    public bool Learn(long accountId, Lesson lesson, int id) =>
        Run("INSERT OR IGNORE INTO WakfuLessons VALUES ($0, $1, $2)", accountId, (int)lesson, id) > 0;

    public IReadOnlyList<(Lesson Lesson, int Id)> Unseen(long accountId) =>
        All("SELECT Lesson, Id FROM WakfuUnseen WHERE Account = $0", row => ((Lesson)row.GetInt32(0), row.GetInt32(1)), accountId);

    public void MarkUnseen(long accountId, Lesson lesson, int id) => Run("INSERT OR IGNORE INTO WakfuUnseen VALUES ($0, $1, $2)", accountId, (int)lesson, id);

    public void MarkSeen(long accountId, Lesson lesson, int id) => Run("DELETE FROM WakfuUnseen WHERE Account = $0 AND Lesson = $1 AND Id = $2", accountId, (int)lesson, id);

    public IReadOnlyList<CosmeticPreset> Presets(long accountId) =>
        All("SELECT Preset FROM WakfuPresets WHERE Account = $0 ORDER BY Id", row => CosmeticPreset.Read((byte[])row[0]), accountId);

    public void Save(long accountId, CosmeticPreset preset) =>
        Run("INSERT OR REPLACE INTO WakfuPresets VALUES ($0, $1, $2)", accountId, preset.Id, ClientTime.Kept(preset.Pack));

    public void Drop(long accountId, int preset) =>
        Run("DELETE FROM WakfuPresets WHERE Account = $0 AND Id = $1; DELETE FROM WakfuPresetsInUse WHERE Account = $0 AND Preset = $1", accountId, preset);

    public IReadOnlyDictionary<long, int> InUse(long accountId) =>
        All("SELECT Character, Preset FROM WakfuPresetsInUse WHERE Account = $0", row => (Character: row.GetInt64(0), Preset: row.GetInt32(1)), accountId)
            .ToDictionary(each => each.Character, each => each.Preset);

    public void Use(long accountId, long characterId, int? preset)
    {
        if (preset is { } id)
            Run("INSERT OR REPLACE INTO WakfuPresetsInUse VALUES ($1, $0, $2)", accountId, characterId, id);
        else
            Run("DELETE FROM WakfuPresetsInUse WHERE Account = $0 AND Character = $1", accountId, characterId);
    }

    private List<T> All<T>(string text, Func<SqliteDataReader, T> read, params ReadOnlySpan<object> values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, text, values);
        using SqliteDataReader row = command.ExecuteReader();
        List<T> all = [];
        while (row.Read())
            all.Add(read(row));
        return all;
    }

    private int Run(string text, params ReadOnlySpan<object> values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, text, values);
        return command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection db, string text, ReadOnlySpan<object> values)
    {
        SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        for (int at = 0; at < values.Length; at++)
            command.Parameters.AddWithValue($"${at}", values[at]);
        return command;
    }

    private SqliteConnection Open()
    {
        SqliteConnection db = WakfuDatabase.Open(_connection);
        return db;
    }
}
