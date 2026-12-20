using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection("MapManager")]
public sealed class WantedHarebourgTests
{
    private const int Quest = 630, Step = 1201, Count = 3416, Baron = 1999;
    private const int Victory = 3994, Exit = 3995, Report = 3996;
    private const long BossRoom = 112203523, ExitRoom = 112204547, Entrance = 112460048, BaronMap = 108922368;
    private const long Character = 8_906_000_630;

    [Fact]
    public async Task The_wanted_notice_requires_the_dungeon_victory_exit_and_single_reward()
    {
        DatabaseManager.EnsureProgressionTables();
        MapManager.Initialize();
        DungeonManager.Initialize();
        Npcs.Initialize();
        WantedPosters.Load();
        QuestEngine.Load();
        QuestEngine.ReloadContent();

        Assert.Equal(ExitRoom, DungeonExitRooms.AfterBoss(BossRoom)!.MapId);
        Readables.Load();
        Assert.Equal(172, Readables.Of(111411713, 480610)!.Document);
        Assert.Null(WantedPosters.ByQuest(Quest));

        ClearCharacterProgress();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, BossRoom);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, null, false);

            await QuestEngine.OnMapEnteredAsync(pipe.Session, ExitRoom, 794);
            Assert.False(log.ObjectiveDone(Exit));

            var fight = new FightInstance(Character, BossRoom, 0);
            fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
            fight.AddMonster(new Fighter { Id = -1, MonsterId = Count, IsMonster = true, Level = 200, MaxHP = 100, CurrentHP = 0 });

            await QuestWatcher.FightEndedAsync(pipe.Session, fight, won: false);
            Assert.False(log.ObjectiveDone(Victory));
            await QuestWatcher.FightEndedAsync(pipe.Session, fight, won: true);
            Assert.True(log.ObjectiveDone(Victory));
            Assert.False(log.ObjectiveDone(Exit));

            await QuestEngine.OnMapEnteredAsync(pipe.Session, Entrance, 789);
            Assert.False(log.ObjectiveDone(Exit));

            pipe.Session.State.MapId = BaronMap;
            var baron = Assert.Single(Npcs.OnMap(BaronMap), npc => npc.NpcId == Baron);
            var talk = new Game.NpcGenericActionRequest(Npcs.Talk, BaronMap, (int)baron.ContextualId);
            await NpcHandler.InteractAsync(pipe.Session, talk);
            Assert.False(log.ObjectiveDone(Report));
            Assert.False(log.Finished(Quest));

            await QuestEngine.OnMapEnteredAsync(pipe.Session, ExitRoom, 794);
            Assert.True(log.ObjectiveDone(Exit));
            Assert.False(log.Finished(Quest));

            await NpcHandler.InteractAsync(pipe.Session, talk);
            Assert.True(log.Finished(Quest));
            Assert.Equal(5, Equipment.HowMany(pipe.Session, 11196));
            Assert.Equal(2040, Equipment.HowMany(pipe.Session, 13052));

            await NpcHandler.InteractAsync(pipe.Session, talk);
            Assert.Equal(5, Equipment.HowMany(pipe.Session, 11196));
            Assert.Equal(2040, Equipment.HowMany(pipe.Session, 13052));
        }
        finally
        {
            ClearCharacterProgress();
        }
    }

    private static void ClearCharacterProgress()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var statement = db.CreateCommand();
        statement.CommandText =
            "DELETE FROM CharacterQuests WHERE CharacterId=$id; " +
            "DELETE FROM CharacterItems WHERE CharacterId=$id; " +
            "DELETE FROM CharacterAchievementCounters WHERE CharacterId=$id;";
        statement.Parameters.AddWithValue("$id", Character);
        statement.ExecuteNonQuery();
    }
}
