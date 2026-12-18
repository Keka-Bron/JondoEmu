using Jondo.Unity.Server;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>A newer client brings subareas the seeded world never heard of: they get their groups, the rest keep theirs.</summary>
[Collection("MapManager")]
public sealed class SubareaGroupSeedTests
{
    [Fact]
    public void Only_a_subarea_without_a_single_group_is_given_some()
    {
        using var world = new SqliteConnection("Data Source=:memory:");
        world.Open();
        Run(world, """
            CREATE TABLE Monsters (Id INTEGER, NameId INTEGER, Look TEXT, Grades TEXT);
            CREATE TABLE Subareas (Id INTEGER, Monsters TEXT);
            CREATE TABLE MapSubareas (MapId INTEGER, SubAreaId INTEGER);
            CREATE TABLE MapMobs (Id INTEGER PRIMARY KEY, MapId INTEGER, MobId INTEGER, CellId INTEGER, MembersJson TEXT);
            INSERT INTO Monsters VALUES (31, 0, '', '{"Array":[{"level":3}]}');
            INSERT INTO Subareas VALUES (1, '{"Array":[31]}'), (2, '{"Array":[31]}'), (3, '{"Array":[]}');
            INSERT INTO MapSubareas VALUES (9000000001, 1), (9000000002, 1), (9000000003, 2), (9000000004, 3);
            INSERT INTO MapMobs (MapId, MobId, CellId, MembersJson) VALUES (9000000001, -1000007, 300, '[]');
            """);

        DatabaseManager.EnsureMobsSeeded(world);

        // The emptied map of a subarea that has groups elsewhere stays as it was, and so does the one with no monsters.
        Assert.Equal(1L, One(world, "SELECT COUNT(*) FROM MapMobs WHERE MapId IN (9000000001, 9000000002, 9000000004)"));
        Assert.InRange(One(world, "SELECT COUNT(*) FROM MapMobs WHERE MapId = 9000000003"), 2, 4);
        Assert.Equal(-1000008L, One(world, "SELECT MAX(MobId) FROM MapMobs WHERE MapId = 9000000003"));

        long before = One(world, "SELECT COUNT(*) FROM MapMobs");
        DatabaseManager.EnsureMobsSeeded(world);
        Assert.Equal(before, One(world, "SELECT COUNT(*) FROM MapMobs"));
    }

    private static void Run(SqliteConnection world, string sql)
    {
        using var command = world.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static long One(SqliteConnection world, string sql)
    {
        using var command = world.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }
}
