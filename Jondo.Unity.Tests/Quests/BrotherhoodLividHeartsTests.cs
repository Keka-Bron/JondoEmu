using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine=Jondo.Unity.Server.Managers.Quests;
using Game=Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class BrotherhoodLividHeartsTests
{
    private const long Character=8_900_195_414, Domain=188219392;
    private const int Q=1954;

    [Fact]
    public async Task Both_towers_require_ordered_victory_heart_interaction_and_final_report()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); MapManager.Initialize(); DungeonManager.Initialize();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Domain);
            using var scope=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);
            var log=QuestEngine.Log!;
            var step=QuestEngine.Book!.Of(Q)!.Steps.Last();
            log.Restore(Q,step.Id,"13590,13591,13592,13593,13694,13695",false);
            var items=step.Rewards.Where(r=>r.For(200)).SelectMany(r=>r.Items)
                .GroupBy(i=>i.Item).Select(g=>(Item:g.Key,Count:g.Sum(x=>x.Count),Before:Equipment.HowMany(p.Session, g.Key))).ToArray();
            await Talk(p,4197,Domain,36449,36448,36447);
            Assert.True(log.ObjectiveDone(13726));
            var towers=new[]{
                (First:187957506L,BossMap:187957512L,Exit:187957516L,GodMap:187957518L,Boss:5100,Heart:511975,God:4296,Arrival:13727,Win:13728,Discover:13729,Click:13730,Report:13731,Replies:new[]{36470,36469,36468,36467}),
                (First:187432960L,BossMap:187437056L,Exit:187439104L,GodMap:187440128L,Boss:5110,Heart:511965,God:4292,Arrival:13732,Win:13733,Discover:13734,Click:13735,Report:13736,Replies:new[]{36460,36459,36458,36457})
            };
            foreach(var t in towers)
            {
                Assert.False(log.ObjectiveDone(t.Win));
                await Enter(p,t.First);
                Assert.True(log.ObjectiveDone(t.Arrival));
                await Enter(p,t.Exit);
                Assert.False(log.ObjectiveDone(t.Discover));
                Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,t.Exit,t.Heart));
                await QuestWatcher.FightEndedAsync(p.Session,Fight(t.BossMap,t.Boss,false),false);
                Assert.False(log.ObjectiveDone(t.Win));
                await QuestWatcher.FightEndedAsync(p.Session,Fight(t.BossMap,t.Boss,true),true);
                Assert.False(log.ObjectiveDone(t.Win));
                await QuestWatcher.FightEndedAsync(p.Session,Fight(t.BossMap,t.Boss,false),true);
                Assert.True(log.ObjectiveDone(t.Win));
                Assert.Equal(t.Exit, DungeonHandler.AfterAWinIn(0, t.BossMap).Map);
                await Enter(p,t.Exit);
                Assert.True(log.ObjectiveDone(t.Discover));
                Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,t.Exit,t.Heart+1));
                Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session,t.Exit,t.Heart));
                Assert.True(log.ObjectiveDone(t.Click));
                Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,t.Exit,t.Heart));
                await Talk(p,t.God,t.GodMap,t.Replies);
                Assert.True(log.ObjectiveDone(t.Report));
                Assert.False(log.Finished(Q));
            }
            long kamasBefore=p.Session.State.Kamas, xpBefore=p.Session.State.Experience;
            await Talk(p,4197,Domain,36451,36450);
            long kamasAfter=p.Session.State.Kamas, xpAfter=p.Session.State.Experience;
            Assert.True(kamasAfter>kamasBefore); Assert.True(xpAfter>xpBefore);
            Assert.True(log.Finished(Q));
            foreach(var item in items) Assert.Equal(item.Before+item.Count,Equipment.HowMany(p.Session, item.Item));
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.Finished(Q));
            Assert.False(await QuestEngine.CompleteByReplyAsync(p.Session,Q,13737));
            Assert.Equal(kamasAfter,p.Session.State.Kamas); Assert.Equal(xpAfter,p.Session.State.Experience);
            foreach(var item in items) Assert.Equal(item.Before+item.Count,Equipment.HowMany(p.Session, item.Item));
        }
        finally { Clean(); }
    }

    private static async Task Talk(ClientPipe p,int npc,long map,params int[] replies)
    {
        p.Session.State.MapId=map;
        var spawn=Assert.Single(Npcs.OnMap(map),x=>x.NpcId==npc);
        await NpcHandler.InteractAsync(p.Session,new Game.NpcGenericActionRequest(Npcs.Talk,map,(int)spawn.ContextualId));
        foreach(int reply in replies)
        {
            Assert.Contains((long)reply,p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session,new(reply));
        }
    }
    private static async Task Enter(ClientPipe p,long map)
    {
        p.Session.State.MapId=map;
        await QuestEngine.OnMapEnteredAsync(p.Session,map,0);
    }
    private static FightInstance Fight(long map,int boss,bool soul)
    {
        var f=new FightInstance(Character,map,0){SoulStoneFight=soul};
        f.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
        f.AddMonster(new Fighter{Id=-1,MonsterId=boss,IsMonster=true,GradeIndex=1,MaxHP=1000,CurrentHP=0,Level=200});
        return f;
    }
    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();
        using var c=db.CreateCommand();
        c.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        c.Parameters.AddWithValue("$c",Character);c.ExecuteNonQuery();
    }
}
