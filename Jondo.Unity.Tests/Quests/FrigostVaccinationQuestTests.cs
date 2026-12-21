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
public sealed class FrigostVaccinationQuestTests
{
    private const int Quest = 615;
    private const long Character = 8_906_000_615;
    private const long Hospital = 54534177, Lighthouse = 58465798, Workshop = 54531089, Tavern = 54790159;

    [Fact]
    public async Task The_vaccine_dialogues_take_the_samples_and_pay_the_catalogue_reward()
    {
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Npcs.Initialize();
        MapManager.Initialize();
        Clean();
        var oldClock = Almanax.Clock;
        var appointmentDay = new DateTime(2026, 12, 16, 5, 0, 0);
        Almanax.Clock = () => appointmentDay;
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Hospital);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            var mayor = QuestEngine.Book!.Of(613)!;
            log.Restore(613, mayor.Steps.Last().Id, null, true);
            Assert.True(await QuestEngine.StartAsync(pipe.Session, 649));
            Assert.False(log.ObjectiveDone(4064));

            await Talk(pipe, 1251, Hospital, 7764);
            Assert.True(log.Active(Quest));
            Assert.DoesNotContain(7765L, pipe.Session.State.LastNpcReplies);
            GiveTestItem(11201, 6);
            await Talk(pipe, 1251, Hospital, 7765);
            Assert.True(log.ObjectiveDone(3720));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 11201));

            await Talk(pipe, 1243, Lighthouse, 7766);
            await Talk(pipe, 1260, Workshop, 7794);
            await Talk(pipe, 1243, Lighthouse, 7773, 7776, 7782, 7783);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11205));
            Assert.False(log.ObjectiveDone(3724));
            pipe.Session.State.MapId = Tavern;
            Assert.DoesNotContain(Npcs.OnMap(Tavern), npc => npc.NpcId == 1243);
            appointmentDay = appointmentDay.AddHours(-3);
            await Talk(pipe, 1243, Tavern, 7791, 7792, 7793);
            Assert.True(log.ObjectiveDone(3724));
            Assert.DoesNotContain(7793L, pipe.Session.State.LastNpcReplies);
            Assert.DoesNotContain(Npcs.OnMap(Tavern), npc => npc.NpcId == 1243);

            await Talk(pipe, 1260, Workshop, 7767);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11203));
            await Talk(pipe, 1243, Lighthouse, 7795);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 11203));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11202));
            await Talk(pipe, 1251, Hospital, 7796);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 11202));
            Assert.False(log.Finished(Quest));
            Assert.DoesNotContain(7797L, pipe.Session.State.LastNpcReplies);

            GiveTestItem(11204, 1);
            var beforeXp = pipe.Session.State.Experience;
            var beforeKamas = pipe.Session.State.Kamas;
            await Talk(pipe, 1251, Hospital, 7797);
            Assert.True(log.Finished(Quest));
            Assert.True(log.ObjectiveDone(4064));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 11204));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 11198));
            Assert.True(pipe.Session.State.Experience > beforeXp);
            Assert.True(pipe.Session.State.Kamas > beforeKamas);
        }
        finally
        {
            Almanax.Clock = oldClock;
            Clean();
        }
    }

    private static async Task Talk(ClientPipe pipe, int npc, long map, params int[] replies)
    {
        pipe.Session.State.MapId = map;
        var spawn = Assert.Single(Npcs.OnMap(map), actor => actor.NpcId == npc);
        await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
        foreach (var reply in replies)
        {
            Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(reply));
        }
    }

    private static void GiveTestItem(int item, int count)
    {
        var uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, item, count, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, item, count, Equipment.Bag, "");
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
