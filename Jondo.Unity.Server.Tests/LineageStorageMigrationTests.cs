using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class LineageStorageMigrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legacy_selection_and_each_lineages_experience_survive_the_upstream_schema(bool hasExperience)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE CharacterLineages(CharacterId INTEGER PRIMARY KEY,LineageId INTEGER NOT NULL);" +
            "INSERT INTO CharacterLineages VALUES(100,6),(101,9);";
        command.ExecuteNonQuery();
        if (hasExperience)
        {
            command.CommandText = "CREATE TABLE CharacterLineageExperience(CharacterId INTEGER,LineageId INTEGER,Experience INTEGER);" +
                "INSERT INTO CharacterLineageExperience VALUES(100,4,253091),(100,6,19),(101,9,38);";
            command.ExecuteNonQuery();
        }
        Lineages.EnsureSchema(connection);
        command.CommandText = "SELECT LineageId FROM CharacterLineages WHERE CharacterId=100 AND Followed=1;";
        Assert.Equal(6L, (long)command.ExecuteScalar()!);
        command.CommandText = "SELECT Experience FROM CharacterLineages WHERE CharacterId=100 AND LineageId=6;";
        Assert.Equal(hasExperience ? 19L : 0L, (long)command.ExecuteScalar()!);
        if (hasExperience)
        {
            command.CommandText = "SELECT Experience FROM CharacterLineages WHERE CharacterId=100 AND LineageId=4;";
            Assert.Equal(253091L, (long)command.ExecuteScalar()!);
        }
        // A second initialization cannot restore stale XP or undo a subsequent choice.
        command.CommandText = "UPDATE CharacterLineages SET Experience=99 WHERE CharacterId=100 AND LineageId=6;";
        command.ExecuteNonQuery();
        Lineages.EnsureSchema(connection);
        command.CommandText = "SELECT Experience FROM CharacterLineages WHERE CharacterId=100 AND LineageId=6;";
        Assert.Equal(99L, (long)command.ExecuteScalar()!);
        command.CommandText = "SELECT COUNT(*) FROM CharacterLineagesLegacy38;";
        Assert.Equal(2L, (long)command.ExecuteScalar()!);
    }

    [Fact]
    public void A_fresh_database_accepts_multiple_lineages_per_character()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        Lineages.EnsureSchema(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO CharacterLineages VALUES(1,4,19,1),(1,6,38,0); SELECT COUNT(*) FROM CharacterLineages;";
        Assert.Equal(2L, (long)command.ExecuteScalar()!);
    }
}
