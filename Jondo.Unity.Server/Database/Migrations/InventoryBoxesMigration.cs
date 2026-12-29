using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Database.Migrations;

/// <summary>
/// The sorting boxes a character makes for his inventory, and the stacks he keeps in each. An item
/// leaves the bag in dozens of ways (dropped, sold, traded, destroyed, merged into another stack) and
/// every one of them deletes its row, so the trigger is what takes it out of its boxes: a uid handed
/// out again later must not turn up in the box of the item that had it before.
/// </summary>
internal static class InventoryBoxesMigration
{
    internal const string Name = "20261229-inventory-boxes";

    /// <summary>Applies to an open world connection; false when already recorded.</summary>
    internal static bool Apply(SqliteConnection db)
    {
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$name", Name);
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS JondoMigrations (Name TEXT PRIMARY KEY, AppliedAt TEXT NOT NULL);
            SELECT 1 FROM JondoMigrations WHERE Name = $name;";
        if (cmd.ExecuteScalar() != null)
        {
            tx.Commit();
            return false;
        }

        cmd.CommandText = @"
            CREATE TABLE CharacterInventoryBoxes (
                Uuid        TEXT    NOT NULL PRIMARY KEY,
                CharacterId INTEGER NOT NULL,
                Place       INTEGER NOT NULL,
                Name        TEXT    NOT NULL,
                Picto       INTEGER NOT NULL,
                UNIQUE (CharacterId, Place));
            CREATE TABLE CharacterInventoryBoxItems (
                ItemUid     INTEGER NOT NULL,
                BoxUuid     TEXT    NOT NULL,
                CharacterId INTEGER NOT NULL,
                PRIMARY KEY (ItemUid, BoxUuid));
            CREATE INDEX idx_inventory_box_items_character ON CharacterInventoryBoxItems(CharacterId);
            CREATE TRIGGER trg_item_leaves_its_boxes AFTER DELETE ON CharacterItems
            BEGIN
                DELETE FROM CharacterInventoryBoxItems WHERE ItemUid = OLD.Uid;
            END;";
        cmd.ExecuteNonQuery();
        cmd.CommandText = "INSERT INTO JondoMigrations (Name, AppliedAt) VALUES ($name, strftime('%Y-%m-%dT%H:%M:%fZ','now'));";
        cmd.ExecuteNonQuery();
        tx.Commit();
        return true;
    }
}
