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
public sealed class SidimoteMemoryLaboratoryTests
{
    private const long Character=8_900_102_628;
    private const long Cafe=180619268, Wake=173018115, Pikar=173020168, Camp=173016068;
    private const int Memory=1860, Laboratory=1861;

    [Fact]
    public async Task Memory_full_dialogue_ambush_documents_and_reward()
    {
        Prepare();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Cafe);
            using var scope=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);
            var log=QuestEngine.Log!;
            Assert.False(log.CanStart(Laboratory,out _));
            Assert.Null(NpcFights.ForEntry(Camp,p.Session.State.ElementsUsed.Contains));
            await Talk(p,3865,Cafe,27412);await Choose(p,33056,33055,33054,33053);
            Assert.True(log.Active(Memory));
            Assert.Equal(Wake,p.Session.State.MapId);
            Assert.False(log.ObjectiveDone(12377));
            await Enter(p,Cafe);
            Assert.True(log.ObjectiveDone(12377));
            await Talk(p,3865,Cafe,27412);await Choose(p,32907,32906,32904);
            Assert.True(log.ObjectiveDone(12378));Assert.True(log.ObjectiveDone(12379));
            await Talk(p,3866,Cafe,27416);await Choose(p,32911,32910,32909);
            Assert.True(log.ObjectiveDone(12380));
            Assert.Null(NpcFights.ForEntry(Camp,p.Session.State.ElementsUsed.Contains));
            await Talk(p,3868,Pikar,27568);await Choose(p,33091,33090,33089,33088,33087);
            Assert.True(log.ObjectiveDone(12381));
            await Enter(p,Camp);Assert.True(log.ObjectiveDone(12382));
            var ambush=Assert.IsType<NpcFights.Fight>(NpcFights.ForEntry(Camp,p.Session.State.ElementsUsed.Contains));
            Assert.True(ambush.Solo);
            Assert.Equal(new[]{4894,4895,4896,4897},ambush.Monsters.Select(x=>x.Monster));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Camp,4894,4895,4896),true);
            Assert.False(log.ObjectiveDone(12383));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Camp,4894,4895,4896,4897),false);
            Assert.False(log.ObjectiveDone(12383));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Cafe,4894,4895,4896,4897),true);
            Assert.False(log.ObjectiveDone(12383));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Camp,4894,4895,4896,4897),true);
            Assert.True(log.ObjectiveDone(12383));
            Assert.Null(NpcFights.ForEntry(Camp,p.Session.State.ElementsUsed.Contains));
            await Talk(p,3870,Camp,27729);await Choose(p,33380,33379,33282,33281);
            Assert.True(log.ObjectiveDone(12384));
            await Talk(p,3871,Camp,27421);await Choose(p,32918,32916,32917,32915,32914);
            Assert.True(log.ObjectiveDone(12385));Assert.Equal(1,Equipment.HowMany(p.Session, 18839));
            await Enter(p,Cafe);Assert.True(log.ObjectiveDone(12386));
            await Talk(p,3865,Cafe,27412);await Choose(p,32921,32920);
            Assert.True(log.ObjectiveDone(12387));
            await Talk(p,3866,Cafe,27432);await Choose(p,32927,32926,32925,32923,32924);
            Assert.True(log.Finished(Memory));Assert.Equal(0,Equipment.HowMany(p.Session, 18839));
            Assert.Equal(5,Equipment.HowMany(p.Session, 2301));
            Assert.True(log.CanStart(Laboratory,out _));
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.Finished(Memory));
        }finally{Clean();}
    }

    [Fact]
    public async Task Laboratory_requires_every_sample_and_the_final_reports()
    {
        Prepare();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Cafe);
            using var scope=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);var log=QuestEngine.Log!;
            // Previous quest is exercised through its real dialogue and fight handlers above.
            log.Restore(Memory,2500,null,true);
            await Talk(p,3875,Cafe,27438);await Choose(p,32933,32928,32929,32930,32931,32934);
            Assert.True(log.Active(Laboratory));
            await Enter(p,177079296);Assert.True(log.ObjectiveDone(12389));
            await Enter(p,176949248);
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,176949248,510389));
            await Click(p,176947200,510387,12390);
            await Click(p,176948224,510388,12391);
            await Click(p,176949248,510389,12392);
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Cafe,298,299),true);
            Assert.False(log.ObjectiveDone(12393));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(176949248,298,299,300,301),true);
            Assert.True(log.ObjectiveDone(12393));
            await Click(p,176950272,510390,12394);
            await QuestWatcher.FightEndedAsync(p.Session,Fight(176951296,3100),false);
            Assert.False(log.ObjectiveDone(12395));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(176951296,3100),true);
            Assert.True(log.ObjectiveDone(12395));
            await Click(p,176952320,510391,12396);
            await Talk(p,3875,Cafe,27444);await Choose(p,32936,32935);
            Assert.True(log.ObjectiveDone(12397));
            await Click(p,173017603,510392,12398);
            await Click(p,173020161,510393,12399);
            await Click(p,173018119,510394,12400);
            await Talk(p,3875,Cafe,27446);await Choose(p,32937);
            Assert.True(log.Finished(Laboratory));Assert.Equal(3,Equipment.HowMany(p.Session, 2321));
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.Finished(Laboratory));
        }finally{Clean();}
    }
    private static async Task Enter(ClientPipe p,long map)
    {p.Session.State.MapId=map;await QuestEngine.OnMapEnteredAsync(p.Session,map,0);}
    private static async Task Click(ClientPipe p,long map,int element,int objective)
    {
        p.Session.State.MapId=map;
        Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session,map,element));
        Assert.True(QuestEngine.Log!.ObjectiveDone(objective));
        Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,map,element));
    }
    private static async Task Talk(ClientPipe p,int npc,long map,long line)
    {
        p.Session.State.MapId=map;
        var s=Assert.Single(Npcs.OnMap(map),x=>x.NpcId==npc);
        await NpcHandler.InteractAsync(p.Session,new Game.NpcGenericActionRequest(Npcs.Talk,map,(int)s.ContextualId));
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
