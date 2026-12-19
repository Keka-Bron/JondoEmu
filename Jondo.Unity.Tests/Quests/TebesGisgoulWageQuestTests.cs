using Jondo.Unity.Server;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine=Jondo.Unity.Server.Managers.Quests;
using Game=Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TebesGisgoulWageQuestTests
{
    const long Character=8_900_187_301;
    const long Mine=178783240,Bwork=172491267,Inn=176818433,Sewer=176817157;

    [Fact]
    public async Task Minerals_two_escorts_four_beers_and_correct_fight_are_required()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); NpcFights.Forget(); MapManager.Initialize();
        try
        {
            await using var p=await ClientPipe.OpenAsync(Character,Character,Mine);
            using var scope=SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel=200;
            QuestEngine.LoadFrom(Character); var log=QuestEngine.Log!;
            await Talk(p,3944,Mine,27945,33685,33684,33683);
            Assert.True(log.Active(1873));
            await Enter(p,Inn); Assert.False(log.ObjectiveDone(12548));
            await Talk(p,3943,Bwork,27946,33704,33703,33702,33701);
            Assert.True(log.ObjectiveDone(12534));
            await Talk(p,3944,Mine,28076,33692,33691);
            Assert.True(log.ObjectiveDone(12544));
            Add(446,29); Add(350,60);
            await Talk(p,3944,Mine,28077);
            Assert.DoesNotContain(33693L,p.Session.State.LastNpcReplies);
            Assert.DoesNotContain(33695L,p.Session.State.LastNpcReplies);
            Add(446,1);
            await Talk(p,3944,Mine,28077,33693,33694,33695);
            Assert.Equal(0,Equipment.HowMany(p.Session, 446)); Assert.Equal(0,Equipment.HowMany(p.Session, 350));
            Assert.Equal(1,Equipment.HowMany(p.Session, 18873));
            await Enter(p,Inn); Assert.True(log.ObjectiveDone(12548));
            Add(18810,3);
            await Talk(p,3950,Inn,28090,33714,33723,33720,33721);
            Assert.False(log.ObjectiveDone(12549)); Assert.Equal(0,Equipment.HowMany(p.Session, 18810));
            Assert.DoesNotContain(33722L,p.Session.State.LastNpcReplies);
            Add(18810,1);
            await Talk(p,3950,Inn,28090,33714,33722);
            Assert.True(log.ObjectiveDone(12549)); Assert.Equal(0,Equipment.HowMany(p.Session, 18873));
            await Talk(p,3952,Inn,28089,33713);
            Assert.Equal(1,Equipment.HowMany(p.Session, 18876));
            await Talk(p,3943,Bwork,27946,33708,33707);
            Assert.True(log.ObjectiveDone(12550)); Assert.Equal(0,Equipment.HowMany(p.Session, 18876));
            await Enter(p,Sewer);Assert.False(log.ObjectiveDone(12555));
            await Talk(p,3944,Mine,28077,33696);
            Assert.Equal(1,Equipment.HowMany(p.Session, 18875));
            await Enter(p,Sewer);Assert.True(log.ObjectiveDone(12555));
            await QuestWatcher.FightEndedAsync(p.Session,Encounter(Inn,4920),true);
            await QuestWatcher.FightEndedAsync(p.Session,Encounter(Sewer,4919),true);
            await QuestWatcher.FightEndedAsync(p.Session,Encounter(Sewer,4920),false);
            Assert.False(log.ObjectiveDone(12556));
            await QuestWatcher.FightEndedAsync(p.Session,Encounter(Sewer,4920),true);
            Assert.True(log.ObjectiveDone(12556));
            await Talk(p,3948,Sewer,28087,33711);
            await Talk(p,3943,Bwork,27946,33706,33705,33709);
            Assert.Equal(0,Equipment.HowMany(p.Session, 18875));
            await Talk(p,3944,Mine,28078,33700,33699,33697);
            Assert.True(log.Finished(1873));Assert.Equal(5,Equipment.HowMany(p.Session, 13746));
            QuestEngine.LoadFrom(Character);Assert.True(QuestEngine.Log!.Finished(1873));
        }
        finally { Clean(); }
    }
    static FightInstance Encounter(long map,int monster)
    {
        var f=new FightInstance(Character,map,0);
        f.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
        f.AddMonster(new Fighter{Id=-1,MonsterId=monster,GradeIndex=0,IsMonster=true,MaxHP=100,CurrentHP=0,Level=180});
        return f;
    }
    static async Task Enter(ClientPipe p,long map)
    { p.Session.State.MapId=map; await QuestEngine.OnMapEnteredAsync(p.Session,map,526); }
    static async Task Talk(ClientPipe p,int npc,long map,long message,params int[] replies)
    {
        await NpcHandler.CloseAsync(p.Session);
        p.Session.State.MapId=map;
        var spawn=Assert.Single(Npcs.OnMap(map),n=>n.NpcId==npc);
        await NpcHandler.InteractAsync(p.Session,new Game.NpcGenericActionRequest(Npcs.Talk,map,(int)spawn.ContextualId));
        Assert.Equal(message,p.Session.State.OpenDialogueMessage);
        foreach(var reply in replies)
        {
            Assert.Contains((long)reply,p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session,new(reply));
        }
    }
    static void Add(int template,int quantity)
    {
        long uid=DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid,Character,template,quantity,Equipment.Bag,""));
        Equipment.Add(SessionContext.Current, uid,template,quantity,Equipment.Bag,"");
    }
    static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString);db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character);cmd.ExecuteNonQuery();
    }
}
