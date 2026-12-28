using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class RareMonsterTemplateTests
{
    [Fact]
    public void One_read_feeds_both_pools_without_sharing_placements_or_using_the_ordinary_monsters_zones()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        int reads = 0;
        // Count row visits, not references to Data within the SQL projection.
        db.CreateFunction("observe", (long id) => { reads++; return true; });
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE RowsOfMonsters (Id INTEGER PRIMARY KEY, Data TEXT);
            INSERT INTO RowsOfMonsters VALUES
              (1, '{"subareas":{"Array":[8,9]}}'),
              (2, '{"correspondingMiniBossId":1,"subareas":{"Array":[7]}}'),
              (3, '{"isBounty":1,"subareas":{"Array":[8]}}'),
              (4, '{"isBounty":2,"subareas":{"Array":[8]}}'),
              (5, '{"correspondingMiniBossId":6}'),
              (7, 'not json');
            CREATE VIEW MonsterTemplates AS SELECT Id, Data FROM RowsOfMonsters WHERE observe(Id);
            """;
        command.ExecuteNonQuery();
        var flags = new Dictionary<int, long>();
        var templates = RareMonsterPool.ReadSpawnTemplates(db, flags);
        Assert.Equal(6, reads);
        Assert.False(templates.ContainsKey(7));
        Assert.False(flags.ContainsKey(7));
        Assert.Equal(5, flags.Count);
        db.Close();

        try
        {
            Archimonsters.Initialize(templates);
            WantedMonsters.Initialize(templates, id => id == 3);
            var group = new List<int> { 2 };
            Archimonsters.MayComeBack(7, group);
            Assert.Equal(2, Assert.Single(group));
            Archimonsters.MayComeBack(9, group);
            Assert.Equal(1, Assert.Single(group));
            WantedMonsters.MayComeBack(8, group);
            Assert.Equal(new[] { 1, 4 }, group);

            Assert.Equal(1, Archimonsters.Thin(123, 1, group, draw: false));
            Assert.Equal(4, WantedMonsters.Thin(123, 1, group, draw: false));
            var other = new List<int> { 1, 3, 4, 6 };
            Archimonsters.Thin(124, 2, other, draw: false, mayStand: false);
            WantedMonsters.Thin(124, 2, other, draw: false);
            Assert.Equal(new[] { 2, 3, 0, 5 }, other);
        }
        finally
        {
            var empty = new Dictionary<int, RareMonsterPool.SpawnTemplate>();
            Archimonsters.Initialize(empty);
            WantedMonsters.Initialize(empty, _ => false);
        }
    }

    [Fact]
    public void Spawn_projection_preserves_64_bit_flags_and_skips_invalid_rows_without_losing_later_ones()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE MonsterTemplates (Id INTEGER PRIMARY KEY, Data TEXT);
            INSERT INTO MonsterTemplates VALUES
              (1, '{"m_flags":4294967312,"subareas":{"Array":[8,null,9,"10"]}}'),
              (2, NULL), (3, 'not json'),
              (4, '{"isBounty":1,"subareas":{"Array":"invalid"}}'),
              (5, '{"correspondingMiniBossId":2,"m_flags":64}'),
              (6, $deep);
            """;
        command.Parameters.AddWithValue("$deep",
            "{\"subareas\":{\"Array\":" + new string('[', 70) + "0" + new string(']', 70) + "}}");
        command.ExecuteNonQuery();
        var flags = new Dictionary<int, long>();
        var templates = RareMonsterPool.ReadSpawnTemplates(db, flags);
        Assert.Equal(new[] { 8, 9 }, templates[1].Zones);
        Assert.Equal(4294967312L, flags[1]);
        Assert.False(templates.ContainsKey(2));
        Assert.Equal(0, flags[2]);
        Assert.False(templates.ContainsKey(3));
        Assert.False(flags.ContainsKey(3));
        Assert.True(templates[4].IsBounty);
        Assert.Empty(templates[4].Zones);
        Assert.Equal(0, flags[4]);
        Assert.Equal(2, templates[5].ArchmonsterId);
        Assert.Equal(64, flags[5]);
        Assert.False(templates.ContainsKey(6));
        Assert.Equal(0, flags[6]);
    }

    [Fact]
    public void A_second_read_uses_the_current_world_and_templates_do_not_borrow_the_json_document()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE MonsterTemplates (Id INTEGER, Data TEXT);
            INSERT INTO MonsterTemplates VALUES (1, '{"isBounty":1,"subareas":{"Array":[42]}}'), (2, NULL);
            """;
        command.ExecuteNonQuery();
        var first = RareMonsterPool.ReadSpawnTemplates(db);
        var full = RareMonsterPool.ReadTemplates(db);
        command.CommandText = "UPDATE MonsterTemplates SET Data = '{}' WHERE Id = 1;";
        command.ExecuteNonQuery();
        var second = RareMonsterPool.ReadSpawnTemplates(db);
        Assert.Single(first);
        Assert.True(first[1].IsBounty);
        Assert.Equal(42, Assert.Single(first[1].Zones));
        Assert.Equal(1, full[1].GetProperty("isBounty").GetInt32());
        Assert.False(second[1].IsBounty);
        Assert.Empty(second[1].Zones);
    }
}
