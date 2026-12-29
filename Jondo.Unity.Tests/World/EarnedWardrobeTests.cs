using System;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class EarnedWardrobeTests
{
    [Fact]
    public void Podium_ornaments_expire_without_losing_permanent_awards()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        var now = DateTimeOffset.UtcNow;
        using var cmd = db.CreateCommand();
        cmd.CommandText = @"CREATE TABLE CharacterTitles(CharacterId INTEGER,TitleId INTEGER);
            INSERT INTO CharacterTitles VALUES(11,494),(12,42);
            CREATE TABLE RaidPodium36(Player INTEGER,Week TEXT,Title INTEGER,Ornament INTEGER);
            INSERT INTO RaidPodium36 VALUES(11,$w,571,184),(12,$w,570,181);
            CREATE TABLE TitanPrizes(Player INTEGER,Ornament INTEGER);
            INSERT INTO TitanPrizes VALUES(11,170);";
        cmd.Parameters.AddWithValue("$w",GuildStore.WeekOf(now.AddDays(-7)));
        cmd.ExecuteNonQuery();
        var all = new TitlesAndOrnamentsEvent([42,494,570,571],[170,181,184]);
        var first = EarnedWardrobe.Read(db,11,now).Filter(all);
        Assert.Equal(new[]{494,571},first.Titles);
        Assert.Equal(new[]{170,184},first.Ornaments);
        var later = EarnedWardrobe.Read(db,11,now.AddDays(7)).Filter(all);
        Assert.Equal(new[]{494,571},later.Titles);
        Assert.Equal(170,Assert.Single(later.Ornaments));
        Assert.Empty(EarnedWardrobe.Read(db,13,now).Filter(all).Titles);
    }
}
