using Microsoft.Data.Sqlite;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A job a character knows, and what it asks of those who look for a crafter.</summary>
internal sealed class Dofus2KnownJob
{
    public required int Job { get; init; }
    public long Experience { get; set; }
    public int Level => Dofus2JobData.LevelOf(Experience);

    /// <summary>CrafterDirectoryParamBitEnum: 1 not free, 2 not free except on failure, 4 resources required.</summary>
    public int Params { get; set; }
    public int MinSlots { get; set; } = 1;
}

/// <summary>The jobs of each character, and the names signed on items, in the world database.</summary>
internal static class Dofus2JobStore
{
    // An item is signed in the middle of the move that makes it.
    private static readonly object Gate = Dofus2Ledger.Gate;

    private const string Tables =
        "CREATE TABLE IF NOT EXISTS Dofus2Jobs (CharacterId INTEGER NOT NULL, JobId INTEGER NOT NULL, " +
        "Experience INTEGER NOT NULL DEFAULT 0, Params INTEGER NOT NULL DEFAULT 0, MinSlots INTEGER NOT NULL DEFAULT 1, " +
        "PRIMARY KEY (CharacterId, JobId));" +
        "CREATE TABLE IF NOT EXISTS Dofus2Signatures (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL UNIQUE);";

    private static SqliteConnection Connect() => Dofus2Ledger.Open(Tables);

    private static object? Run(SqliteConnection connection, string sql, params (string Name, object Value)[] values)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        return command.ExecuteScalar();
    }

    public static List<Dofus2KnownJob> Load(long characterId)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT JobId, Experience, Params, MinSlots FROM Dofus2Jobs WHERE CharacterId = $c ORDER BY rowid;";
            select.Parameters.AddWithValue("$c", characterId);
            using var reader = select.ExecuteReader();
            var jobs = new List<Dofus2KnownJob>();
            while (reader.Read())
                jobs.Add(new Dofus2KnownJob
                {
                    Job = reader.GetInt32(0), Experience = reader.GetInt64(1), Params = reader.GetInt32(2), MinSlots = reader.GetInt32(3),
                });
            return jobs;
        }
    }

    public static void Save(long characterId, Dofus2KnownJob job)
    {
        lock (Gate)
        {
            using var connection = Connect();
            Run(connection, "INSERT INTO Dofus2Jobs (CharacterId, JobId, Experience, Params, MinSlots) VALUES ($c, $j, $x, $p, $m) " +
                            "ON CONFLICT (CharacterId, JobId) DO UPDATE SET Experience = $x, Params = $p, MinSlots = $m;",
                ("$c", characterId), ("$j", job.Job), ("$x", job.Experience), ("$p", job.Params), ("$m", job.MinSlots));
        }
    }

    public static void Delete(long characterId, int job)
    {
        lock (Gate)
        {
            using var connection = Connect();
            Run(connection, "DELETE FROM Dofus2Jobs WHERE CharacterId = $c AND JobId = $j;", ("$c", characterId), ("$j", job));
        }
    }

    /// <summary>The number an item keeps for a signature: its effects are pairs of numbers, and this one is a name.</summary>
    public static int SignatureOf(string name)
    {
        lock (Gate)
        {
            using var connection = Connect();
            Run(connection, "INSERT OR IGNORE INTO Dofus2Signatures (Name) VALUES ($n);", ("$n", name));
            return Convert.ToInt32(Run(connection, "SELECT Id FROM Dofus2Signatures WHERE Name = $n;", ("$n", name)));
        }
    }

    public static string NameOf(int signature)
    {
        lock (Gate)
        {
            using var connection = Connect();
            return Run(connection, "SELECT Name FROM Dofus2Signatures WHERE Id = $i;", ("$i", signature)) as string ?? "";
        }
    }
}
