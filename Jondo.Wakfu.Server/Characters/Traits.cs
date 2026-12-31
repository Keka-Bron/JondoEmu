using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>Small things that are kept of a character, each a number with a name.</summary>
public interface IWakfuTraits
{
    long? Of(long characterId, string name);
    void Set(long characterId, string name, long value);
    void Forget(long characterId, string name);

    /// <summary>Those whose name starts with something.</summary>
    IReadOnlyDictionary<string, long> Starting(long characterId, string prefix);

    /// <summary>The same of every character.</summary>
    IReadOnlyList<(long Character, string Name, long Value)> OfAll(string prefix);
}

public static class Trait
{
    /// <summary>The statue its soul is linked to, by the number of its element.</summary>
    public const string Phoenix = "phoenix";

    /// <summary>The nation whose prison it is in.</summary>
    public const string Prison = "prison";

    /// <summary>The beginning of the names of the heroes and companions that went with it when it was last played, by their places.</summary>
    public const string With = "with ";

    /// <summary>The world it was in before the one it is in, for the doors that lead back to it.</summary>
    public const string CameFrom = "came from";

    /// <summary>What it has made and destroyed; see <see cref="WakfuGauge"/>.</summary>
    public const string Gauge = "wakfu gauge";
}

public sealed class SqliteTraits : IWakfuTraits
{
    private readonly string _connection;

    public SqliteTraits(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuTraits (Character INTEGER NOT NULL, Name TEXT NOT NULL, Value INTEGER NOT NULL, PRIMARY KEY (Character, Name))";
        command.ExecuteNonQuery();
    }

    public long? Of(long characterId, string name)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Value FROM WakfuTraits WHERE Character = $character AND Name = $name";
        command.Parameters.AddWithValue("$character", characterId);
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() as long?;
    }

    public void Set(long characterId, string name, long value)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO WakfuTraits VALUES ($character, $name, $value)";
        command.Parameters.AddWithValue("$character", characterId);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    public void Forget(long characterId, string name)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "DELETE FROM WakfuTraits WHERE Character = $character AND Name = $name";
        command.Parameters.AddWithValue("$character", characterId);
        command.Parameters.AddWithValue("$name", name);
        command.ExecuteNonQuery();
    }

    public IReadOnlyDictionary<string, long> Starting(long characterId, string prefix)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Name, Value FROM WakfuTraits WHERE Character = $character AND substr(Name, 1, length($prefix)) = $prefix";
        command.Parameters.AddWithValue("$character", characterId);
        command.Parameters.AddWithValue("$prefix", prefix);
        using SqliteDataReader row = command.ExecuteReader();
        Dictionary<string, long> found = [];
        while (row.Read())
            found[row.GetString(0)] = row.GetInt64(1);
        return found;
    }

    public IReadOnlyList<(long Character, string Name, long Value)> OfAll(string prefix)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Character, Name, Value FROM WakfuTraits WHERE substr(Name, 1, length($prefix)) = $prefix";
        command.Parameters.AddWithValue("$prefix", prefix);
        using SqliteDataReader row = command.ExecuteReader();
        List<(long, string, long)> found = [];
        while (row.Read())
            found.Add((row.GetInt64(0), row.GetString(1), row.GetInt64(2)));
        return found;
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
