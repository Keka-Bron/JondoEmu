using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The sorting boxes of a character's inventory. A box holds stacks by their uid and an item may be in
/// several at once: the client keeps a set of boxes on each item. An item that leaves the bag leaves
/// them by itself (<see cref="Database.Migrations.InventoryBoxesMigration"/>).
/// </summary>
internal static class InventoryBoxes
{
    /// <summary>The views the client has for them, StorageCustomView1 to 8.</summary>
    internal const int Most = 8;

    /// <summary>The client's own limit, TagEditorUi.HardcodedMaxLength.</summary>
    internal const int LongestName = 25;

    internal sealed record Box(string Uuid, string Name, int Picto, IReadOnlyList<int> Items);

    /// <summary>The character's boxes in the order he made them. Not being able to read them does not keep him out of the world.</summary>
    internal static IReadOnlyList<Box> Of(long characterId)
    {
        var boxes = new List<Box>();
        if (characterId <= 0) return boxes;
        try
        {
            using var db = Open();
            using var cmd = Command(db, null, @"
                SELECT b.Uuid, b.Name, b.Picto, i.ItemUid FROM CharacterInventoryBoxes b
                LEFT JOIN CharacterInventoryBoxItems i ON i.BoxUuid = b.Uuid AND i.CharacterId = b.CharacterId
                WHERE b.CharacterId = $c ORDER BY b.Place, i.ItemUid;", characterId);
            using var rows = cmd.ExecuteReader();
            while (rows.Read())
            {
                string uuid = rows.GetString(0);
                if (boxes.Count == 0 || boxes[^1].Uuid != uuid)
                    boxes.Add(new(uuid, rows.GetString(1), rows.GetInt32(2), new List<int>()));
                if (!rows.IsDBNull(3)) ((List<int>)boxes[^1].Items).Add(rows.GetInt32(3));
            }
        }
        catch (SqliteException ex)
        {
            Console.WriteLine($"[Inventory] Could not read the sorting boxes of {characterId}: {ex.Message}");
        }
        return boxes;
    }

    /// <summary>The uuid of the new box, or empty when it is refused.</summary>
    internal static string Create(long characterId, string name, int picto)
    {
        if (characterId <= 0 || !IsName(name)) return "";
        string uuid = Guid.NewGuid().ToString();
        using var db = Open();
        // One statement, so two requests at once cannot both take the last place.
        using var cmd = Command(db, null, @"
            INSERT INTO CharacterInventoryBoxes (Uuid, CharacterId, Place, Name, Picto)
            SELECT $u, $c, COALESCE(MAX(Place), 0) + 1, $n, $p FROM CharacterInventoryBoxes
            WHERE CharacterId = $c HAVING COUNT(*) < $most;", characterId);
        cmd.Parameters.AddWithValue("$u", uuid);
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$p", picto);
        cmd.Parameters.AddWithValue("$most", Most);
        return cmd.ExecuteNonQuery() == 1 ? uuid : "";
    }

    internal static bool Update(long characterId, string uuid, string name, int picto)
    {
        if (!IsName(name)) return false;
        using var db = Open();
        using var cmd = Command(db, null,
            "UPDATE CharacterInventoryBoxes SET Name = $n, Picto = $p WHERE Uuid = $u AND CharacterId = $c;", characterId);
        cmd.Parameters.AddWithValue("$u", uuid);
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$p", picto);
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>The box goes; what was in it stays in the bag.</summary>
    internal static bool Delete(long characterId, string uuid)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = Command(db, tx, "DELETE FROM CharacterInventoryBoxItems WHERE BoxUuid = $u AND CharacterId = $c;", characterId);
        cmd.Parameters.AddWithValue("$u", uuid);
        cmd.ExecuteNonQuery();
        cmd.CommandText = "DELETE FROM CharacterInventoryBoxes WHERE Uuid = $u AND CharacterId = $c;";
        bool gone = cmd.ExecuteNonQuery() == 1;
        tx.Commit();
        return gone;
    }

    /// <summary>Puts items in their boxes; answers those whose item and box are both his, already there or not.</summary>
    internal static IReadOnlyList<int> Put(long characterId, IEnumerable<(int Item, string Box)> links)
        => Move(characterId, links, "INSERT OR IGNORE INTO CharacterInventoryBoxItems (ItemUid, BoxUuid, CharacterId) VALUES ($i, $u, $c);");

    /// <summary>Takes items out of their boxes; answers those whose item and box are both his.</summary>
    internal static IReadOnlyList<int> Take(long characterId, IEnumerable<(int Item, string Box)> links)
        => Move(characterId, links, "DELETE FROM CharacterInventoryBoxItems WHERE ItemUid = $i AND BoxUuid = $u AND CharacterId = $c;");

    private static IReadOnlyList<int> Move(long characterId, IEnumerable<(int Item, string Box)> links, string change)
    {
        var moved = new List<int>();
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var his = Command(db, tx, @"
            SELECT 1 WHERE EXISTS (SELECT 1 FROM CharacterInventoryBoxes WHERE Uuid = $u AND CharacterId = $c)
                       AND EXISTS (SELECT 1 FROM CharacterItems WHERE Uid = $i AND CharacterId = $c);", characterId);
        using var write = Command(db, tx, change, characterId);
        foreach (var cmd in new[] { his, write })
        {
            cmd.Parameters.Add("$i", SqliteType.Integer);
            cmd.Parameters.Add("$u", SqliteType.Text);
        }
        foreach (var (item, box) in links.Distinct())
        {
            foreach (var cmd in new[] { his, write })
            {
                cmd.Parameters["$i"].Value = item;
                cmd.Parameters["$u"].Value = box;
            }
            if (his.ExecuteScalar() == null) continue;
            write.ExecuteNonQuery();
            moved.Add(item);
        }
        tx.Commit();
        return moved.Distinct().ToArray();
    }

    private static bool IsName(string name) => !string.IsNullOrEmpty(name) && name.Length <= LongestName;

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, long characterId)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$c", characterId);
        return cmd;
    }

    private static SqliteConnection Open()
    {
        var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        return db;
    }
}
