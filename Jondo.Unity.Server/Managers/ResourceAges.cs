using Jondo.Unity.Launcher;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The bonus of a resource nobody gathers: it grows with the hours it has been whole, adds its percent
/// to the quantity and to the job experience, and starts from nothing once it is gathered.
/// </summary>
/// <remarks>
/// The client only writes the number it is sent (InteractiveElement's age bonus). The rule and the limit
/// of 200 are the devblog's of the version that brought it (2.9), which gave 4 percent an hour. The game's
/// captures give another pace: the same plants seen twice within an hour add up to 6.4 hours of waiting and
/// 6 steps of one, where 4 an hour would be 25, and one seen at 2 was at 3 half an hour later. One an hour.
/// </remarks>
internal static class ResourceAges
{
    internal const int PercentPerHour = 1;
    internal const int MostPercent = 200;

    private static readonly object Gate = new();
    /// <summary>Since when each one is whole; what is not here, since this world began to count.</summary>
    private static readonly Dictionary<(long Map, int Element), DateTime> Since = [];
    private static DateTime _began = DateTime.UtcNow;

    internal static int Percent(DateTime since, DateTime now)
        => (int)Math.Clamp((now - since).TotalHours * PercentPerHour, 0, MostPercent);

    internal static int Of((long, int) key, DateTime now)
    {
        lock (Gate) return Percent(Since.TryGetValue(key, out var since) ? since : _began, now);
    }

    /// <summary>
    /// What a harvest's experience is with it: never less than one more. Measured in the captures: 26 at
    /// 1 percent paid 27, and 34 at 3 percent, 35.
    /// </summary>
    internal static long Experience(long experience, int percent)
        => percent <= 0 || experience <= 0 ? experience : experience + Math.Max(1, experience * percent / 100);

    /// <summary>What a harvest's quantity is with it, rounded down (INFERRED: no capture tells).</summary>
    internal static int Quantity(int quantity, int percent) => quantity + (int)((long)quantity * Math.Max(0, percent) / 100);

    /// <summary>Gathered: it counts again from when it is back.</summary>
    internal static void Restart((long Map, int Element) key, DateTime back)
    {
        lock (Gate) Since[key] = back;
        try
        {
            using var connection = Open();
            Write(connection, key, back);
        }
        catch (SqliteException ex) { Console.WriteLine($"[Resources] The age of {key} is not kept: {ex.Message}"); }
    }

    /// <summary>The ages kept in the world's database, so a restart does not take them back to nothing.</summary>
    internal static void Load()
    {
        lock (Gate)
        {
            Since.Clear();
            _began = DateTime.UtcNow;
            if (!File.Exists(Paths.WorldDb)) return;
            try
            {
                using var connection = Open();
                using var read = connection.CreateCommand();
                read.CommandText = "SELECT MapId, ElementId, Since FROM ResourceAges;";
                bool began = false;
                using (var rows = read.ExecuteReader())
                    while (rows.Read())
                    {
                        var key = (rows.GetInt64(0), rows.GetInt32(1));
                        var since = DateTimeOffset.FromUnixTimeSeconds(rows.GetInt64(2)).UtcDateTime;
                        if (key == Beginning) (_began, began) = (since, true);
                        else Since[key] = since;
                    }
                if (!began) Write(connection, Beginning, _began);
            }
            catch (SqliteException ex) { Console.WriteLine($"[Resources] The resources' ages could not be read: {ex.Message}"); }
        }
    }

    /// <summary>The row that says when this world began to count.</summary>
    private static readonly (long, int) Beginning = (0, 0);

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS ResourceAges (MapId INTEGER NOT NULL, ElementId INTEGER NOT NULL, " +
                             "Since INTEGER NOT NULL, PRIMARY KEY (MapId, ElementId));";
        create.ExecuteNonQuery();
        return connection;
    }

    private static void Write(SqliteConnection connection, (long Map, int Element) key, DateTime since)
    {
        using var write = connection.CreateCommand();
        write.CommandText = "INSERT INTO ResourceAges (MapId, ElementId, Since) VALUES ($map, $element, $since) " +
                            "ON CONFLICT (MapId, ElementId) DO UPDATE SET Since = excluded.Since;";
        write.Parameters.AddWithValue("$map", key.Map);
        write.Parameters.AddWithValue("$element", key.Element);
        write.Parameters.AddWithValue("$since", new DateTimeOffset(since).ToUnixTimeSeconds());
        write.ExecuteNonQuery();
    }
}
