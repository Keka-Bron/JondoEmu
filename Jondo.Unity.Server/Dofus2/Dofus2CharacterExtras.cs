using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What items leave on a character for good: the points its scrolls gave to each characteristic, the
/// spells learnt from one, and what its spell bar has been given (Dofus2Extras in dofus2.db).
/// </summary>
internal sealed class Dofus2CharacterExtras
{
    public long CharacterId { get; private init; }

    /// <summary>The level whose spells already had their place on the bar: one taken off does not come back.</summary>
    public int BarLevel { get; set; }

    /// <summary>Its blow (fists or weapon) already had its place on the bar: taken off, it does not come back either.</summary>
    public bool Armed { get; set; }

    /// <summary>The effect of the scroll (606 to 611) to the points it has given so far.</summary>
    public Dictionary<int, int> Scrolled { get; } = [];

    public SortedSet<int> Learnt { get; } = [];

    private static readonly ConcurrentDictionary<long, Dofus2CharacterExtras> Cache = new();
    private static readonly object Gate = new();
    private static bool _columnsReady;

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(Dofus2Ledger.ConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Extras (CharacterId INTEGER PRIMARY KEY, " +
                             "BarLevel INTEGER NOT NULL, Scrolled TEXT NOT NULL, Learnt TEXT NOT NULL, Armed INTEGER NOT NULL DEFAULT 0);";
        create.ExecuteNonQuery();
        if (_columnsReady) return connection;
        using var old = connection.CreateCommand();
        old.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Dofus2Extras') WHERE name = 'Armed';";
        if ((long)old.ExecuteScalar()! == 0)
        {
            using var alter = connection.CreateCommand();
            alter.CommandText = "ALTER TABLE Dofus2Extras ADD COLUMN Armed INTEGER NOT NULL DEFAULT 0;";
            alter.ExecuteNonQuery();
        }
        _columnsReady = true;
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
            select.CommandText = "SELECT BarLevel, Scrolled, Learnt, Armed FROM Dofus2Extras WHERE CharacterId = $id;";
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
                extras.Armed = reader.GetInt32(3) != 0;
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
            upsert.CommandText = "INSERT OR REPLACE INTO Dofus2Extras (CharacterId, BarLevel, Scrolled, Learnt, Armed) " +
                                 "VALUES ($id, $bar, $scrolled, $learnt, $armed);";
            upsert.Parameters.AddWithValue("$id", CharacterId);
            upsert.Parameters.AddWithValue("$bar", BarLevel);
            upsert.Parameters.AddWithValue("$scrolled", string.Join(',', Scrolled.Select(s => $"{s.Key}:{s.Value}")));
            upsert.Parameters.AddWithValue("$learnt", string.Join(',', Learnt));
            upsert.Parameters.AddWithValue("$armed", Armed ? 1 : 0);
            upsert.ExecuteNonQuery();
        }
    }

    /// <summary>Forgets what was read, so the next look comes from the database (the tests).</summary>
    internal static void Drop(long characterId) => Cache.TryRemove(characterId, out _);
}
