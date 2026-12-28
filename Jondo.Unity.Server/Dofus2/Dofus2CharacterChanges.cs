using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The characters told to change name or colours, by the staff or by a potion: the client asks for them in the character
/// list, the next time each one is chosen. The sex a potion changes waits here too, and changes as the list is read.
/// </summary>
internal static class Dofus2CharacterChanges
{
    [Flags]
    public enum Change { None = 0, Name = 1, Colors = 2, Sex = 4 }

    private static readonly object Gate = new();

    public static Change Of(long characterId)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT Changes FROM Dofus2CharacterChanges WHERE CharacterId = $c;";
            select.Parameters.AddWithValue("$c", characterId);
            return (Change)Convert.ToInt32(select.ExecuteScalar() ?? 0);
        }
    }

    /// <summary>False when that change is already waiting.</summary>
    public static bool Ask(long characterId, Change change)
    {
        var now = Of(characterId);
        if (now.HasFlag(change)) return false;
        Write(characterId, now | change);
        return true;
    }

    public static void Done(long characterId, Change change) => Write(characterId, Of(characterId) & ~change);

    private static void Write(long characterId, Change changes)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var write = connection.CreateCommand();
            write.CommandText = changes == Change.None
                ? "DELETE FROM Dofus2CharacterChanges WHERE CharacterId = $c;"
                : "INSERT INTO Dofus2CharacterChanges (CharacterId, Changes) VALUES ($c, $w) ON CONFLICT(CharacterId) DO UPDATE SET Changes = $w;";
            write.Parameters.AddWithValue("$c", characterId);
            write.Parameters.AddWithValue("$w", (int)changes);
            write.ExecuteNonQuery();
        }
    }

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(Dofus2Ledger.ConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2CharacterChanges (CharacterId INTEGER PRIMARY KEY, Changes INTEGER NOT NULL);";
        create.ExecuteNonQuery();
        return connection;
    }
}
