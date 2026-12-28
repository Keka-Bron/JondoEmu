using Microsoft.Data.Sqlite;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class IvoryExchangeTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(120, 0)]
    [InlineData(239, 0)]
    [InlineData(240, 2)]
    [InlineData(359, 2)]
    [InlineData(360, 4)]
    public void KeepOneLotForTheColumn(int earned, int coins)
        => Assert.Equal(coins, IvoryExchange.Coins(earned));

    [Theory]
    [InlineData(".ivoire 6", 6, true)]
    [InlineData(".ivoire 6", 4, false)]
    [InlineData(".ivoire 0", 0, false)]
    [InlineData(".ivoire 6!", 6, false)]
    public void ConfirmOnlyTheExactQuote(string text, int amount, bool valid)
        => Assert.Equal(valid, IvoryExchange.Matches(text, amount));

    private static SqliteConnection World()
    {
        var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var c = db.CreateCommand();
        c.CommandText = @"CREATE TABLE CharacterAchievementCounters(CharacterId,Kind,Key,Count);
            INSERT INTO CharacterAchievementCounters VALUES (1,'Iv',1,361),(1,'Iv',2,240),(1,'Iv',3,200),(1,'Iv',4,200),(2,'Iv',1,361);
            CREATE TABLE CharacterItems(CharacterId,Uid UNIQUE,Gid,Position,Quantity,Effects);";
        c.ExecuteNonQuery();
        return db;
    }

    private static long Number(SqliteConnection db, string sql)
    {
        using var c = db.CreateCommand();
        c.CommandText = sql;
        return (long)c.ExecuteScalar()!;
    }

    [Fact]
    public void CompleteRegionalLotsOnlyAndNoReplay()
    {
        using var db = World();
        long[] before = [361, 240, 200, 200];
        Assert.Contains("6 draconic coins", IvoryExchange.Preview(before));
        Assert.True(IvoryExchange.Pay(db, 1, before, 9, 0, "[]"));
        Assert.False(IvoryExchange.Pay(db, 1, before, 9, 6, "[]"));
        Assert.Equal(6, Number(db, "SELECT Quantity FROM CharacterItems WHERE CharacterId=1 AND Gid=32501"));
        Assert.Equal(641, Number(db, "SELECT SUM(Count) FROM CharacterAchievementCounters WHERE CharacterId=1"));
        Assert.Equal(361, Number(db, "SELECT Count FROM CharacterAchievementCounters WHERE CharacterId=2"));
        Assert.Null(IvoryExchange.Preview([121,120,200,200]));
    }

    [Fact]
    public void StaleBalanceAndWrongStackRollBackTheWholeExchange()
    {
        using var db = World();
        Assert.False(IvoryExchange.Pay(db, 1, [361,360,200,200], 9, 0, "[]"));
        Assert.False(IvoryExchange.Pay(db, 1, [361,240,200,200], 9, 1, "[]"));
        Assert.Equal(1001, Number(db, "SELECT SUM(Count) FROM CharacterAchievementCounters WHERE CharacterId=1"));
        Assert.Equal(0, Number(db, "SELECT COUNT(*) FROM CharacterItems"));
    }

    [Fact]
    public void CreditExistingStackOnce()
    {
        using var db = World();
        using var c = db.CreateCommand();
        c.CommandText = "INSERT INTO CharacterItems VALUES(1,9,32501,63,30,'[]')";
        c.ExecuteNonQuery();
        Assert.True(IvoryExchange.Pay(db, 1, [361,240,200,200], 9, 30, "[]"));
        Assert.Equal(36, Number(db, "SELECT Quantity FROM CharacterItems WHERE Uid=9"));
    }
}
