using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>The help notifications a character has already closed, one bit each, so they do not come back.</summary>
internal static class Dofus2Notices
{
    private const int Most = 4096;
    private static readonly ConcurrentDictionary<long, List<int>> ByCharacter = new();
    private static readonly object Gate = new();

    public static List<int> Of(long characterId)
    {
        var flags = ByCharacter.GetOrAdd(characterId, Read);
        lock (flags) return [.. flags];
    }

    /// <summary>Bit i of the n-th number is notification n * 32 + i.</summary>
    public static void Close(long characterId, int index)
    {
        if (index is < 0 or >= Most) return;
        var flags = ByCharacter.GetOrAdd(characterId, Read);
        lock (flags)
        {
            while (flags.Count <= index / 32) flags.Add(0);
            flags[index / 32] |= 1 << (index % 32);
            Write(characterId, flags);
        }
    }

    public static void Reset(long characterId)
    {
        var flags = ByCharacter.GetOrAdd(characterId, Read);
        lock (flags)
        {
            flags.Clear();
            Write(characterId, flags);
        }
    }

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Notices (CharacterId INTEGER PRIMARY KEY, Flags TEXT NOT NULL);";
        create.ExecuteNonQuery();
        return connection;
    }

    private static List<int> Read(long characterId)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT Flags FROM Dofus2Notices WHERE CharacterId = $c;";
            select.Parameters.AddWithValue("$c", characterId);
            return (select.ExecuteScalar() as string ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
        }
    }

    private static void Write(long characterId, List<int> flags)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var upsert = connection.CreateCommand();
            upsert.CommandText = "INSERT INTO Dofus2Notices (CharacterId, Flags) VALUES ($c, $f) ON CONFLICT(CharacterId) DO UPDATE SET Flags = $f;";
            upsert.Parameters.AddWithValue("$c", characterId);
            upsert.Parameters.AddWithValue("$f", string.Join(',', flags));
            upsert.ExecuteNonQuery();
        }
    }
}
