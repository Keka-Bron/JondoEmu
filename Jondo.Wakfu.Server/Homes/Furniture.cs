using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>A piece of furniture that somebody has put in its haven bag or in one of its ranches.</summary>
/// <param name="Item">The item it was learnt from.</param>
/// <param name="Turn">Which way it looks.</param>
public sealed record PlacedFurniture(long Uid, int Item, int X, int Y, short Altitude, byte Turn);

/// <summary>The furniture of each home: a copy of one of the worlds where there can be some.</summary>
public interface IWakfuFurniture
{
    IReadOnlyList<PlacedFurniture> Of(long world, long copy);

    void Save(long world, long copy, IReadOnlyList<PlacedFurniture> all);
}

public sealed class SqliteFurniture : IWakfuFurniture
{
    private readonly string _connection;

    public SqliteFurniture(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuFurniture (World INTEGER NOT NULL, Copy INTEGER NOT NULL, Data TEXT NOT NULL, PRIMARY KEY (World, Copy))";
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<PlacedFurniture> Of(long world, long copy)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Data FROM WakfuFurniture WHERE World = $world AND Copy = $copy";
        command.Parameters.AddWithValue("$world", world);
        command.Parameters.AddWithValue("$copy", copy);
        return command.ExecuteScalar() is string data ? JsonSerializer.Deserialize<PlacedFurniture[]>(data) ?? [] : [];
    }

    public void Save(long world, long copy, IReadOnlyList<PlacedFurniture> all)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO WakfuFurniture VALUES ($world, $copy, $data)";
        command.Parameters.AddWithValue("$world", world);
        command.Parameters.AddWithValue("$copy", copy);
        command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(all));
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
