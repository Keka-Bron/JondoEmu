using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TebesSidimoteCultTests
{
    private const long Character = 8_900_102_626;
    private const long Camp = 172754442, Cave = 179178764, Hunter = 172754443;

    [Fact]
    public async Task Cult_investigation_requires_six_unique_clues_victory_and_real_escort()
    {
        Prepare();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Camp);
            using var ctx=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);var log=QuestEngine.Log!;
            Assert.False(log.CanStart(1875,out _));
            Assert.Empty(Npcs.OnMap(Cave).Where(n=>n.NpcId is 3915 or 3954 or 3955));
            await Talk(p,3953,Camp,27868);
            await Choose(p,33448,33447,33446,33444,33443);
            Assert.True(log.Active(1874));
            await Enter(p,Cave);Assert.False(log.ObjectiveDone(12568));
            Assert.Null(NpcFights.For(3915,Cave,33472));
            var clues=new (int o,long m,int e,int item)[]{
              (12565,172758017,510918,18879),(12560,172753932,510914,0),
              (12566,172755973,510919,18880),(12562,172752899,510916,18877),
              (12564,172756482,510917,18878),(12563,172754945,510915,0)};
            foreach(var (o,m,e,item) in clues.Take(5))
            {
                p.Session.State.MapId=m;
                Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session,m,e));
                Assert.True(log.ObjectiveDone(o));
                Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,m,e));
                if(item!=0)Assert.Equal(1,Equipment.HowMany(p.Session, item));
            }
            await Talk(p,3953,Camp,27868);Assert.DoesNotContain(33451L,p.Session.State.LastNpcReplies);
            var last=clues.Last();p.Session.State.MapId=last.m;
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session,last.m,last.e));
            await Talk(p,3953,Camp,27868);await Choose(p,33451,33450,33449);
            Assert.True(log.ObjectiveDone(12567));
            // MapInformationService sends the actor list before EnterQuestMapAsync.
            // The cultists must already be visible on the first arrival after Vanelle's report.
            p.Session.State.MapId=Cave;
            foreach(int n in new[]{3915,3954,3955}) Assert.Contains(Npcs.OnMap(Cave),s=>s.NpcId==n);
            Assert.Null(NpcFights.For(3915,Cave,33472));
            await Enter(p,Cave);Assert.True(log.ObjectiveDone(12568));
            foreach(var (n,r) in new[]{(3915,33472),(3954,33476),(3955,33477)})
            {
                Assert.Contains(Npcs.OnMap(Cave),s=>s.NpcId==n);
                var f=Assert.IsType<NpcFights.Fight>(NpcFights.For(n,Cave,r));
                Assert.Equal(new[]{4921,4923},f.Monsters.Select(x=>x.Monster).OrderBy(x=>x));
                Assert.False(f.Solo);
            }
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Cave,4921,4923),false);
            Assert.False(log.ObjectiveDone(12569));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Camp,4921,4923),true);
            Assert.False(log.ObjectiveDone(12569));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Cave,4921,4923),true);
            Assert.True(log.ObjectiveDone(12569));
            Assert.Null(NpcFights.For(3915,Cave,33472));
            Assert.DoesNotContain(Npcs.OnMap(Cave),s=>s.NpcId is 3954 or 3955);
            await Enter(p,Camp);Assert.False(log.ObjectiveDone(12575));
            await Talk(p,3915,Cave,27891);await Choose(p,33475,33474,33473);
            Assert.True(log.ObjectiveDone(12574));Assert.Equal(1,Equipment.HowMany(p.Session, 18882));
            await Enter(p,Camp);Assert.True(log.ObjectiveDone(12575));
            await Talk(p,3953,Camp,27875);await Choose(p,33459,33458,33457,33456,33455);
            Assert.True(log.Finished(1874));Assert.Equal(0,Equipment.HowMany(p.Session, 18882));
            Assert.Equal(3,Equipment.HowMany(p.Session, 19071));Assert.Equal(3,Equipment.HowMany(p.Session, 19070));
            Assert.True(log.CanStart(1875,out _));
            QuestEngine.LoadFrom(Character);Assert.True(QuestEngine.Log!.Finished(1874));
        }finally{Clean();}
    }

    [Fact]
    public async Task Four_independent_hunt_counters_persist_and_require_forty_real_kills()
    {
        Prepare();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Hunter);
            using var ctx=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);var log=QuestEngine.Log!;
            await Talk(p,3988,Hunter,27864);await Choose(p,33439,33437);
            Assert.True(log.Active(1882));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Hunter,4878,4879,4880,4881),false);
            Assert.Empty(log.Run(1882)!.Counted);
            for(int i=0;i<9;i++)
                await QuestWatcher.FightEndedAsync(p.Session,Fight(Hunter,4878,4879,4880,4881),true);
            foreach(int o in Enumerable.Range(12652,4))
            {
                Assert.Equal(9,log.Run(1882)!.Counted[o]);Assert.False(log.ObjectiveDone(o));
            }
            QuestEngine.LoadFrom(Character);log=QuestEngine.Log!;
            foreach(int o in Enumerable.Range(12652,4))Assert.Equal(9,log.Run(1882)!.Counted[o]);
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Hunter,4878,4879,4880),true);
            await Talk(p,3988,Hunter,27864);Assert.DoesNotContain(33441L,p.Session.State.LastNpcReplies);
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Hunter,4881),true);
            Assert.All(Enumerable.Range(12652,4),o=>Assert.True(log.ObjectiveDone(o)));
            await Talk(p,3988,Hunter,27864);await Choose(p,33441,33440);
            Assert.True(log.Finished(1882));Assert.Equal(3,Equipment.HowMany(p.Session, 19073));Assert.Equal(3,Equipment.HowMany(p.Session, 19072));
            QuestEngine.LoadFrom(Character);Assert.True(QuestEngine.Log!.Finished(1882));
        }finally{Clean();}
    }

    private static async Task Enter(ClientPipe p,long map)
    {
        p.Session.State.MapId=map;
        await QuestEngine.OnMapEnteredAsync(p.Session,map,517);
    }
    private static async Task Talk(ClientPipe p,int n,long m,long line)
    {
        p.Session.State.MapId=m;
        var spawn=Assert.Single(Npcs.OnMap(m),x=>x.NpcId==n);
        await NpcHandler.InteractAsync(p.Session,new Game.NpcGenericActionRequest(Npcs.Talk,m,(int)spawn.ContextualId));
        Assert.Equal(line,p.Session.State.OpenDialogueMessage);
    }
    private static async Task Choose(ClientPipe p,params int[] replies)
    {
        foreach(int r in replies)
        {
            Assert.Contains((long)r,p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session,new(r));
        }
    }
    private static FightInstance Fight(long m,params int[] monsters)
    {
        var f=new FightInstance(Character,m,0);
        f.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
        long i=-1;
        foreach(int n in monsters)f.AddMonster(new Fighter{Id=i--,MonsterId=n,IsMonster=true,GradeIndex=0,MaxHP=100,CurrentHP=0,Level=200});
        return f;
    }
    private static void Prepare()
    {
        DatabaseManager.EnsureProgressionTables();Clean();
        QuestEngine.Load();QuestEngine.ReloadContent();Npcs.Initialize();NpcFights.Forget();MapManager.Initialize();
    }
    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();
        using var c=db.CreateCommand();
        c.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        c.Parameters.AddWithValue("$c",Character);c.ExecuteNonQuery();
    }
}
