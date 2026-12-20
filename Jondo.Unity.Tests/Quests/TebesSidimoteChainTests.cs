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

// All inventory and battle fixtures below are on the isolated source test database.
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TebesSidimoteChainTests
{
    private const long Character = 8_900_102_625;
    private const long Camp = 171705350, Test = 171704841, Hyrini = 171704840, Smuggler = 171707907;
    private static void Prepare()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); NpcFights.Forget(); MapManager.Initialize();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Inner_beast_full_chain_preserves_phases_payment_and_rewards(bool pay)
    {
        Prepare();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Camp);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            pipe.Session.State.Kamas = 10000;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            Assert.False(log.CanStart(1872, out _));
            Assert.DoesNotContain(Npcs.OnMap(Test), n => n.NpcId == 3936 || n.NpcId == 3937);
            Assert.Null(NpcFights.For(3937, Test, 33601));
            await Talk(pipe, 3906, Camp, 27677);
            await Choose(pipe,33549); await Choose(pipe,33548);
            await Choose(pipe, 33547);
            Assert.True(log.Active(1871));
            await Talk(pipe, 3935, Test, 27927);
            foreach (var reply in new[]{33583,33582,33581,33580,33579}) await Choose(pipe,reply);
            Assert.True(log.ObjectiveDone(12506));
            Add(18860,5); Add(18861,4);
            await Talk(pipe,3935,Test,28000);
            Assert.DoesNotContain(33585L,pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(12507));
            Add(18861,1);
            await Talk(pipe,3935,Test,28000);
            await Choose(pipe,33585);
            Assert.True(log.ObjectiveDone(12507)); Assert.True(log.ObjectiveDone(12508));
            Assert.Equal(0,Equipment.HowMany(pipe.Session, 18860)); Assert.Equal(0,Equipment.HowMany(pipe.Session, 18861));
            await Choose(pipe,33584);
            Assert.DoesNotContain(Npcs.OnMap(Test),n=>n.NpcId==3935);
            await Talk(pipe,3936,Test,28014);
            await Choose(pipe,33600); await Choose(pipe,33599);
            Assert.True(log.ObjectiveDone(12509));
            await Talk(pipe,3935,Test,28003);
            await Choose(pipe,33587); await Choose(pipe,33586);
            Assert.True(log.ObjectiveDone(12510));
            Assert.Equal(4915,Assert.Single(Assert.IsType<NpcFights.Fight>(NpcFights.For(3937,Test,33601)).Monsters).Monster);
            Assert.False(log.ObjectiveDone(12511));
            await Win(pipe,Test,4915);
            Assert.True(log.ObjectiveDone(12511));
            Assert.Null(NpcFights.For(3937,Test,33601));
            await Talk(pipe,3935,Test,28005);
            foreach(var reply in new[]{33592,33591,33590,33589}) await Choose(pipe,reply);
            Assert.True(log.ObjectiveDone(12512));
            await Talk(pipe,3906,Camp,27978);
            foreach(var reply in new[]{33554,33553,33552,33551,33550}) await Choose(pipe,reply);
            Assert.True(log.ObjectiveDone(12513));
            Assert.DoesNotContain(Npcs.OnMap(Camp),n=>n.NpcId==3906);
            await Talk(pipe,3935,Camp,28009);
            foreach(var reply in new[]{33598,33597,33596,33595,33594}) await Choose(pipe,reply);
            Assert.True(log.ObjectiveDone(12514));
            await Talk(pipe,3938,Smuggler,27928); await Choose(pipe,33603);
            if(pay)
            {
                pipe.Session.State.Kamas=4999;
                await NpcHandler.ReplyAsync(pipe.Session,new(33602));
                Assert.Equal(4999,pipe.Session.State.Kamas);
                Assert.False(log.ObjectiveDone(12515)); Assert.Equal(0,Equipment.HowMany(pipe.Session, 18862));
                pipe.Session.State.Kamas=10000;
                await Talk(pipe,3938,Smuggler,27928); await Choose(pipe,33603); await Choose(pipe,33602);
                Assert.Equal(5000,pipe.Session.State.Kamas);
            }
            else
            {
                long beforeBarter=pipe.Session.State.Kamas;
                await Choose(pipe,33608);
                Assert.DoesNotContain(33604L,pipe.Session.State.LastNpcReplies);
                Add(2578,2);
                await Talk(pipe,3938,Smuggler,27928); await Choose(pipe,33603); await Choose(pipe,33608); await Choose(pipe,33604);
                Assert.Equal(0,Equipment.HowMany(pipe.Session, 2578));
                Assert.Equal(beforeBarter,pipe.Session.State.Kamas);
            }
            Assert.True(log.ObjectiveDone(12515)); Assert.Equal(1,Equipment.HowMany(pipe.Session, 18862));
            await Talk(pipe,3985,Camp,27682); await Choose(pipe,33567);
            Assert.True(log.ObjectiveDone(12516)); Assert.Equal(0,Equipment.HowMany(pipe.Session, 18862));
            await Talk(pipe,3906,Camp,27983); await Choose(pipe,33558);
            Assert.True(log.Finished(1871)); Assert.True(log.CanStart(1872,out _));
            Assert.Equal(5,Equipment.HowMany(pipe.Session, 439));
            QuestEngine.LoadFrom(Character); Assert.True(QuestEngine.Log!.Finished(1871));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Fire_six_unique_bones_and_tombs_then_final_report()
    {
        Prepare();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Camp);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);
            var log=QuestEngine.Log!;
            // The previous quest is exercised end-to-end above, not on the live character.
            log.Restore(1871,2511,null,true);
            await Talk(pipe,3906,Camp,27677); await Choose(pipe,33557); await Choose(pipe,33556);
            Assert.True(log.Active(1872));
            await Talk(pipe,3907,Hyrini,27990);
            foreach(var r in new[]{33574,33573,33572,33571,33570,33568})await Choose(pipe,r);
            Assert.True(log.ObjectiveDone(12518));
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session,Hyrini,510908));
            foreach(var (npc,map,reply,monster,count) in new (int,long,int,int,int)[]{
              (3940,171707908,33609,4916,1),(3941,171705864,33611,4917,2),(3942,171706889,33613,4918,1)})
            {
                pipe.Session.State.MapId=map;
                var fight=Assert.IsType<NpcFights.Fight>(NpcFights.For(npc,map,reply));
                Assert.Equal(count,fight.Monsters.Count);
                Assert.All(fight.Monsters,m=>Assert.Equal(monster,m.Monster));
            }
            // Simulate native battle loot delivery to the real quest engine, not quest flag writes.
            foreach(var (item,map,objective) in new (int,long,int)[]{
              (18869,171706889,12523),(18865,171707908,12519),(18866,171705864,12520),(18868,155718656,12524)})
            {
                pipe.Session.State.MapId=map; Add(item,1);
                await QuestEngine.OnGatheredAsync(pipe.Session,item,map);
                Assert.True(log.ObjectiveDone(objective));
            }
            pipe.Session.State.MapId=180618242;
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session,180618242,510907));
            Assert.Equal(1,Equipment.HowMany(pipe.Session, 18870));
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session,180618242,510907));
            pipe.Session.State.MapId=171706370;
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session,171706370,510906));
            Assert.Equal(1,Equipment.HowMany(pipe.Session, 18867));
            Assert.All(Enumerable.Range(12519,6),o=>Assert.True(log.ObjectiveDone(o),o.ToString()));
            await Talk(pipe,3907,Hyrini,27995);await Choose(pipe,33576);await Choose(pipe,33575);
            Assert.True(log.ObjectiveDone(12525));
            foreach(var i in new[]{5,0,4,1,3,2})
            {
                Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session,Hyrini,510908+i));
                Assert.True(log.ObjectiveDone(12526+i));
                Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session,Hyrini,510908+i));
            }
            foreach(var item in Enumerable.Range(18865,6))Assert.Equal(0,Equipment.HowMany(pipe.Session, item));
            await Talk(pipe,3907,Hyrini,27997);await Choose(pipe,33577);
            Assert.True(log.ObjectiveDone(12532));
            await Talk(pipe,3906,Camp,27988);await Choose(pipe,33563);
            Assert.True(log.Finished(1872));Assert.Equal(3,Equipment.HowMany(pipe.Session, 440));
            QuestEngine.LoadFrom(Character);Assert.True(QuestEngine.Log!.Finished(1872));
        }
        finally{Clean();}
    }

    [Fact]
    public async Task Meulou_iron_bone_comes_from_a_real_dungeon_victory_and_cannot_be_farmed_twice()
    {
        Prepare();
        // A dungeon fight must be recognisable as such to the monster's
        // Mt=1 quest-loot condition. Other non-dungeon quest tests do not
        // need to initialise these mappings.
        DungeonManager.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Camp);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            // Earlier quest has a complete end-to-end test; do not modify the live account.
            log.Restore(1871, 2511, null, true);
            await Talk(pipe, 3906, Camp, 27677);
            await Choose(pipe, 33557);
            await Choose(pipe, 33556);
            Assert.True(log.Active(1872));
            await Talk(pipe, 3907, Hyrini, 27990);
            foreach (var reply in new[] {33574,33573,33572,33571,33570,33568})
                await Choose(pipe, reply);
            Assert.True(log.ObjectiveDone(12518));
            Assert.False(log.ObjectiveDone(12524));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 18868));

            // The Meulou monster (232) is in the sixth dungeon room 155718656.
            // Do not use Add(item) or set quest objective flags: the normal
            // fight-end and monster loot handlers must provide the bone.
            await Win(pipe, 155718656, 232);
            Assert.True(log.ObjectiveDone(12524));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 18868));
            await Win(pipe, 155718656, 232);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 18868));
            Assert.False(log.Finished(1872));
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.ObjectiveDone(12524));
        }
        finally { Clean(); }
    }

    private static async Task Talk(ClientPipe pipe,int npc,long map,long opening)
    {
        pipe.Session.State.MapId=map;
        var spawn=Assert.Single(Npcs.OnMap(map),n=>n.NpcId==npc);
        await NpcHandler.InteractAsync(pipe.Session,new Game.NpcGenericActionRequest(Npcs.Talk,map,(int)spawn.ContextualId));
        Assert.Equal(opening,pipe.Session.State.OpenDialogueMessage);
    }

    private static async Task Choose(ClientPipe pipe,int reply)
    {
        Assert.Contains((long)reply,pipe.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(pipe.Session,new(reply));
    }

    private static void Add(int template,int quantity)
    {
        long uid=DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid,Character,template,quantity,Equipment.Bag,""));
        Equipment.Add(SessionContext.Current, uid,template,quantity,Equipment.Bag,"");
    }

    private static async Task Win(ClientPipe pipe,long map,int monster)
    {
        pipe.Session.State.MapId=map;
        var fight=new FightInstance(Character,map,0);
        fight.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
        fight.AddMonster(new Fighter{Id=-1,MonsterId=monster,IsMonster=true,GradeIndex=0,MaxHP=100,CurrentHP=0,Level=100});
        Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient,fight));
    }

    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character);cmd.ExecuteNonQuery();
    }
}
