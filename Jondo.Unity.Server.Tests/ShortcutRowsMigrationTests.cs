using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Database;
using Jondo.Unity.Server.Database.Migrations;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ShortcutRowsMigrationTests
{
    private const string Legacy = """
        CREATE TABLE CharacterItemShortcuts (CharacterId INTEGER NOT NULL, Slot INTEGER NOT NULL,
            Shortcut BLOB NOT NULL, PRIMARY KEY (CharacterId,Slot));
        """;

    [Fact]
    public void Both_profiles_upgrade_the_same_historical_bytes_to_the_same_ordered_bars()
    {
        using var db = Open();
        Exec(db, Legacy);
        // Historical message bytes, independent of the selected wire codec. Empty spell message is melee.
        Exec(db, """
            INSERT INTO CharacterItemShortcuts VALUES
              (11,6,X'100642030A016F'), (11,2,X'10022203120170'), (11,4,X'10043A02082A'),
              (11,0,X'3200'), (11,1,X'10014A04101A181B'), (11,3,X'10030A02102B'),
              (11,5,X'10051A02182C'), (12,5,X'10051A021001');
            """);
        Assert.True(ShortcutRowsMigration.Apply(db));
        Assert.False(ShortcutRowsMigration.Apply(db));
        Assert.Equal(new Shortcut[] {
            new(0, new ShortcutCaseShortcutSpell(new(0))), new(1, new ShortcutCaseShortcutObjectItem(new(26, 27))),
            new(2, new ShortcutCaseShortcutPreset(new("p"))), new(3, new ShortcutCaseShortcutEmote(new(43))),
            new(4, new ShortcutCaseShortcutSmiley(new(42))), new(5, new ShortcutCaseShortcutCosmeticObject(new(false, 44))),
            new(6, new ShortcutCaseShortcutOutfit(new("o"))) }, ShortcutRows.Read(db, 11).Values);
        Assert.Equal(new Shortcut(5, new ShortcutCaseShortcutCosmeticObject(new(true, 0))), Assert.Single(ShortcutRows.Read(db, 12)).Value);
        Assert.Equal(0L, Scalar(db, "SELECT count(*) FROM pragma_table_info('CharacterItemShortcuts') WHERE name='Shortcut';"));
    }

    [Theory]
    [InlineData("FF")]       // malformed
    [InlineData("1001")]     // no content
    [InlineData("10015200")] // unknown branch only
    [InlineData("10023200")] // disagrees with slot 1
    public void Bad_second_slot_preserves_original_bytes_and_ledger_for_retry(string badHex)
    {
        using var db = Open();
        Exec(db, Legacy);
        Exec(db, "CREATE TABLE JondoMigrations (Name TEXT PRIMARY KEY, AppliedAt TEXT NOT NULL);");
        Exec(db, "INSERT INTO JondoMigrations VALUES ('prior','then');");
        Exec(db, $"INSERT INTO CharacterItemShortcuts VALUES (21,0,X'3200'),(21,1,X'{badHex}');");
        var error = Assert.Throws<InvalidDataException>(() => ShortcutRowsMigration.Apply(db));
        Assert.Contains("character 21, slot 1", error.Message);
        Assert.Equal("3200", Scalar(db, "SELECT hex(Shortcut) FROM CharacterItemShortcuts WHERE Slot=0;"));
        Assert.Equal(badHex, Scalar(db, "SELECT hex(Shortcut) FROM CharacterItemShortcuts WHERE Slot=1;"));
        Assert.Equal("prior", Scalar(db, "SELECT group_concat(Name) FROM JondoMigrations;"));
        Exec(db, "UPDATE CharacterItemShortcuts SET Shortcut=X'10013200' WHERE Slot=1;");
        Assert.True(ShortcutRowsMigration.Apply(db));
    }

    [Fact]
    public void Fresh_world_accepts_new_writes_and_rejects_ambiguous_rows()
    {
        using var db = Open();
        Assert.True(ShortcutRowsMigration.Apply(db));
        Assert.Empty(ShortcutRows.Read(db, 11));
        ShortcutRows.Put(db, null, 11, new(1, new ShortcutCaseShortcutSpell(new(0))));
        var outfit = new Shortcut(1, new ShortcutCaseShortcutOutfit(new("")));
        ShortcutRows.Put(db, null, 11, outfit);
        Assert.False(ShortcutRowsMigration.Apply(db));
        Assert.Equal(outfit, Assert.Single(ShortcutRows.Read(db, 11)).Value);
        foreach (var values in new[] { "'spell',NULL,NULL", "'spell',0,1", "'new-kind',NULL,NULL" })
            Assert.Throws<SqliteException>(() => Exec(db, $"INSERT INTO CharacterItemShortcuts (CharacterId,Slot,Kind,SpellId,ItemGid) VALUES (11,2,{values});"));
    }

    [Fact]
    public void Failed_swap_rolls_back_both_slots_and_successful_swap_can_move_to_empty()
    {
        using var db = Open();
        ShortcutRowsMigration.Apply(db);
        var a = new Shortcut(1, new ShortcutCaseShortcutPreset(new("a")));
        var b = new Shortcut(2, new ShortcutCaseShortcutOutfit(new("b")));
        ShortcutRows.Put(db, null, 11, a);
        ShortcutRows.Put(db, null, 11, b);
        Exec(db, "CREATE TRIGGER fail BEFORE INSERT ON CharacterItemShortcuts WHEN NEW.Slot=2 BEGIN SELECT RAISE(ABORT,'test'); END;");
        Assert.Throws<SqliteException>(() => ItemShortcuts.Swap(db, 11, 1, 2));
        Assert.Equal(new[] { a, b }, ShortcutRows.Read(db, 11).Values);
        Exec(db, "DROP TRIGGER fail;");
        Assert.Equal((b with { SlotId = 1 }, a with { SlotId = 2 }), ItemShortcuts.Swap(db, 11, 1, 2));
        var moved = ItemShortcuts.Swap(db, 11, 1, 3);
        Assert.Null(moved.First);
        Assert.Equal(b with { SlotId = 3 }, moved.Second);
        Assert.Equal(new[] { a with { SlotId = 2 }, b with { SlotId = 3 } }, ShortcutRows.Read(db, 11).Values);
    }

    private static SqliteConnection Open()
    {
        var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        return db;
    }

    private static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
