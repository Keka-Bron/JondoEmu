using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TebesRiktusQuestTests
{
    private const long Character = 8_900_187_701;
    private const long G=180617218,V=171968526,Y=180619266,E=172098569,M=172098573,D=172098066;
    private const long T=180620288,A=171967504,C=172098571,Meeting=180619264;

    [Fact]
    public async Task Riktus_opinions_documents_materials_and_meeting_follow_native_reply_order()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); NpcFights.Forget(); MapManager.Initialize();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,G);
            using var scope=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);
            var log=QuestEngine.Log!;
            Assert.False(log.CanStart(1878,out _));
            await Talk(p,3979,G,27695,33251,33250,33249,33248,33247,33246);
            Assert.True(log.Active(1877));
            await Talk(p,3983,D,27717,33269,33268);
            await Talk(p,3978,V,27702,33254,33253);
            await Talk(p,3982,M,27712,33267,33266,33265,33264,33263);
            await Talk(p,3981,E,27709,33262,33261,33260);
            await Talk(p,3980,Y,27707,33259,33258);
            Assert.All(Enumerable.Range(12614,5),o=>Assert.True(log.ObjectiveDone(o)));
            await Talk(p,3979,G,27719,33273,33272,33271,33270);
            Assert.True(log.ObjectiveDone(12619));
            Add(19050,14);
            await Talk(p,3979,G,27722);
            Assert.DoesNotContain(33276L,p.Session.State.LastNpcReplies);
            Add(19050,1);
            await Talk(p,3979,G,27722,33276);
            Assert.True(log.ObjectiveDone(12620)); Assert.Equal(0,Equipment.HowMany(p.Session, 19050));
            var materials=new[]{(247,5),(2357,25),(445,30),(361,5),(1975,10),(537,10),(2331,10),(10831,1),(997,1)};
            foreach(var (i,n) in materials)Add(i,i==997?n-1:n);
            await Talk(p,3979,G,27723);
            Assert.DoesNotContain(33280L,p.Session.State.LastNpcReplies);
            Add(997,1);
            await Talk(p,3979,G,27723,33280,33279);
            Assert.All(Enumerable.Range(12621,10),o=>Assert.True(log.ObjectiveDone(o)));
            foreach(var (i,_) in materials)Assert.Equal(0,Equipment.HowMany(p.Session, i));
            await Talk(p,3979,G,27725,33278,33277);
            Assert.True(log.Active(1878));Assert.False(log.Finished(1877));
            await Talk(p,3983,D,27732,33288,33287,33286,33285,33284);
            await Talk(p,3978,V,27737,33291,33290);
            await Talk(p,3990,T,27739,33294,33293);
            await Enter(p,A);
            Assert.True(log.ObjectiveDone(12638));
            await Talk(p,3990,A,27741,33296,33295);
            await Talk(p,3983,D,27747,33304,33303,33302,33301);
            Assert.Equal(1,Equipment.HowMany(p.Session, 19055));
            await Talk(p,3913,C,27759,33318,33317);
            Assert.Equal(0,Equipment.HowMany(p.Session, 19055));
            await Enter(p,Meeting);
            Assert.True(log.ObjectiveDone(12642));
            await Talk(p,3983,Meeting,27761,33321,33320);
            await Talk(p,3982,Meeting,27763,33322,33333);
            await Talk(p,3978,Meeting,27765,33325,33324,33323);
            await Talk(p,3993,Meeting,27769,33326);
            await Talk(p,3983,Meeting,27772,33331);
            await Talk(p,3982,Meeting,27773,33332,33333);
            await Talk(p,3993,Meeting,27780,33339);
            await Talk(p,3983,Meeting,27782,33345,33344);
            Assert.True(log.Finished(1878));Assert.True(log.ObjectiveDone(12631));Assert.Equal(5,Equipment.HowMany(p.Session, 1614));
            Assert.False(log.Finished(1877));Assert.False(log.CanStart(1881,out _));
            await Talk(p,3983,Meeting,27784,33343,33342,33351);
            Assert.True(log.Active(1879));
            // The real Unity client sends the first action (Trade) for Hel Munster.
            p.Session.State.MapId=149946368;
            var hel=Assert.Single(Npcs.OnMap(149946368),n=>n.NpcId==176);
            await NpcHandler.InteractAsync(p.Session,new Game.NpcGenericActionRequest(Npcs.Trade,149946368,(int)hel.ContextualId));
            Assert.Equal(664,p.Session.State.OpenDialogueMessage);
            Assert.Contains(33355L,p.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(12657));
            await NpcHandler.ReplyAsync(p.Session,new(33355));
            Assert.Equal(27795,p.Session.State.OpenDialogueMessage);
            Assert.Contains(33354L,p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session,new(33354));
            Assert.True(log.ObjectiveDone(12657));
            await NpcHandler.CloseAsync(p.Session);
            NpcShops.Initialize();
            await NpcHandler.InteractAsync(p.Session,new Game.NpcGenericActionRequest(Npcs.Trade,149946368,(int)hel.ContextualId));
            Assert.Equal(176,p.Session.State.OpenNpcShopNpcId);
            Assert.Equal(0,p.Session.State.OpenDialogueNpcId);
            await Talk(p,3208,147853824,27797,33356);
            await Talk(p,3994,149946370,27802,33361,33360);
            await Talk(p,3995,147849728,27805,33364,33363,33362);
            await Talk(p,3979,G,27824,33387);
            Assert.True(log.Finished(1879));Assert.True(log.ObjectiveDone(12632));Assert.Equal(5,Equipment.HowMany(p.Session, 1611));
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.Finished(1878));Assert.True(QuestEngine.Log.Finished(1879));
            Assert.False(QuestEngine.Log.Finished(1877));
            // The real native-client convoy previously won but was not credited because
            // FightMaps is a dungeon-only restriction. Reproduce the outdoor victory here.
            log=QuestEngine.Log!;
            await Talk(p,3979,G,27824,33387,33385);
            Assert.True(log.Active(1880));
            await Talk(p,3981,E,27709,33389);
            await QuestEngine.TickAsync(p.Session,1880,12663);
            Add(19065,1);
            await Talk(p,3979,G,27827,33391);
            await Talk(p,3980,Y,27828,33397,33395,33394,33393,33392);
            await Enter(p,173018124);
            Assert.True(log.ObjectiveDone(12666));
            await QuestWatcher.FightEndedAsync(p.Session,ConvoyFight(G,4935,4936),true);
            Assert.False(log.ObjectiveDone(12667));
            await QuestWatcher.FightEndedAsync(p.Session,ConvoyFight(173018124,4935),true);
            Assert.False(log.ObjectiveDone(12667));
            await QuestWatcher.FightEndedAsync(p.Session,ConvoyFight(173018124,4935,4936),false);
            Assert.False(log.ObjectiveDone(12667));
            // FightHandler's real loot path, not a synthetic quest-item grant.
            p.Session.State.MapId=173018124;
            Assert.True(await FightHandler.CheckFightOverAsync(p.ToClient,ConvoyFight(173018124,4935,4936)));
            Assert.True(log.ObjectiveDone(12667));
            Assert.Equal(1,Equipment.HowMany(p.Session, 19066));
            await Talk(p,3981,E,27842,33410);
            Assert.Equal(0,Equipment.HowMany(p.Session, 19066));
            await Talk(p,3979,G,27844,33413);
            Assert.True(log.Finished(1880));
            await Talk(p,3979,G,27844,33413);
            Assert.True(log.Finished(1880));
            Assert.True(log.Finished(1877));
            Assert.Equal(5,Equipment.HowMany(p.Session, 2316));
            Assert.Equal(5,Equipment.HowMany(p.Session, 1610));
        }
        finally { Clean(); }
    }

    [Fact]
    public void Hermit_and_final_parade_require_their_native_fight_and_dungeon()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        var crate=QuestEngine.Bindings.Of(12663)!;
        Assert.Equal(QuestBindingKind.Click,crate.Kind);
        Assert.Equal(new[]{12662},crate.AfterObjectives);
        Assert.Equal(new[]{(19065,1)},crate.Gives);
        var convoy=QuestEngine.Bindings.Of(12667)!;
        Assert.Equal(QuestBindingKind.Beat,convoy.Kind);
        Assert.True(convoy.Alone);Assert.True(convoy.AllMonsters);
        Assert.Equal(new[]{4935,4936},convoy.AnyOfMonsters);
        Assert.Empty(convoy.Gives); // The document is native loot, not a second quest grant.
        Assert.Empty(convoy.FightMaps); // This is a scripted outdoor encounter, not a dungeon.
        Assert.Equal(173018124L,convoy.MapId);
        var boss=QuestEngine.Book!.Objective(12671)!;
        Assert.Equal(4860,boss.MonsterId);Assert.True(boss.DungeonOnly);
        Assert.Equal(181669888L,boss.OnMap);
        Assert.Equal(new[]{12670},QuestEngine.Bindings.Of(12671)!.AfterObjectives);
        Assert.Equal(new[]{12678},QuestEngine.Bindings.Of(12679)!.AfterObjectives);
        Assert.Equal("Qf=1878",QuestEngine.Bindings.Of(12631)!.Criterion);
        Assert.Equal("Qf=1879",QuestEngine.Bindings.Of(12632)!.Criterion);
    }
    private static FightInstance ConvoyFight(long map,params int[] monsters)
    {
        var fight=new FightInstance(Character,map,0);
        fight.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
        long i=-1;
        foreach(int n in monsters)fight.AddMonster(new Fighter{Id=i--,MonsterId=n,IsMonster=true,GradeIndex=0,MaxHP=100,CurrentHP=0,Level=90});
        return fight;
    }
    private static async Task Enter(ClientPipe p,long map)
    {
        p.Session.State.MapId=map;
        await QuestEngine.OnMapEnteredAsync(p.Session,map,526);
    }
    private static async Task Talk(ClientPipe p,int npc,long map,long opening,params int[] replies)
    {
        p.Session.State.MapId=map;
        var spawn=Assert.Single(Npcs.OnMap(map),n=>n.NpcId==npc);
        await NpcHandler.InteractAsync(p.Session,new Game.NpcGenericActionRequest(Npcs.Talk,map,(int)spawn.ContextualId));
        Assert.Equal(opening,p.Session.State.OpenDialogueMessage);
        foreach(var reply in replies)
        {
            Assert.Contains((long)reply,p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session,new(reply));
        }
    }
    private static void Add(int template,int quantity)
    {
        if(quantity<=0)return;
        long uid=DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid,Character,template,quantity,Equipment.Bag,""));
        Equipment.Add(SessionContext.Current, uid,template,quantity,Equipment.Bag,"");
    }
    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character);cmd.ExecuteNonQuery();
    }
}
