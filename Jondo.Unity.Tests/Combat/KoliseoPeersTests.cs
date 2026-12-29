using System;
using System.Collections.Generic;
using System.IO;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public class KoliseoPeersTests
{
    [Fact]
    public void Remote_ids_are_scoped_and_expired_or_unplaced_rows_stay_out()
    {
        var path = Path.GetTempFileName();
        try
        {
            var now = DateTimeOffset.UtcNow;
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path, Pooling=false }.ToString()))
            {
                db.Open();
                using var sql = db.CreateCommand();
                sql.CommandText = @"CREATE TABLE Characters(Id,Breed,Sex,Name,Level,ServerId);
                    CREATE TABLE KoliseoSeasons(Id,StartedAt);
                    CREATE TABLE KoliseoRatings(CharacterId,Mode,Season,Rating,League,PlacementLeft,SeasonWins,SeasonFights);
                    INSERT INTO Characters VALUES(7,8,1,'Remote',200,291),(8,9,0,'New',200,291);
                    INSERT INTO KoliseoSeasons VALUES(1,$now);
                    INSERT INTO KoliseoRatings VALUES(7,0,1,4200,18,0,3,4),(8,0,1,5000,18,1,1,1);";
                sql.Parameters.AddWithValue("$now",now.ToUnixTimeMilliseconds());
                sql.ExecuteNonQuery();
            }
            var local = new List<Ladders.KoliseoLine>{new(1,new(7,290,9,0,"Local",200),50,18,4000)};
            var peers = new Dictionary<int,string>{{291,path},{290,path}};
            var both = KoliseoPeers.Merge(local,[290],peers,0,0,200,now);
            Assert.Equal(2,both.Count);
            Assert.True(both[0].Remote);
            Assert.Equal(75,both[0].WinRate);
            Assert.Equal(2,Assert.Single(both,x=>!x.Remote && x.Who.Id==7).Rank);
            Assert.Single(KoliseoPeers.Merge(local,[290],peers,1,0,0,now));
            Assert.Single(KoliseoPeers.Merge(local,[290],peers,0,9,0,now));
            Assert.Single(KoliseoPeers.Merge(local,[290],peers,0,0,0,now.Add(KoliseoLadder.SeasonLength)));
        }
        finally { File.Delete(path); }
    }
}
