using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// Sur la piste de Droupik closes on a real walk in Tal Kasha's fourth room.
/// Its catalogue title must be owned after the same payout as its XP and kamas.
/// </summary>
[Collection("MapManager")]
public sealed class QuestTitleRewardTests
{
    private const int Quest = 1838, Step = 2478, Reward = 5610, Title = 214;
    private const long DungeonRoom = 176163840;
    private const long Character = 8_906_183_801, OtherCharacter = 8_906_183_802;

    [Fact]
    public void Droupiks_native_reward_includes_title_214_without_an_authored_reward_override()
    {
        QuestEngine.Load();
        var quest = QuestEngine.Book!.Of(Quest);
        Assert.NotNull(quest);
        var step = Assert.Single(quest!.Steps);
        Assert.Equal(Step, step.Id);
        Assert.Equal(new[] { 12162, 12163, 12164, 12165 }, step.Objectives.Select(value => value.Id));
        var reward = Assert.Single(step.Rewards);
        Assert.Equal(Reward, reward.Id);
        Assert.Equal(new[] { Title }, reward.Titles);
        Assert.True(reward.For(200));
        Assert.True(reward.ExperienceRatio > 0);
        Assert.True(reward.KamasRatio > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Final_walk_persists_the_title_for_its_owner_and_a_repeat_walk_does_not_pay_again(bool alreadyOwned)
    {
        Assert.True(File.Exists(Paths.WorldDb), "The integration fixture needs the source test database.");
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        Titles.Initialize();
        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, DungeonRoom, "QuestTitleReward");
            var owner = pipe.Session;
            owner.State.CharacterLevel = 200;
            owner.State.Kamas = 123;
            owner.State.Experience = 456;
            var log = new QuestLog(QuestEngine.Book!, () => owner.State.CharacterLevel, () => owner.State.MapId);
            owner.State.Quests = log;
            log.Restore(Quest, Step, "12162,12163,12164", false);
            var binding = QuestEngine.Bindings.Of(12165);
            Assert.NotNull(binding);
            Assert.Equal(QuestBindingKind.Walk, binding!.Kind);
            Assert.Equal(DungeonRoom, binding.MapId);
            Assert.Equal(false, Titles.Knows(Character, Title));
            if (alreadyOwned) Titles.Grant(Character, new[] { Title });

            // A stale ambient session must not receive another character's title or money.
            var unrelated = GameSession.SinSocket();
            unrelated.State.CharacterId = OtherCharacter;
            using var context = SessionContext.Push(unrelated);
            await QuestEngine.OnWalkedAsync(owner, DungeonRoom, 300).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(log.Finished(Quest));
            Assert.Equal(true, Titles.Knows(Character, Title));
            Assert.Equal(1, Titles.OwnedBy(Character).Count(value => value == Title));
            Assert.Equal(false, Titles.Knows(OtherCharacter, Title));
            Assert.True(owner.State.Kamas > 123);
            Assert.True(owner.State.Experience > 456);
            Assert.Equal(0, unrelated.State.Kamas);
            Assert.Equal(0, unrelated.State.Experience);
            Assert.Same(unrelated, SessionContext.Actual);

            var paidKamas = owner.State.Kamas;
            var paidExperience = owner.State.Experience;
            await QuestEngine.OnWalkedAsync(owner, DungeonRoom, 301).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(paidKamas, owner.State.Kamas);
            Assert.Equal(paidExperience, owner.State.Experience);
            Assert.Equal(1, Titles.OwnedBy(Character).Count(value => value == Title));
            Assert.Same(unrelated, SessionContext.Actual);
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        foreach (long character in new[] { Character, OtherCharacter })
        {
            foreach (int quest in FollowedQuests.Of(character)) FollowedQuests.Unfollow(character, quest);
            using var command = connection.CreateCommand();
            command.CommandText =
                "DELETE FROM CharacterTitles WHERE CharacterId = $c; " +
                "DELETE FROM CharacterQuests WHERE CharacterId = $c; " +
                "DELETE FROM CharacterItems WHERE CharacterId = $c; " +
                "DELETE FROM CharacterAchievementCounters WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", character);
            command.ExecuteNonQuery();
        }
    }
}
