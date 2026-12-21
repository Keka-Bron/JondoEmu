using Jondo.Unity.Launcher;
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

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class VulkaniaBloodTests
{
    private const int Serum = 15586, Blood = 15588, Orichor = 15206;
    private const long Village = 76287498;

    [Theory]
    [InlineData(100, 50)]
    [InlineData(149, 50)]
    [InlineData(150, 100)]
    [InlineData(200, 100)]
    public async Task Blood_test_uses_one_roll_per_monster_and_pays_the_right_tier(int level, int reward)
    {
        long character = 8_900_156_600L + level;
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        QuestFightDrops.Forget();
        Npcs.Initialize();
        Clean(character);
        bool forced = SeasonalEvents.ForcedOn.TryGetValue(SeasonalEvents.Vulkania, out bool original);
        try
        {
            SeasonalEvents.ForcedOn[SeasonalEvents.Vulkania] = true;
            await using var pipe = await ClientPipe.OpenAsync(character, character, Village);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = 99;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            async Task Reply(int line, int reply)
            {
                session.State.OpenDialogueNpcId = 2443;
                session.State.OpenDialogueMapId = Village;
                session.State.OpenDialogueMessage = session.State.LastNpcQuestion = line;
                session.State.LastNpcReplies = new long[] { reply };
                await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(reply));
            }

            Assert.False(QuestEngine.MayTake(1566));
            session.State.CharacterLevel = level;
            bool expert = level >= 150;
            await Reply(18928, expert ? 22588 : 22590);
            Assert.True(log.Active(1566));
            var fight = new FightInstance(9_156_600 + level, expert ? 74978817 : 74978819);
            fight.AddPlayer(new Fighter { Id = character, TeamId = 0, Level = level, MaxHP = 100, CurrentHP = 100 });

            // Tables in world.db and fight_drops.json are rolled independently. A second row
            // would give one Krokille two chances and let a single boss yield both samples.
            void Check(int monster, int item, int cap, double chance, bool eligible)
            {
                Assert.DoesNotContain(QuestFightDrops.All, d => d.Item == item && d.From(monster));
                for (int grade = 0; grade < 5; grade++)
                {
                    var drop = Assert.Single(DatabaseManager.GetMonsterDrops(monster, grade), d => d.ObjectId == item);
                    Assert.Equal(chance, drop.PercentDrop);
                    bool CanDrop(int count) => FightHandler.SeLoLleva(fight, drop.ReceiverCriterion,
                        id => id == item ? count : 0, monster);
                    Assert.Equal(eligible, CanDrop(cap - 1));
                    Assert.False(CanDrop(cap));
                }
            }

            foreach (int monster in Enumerable.Range(3155, 10))
                Check(monster, Serum, 40, 25, expert == (monster >= 3160));
            foreach (int boss in new[] { 3293, 3296, 3142, 3143 })
                Check(boss, Blood, 2, 100, expert == (boss is 3142 or 3143));

            long xp = session.State.Experience, kamas = session.State.Kamas;
            int report = expert ? 18926 : 18927;
            Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, Serum, 40));
            Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, Blood, 1));
            await Reply(report, 22642);
            Assert.True(log.Active(1566));
            Assert.Equal(40, Equipment.HowMany(session, Serum));
            Assert.Equal(1, Equipment.HowMany(session, Blood));
            Assert.Equal(0, Equipment.HowMany(session, Orichor));
            Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, Blood, 1));
            await Reply(report, 22642);
            Assert.True(log.Finished(1566));
            Assert.Equal(0, Equipment.HowMany(session, Serum));
            Assert.Equal(0, Equipment.HowMany(session, Blood));
            Assert.True(session.State.Experience > xp);
            Assert.True(session.State.Kamas > kamas);
            Assert.Equal(reward, Equipment.HowMany(session, Orichor));
            await Reply(report, 22642);
            Assert.Equal(reward, Equipment.HowMany(session, Orichor));
        }
        finally
        {
            if (forced) SeasonalEvents.ForcedOn[SeasonalEvents.Vulkania] = original;
            else SeasonalEvents.ForcedOn.TryRemove(SeasonalEvents.Vulkania, out _);
            Clean(character);
        }
    }

    private static void Clean(long character)
    {
        foreach (int quest in FollowedQuests.Of(character)) FollowedQuests.Unfollow(character, quest);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterEmotes WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", character);
        command.ExecuteNonQuery();
    }
}
