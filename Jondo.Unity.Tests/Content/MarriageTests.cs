using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class MarriageTests
{
    [Theory]
    [InlineData(329, 358, true)]
    [InlineData(358, 329, true)]
    [InlineData(329, 329, false)]
    [InlineData(330, 358, false)]
    [InlineData(325, 329, false)]
    public void CeremonyUsesBothMarks(int first, int second, bool allowed)
        => Assert.Equal(allowed, Server.Handlers.Church.AtAltar(first, second));

    private static SqliteConnection World()
    {
        var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var seed = db.CreateCommand();
        seed.CommandText = """
            CREATE TABLE Characters (Id INTEGER PRIMARY KEY, ServerId INTEGER, Kamas INTEGER);
            INSERT INTO Characters VALUES (1, 1, 70000), (2, 1, 40000), (3, 1, 50000), (4, 2, 0);
            """;
        seed.ExecuteNonQuery();
        Marriages.Initialize(db);
        Marriages.Initialize(db);
        return db;
    }

    [Fact]
    public void CeremonyChecksBothSidesOfExistingPairsAndTheWorld()
    {
        using var db = World();
        Assert.False(Marriages.Marry(db, 1, 1));
        Assert.False(Marriages.Marry(db, 1, 4));
        Assert.False(Marriages.Marry(db, 1, 5));
        Assert.True(Marriages.Marry(db, 3, 2));
        Assert.Equal(3, Marriages.SpouseOf(db, 2));
        Assert.Equal(2, Marriages.SpouseOf(db, 3));
        Assert.False(Marriages.Marry(db, 1, 2));
        Assert.False(Marriages.Marry(db, 1, 3));
        Assert.False(Marriages.Marry(db, 2, 3));
        Assert.Equal(0, Marriages.SpouseOf(db, 1));
    }

    [Fact]
    public void DivorceChargesOnceAndCannotEndALaterMarriageWithSomeoneElse()
    {
        using var db = World();
        Assert.True(Marriages.Marry(db, 2, 1));
        Assert.False(Marriages.Divorce(db, 2, 1, 40000));
        Assert.Equal(1, Marriages.SpouseOf(db, 2));
        Assert.True(Marriages.Divorce(db, 1, 2, 70000));
        Assert.Equal(0, Marriages.SpouseOf(db, 2));
        Assert.False(Marriages.Divorce(db, 1, 2, 70000));
        Assert.True(Marriages.Marry(db, 1, 3));
        Assert.False(Marriages.Divorce(db, 1, 2, 70000));
        Assert.Equal(3, Marriages.SpouseOf(db, 1));
        using var balances = db.CreateCommand();
        balances.CommandText = "SELECT Kamas FROM Characters ORDER BY Id";
        using var reader = balances.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(20000, reader.GetInt64(0));
        Assert.True(reader.Read());
        Assert.Equal(40000, reader.GetInt64(0));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void DeletingEitherCharacterFreesTheOther(long removed, long survivor)
    {
        using var db = World();
        Assert.True(Marriages.Marry(db, removed, survivor));
        using var delete = db.CreateCommand();
        delete.CommandText = "DELETE FROM Characters WHERE Id = $removed";
        delete.Parameters.AddWithValue("$removed", removed);
        delete.ExecuteNonQuery();
        Assert.Equal(0, Marriages.SpouseOf(db, survivor));
        Assert.True(Marriages.Marry(db, survivor, 3));
    }
}
