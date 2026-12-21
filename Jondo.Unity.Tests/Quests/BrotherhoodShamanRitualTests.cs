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
public sealed class BrotherhoodShamanRitualTests
{
    const long Character=8_900_195_604;
    const int Q=1956;
    const long Domain=188219392, Meeting=165154311, First=186908930, Second=187695104, Third=187695108;

    [Fact]
    public async Task Ritual_dialogues_and_encounters_follow_the_quest_phase()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); NpcFights.Forget(); MapManager.Initialize();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Meeting);
            using var scope=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);
            var log=QuestEngine.Log!;
            var rituals=new[] {
                (Map:First,Arrival:13712,Win:13714,Count:3,Line:30226,Before:new[]{36393,36403},Attack:36398,AfterLine:30231,AfterReply:36396),
                (Map:Second,Arrival:13717,Win:13718,Count:2,Line:30227,Before:new[]{36401,36402},Attack:36400,AfterLine:30225,AfterReply:36399),
                (Map:Third,Arrival:13719,Win:13720,Count:4,Line:30226,Before:new[]{36395,36406,36405},Attack:36397,AfterLine:30228,AfterReply:36404)
            };
            foreach(var r in rituals)
            {
                Assert.Null(NpcFights.For(4287,r.Map,r.Attack));
                Assert.DoesNotContain(Q,QuestEngine.InProgressWith(4287,r.Map));
            }
            Assert.Null(NpcFights.For(4291,Third,36410));
            log.Restore(1954,2587,"13590,13591,13592,13593,13694",false);
            Assert.True(await QuestEngine.StartAsync(p.Session,Q));
            await Talk(p,4287,Meeting,30224);
            await Choose(p,36392);
            Assert.True(log.ObjectiveDone(13713));
            foreach(var r in rituals)
            {
                Assert.Null(NpcFights.For(4287,r.Map,r.Attack));
                Assert.DoesNotContain(Q,QuestEngine.InProgressWith(4287,r.Map));
                p.Session.State.MapId=r.Map;
                await QuestEngine.OnMapEnteredAsync(p.Session,r.Map,0);
                Assert.True(log.ObjectiveDone(r.Arrival));
                Assert.Contains(Q,QuestEngine.InProgressWith(4287,r.Map));
                Assert.DoesNotContain(Q,QuestEngine.InProgressWith(4287,Domain));
                await Talk(p,4287,r.Map,r.Line);
                Assert.False(log.ObjectiveDone(r.Win));
                await Choose(p,r.Before);
                Assert.Contains((long)r.Attack,p.Session.State.LastNpcReplies);
                var configured=Assert.IsType<NpcFights.Fight>(NpcFights.For(4287,r.Map,r.Attack));
                Assert.Equal(r.Count,configured.Monsters.Count);
                Assert.All(configured.Monsters,m=>Assert.Equal(5202,m.Monster));
                Assert.Equal(5207,Assert.Single(configured.Allies).Monster);
                Assert.True(configured.AlliesMustLive);
                await QuestWatcher.FightEndedAsync(p.Session,Fight(r.Map,r.Count,5202),false);
                Assert.False(log.ObjectiveDone(r.Win));
                await QuestWatcher.FightEndedAsync(p.Session,Fight(r.Map+1,r.Count,5202),true);
                Assert.False(log.ObjectiveDone(r.Win));
                await QuestWatcher.FightEndedAsync(p.Session,Fight(r.Map,r.Count,5202),true);
                Assert.True(log.ObjectiveDone(r.Win));
                Assert.Null(NpcFights.For(4287,r.Map,r.Attack));
                if(r.Map==Third) Assert.Contains(Q,QuestEngine.InProgressWith(4287,r.Map));
                else Assert.DoesNotContain(Q,QuestEngine.InProgressWith(4287,r.Map));
                await Talk(p,4287,r.Map,r.AfterLine);
                await Choose(p,r.AfterReply);
                Assert.DoesNotContain(Q,QuestEngine.InProgressWith(4287,r.Map));
            }
            Assert.True(log.ObjectiveDone(13721));
            await Talk(p,4291,Third,30237);
            Assert.True(log.ObjectiveDone(13722));
            Assert.Contains(36410L,p.Session.State.LastNpcReplies);
            Assert.Equal(5190,Assert.Single(Assert.IsType<NpcFights.Fight>(NpcFights.For(4291,Third,36410)).Monsters).Monster);
            Assert.True(await FightHandler.CheckFightOverAsync(p.ToClient,Fight(Third,1,5190)));
            Assert.True(log.ObjectiveDone(13723));
            Assert.Null(NpcFights.For(4291,Third,36410));
            Assert.Equal(1,Equipment.HowMany(p.Session, 19522));
            await Talk(p,4250,Domain,30197);
            await Choose(p,36391,36390,36389);
            Assert.True(log.ObjectiveDone(13724));
            await Talk(p,4295,Domain,30260);
            await Choose(p,36440,36439,36438,36437,36436);
            Assert.True(log.Finished(Q));
            Assert.True(log.ObjectiveDone(13695));
            Assert.Equal(3,Equipment.HowMany(p.Session, 543));
            Assert.Equal(3,Equipment.HowMany(p.Session, 545));
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.Finished(Q));
        }
        finally { Clean(); }
    }

    private static async Task Talk(ClientPipe p,int n,long m,long line)
    {
        p.Session.State.MapId=m;
        var s=Assert.Single(Npcs.OnMap(m),x=>x.NpcId==n);
        await NpcHandler.InteractAsync(p.Session,new Game.NpcGenericActionRequest(Npcs.Talk,m,(int)s.ContextualId));
        Assert.Equal(line,p.Session.State.OpenDialogueMessage);
    }
    private static async Task Choose(ClientPipe p,params int[] replies)
    {foreach(int r in replies){Assert.Contains((long)r,p.Session.State.LastNpcReplies);await NpcHandler.ReplyAsync(p.Session,new(r));}}
    private static FightInstance Fight(long map,int count,int monster)
    {
        var f=new FightInstance(Character,map,0);
        f.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
        for(int i=1;i<=count;i++) f.AddMonster(new Fighter{Id=-i,MonsterId=monster,IsMonster=true,GradeIndex=0,MaxHP=100,CurrentHP=0,Level=200});
        return f;
    }
    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();using var c=db.CreateCommand();
        c.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        c.Parameters.AddWithValue("$c",Character);c.ExecuteNonQuery();
    }
}
