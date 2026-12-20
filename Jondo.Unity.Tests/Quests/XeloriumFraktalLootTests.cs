using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine=Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class XeloriumFraktalLootTests
{
    const long Character=8_900_159_303, Map=143138823;
    const int Quest=1593, Step=2213, Spirit=3852, Pearl=15889;

    [Theory]
    [InlineData(true,false,1)]
    [InlineData(true,true,1)]
    [InlineData(false,false,0)]
    public async Task Native_and_legacy_loot_never_duplicate_the_fraktal_fragment(bool eligible,bool alreadyHeld,int expected)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        QuestFightDrops.Forget();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Map);
            using var scope=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);
            var log=QuestEngine.Log!;
            if(eligible)
            {
                log.Restore(Quest,Step,"9150,9151,9152,9153",false);
                long blade=DatabaseManager.NextItemUid();
                Assert.True(DatabaseManager.InsertCharacterItem(blade,Character,15873,1,Equipment.Bag,""));
                Equipment.Add(p.Session, blade,15873,1,Equipment.Bag,"");
            }
            var original=Assert.Single(DatabaseManager.GetMonsterDrops(Spirit,0),d=>d.ObjectId==Pearl);
            var fallback=Assert.Single(QuestFightDrops.All,d=>d.Item==Pearl);
            Assert.Contains("PO!15889",original.ReceiverCriterion);
            Assert.Contains("PO!15889",fallback.Criterion);
            if(alreadyHeld)
            {
                long uid=DatabaseManager.NextItemUid();
                Assert.True(DatabaseManager.InsertCharacterItem(uid,Character,Pearl,1,Equipment.Bag,""));
                Equipment.Add(p.Session, uid,Pearl,1,Equipment.Bag,"");
            }
            var f=new FightInstance(Character,Map,0);
            f.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
            f.AddMonster(new Fighter{Id=-1,MonsterId=Spirit,IsMonster=true,GradeIndex=0,Level=200,MaxHP=14000,CurrentHP=0});
            Assert.True(await FightHandler.CheckFightOverAsync(p.ToClient,f));
            Assert.Equal(expected,Equipment.HowMany(p.Session, Pearl));
        }
        finally{Clean();}
    }
    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character);cmd.ExecuteNonQuery();
    }
}
