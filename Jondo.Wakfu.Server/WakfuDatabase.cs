using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server;

/// <summary>How the database of the players is opened, the same way by all who keep something in it.</summary>
public static class WakfuDatabase
{
    /// <summary>
    /// The database writes ahead in a log of its own, as those of the other games do, and stays so from then on. Without it whoever wrote locked the whole file, and with some hundred
    /// and fifty simulated players about, those who waited gave up: "database is locked".
    /// </summary>
    public static void KeepALog(string connectionString)
    {
        using SqliteConnection db = Open(connectionString);
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "PRAGMA journal_mode = WAL";
        try
        {
            command.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
            // Another server has it open as it was: it goes on so, and changes the next time.
        }
    }

    /// <summary>
    /// The log goes to the disk from time to time, and not before each answer: a power cut may take the last moments, never the database. Who finds somebody else
    /// writing tries again in a few milliseconds; the library by itself sleeps 150 each time. Both have to be said to every connection.
    /// </summary>
    public static SqliteConnection Open(string connectionString)
    {
        var db = new SqliteConnection(connectionString);
        db.Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "PRAGMA busy_timeout = 5000; PRAGMA synchronous = NORMAL";
        command.ExecuteNonQuery();
        return db;
    }
}
