using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class SidimoteCemeteryTests
{
    private const long Character=8_900_102_627;
    private const long Priest=172360196, Ceremony=171445763, Jail=216663046, Switch=216530950;
    private const int Quest=1858, Follow=1859;

    [Fact]
    public async Task Ceremony_requires_the_whole_encounter_and_spawns_the_troublemakers()
    {
        Prepare();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Priest);
            using var ctx=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);var log=QuestEngine.Log!;
            Assert.False(log.CanStart(Follow,out _));
            await Talk(p,3846,Priest,27345);
            await Choose(p,32842,32841,32840,32839,32838,32837);
            Assert.True(log.Active(Quest));
            await Enter(p,Ceremony);
            Assert.True(log.ObjectiveDone(12356));
            foreach(int n in Enumerable.Range(3851,4))
            {
                Assert.DoesNotContain(Npcs.OnMap(Ceremony),s=>s.NpcId==n);
                Assert.Null(NpcFights.For(n,Ceremony,32848+2*(n-3851)));
            }
            await Talk(p,3846,Ceremony,27352);
            await Choose(p,32847,32846,32845,32844,32843);
            Assert.True(log.ObjectiveDone(12357));
            foreach(int n in Enumerable.Range(3851,4))
            {
                Assert.Contains(Npcs.OnMap(Ceremony),s=>s.NpcId==n);
                var f=Assert.IsType<NpcFights.Fight>(NpcFights.For(n,Ceremony,32848+2*(n-3851)));
                Assert.Equal(new[]{4888,4889,4890,4891},f.Monsters.Select(x=>x.Monster));
                Assert.NotEqual(true,f.Solo);
            }
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Ceremony,4888,4889,4890),true);
            Assert.False(log.ObjectiveDone(12358));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Priest,4888,4889,4890,4891),true);
            Assert.False(log.ObjectiveDone(12358));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Ceremony,4888,4889,4890,4891),false);
            Assert.False(log.ObjectiveDone(12358));
            await QuestWatcher.FightEndedAsync(p.Session,Fight(Ceremony,4888,4889,4890,4891),true);
            Assert.True(log.ObjectiveDone(12358));
            foreach(int n in Enumerable.Range(3851,4))
            {
                Assert.DoesNotContain(Npcs.OnMap(Ceremony),s=>s.NpcId==n);
                Assert.Null(NpcFights.For(n,Ceremony,32848+2*(n-3851)));
            }
            await Talk(p,3846,Ceremony,27365);
            await Choose(p,32858,32857,32856);
            Assert.True(log.ObjectiveDone(12359));
            await Enter(p,Jail);
            Assert.True(log.ObjectiveDone(12360));
            await Talk(p,3855,Jail,27368);
            await Choose(p,32862,32861,32860,32859);
            Assert.True(log.ObjectiveDone(12361));
            await Talk(p,3856,Jail,27544);
            Assert.Contains(33064L,p.Session.State.LastNpcReplies);
            await Choose(p,33064,33059);
            // An attempt without the beer cannot complete the native bring-item objective.
            await NpcHandler.ReplyAsync(p.Session,new(33058));
            Assert.False(log.ObjectiveDone(12362));
            Add(2044,1);
            await Talk(p,3856,Jail,27544);
            await Choose(p,33064,33059,33058);
            Assert.True(log.ObjectiveDone(12362));
            Assert.Equal(0,Equipment.HowMany(p.Session, 2044));
            await Talk(p,3855,Jail,27368);await Choose(p,32863);
            Assert.True(log.ObjectiveDone(12363));
            p.Session.State.MapId=Switch;
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,Switch,522471));
            await Talk(p,3857,Jail,27373);
            await Choose(p,32869,32868,32867,32866,32865);
            Assert.True(log.ObjectiveDone(12364));
            p.Session.State.MapId=Switch;
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session,Switch,522471));
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,Switch,522471));
            Assert.True(log.ObjectiveDone(12365));
            await Talk(p,3855,Jail,27368);
            await Choose(p,32874,32872,32871,32873,32870);
            Assert.True(log.Finished(Quest));
            Assert.Equal(5,Equipment.HowMany(p.Session, 13491));
            Assert.True(log.CanStart(Follow,out _));
            QuestEngine.LoadFrom(Character);Assert.True(QuestEngine.Log!.Finished(Quest));
            await Talk(p,3855,Jail,27383);await Choose(p,32876);
            Assert.True(QuestEngine.Log!.Active(Follow));
            await Talk(p,3857,Jail,27373);await Choose(p,32880,32879,32878);
            Assert.True(QuestEngine.Log!.ObjectiveDone(12367));
        }finally{Clean();}
    }

    [Theory]
    [InlineData(171442694L,510458)]
    [InlineData(171443718L,510459)]
    public async Task Clue_reveals_ghost_and_gates_the_two_solo_encounters(long clue,int element)
    {
        Prepare();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Jail);
            using var ctx=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character);var log=QuestEngine.Log!;
            // Dedicated test fixture: previous chain is exercised in the preceding test.
            log.Restore(Quest,2498,null,true);
            await Talk(p,3855,Jail,27383);await Choose(p,32876);
            Assert.Null(NpcFights.For(3863,clue,32884));
            Assert.Null(NpcFights.For(3864,171445249,32897));
            await Talk(p,3857,Jail,27373);await Choose(p,32880,32879,32878);
            Assert.True(log.ObjectiveDone(12367));
            Assert.Equal(1,Equipment.HowMany(p.Session, 18837));
            await Talk(p,3859,171442178,27386);
            Assert.DoesNotContain(32883L,p.Session.State.LastNpcReplies);
            // Supply only the crafted consumables in this fixture. Their real use
            // must create the roleplay disguise; never insert the buff itself.
            Add(18836,3);
            await UseDisguise(p,2);
            await Talk(p,3859,171442178,27387);await Choose(p,32883,32882,32881);
            Assert.True(log.ObjectiveDone(12368));
            p.Session.State.MapId=clue;
            Assert.DoesNotContain(Npcs.OnMap(clue),n=>n.NpcId==3863);
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session,clue,element));
            Assert.True(log.ObjectiveDone(12369));
            Assert.Contains(Npcs.OnMap(clue),n=>n.NpcId==3863);
            Assert.True(QuestEngine.Bindings.Of(12369)!.ShowsNpc==3863);
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session,clue,element));
            Assert.True(Assert.IsType<NpcFights.Fight>(NpcFights.For(3863,clue,32884)).Solo);
            await QuestWatcher.FightEndedAsync(p.Session,Fight(clue,4892),true);
            Assert.True(log.ObjectiveDone(12370));
            Assert.Null(NpcFights.For(3863,clue,32884));
            await AlterationHandler.AfterFightAsync(p.Session,true);
            Assert.Null(Equipment.InSlot(p.Session, SlotLooks.RoleplayBuffer));
            await UseDisguise(p,1);
            await Talk(p,3859,171442178,27387);await Choose(p,32886);
            await Talk(p,3860,171443200,27394);await Choose(p,32893,32892,32891,32888,32889,32890);
            await Talk(p,3861,171444737,27402);await Choose(p,32896,32895,32894);
            Assert.True(log.ObjectiveDone(12373));
            Assert.True(Assert.IsType<NpcFights.Fight>(NpcFights.For(3864,171445249,32897)).Solo);
            p.Session.State.MapId=171445249;
            await QuestWatcher.FightEndedAsync(p.Session,Fight(171445249,4893),true);
            Assert.True(log.ObjectiveDone(12374));
            Assert.Null(NpcFights.For(3864,171445249,32897));
            await AlterationHandler.AfterFightAsync(p.Session,true);
            Assert.Null(Equipment.InSlot(p.Session, SlotLooks.RoleplayBuffer));
            await UseDisguise(p,0);
            await Talk(p,3861,171444737,27402);await Choose(p,32900);
            await Talk(p,3862,178259202,27408);await Choose(p,32903,32902,32901);
            Assert.True(log.Finished(Follow));Assert.Equal(5,Equipment.HowMany(p.Session, 429));
            QuestEngine.LoadFrom(Character);Assert.True(QuestEngine.Log!.Finished(Follow));
        }finally{Clean();}
    }

    [Theory]
    [InlineData(12358,171445763L,4888,4889,4890,4891)]
    [InlineData(12383,173016068L,4894,4895,4896,4897)]
    [InlineData(12496,171969554L,4911,4912,0,0)]
    public void Group_binding_matches_all_monsters_on_the_named_map(int objective,long map,int a,int b,int c,int d)
    {
        QuestEngine.Load();QuestEngine.ReloadContent();
        var binding=Assert.IsType<QuestBinding>(QuestEngine.Bindings.Of(objective));
        var full=new[]{a,b,c,d}.Where(x=>x!=0).ToArray();
        Assert.Equal(map,binding.MapId);Assert.True(binding.AllMonsters);
        Assert.False(binding.NamesOneOf(x=>x==a));
        Assert.True(binding.NamesOneOf(full.Contains));
        var ordinary=new QuestBinding{AnyOfMonsters=full};
        Assert.True(ordinary.NamesOneOf(x=>x==a));
    }

    private static async Task UseDisguise(ClientPipe p,int remaining)
    {
        var potion=Assert.Single(Equipment.All(p.Session),i=>i.Template==18836);
        Assert.True(await BonusItemHandler.TryUseAsync(p.Session,potion));
        Assert.Equal(remaining,Equipment.HowMany(p.Session, 18836));
        var disguise=Equipment.InSlot(p.Session, SlotLooks.RoleplayBuffer);
        Assert.NotNull(disguise);
        Assert.Equal(18838,disguise!.Template);
        Assert.Equal(1,Equipment.HowMany(p.Session, 18838));
    }

    private static async Task Enter(ClientPipe p,long map)
    {p.Session.State.MapId=map;await QuestEngine.OnMapEnteredAsync(p.Session,map,0);}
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
    private static void Add(int template,int quantity)
    {
        long uid=DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid,Character,template,quantity,Equipment.Bag,""));
        Equipment.Add(SessionContext.Current, uid,template,quantity,Equipment.Bag,"");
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
