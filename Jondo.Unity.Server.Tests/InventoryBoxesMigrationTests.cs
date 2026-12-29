using Jondo.Unity.Server.Database.Migrations;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Server.Tests;

// Each migration runs against an isolated in-memory database.
public sealed class InventoryBoxesMigrationTests
{
    [Fact]
    public void It_is_applied_once_and_keeps_what_was_saved_since()
    {
        using var db = Open();
        Assert.True(InventoryBoxesMigration.Apply(db));
        Execute(db, "INSERT INTO CharacterInventoryBoxes VALUES ('a', 1, 1, 'Ores', 2);");
        Assert.False(InventoryBoxesMigration.Apply(db));
        Assert.Equal(1L, Scalar(db, "SELECT COUNT(*) FROM CharacterInventoryBoxes;"));
    }

    [Fact]
    public void An_item_deleted_by_any_statement_leaves_its_boxes_and_one_only_changed_stays()
    {
        using var db = Open();
        InventoryBoxesMigration.Apply(db);
        Execute(db, @"INSERT INTO CharacterItems (Uid, CharacterId, Quantity) VALUES (10, 1, 5), (11, 1, 1);
            INSERT INTO CharacterInventoryBoxItems VALUES (10, 'a', 1), (10, 'b', 1), (11, 'a', 1);
            UPDATE CharacterItems SET Quantity = 4 WHERE Uid = 11;
            DELETE FROM CharacterItems WHERE Uid = 10;");
        Assert.Equal(11L, Scalar(db, "SELECT SUM(ItemUid) FROM CharacterInventoryBoxItems;"));
    }

    private static SqliteConnection Open()
    {
        var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        Execute(db, "CREATE TABLE CharacterItems (Uid INTEGER PRIMARY KEY, CharacterId INTEGER, Quantity INTEGER);");
        return db;
    }

    private static void Execute(SqliteConnection db, string sql) { using var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
    private static object? Scalar(SqliteConnection db, string sql) { using var cmd = db.CreateCommand(); cmd.CommandText = sql; return cmd.ExecuteScalar(); }
}
