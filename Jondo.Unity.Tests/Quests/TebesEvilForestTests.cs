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

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TebesEvilForestTests
{
    const long Character = 8_900_245_301;
    const long TreeExterior = 220988932, RitualRoom = 221251588;

    [Fact]
    public async Task Tree_entry_requires_the_disguise_and_the_actual_interior()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, TreeExterior);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            // Isolated fixture, never the live QA character's progress.
            log.Restore(2453, 3109, packed: "18550,18555,18556,18557,18558,18559", finished: false);
            await Enter(pipe, TreeExterior);
            Assert.False(log.ObjectiveDone(18560));
            await Enter(pipe, RitualRoom);
            Assert.False(log.ObjectiveDone(18560));
            Add(26766, 1);
            await Enter(pipe, TreeExterior);
            Assert.False(log.ObjectiveDone(18560));
            await Enter(pipe, RitualRoom);
            Assert.True(log.ObjectiveDone(18560));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 26766));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Malter_victories_require_the_ordered_encounters_and_correct_map()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, 220988934);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(2450, 0, packed: null, finished: true);
            log.Restore(2452, 3108, packed: "18582,18583,18584,18585", finished: false);
            var encounters = new (int Objective,long Map,int Monster)[]{
                (18586,220988934,6967),(18587,220988935,6968),
                (18588,220988423,6969),(18589,220987911,6970),(18590,220987399,6967)};
            await QuestWatcher.FightEndedAsync(pipe.Session,Encounter(220988935,6968),true);
            Assert.False(log.ObjectiveDone(18587));
            foreach(var (objective,map,monster) in encounters)
            {
                await QuestWatcher.FightEndedAsync(pipe.Session,Encounter(map,1155),true);
                await QuestWatcher.FightEndedAsync(pipe.Session,Encounter(map,monster),false);
                Assert.False(log.ObjectiveDone(objective));
                await QuestWatcher.FightEndedAsync(pipe.Session,Encounter(map,monster),true);
                Assert.True(log.ObjectiveDone(objective));
            }
            Assert.False(log.Finished(2452));
            Assert.False(log.ObjectiveDone(18591));
            Assert.False(log.ObjectiveDone(18592));
        }
        finally { Clean(); }
    }

    static FightInstance Encounter(long map,int monster)
    {
        var f=new FightInstance(Character,map,0);
        f.AddPlayer(new Fighter{Id=Character,Level=200,MaxHP=1000,CurrentHP=1000});
        f.AddMonster(new Fighter{Id=-1,MonsterId=monster,GradeIndex=0,IsMonster=true,MaxHP=100,CurrentHP=0,Level=150});
        return f;
    }
    static async Task Enter(ClientPipe p,long map)
    {
        p.Session.State.MapId=map;
        await QuestEngine.OnMapEnteredAsync(p.Session,map,0);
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
