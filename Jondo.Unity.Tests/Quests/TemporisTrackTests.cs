using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisTrackTests
{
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
