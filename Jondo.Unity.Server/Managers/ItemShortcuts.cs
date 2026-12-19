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

    /// <summary>
    /// The item id (Gid) of the inventory stack <paramref name="uid"/> if the character owns it, else null.
    /// The client only sends the stack's uid when a slot is filled, so this is how the server learns
    /// which item the slot is for.
    /// </summary>
    public static int? GidOfStack(long characterId, int uid)
    {
        using var db = Open();
        return GidOfStack(db, null, characterId, uid);
    }

    /// <summary>
    /// Repairs the character's item slots against the stacks he owns, once per bar load. A slot whose
    /// stack exists gets its item id filled in. A slot whose stack is gone moves to another stack of the
    /// same item, or keeps its item id if none is left. A slot with neither a live stack nor an item
    /// id (saved before the id was stored) cannot be recovered and is removed.
    /// </summary>
    internal static void Reconcile(long characterId)
    {
        if (characterId <= 0) return;
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        foreach (var (slot, shortcut) in ShortcutRows.Read(db, characterId, tx))
        {
            if (shortcut.ShortcutCase is not ShortcutCaseShortcutObjectItem { Value: var item }) continue;

            if (GidOfStack(db, tx, characterId, item.ItemUid) is int gid)
            {
                if (item.ItemGid != gid)
                    ShortcutRows.Put(db, tx, characterId, shortcut with { ShortcutCase = new ShortcutCaseShortcutObjectItem(item with { ItemGid = gid }) });
            }
            else if (item.ItemGid != 0)
            {
                if (AnotherStackOf(db, tx, characterId, item.ItemGid) is int uid)
                    ShortcutRows.Put(db, tx, characterId, shortcut with { ShortcutCase = new ShortcutCaseShortcutObjectItem(item with { ItemUid = uid }) });
            }
            else Delete(db, tx, characterId, slot);
        }
        tx.Commit();
    }

    /// <summary>
    /// Called when a new bag stack of the item <paramref name="gid"/> (uid <paramref name="newUid"/>) arrives.
    /// Every bar slot of that item whose own stack no longer exists is pointed at the new stack, so a slot
    /// whose stack was emptied lights up again when the item is gathered anew. Returns the slots changed,
    /// to send to the client.
    /// </summary>
    internal static IReadOnlyList<Shortcut> Relink(long characterId, int gid, int newUid)
    {
        var changed = new List<Shortcut>();
        if (characterId <= 0 || gid == 0) return changed;
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        foreach (var (_, shortcut) in ShortcutRows.Read(db, characterId, tx))
        {
            if (shortcut.ShortcutCase is not ShortcutCaseShortcutObjectItem { Value: var item }) continue;
            if (item.ItemGid != gid || item.ItemUid == newUid) continue;
            if (GidOfStack(db, tx, characterId, item.ItemUid) != null) continue; // its own stack is still there

            var moved = shortcut with { ShortcutCase = new ShortcutCaseShortcutObjectItem(item with { ItemUid = newUid }) };
            ShortcutRows.Put(db, tx, characterId, moved);
            changed.Add(moved);
        }
        tx.Commit();
        return changed;
    }

    /// <summary>
    /// The item id of the character's stack <paramref name="uid"/> on the given connection, or null if
    /// the character has no such stack.
    /// </summary>
    private static int? GidOfStack(SqliteConnection db, SqliteTransaction? tx, long characterId, int uid)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Gid FROM CharacterItems WHERE CharacterId = $c AND Uid = $u LIMIT 1;";
        cmd.Parameters.AddWithValue("$c", characterId);
        cmd.Parameters.AddWithValue("$u", uid);
        return cmd.ExecuteScalar() is long gid ? (int)gid : null;
    }

    /// <summary>
    /// The uid of one of the character's bag stacks of the item <paramref name="gid"/>, or null if he has none.
    /// </summary>
    private static int? AnotherStackOf(SqliteConnection db, SqliteTransaction? tx, long characterId, int gid)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Uid FROM CharacterItems WHERE CharacterId = $c AND Gid = $g AND Position = $p ORDER BY Uid LIMIT 1;";
        cmd.Parameters.AddWithValue("$c", characterId);
        cmd.Parameters.AddWithValue("$g", gid);
        cmd.Parameters.AddWithValue("$p", Equipment.Bag);
        return cmd.ExecuteScalar() is long uid ? (int)uid : null;
    }

    private static SqliteConnection Open()
    {
        var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        return db;
    }
}
