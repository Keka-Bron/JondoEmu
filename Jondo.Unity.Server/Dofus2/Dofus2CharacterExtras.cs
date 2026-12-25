using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What items leave on a character for good: the points its scrolls gave to each characteristic, the
/// spells learnt from one, and the level its spell bar has been filled up to (Dofus2Extras in world.db).
/// </summary>
internal sealed class Dofus2CharacterExtras
{
    public long CharacterId { get; private init; }

    /// <summary>The level whose spells already had their place on the bar: one taken off does not come back.</summary>
    public int BarLevel { get; set; }

    /// <summary>The effect of the scroll (606 to 611) to the points it has given so far.</summary>
    public Dictionary<int, int> Scrolled { get; } = [];

    public SortedSet<int> Learnt { get; } = [];

    private static readonly ConcurrentDictionary<long, Dofus2CharacterExtras> Cache = new();
    private static readonly object Gate = new();

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Extras (CharacterId INTEGER PRIMARY KEY, " +
                             "BarLevel INTEGER NOT NULL, Scrolled TEXT NOT NULL, Learnt TEXT NOT NULL);";
        create.ExecuteNonQuery();
        return connection;
    }

    public static Dofus2CharacterExtras Of(long characterId)
    {
        if (Cache.TryGetValue(characterId, out var known)) return known;
        lock (Gate)
        {
            if (Cache.TryGetValue(characterId, out known)) return known;
            using var connection = Open();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT BarLevel, Scrolled, Learnt FROM Dofus2Extras WHERE CharacterId = $id;";
            select.Parameters.AddWithValue("$id", characterId);
            using var reader = select.ExecuteReader();
            var extras = new Dofus2CharacterExtras { CharacterId = characterId };
            if (reader.Read())
            {
                extras.BarLevel = reader.GetInt32(0);
                foreach (var pair in reader.GetString(1).Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = pair.Split(':');
                    extras.Scrolled[int.Parse(parts[0])] = int.Parse(parts[1]);
                }
                foreach (var spell in reader.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries))
                    extras.Learnt.Add(int.Parse(spell));
            }
            return Cache[characterId] = extras;
        }
    }

    public void Save()
    {
        lock (Gate)
        {
            using var connection = Open();
            using var upsert = connection.CreateCommand();
            upsert.CommandText = "INSERT OR REPLACE INTO Dofus2Extras (CharacterId, BarLevel, Scrolled, Learnt) " +
                                 "VALUES ($id, $bar, $scrolled, $learnt);";
            upsert.Parameters.AddWithValue("$id", CharacterId);
            upsert.Parameters.AddWithValue("$bar", BarLevel);
            upsert.Parameters.AddWithValue("$scrolled", string.Join(',', Scrolled.Select(s => $"{s.Key}:{s.Value}")));
            upsert.Parameters.AddWithValue("$learnt", string.Join(',', Learnt));
            upsert.ExecuteNonQuery();
        }
    }

    /// <summary>Forgets what was read, so the next look comes from the database (the tests).</summary>
    internal static void Drop(long characterId) => Cache.TryRemove(characterId, out _);
}
