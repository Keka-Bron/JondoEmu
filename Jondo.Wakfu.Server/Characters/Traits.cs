using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>Small things that are kept of a character, each a number with a name.</summary>
public interface IWakfuTraits
{
    long? Of(long characterId, string name);
    void Set(long characterId, string name, long value);
}

public static class Trait
{
    /// <summary>The statue its soul is linked to, by the number of its element.</summary>
    public const string Phoenix = "phoenix";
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

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
