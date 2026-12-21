using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class FrigostVillageOpinionsQuestTests
{
    private const int Quest = 683;
    private const long Character = 8_906_000_683, GabyMap = 54170953;

    [Fact]
    public async Task Gaby_waits_for_all_eight_opinions_and_grants_the_reward_once()
    {
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Npcs.Initialize();
        MapManager.Initialize();
        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, GabyMap);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            Assert.False(log.Active(Quest));

            await Open(pipe, 1406, GabyMap);
            await Choose(pipe, 8565);
            Assert.True(log.Active(Quest));
            await Open(pipe, 1406, GabyMap);
            Assert.DoesNotContain(8566L, pipe.Session.State.LastNpcReplies);

            var villagers = new (int Npc, long Map)[]
            {
                (1281, 54171466), (1371, 54171467), (1370, 54172489), (1369, 54172488),
                (1372, 54171975), (1383, 59770888), (1373, 54174025), (1374, 54174025),
            };
            for (int i = 0; i < villagers.Length; i++)
            {
                var villager = villagers[i];
                await Open(pipe, villager.Npc, villager.Map);
                await Choose(pipe, 8567 + i);
                Assert.True(log.ObjectiveDone(4461 + i));
            }

            Assert.False(log.Finished(Quest));
            var experience = pipe.Session.State.Experience;
            var kamas = pipe.Session.State.Kamas;
            await Open(pipe, 1406, GabyMap);
            await Choose(pipe, 8566);
            Assert.True(log.Finished(Quest));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11196));
            Assert.True(pipe.Session.State.Experience > experience);
            Assert.True(pipe.Session.State.Kamas > kamas);

            await Open(pipe, 1406, GabyMap);
            Assert.DoesNotContain(8566L, pipe.Session.State.LastNpcReplies);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11196));
        }
        finally
        {
            Clean();
        }
    }

    private static async Task Open(ClientPipe pipe, int npc, long map)
    {
        pipe.Session.State.MapId = map;
        var spawn = Assert.Single(Npcs.OnMap(map), actor => actor.NpcId == npc);
        await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
    }

    private static async Task Choose(ClientPipe pipe, int reply)
    {
        Assert.Contains(reply, pipe.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(pipe.Session, new(reply));
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$character; " +
                          "DELETE FROM CharacterItems WHERE CharacterId=$character; " +
                          "DELETE FROM CharacterAchievementCounters WHERE CharacterId=$character;";
        cmd.Parameters.AddWithValue("$character", Character);
        cmd.ExecuteNonQuery();
    }
}
