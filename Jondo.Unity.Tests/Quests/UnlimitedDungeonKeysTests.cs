using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

[CollectionDefinition("Dungeon key policy", DisableParallelization = true)]
public sealed class KeyPolicyCollection { }

[Collection("Dungeon key policy")]
public sealed class UnlimitedDungeonKeysTests
{
    [Fact]
    public void UnlimitedTemporarilyHidesWeeklyDebitsWithoutClearingOrAddingAny()
    {
        var old = ServerSettings.Current;
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        DungeonKeyring.EnsureTable(db);
        var now = new DateTime(2026,12,23);
        try
        {
            void Spend(long character, bool expected)
            {
                using var tx=db.BeginTransaction();
                Assert.Equal(expected,DungeonKeyring.TrySpendFreeEntry(db,tx,character,54,now));
                tx.Commit();
            }
            ServerSettings.UseForTests(new ServerSettings { UnlimitedDungeonKeys=false });
            Spend(101,true);
            Spend(101,false);
            ServerSettings.UseForTests(new ServerSettings { UnlimitedDungeonKeys=true });
            Spend(101,true);
            Spend(102,true);
            Spend(102,true);
            Assert.True(DungeonKeyring.FreeEntryLeft(101,54,now));
            Assert.Empty(DungeonKeyring.SpentDungeons(101,now));
            ServerSettings.UseForTests(new ServerSettings { UnlimitedDungeonKeys=false });
            Spend(101,false);
            Spend(102,true);
        }
        finally { ServerSettings.UseForTests(old); }
    }
}
