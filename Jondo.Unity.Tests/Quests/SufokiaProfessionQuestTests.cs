using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>Regression coverage for the six Sufokia profession contracts independently replayed in the native client.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class SufokiaProfessionQuestTests
{
    private const long Character = 8_900_102_615, GiverMap = 91751943;
    private const int Giver = 1598;

    [Theory]
    [InlineData(943, 28, 12013, 13497, 533, 13288, 15, 88082705L, 10403)]
    [InlineData(944, 2, 12014, 13499, 476, 13290, 15, 88081666L, 695)]
    [InlineData(945, 24, 12015, 13501, 442, 13289, 10, 33818112L, 10398)]
    [InlineData(946, 26, 12016, 13503, 395, 13292, 15, 88080651L, 10402)]
    [InlineData(947, 36, 12017, 13505, 1757, 13291, 10, 88081920L, 10405)]
    [InlineData(948, 41, 12018, 13507, 0, 13293, 10, 88081666L, 10404)]
    public async Task Contract_requires_profession_and_complete_delivery_then_pays_once(
        int quest, int job, int message, int accept, int resource, int item, int count, long field, int reward)
    {
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Npcs.Initialize();
        MapManager.Initialize();
        Interactives.Initialize();
        HarvestDrops.Forget();
        Clean();

        var oldClock = Almanax.Clock;
        var oldQuestClock = QuestLog.Clock;
        var now = new DateTime(2026, 12, 16, 12, 0, 0);
        try
        {
            Almanax.Clock = () => now;
            QuestLog.Clock = () => now;
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, GiverMap);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;

            pipe.Session.State.Jobs[job] = new JobExperience.Progress { JobId = job, Experience = JobExperience.Floor(39) };
            Assert.False(QuestEngine.MayTake(quest));
            pipe.Session.State.Jobs[job] = new JobExperience.Progress { JobId = job, Experience = JobExperience.Floor(40) };
            Assert.True(QuestEngine.MayTake(quest));

            // Enter the contract-specific conversation through the authored selection replies.
            await Reply(pipe, 11917, 13490);
            await Reply(pipe, 12012, 13491 + quest - 943);
            await Reply(pipe, message, accept);
            Assert.True(log.Active(quest));

            await Reply(pipe, message, 13509);
            Assert.True(log.Active(quest));
            if (resource != 0)
            {
                await HarvestDrops.OnGatheredAsync(pipe.Session, resource, 66061312L);
                Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
                for (int i = 0; i < count - 1; i++)
                    await HarvestDrops.OnGatheredAsync(pipe.Session, resource, field);
                Assert.Equal(count - 1, Equipment.HowMany(pipe.Session, item));
                await Reply(pipe, message, 13509);
                Assert.True(log.Active(quest));
                Assert.Equal(count - 1, Equipment.HowMany(pipe.Session, item));
                for (int i = 0; i < 3; i++)
                    await HarvestDrops.OnGatheredAsync(pipe.Session, resource, field);
                Assert.Equal(count, Equipment.HowMany(pipe.Session, item));
            }
            else
            {
                // Hunter loot is probabilistic in the extracted monster data.
                // Exercise its native drop declaration, then use an isolated inventory
                // fixture for deterministic handover (the actual fights were replayed natively).
                var drop = Assert.Single(DatabaseManager.GetMonsterDrops(2349, 0), d => d.ObjectId == item);
                Assert.Equal("Qa=948&PO<13293,10&PB=4", drop.ReceiverCriterion);
                Add(item, count - 1);
                await Reply(pipe, message, 13509);
                Assert.True(log.Active(quest));
                Assert.Equal(count - 1, Equipment.HowMany(pipe.Session, item));
                Add(item, 1);
            }

            long kamasBefore = pipe.Session.State.Kamas, xpBefore = pipe.Session.State.Experience;
            int rewardBefore = Equipment.HowMany(pipe.Session, reward);
            await Reply(pipe, message, 13509);
            Assert.True(log.Finished(quest));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
            Assert.True(pipe.Session.State.Kamas > kamasBefore);
            Assert.True(pipe.Session.State.Experience > xpBefore);
            Assert.Equal(rewardBefore + 1, Equipment.HowMany(pipe.Session, reward));

            long kamasAfter = pipe.Session.State.Kamas, xpAfter = pipe.Session.State.Experience;
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.Finished(quest));
            await Reply(pipe, message, 13509);
            Assert.Equal(kamasAfter, pipe.Session.State.Kamas);
            Assert.Equal(xpAfter, pipe.Session.State.Experience);
            Assert.Equal(rewardBefore + 1, Equipment.HowMany(pipe.Session, reward));
            Assert.False(QuestEngine.MayTake(quest));
            now = now.AddDays(1);
            Assert.True(QuestEngine.MayTake(quest));
        }
        finally
        {
            Almanax.Clock = oldClock;
            QuestLog.Clock = oldQuestClock;
            Clean();
        }
    }

    private static async Task Reply(ClientPipe pipe, int message, int reply)
    {
        pipe.Session.State.MapId = GiverMap;
        pipe.Session.State.OpenDialogueNpcId = Giver;
        pipe.Session.State.OpenDialogueMapId = GiverMap;
        pipe.Session.State.OpenDialogueMessage = message;
        await NpcHandler.ReplyAsync(pipe.Session, new(reply));
    }

    private static void Add(int template, int quantity)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, quantity, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, template, quantity, Equipment.Bag, "");
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character);
        cmd.ExecuteNonQuery();
    }
}
