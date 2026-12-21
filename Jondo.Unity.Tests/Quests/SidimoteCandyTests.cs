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
using QuestEngine=Jondo.Unity.Server.Managers.Quests;
using Game=Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class SidimoteCandyTests
{
    private const long Character=8_900_102_629;
    private const int Q=1870, VictoryMark=-1870001;
    private const long Liwi=212863490,Walter=171966484,Gradibus=171969554,Relay=171967497;
    private const long First=171967508,Second=171967502,Third=171966474;
    [Fact]
    public async Task Candy_chain_preserves_balloon_inventory_and_requires_all_three_fights()
    {
        Prepare();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Liwi);
            using var scope=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);var log=QuestEngine.Log!;
            Assert.Null(NpcFights.For(3928,Gradibus,33671));
            await Talk(p,3926,Liwi,27931);await Choose(p,33641,33640,33639,33638,33636);
            Assert.True(log.Active(Q));
            await Talk(p,3927,Walter,27932);await Choose(p,33649,33648,33647,33646,33645,33651,33643,33642);
            Assert.True(log.ObjectiveDone(12493),"Find Walter");Assert.True(log.ObjectiveDone(12494),"Discuss with Walter");
            await Talk(p,3928,Gradibus,28065);
            Assert.True(log.ObjectiveDone(12495));
            Assert.NotNull(NpcFights.For(3928,Gradibus,33671));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Gradibus,4911),true);
            Assert.False(log.ObjectiveDone(12496));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Gradibus,4911,4912),true);
            Assert.True(log.ObjectiveDone(12496));
            await Talk(p,3928,Gradibus,28060);await Choose(p,33666,33665);
            Assert.True(log.ObjectiveDone(12497));
            await Talk(p,3927,Walter,27932);await Choose(p,33652,33644,33650);
            Assert.True(log.ObjectiveDone(12498));
            await Talk(p,3927,Walter,27932);Assert.DoesNotContain(33654L,p.Session.State.LastNpcReplies);
            Assert.NotNull(NpcFights.For(3931,Relay,33675));
            // Exercise the actual victory/drop path rather than inserting the hair.
            p.Session.State.MapId=Relay;
            Assert.True(await FightHandler.CheckFightOverAsync(p.ToClient,Fight(Relay,4913)));
            Assert.Equal(1,Equipment.HowMany(p.Session, 18856));
            await Talk(p,3927,Walter,27932);await Choose(p,33654);
            Assert.True(log.ObjectiveDone(12499));Assert.Equal(0,Equipment.HowMany(p.Session, 18856));
            Assert.All(new[]{18857,18858,18859},i=>Assert.Equal(1,Equipment.HowMany(p.Session, i)));
            // Closing this conversation must not lose the three already-created balloons.
            await Talk(p,3934,Second,27936);Assert.DoesNotContain(33679L,p.Session.State.LastNpcReplies);
            await Talk(p,3934,First,28069);await Choose(p,33677,33676);
            Assert.True(log.ObjectiveDone(12500));Assert.Equal(0,Equipment.HowMany(p.Session, 18857));
            await Talk(p,3934,Second,28071);await Choose(p,33679,33678);
            Assert.True(log.ObjectiveDone(12501));Assert.Equal(0,Equipment.HowMany(p.Session, 18858));
            await Talk(p,3934,Third,28069);await Choose(p,33681);
            Assert.True(log.ObjectiveDone(12502));Assert.Equal(0,Equipment.HowMany(p.Session, 18859));
            Assert.Contains(33680L,p.Session.State.LastNpcReplies);
            var finalFight=Assert.IsType<NpcFights.Fight>(NpcFights.For(3934,Third,33680));
            Assert.Equal(VictoryMark,finalFight.Marks);
            await Talk(p,3927,Walter,27932);Assert.DoesNotContain(33659L,p.Session.State.LastNpcReplies);
            // Cancelling the attack or returning after a loss must allow the encounter again,
            // even though the hilarious balloon has already been consumed.
            await Talk(p,3934,Third,28072);Assert.Contains(33680L,p.Session.State.LastNpcReplies);
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Third,4914),false);
            Assert.NotNull(NpcFights.For(3934,Third,33680));
            p.Session.State.MapId=Third;
            var f=Fight(Third,4914);f.WinMarks=finalFight.Marks;
            Assert.True(await FightHandler.CheckFightOverAsync(p.ToClient,f));
            Assert.Contains(VictoryMark,p.Session.State.ElementsUsed);
            Assert.Null(NpcFights.For(3934,Third,33680));
            await Talk(p,3927,Walter,27932);await Choose(p,33659,33660);
            Assert.True(log.ObjectiveDone(12503));Assert.Equal(1,Equipment.HowMany(p.Session, 18858));
            await Talk(p,3928,Gradibus,28059);await Choose(p,33670,33668);
            Assert.True(log.ObjectiveDone(12504));Assert.Equal(0,Equipment.HowMany(p.Session, 18858));
            await Talk(p,3927,Walter,27932);await Choose(p,33663,33662,33661);
            Assert.True(log.Finished(Q));
            Assert.All(new[]{1610,1614,1611,2316},i=>Assert.Equal(1,Equipment.HowMany(p.Session, i)));
            QuestEngine.LoadFrom(Character);Assert.True(QuestEngine.Log!.Finished(Q));
            Assert.Contains(VictoryMark,DatabaseManager.LoadElementsUsed(Character));
        }finally{Clean();}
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
    private static FightInstance Fight(long map,params int[] monsters)
    {
        var f=new FightInstance(Character,map,0);
        f.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
        long i=-1;foreach(int n in monsters)f.AddMonster(new Fighter{Id=i--,MonsterId=n,IsMonster=true,GradeIndex=0,MaxHP=100,CurrentHP=0,Level=200});
        return f;
    }
    private static void Prepare()
    {
        DatabaseManager.EnsureProgressionTables();Clean();
        QuestEngine.Load();QuestEngine.ReloadContent();Npcs.Initialize();NpcFights.Forget();MapManager.Initialize();
    }
    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();using var c=db.CreateCommand();
        c.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        c.Parameters.AddWithValue("$c",Character);c.ExecuteNonQuery();
    }
}
