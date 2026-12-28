using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class MapMobTests
{
    [Fact]
    public void One_read_feeds_spawn_order_and_seeded_room_order_without_sharing_mutable_ids()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        int reads = 0;
        db.CreateFunction("observe", (string json) => { reads++; return json; });
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE GroupsById (Id INTEGER PRIMARY KEY, MapId INTEGER, MobId INTEGER, CellId INTEGER, Members TEXT);
            INSERT INTO GroupsById VALUES
              (1, 200, -2, 42, '[{"id":263,"grade":9,"level":1},{"id":261,"grade":0,"level":150}]'),
              (2, 100, -1, 43, '[{"id":494,"grade":2,"level":200}]'),
              (3, 100, -2, 44, '[{"id":261,"grade":3,"level":170},{"id":52,"grade":4,"level":1}]'),
              (4, 100, -3, 45, '[{"id":52,"grade":0,"level":0}]'),
              (5, 200, -1, 46, 'bad json');
            CREATE VIEW MapMobs AS SELECT Id, MapId, MobId, CellId, observe(Members) AS MembersJson FROM GroupsById;
            """;
        command.ExecuteNonQuery();
        var groups = MapMob.Read(db);
        Assert.Equal(5, reads);
        db.Close();
        Assert.Equal(new[] { 4, 3, 2, 1 }, groups.Select(g => g.Id));
        var ids = groups[3].Members.Select(m => m.Id).ToList();
        ids[0] = 0;
        var pool = new Dreams.MonsterPool(groups, new Dictionary<int, RareMonsterPool.SpawnTemplate>
        {
            [3527] = new(0, true, []), [261] = new(0, false, []), [366] = new(0, true, [])
        });
        Assert.Equal(new[] { 1, 3 }, pool.Groups.Select(g => g.Id));
        Assert.Same(groups[3], pool.Groups[0]);
        Assert.Equal(new MapMob.Member(263, 9, 1), pool.Groups[0].Members[0]);
        Assert.Equal(150, pool.Groups[0].Level);
        Assert.Equal(new[] { 263, 261, 52 }, pool.Strong);
        Assert.Equal(new[] { 366, 3527 }, pool.Bounties);
    }

    [Fact]
    public void An_incomplete_row_can_still_define_a_room_but_not_a_spawn()
    {
        var group = MapMob.Parse(1, 200, -1, 42,
            """[{"id":263,"level":1},{"level":91},{"id":261,"grade":3}]"""u8.ToArray())!;
        Assert.False(group.CanSpawn);
        Assert.Equal(91, group.Level);
        Assert.Equal(new[] { new MapMob.Member(263, 0, 1), new MapMob.Member(261, 3, 0) }, group.Members);

        var broken = MapMob.Parse(2, 200, -2, 43,
            """[{"id":263,"grade":"bad","level":1},{"id":261,"grade":3,"level":70}]"""u8.ToArray())!;
        Assert.False(broken.CanSpawn);
        Assert.Empty(broken.Members);
        Assert.Equal(70, broken.Level);
        Assert.Null(MapMob.Parse(3, 200, -3, 44, """[{"level":"bad"}]"""u8.ToArray()));
    }
}
