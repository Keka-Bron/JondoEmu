using System;
using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Alignment = Jondo.Unity.Server.Managers.Alignments.Alignment;

namespace Jondo.Unity.Server.Managers;

/// <summary>The alignments kept in one database: this world's (<see cref="Alignments"/>), or the 2.x characters'.</summary>
public sealed class AlignmentBook(Func<string> connectionString)
{
    private readonly ConcurrentDictionary<long, Alignment> _known = new();
    private readonly object _tableLock = new();
    private bool _tableReady;

    public Alignment Of(long characterId)
        => characterId == 0 ? Alignments.Unsworn : _known.GetOrAdd(characterId, Read);

    /// <summary>The side as the criterion «Ps» counts it: 0 neutral, 1 Bonta, 2 Brakmar.</summary>
    public int CriterionSide(long characterId) => Of(characterId).Side - Alignments.Neutral;

    /// <summary>The city with the fewer sworn characters, or Neutral while both have as many.</summary>
    public int Minority()
    {
        try
        {
            using var connection = new SqliteConnection(connectionString());
            connection.Open();
            EnsureTable(connection);
            var command = connection.CreateCommand();
            command.CommandText = "SELECT COALESCE(SUM(Side = $b), 0), COALESCE(SUM(Side = $k), 0) FROM CharacterAlignments;";
            command.Parameters.AddWithValue("$b", Alignments.Bonta);
            command.Parameters.AddWithValue("$k", Alignments.Brakmar);
            using var reader = command.ExecuteReader();
            return reader.Read() ? Alignments.Fewer(reader.GetInt64(0), reader.GetInt64(1)) : Alignments.Neutral;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Alignment] Could not count the cities: {ex.Message}");
            return Alignments.Neutral;
        }
    }

    /// <summary>Sworn to a city, or back to neutral: kept, with when. PvP starts off.</summary>
    public Alignment Set(long characterId, int side, long nowMs)
    {
        var alignment = new Alignment(side, 0, nowMs);
        _known[characterId] = alignment;
        Store(characterId, alignment);
        return alignment;
    }

    /// <summary>
    /// Honour and dishonour won or lost, neither below nothing nor honour over its most; a
    /// neutral one has none. The grade is the new honour's.
    /// </summary>
    public Alignment AddHonour(long characterId, int honour, int dishonour = 0)
    {
        var alignment = Of(characterId);
        if (!alignment.Sworn || (honour == 0 && dishonour == 0)) return alignment;
        int kept = Math.Clamp(alignment.Honour + honour, 0, Managers.Honour.Most);
        alignment = alignment with
        {
            Honour = kept,
            Dishonour = Math.Max(0, alignment.Dishonour + dishonour),
            Grade = Managers.Honour.GradeOf(kept),
        };
        _known[characterId] = alignment;
        Store(characterId, alignment);
        return alignment;
    }

    /// <summary>PvP switched on or off; a neutral one has none to switch.</summary>
    public Alignment SetPvp(long characterId, bool on)
    {
        var alignment = Of(characterId);
        if (!alignment.Sworn || alignment.Pvp == on) return alignment;
        alignment = alignment with { Pvp = on };
        _known[characterId] = alignment;
        Store(characterId, alignment);
        return alignment;
    }

    /// <summary>For the tests: forget what was read.</summary>
    internal void Forget(long characterId) => _known.TryRemove(characterId, out _);

    private void EnsureTable(SqliteConnection connection)
    {
        if (_tableReady) return;
        lock (_tableLock)
        {
            if (_tableReady) return;
            var command = connection.CreateCommand();
            command.CommandText = @"CREATE TABLE IF NOT EXISTS CharacterAlignments (
                    CharacterId INTEGER PRIMARY KEY,
                    Side        INTEGER NOT NULL,
                    Grade       INTEGER NOT NULL DEFAULT 0,
                    ChangedMs   INTEGER NOT NULL DEFAULT 0,
                    Pvp         INTEGER NOT NULL DEFAULT 0);";
            command.ExecuteNonQuery();

            // A table made before PvP, or before honour, gets its columns.
            foreach (string column in new[] { "Pvp", "Honour", "Dishonour" })
            {
                command.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('CharacterAlignments') WHERE name = '{column}';";
                if (Convert.ToInt64(command.ExecuteScalar()) != 0) continue;
                command.CommandText = $"ALTER TABLE CharacterAlignments ADD COLUMN {column} INTEGER NOT NULL DEFAULT 0;";
                command.ExecuteNonQuery();
            }
            _tableReady = true;
        }
    }

    private Alignment Read(long characterId)
    {
        try
        {
            using var connection = new SqliteConnection(connectionString());
            connection.Open();
            EnsureTable(connection);
            var command = connection.CreateCommand();
            command.CommandText = "SELECT Side, Grade, ChangedMs, Pvp, Honour, Dishonour FROM CharacterAlignments WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", characterId);
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new Alignment(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt64(2), reader.GetInt64(3) != 0,
                                reader.GetInt32(4), reader.GetInt32(5))
                : Alignments.Unsworn;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Alignment] Could not read {characterId}'s alignment: {ex.Message}");
            return Alignments.Unsworn;
        }
    }

    private void Store(long characterId, Alignment alignment)
    {
        try
        {
            using var connection = new SqliteConnection(connectionString());
            connection.Open();
            EnsureTable(connection);
            var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO CharacterAlignments (CharacterId, Side, Grade, ChangedMs, Pvp, Honour, Dishonour) " +
                                  "VALUES ($id, $side, $grade, $when, $pvp, $honour, $dishonour) ON CONFLICT(CharacterId) DO UPDATE SET " +
                                  "Side = excluded.Side, Grade = excluded.Grade, ChangedMs = excluded.ChangedMs, Pvp = excluded.Pvp, " +
                                  "Honour = excluded.Honour, Dishonour = excluded.Dishonour;";
            command.Parameters.AddWithValue("$honour", alignment.Honour);
            command.Parameters.AddWithValue("$dishonour", alignment.Dishonour);
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$side", alignment.Side);
            command.Parameters.AddWithValue("$grade", alignment.Grade);
            command.Parameters.AddWithValue("$when", alignment.ChangedMs);
            command.Parameters.AddWithValue("$pvp", alignment.Pvp ? 1 : 0);
            command.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Alignment] Could not keep {characterId}'s alignment: {ex.Message}");
        }
    }
}
