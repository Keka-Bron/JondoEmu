using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>Where the bars of the characters are kept.</summary>
public interface IWakfuShortcuts
{
    /// <summary>What is in each place; see <see cref="Shortcut.PlaceOf"/>.</summary>
    IReadOnlyDictionary<int, Shortcut> Of(long characterId);
    void Change(long characterId, IEnumerable<int> gone, IEnumerable<KeyValuePair<int, Shortcut>> put);
}

public sealed class SqliteShortcuts : IWakfuShortcuts
{
    private readonly string _connection;

    public SqliteShortcuts(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        Run(db, "CREATE TABLE IF NOT EXISTS WakfuShortcuts (Character INTEGER NOT NULL, Place INTEGER NOT NULL, Kind INTEGER NOT NULL, Uid INTEGER NOT NULL, Id INTEGER NOT NULL, Picture INTEGER NOT NULL, PRIMARY KEY (Character, Place))");
    }

    public IReadOnlyDictionary<int, Shortcut> Of(long characterId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Place, Kind, Uid, Id, Picture FROM WakfuShortcuts WHERE Character = $0";
        command.Parameters.AddWithValue("$0", characterId);
        using SqliteDataReader row = command.ExecuteReader();
        Dictionary<int, Shortcut> all = [];
        while (row.Read())
            all[row.GetInt32(0)] = new Shortcut(row.GetByte(1), row.GetInt64(2), row.GetInt32(3), row.GetInt32(4));
        return all;
    }

    public void Change(long characterId, IEnumerable<int> gone, IEnumerable<KeyValuePair<int, Shortcut>> put)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        foreach (int place in gone)
            Run(db, "DELETE FROM WakfuShortcuts WHERE Character = $0 AND Place = $1", characterId, place);
        foreach (var (place, what) in put)
            Run(db, "INSERT OR REPLACE INTO WakfuShortcuts VALUES ($0, $1, $2, $3, $4, $5)", characterId, place, what.Kind, what.Uid, what.Id, what.Picture);
        all.Commit();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private static void Run(SqliteConnection db, string text, params ReadOnlySpan<object> values)
    {
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        for (int at = 0; at < values.Length; at++)
            command.Parameters.AddWithValue($"${at}", values[at]);
        command.ExecuteNonQuery();
    }
}

/// <summary>Keeps the bars as the players arrange them: the client says what has changed every now and then, and when it leaves.</summary>
public sealed class ShortcutHandler(IWakfuShortcuts store, IWakfuCharacters characters)
{
    public void AddTo(Dictionary<string, WakfuHandler> handlers) => handlers["ShortcutsRequest"] = (client, body) =>
    {
        ShortcutsRequest asked = ShortcutsRequest.Read(body);
        if (client.Account is { } account && characters.Of(account.Id).Any(each => each.Id == asked.CharacterId))
            store.Change(asked.CharacterId, asked.Gone, asked.Put.Where(each => Shortcut.IsPlace(each.Key)));
        return Task.CompletedTask;
    };
}
