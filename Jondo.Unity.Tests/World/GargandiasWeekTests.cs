using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class GargandiasWeekTests
{
    [Theory]
    [InlineData(1,100,200,170,494)]
    [InlineData(2,100,200,169,0)]
    [InlineData(3,100,200,168,0)]
    [InlineData(10,100,150,0,0)]
    [InlineData(100,75,50,0,0)]
    [InlineData(150,20,10,0,0)]
    [InlineData(151,10,0,0,0)]
    public void Weekly_rewards(int rank, int items, int millions, int ornament, int title)
        => Assert.Equal(new GargandiasWeek.Prize(items, millions * 1000000L, ornament, title),
            GargandiasWeek.Reward(rank, 300));

    [Fact]
    public void Teams_share_a_rank_and_keep_only_their_best_score_per_world()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE Characters(Id INTEGER,ServerId INTEGER); INSERT INTO Characters VALUES(1,290),(2,290),(3,290),(4,291);";
        cmd.ExecuteNonQuery();
        GargandiasWeek.Record(db, 3, [1,2], 550);
        GargandiasWeek.Record(db, 3, [2,1], 350);
        GargandiasWeek.Record(db, 3, [3], 500);
        GargandiasWeek.Record(db, 3, [4], 900);
        GargandiasWeek.Record(db, 3, [1,4], 999);
        Assert.Empty(GargandiasWeek.Pending(db, 1, 3));
        Assert.Equal((3L,1L,2L), Assert.Single(GargandiasWeek.Pending(db, 1, 4)));
        Assert.Equal((3L,1L,2L), Assert.Single(GargandiasWeek.Pending(db, 2, 4)));
        Assert.Equal((3L,2L,2L), Assert.Single(GargandiasWeek.Pending(db, 3, 4)));
        Assert.Equal((3L,1L,1L), Assert.Single(GargandiasWeek.Pending(db, 4, 4)));
        Assert.Equal(600020L, GargandiasWeek.Score(20, 5));
    }
}
