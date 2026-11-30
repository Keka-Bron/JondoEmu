using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Database;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>The general bar. DatabaseManager initializes its table before serving sessions.</summary>
public static class ItemShortcuts
{
    public static SortedDictionary<int, Shortcut> Of(long characterId)
    {
        if (characterId <= 0) return new();
        using var db = Open();
        return ShortcutRows.Read(db, characterId);
    }

    public static void Put(long characterId, Shortcut shortcut)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(characterId);
        using var db = Open();
        ShortcutRows.Put(db, null, characterId, shortcut);
    }

    public static void Remove(long characterId, int slot)
    {
        using var db = Open();
        Delete(db, null, characterId, slot);
    }

    public static (Shortcut? First, Shortcut? Second) Swap(long characterId, int first, int second)
    {
        using var db = Open();
        return Swap(db, characterId, first, second);
    }

    internal static (Shortcut? First, Shortcut? Second) Swap(SqliteConnection db, long characterId, int first, int second)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfNegative(second);
        using var tx = db.BeginTransaction(deferred: false);
        var slots = ShortcutRows.Read(db, characterId, tx);
        slots.TryGetValue(first, out var atFirst);
        slots.TryGetValue(second, out var atSecond);
        if (first != second)
        {
            Delete(db, tx, characterId, first);
            Delete(db, tx, characterId, second);
            if (atSecond != null) ShortcutRows.Put(db, tx, characterId, atSecond = atSecond with { SlotId = first });
            if (atFirst != null) ShortcutRows.Put(db, tx, characterId, atFirst = atFirst with { SlotId = second });
        }
        tx.Commit();
        return (atSecond, atFirst);
    }

    internal static int[] Clear(long characterId)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var slots = ShortcutRows.Read(db, characterId, tx).Keys.ToArray();
        Delete(db, tx, characterId);
        tx.Commit();
        return slots;
    }

    internal static void Forget(long characterId)
    {
        using var db = Open();
        Delete(db, null, characterId);
    }

    private static void Delete(SqliteConnection db, SqliteTransaction? tx, long characterId, int? slot = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM CharacterItemShortcuts WHERE CharacterId = $c";
        cmd.Parameters.AddWithValue("$c", characterId);
        if (slot.HasValue)
        {
            cmd.CommandText += " AND Slot = $s";
            cmd.Parameters.AddWithValue("$s", slot.Value);
        }
        cmd.ExecuteNonQuery();
    }

    private static SqliteConnection Open()
    {
        var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        return db;
    }
}
