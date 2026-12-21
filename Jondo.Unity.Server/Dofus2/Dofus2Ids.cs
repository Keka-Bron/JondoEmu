using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.x protocol carries character ids as 32-bit ints, and the server's ids are larger.
/// Each character seen by a 2.x client gets a small, stable number of its own, kept in
/// world.db (Dofus2Characters), and every 2.x message uses that number.
/// </summary>
internal static class Dofus2Ids
{
    private static readonly ConcurrentDictionary<long, int> ByCharacter = new();
    private static readonly ConcurrentDictionary<int, long> ByWireId = new();
    private static readonly object Gate = new();
    private static bool _tableReady;

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        if (!_tableReady)
        {
            using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Characters (" +
                                 "WireId INTEGER PRIMARY KEY AUTOINCREMENT, CharacterId INTEGER NOT NULL UNIQUE);";
            create.ExecuteNonQuery();
            _tableReady = true;
        }
        return connection;
    }

    /// <summary>The 2.x id of a character, made the first time it is asked for.</summary>
    public static int Of(long characterId)
    {
        if (ByCharacter.TryGetValue(characterId, out var known)) return known;
        lock (Gate)
        {
            using var connection = Open();
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT OR IGNORE INTO Dofus2Characters (CharacterId) VALUES ($id);" +
                                 "SELECT WireId FROM Dofus2Characters WHERE CharacterId = $id;";
            insert.Parameters.AddWithValue("$id", characterId);
            int wireId = checked((int)(long)insert.ExecuteScalar()!);
            ByCharacter[characterId] = wireId;
            ByWireId[wireId] = characterId;
            return wireId;
        }
    }

    /// <summary>The server id behind a 2.x id, or 0 if there is none.</summary>
    public static long CharacterOf(long wireId)
    {
        if (wireId is <= 0 or > int.MaxValue) return 0;
        if (ByWireId.TryGetValue((int)wireId, out var known)) return known;
        lock (Gate)
        {
            using var connection = Open();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT CharacterId FROM Dofus2Characters WHERE WireId = $wire;";
            select.Parameters.AddWithValue("$wire", wireId);
            if (select.ExecuteScalar() is not long characterId) return 0;
            ByCharacter[characterId] = (int)wireId;
            ByWireId[(int)wireId] = characterId;
            return characterId;
        }
    }
}
