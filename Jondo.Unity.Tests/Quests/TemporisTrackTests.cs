using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisTrackTests
{
    [Fact]
    public void LeagueNeedsTheFirstQuestAndFiveWinsAndPaysBothRewardsOnce()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE CharacterAchievementCounters(CharacterId,Kind,Key,Count,PRIMARY KEY(CharacterId,Kind,Key));" +
            "CREATE TABLE CharacterItems(CharacterId,Uid INTEGER PRIMARY KEY,Gid,Position,Quantity,Effects);" +
            "CREATE TABLE CharacterElements(CharacterId,ElementId);" +
            "CREATE TABLE CharacterQuests(CharacterId,QuestId,Completed);" +
            "INSERT INTO CharacterElements VALUES(1,-2494101),(1,-2494102),(1,-2494103),(1,-2494105),(2,-2494104)";
        cmd.ExecuteNonQuery();
        bool Claim(int b) => OsatopiaTrack.PayLeague(db,1,1,b,"[]","[]");
        Assert.False(Claim(2));
        cmd.CommandText = "INSERT INTO CharacterQuests VALUES(1,2494,1)";
        cmd.ExecuteNonQuery();
        Assert.False(Claim(2));
        cmd.CommandText = "INSERT INTO CharacterElements VALUES(1,-2494104);UPDATE CharacterQuests SET Completed=0";
        cmd.ExecuteNonQuery();
        Assert.False(Claim(2));
        cmd.CommandText = "UPDATE CharacterQuests SET Completed=1";
        cmd.ExecuteNonQuery();
        Assert.Throws<SqliteException>(() => Claim(1));
        Assert.True(Claim(2));
        Assert.False(Claim(3));
        cmd.CommandText = "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=1 AND " +
            "((Gid=27068 AND Quantity=500) OR (Gid=20763 AND Quantity=100))";
        Assert.Equal(2L, (long)cmd.ExecuteScalar()!);
    }

    [Fact]
    public void MiaouNeedsAllOtherDistinctSpeciesOnTheCarriageMapAndCannotBeFarmed()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE CharacterAchievementCounters(CharacterId,Kind,Key,Count,PRIMARY KEY(CharacterId,Kind,Key));" +
            "CREATE TABLE CharacterItems(CharacterId,Uid INTEGER PRIMARY KEY,Gid,Position,Quantity,Effects);" +
            "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<149) " +
            "INSERT INTO CharacterItems SELECT 1,i,i,$bag,2,'[]' FROM n;" +
            "INSERT INTO CharacterItems VALUES(2,150,150,$bag,1,'[]')";
        cmd.Parameters.AddWithValue("$bag",Equipment.Bag);
        cmd.ExecuteNonQuery();
        var ids = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Range(1,150));
        bool Claim(int map=189531147) => OsatopiaTrack.ClaimMiaou(db,1,map,ids,151,"[]");
        Assert.False(Claim());
        cmd.CommandText="UPDATE CharacterItems SET CharacterId=1 WHERE Uid=150";
        cmd.ExecuteNonQuery();
        Assert.False(Claim(1));
        Assert.True(Claim());
        cmd.CommandText="DELETE FROM CharacterItems WHERE Gid=26988";
        cmd.ExecuteNonQuery();
        Assert.False(Claim());
    }

    [Theory]
    [InlineData(0, 40, 2906, 28727)]
    [InlineData(1, 190, 2914, 28761)]
    [InlineData(2, 610, 2928, 28787)]
    [InlineData(3, 1170, 2942, 28809)]
    [InlineData(4, 1850, 2956, 28842)]
    public void ProofFirstStillNeedsTheTrackAndEachClaimPaysOnlyOnce(int i, int cost, int badge, int normal)
    {
        var row = new OsatopiaTrack.Step(badge, cost, normal, 7777+i, normal+150, 29356+i, 7718-i, []);
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE CharacterAchievementCounters(CharacterId INTEGER,Kind TEXT,Key INTEGER,Count INTEGER,PRIMARY KEY(CharacterId,Kind,Key));" +
            "CREATE TABLE CharacterItems(CharacterId INTEGER,Uid INTEGER PRIMARY KEY,Gid INTEGER,Position INTEGER,Quantity INTEGER,Effects TEXT);" +
            "INSERT INTO CharacterItems VALUES (1,1,20763,$bag,$n,''),(1,2,$proof,$bag,1,''),(2,3,20763,$bag,2000,'')";
        cmd.Parameters.AddWithValue("$bag", Equipment.Bag);
        cmd.Parameters.AddWithValue("$n", cost-1);
        cmd.Parameters.AddWithValue("$proof", row.Proof);
        cmd.ExecuteNonQuery();
        bool Claim(bool kroma, int uid) => OsatopiaTrack.Pay(db,1,row,kroma,uid,"[]");
        Assert.False(Claim(false, 4));
        Assert.False(Claim(true, 5));
        cmd.CommandText = "UPDATE CharacterItems SET Quantity=Quantity+1 WHERE Uid=1";
        cmd.ExecuteNonQuery();
        Assert.Throws<SqliteException>(() => Claim(false, 3));
        Assert.True(Claim(false, 4));
        Assert.False(Claim(false, 6));
        Assert.True(Claim(true, 5));
        Assert.False(Claim(true, 7));
        cmd.CommandText = "SELECT Quantity FROM CharacterItems WHERE Uid=1";
        Assert.Equal((long)cost, (long)cmd.ExecuteScalar()!);
        cmd.CommandText = "SELECT SUM(Gid) FROM CharacterItems WHERE Uid IN (4,5)";
        Assert.Equal((long)normal + row.Kroma, (long)cmd.ExecuteScalar()!);
    }
}
