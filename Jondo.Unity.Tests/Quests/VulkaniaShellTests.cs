using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class VulkaniaShellTests
{
    private const int Thomas = 1460, Cards = 12527, Stamp = 726;
    private const long Village = 76286986, Beach = 76286987;

    [Fact]
    public void Every_site_is_a_unique_shell_on_the_named_beach()
    {
        Interactives.Initialize();
        var visited = new HashSet<int>();
        Assert.Equal(11, VulkaniaShells.Beaches.Count);
        foreach (var (map, ids) in VulkaniaShells.Beaches)
            foreach (int id in ids)
            {
                var site = Interactives.ByElementId(map, id);
                Assert.Equal(id, site.Id);
                Assert.True(site.Gfx is 1689 or 1725);
                Assert.True(visited.Add(id));
            }
        Assert.Equal(81, visited.Count);
    }

    [Theory]
    [InlineData(1, 727, 0, 0)]
    [InlineData(50, 727, 39, 0)]
    [InlineData(51, 728, 40, 0)]
    [InlineData(100, 728, 79, 0)]
    [InlineData(101, 729, 80, 1)]
    [InlineData(150, 729, 119, 1)]
    [InlineData(151, 730, 120, 2)]
    [InlineData(185, 730, 199, 2)]
    [InlineData(200, 730, 200, 3)]
    public async Task Thomas_uses_the_start_time_and_pays_each_eligible_quest_once(
        int level, int tier, int score, int lots)
    {
        long character = 8_900_726_000L + level;
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Interactives.Initialize();
        Npcs.Initialize();
        Clean(character);
        bool forced = SeasonalEvents.ForcedOn.TryGetValue(SeasonalEvents.Vulkania, out bool original);
        var clock = QuestLog.Clock;
        try
        {
            SeasonalEvents.ForcedOn[SeasonalEvents.Vulkania] = true;
            DateTime now = DateTime.Now.AddSeconds(3);
            QuestLog.Clock = () => now;
            await using var pipe = await ClientPipe.OpenAsync(character, character, Village);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = level;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            var tree = NpcDialogues.For(Thomas, Village)!;
            async Task Reply(int line, int reply)
            {
                session.State.OpenDialogueNpcId = Thomas;
                session.State.OpenDialogueMapId = Village;
                session.State.OpenDialogueMessage = session.State.LastNpcQuestion = line;
                session.State.LastNpcReplies = new long[] { reply };
                await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(reply));
            }

            Assert.False(QuestEngine.MayTake(tier));
            log.Restore(724, 0, "", true);
            await Reply(8993, 9099);
            await Reply(8994, 9100);
            await Reply(8995, 9102);
            Assert.True(log.Active(tier));
            Assert.True(log.Active(Stamp));
            Assert.Single(log.Doing(), q => QuestLog.IsShellHunt(q.QuestId));
            Assert.Equal(1, Equipment.HowMany(session, 12487));
            Assert.Equal(8996, NpcHandler.OpeningFor(tree)!.Message);
            long start = log.Run(tier)!.AttemptStartedAt;
            Assert.Equal(new DateTimeOffset(now).ToUnixTimeSeconds(), start);
            await Reply(8995, 9102);
            Assert.Equal(1, Equipment.HowMany(session, 12487));

            now = now.AddSeconds(899);
            Assert.True(VulkaniaShells.Collecting(log.Run(tier)));
            bool Enabled() => Assert.Single(MapInteractiveMessages.Snapshot(Beach, character).Elements,
                e => e.ElementId == 461912).EnabledSkills.Count > 0;
            Assert.True(Enabled());
            Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, 12470, 2));
            if (score > 0) Assert.True(await QuestFollowers.GiveAsync(pipe.ToClient, 12471, score));
            await Reply(9003, 9121);
            Assert.Equal(0, Equipment.HowMany(session, Cards));
            Assert.Equal(score, Equipment.HowMany(session, 12471));
            now = now.AddSeconds(1);
            Assert.False(Enabled());
            Assert.Equal(8998, NpcHandler.OpeningFor(tree)!.Message);
            Assert.False(VulkaniaShells.Collecting(log.Run(tier)));

            if (score > 0)
            {
                // Real 10/5/1 trade choices, including an invalid batch after the last item.
                foreach (var (size, reply) in new[] { (10, 9123), (5, 9122), (1, 9121) })
                    for (int n = Equipment.HowMany(session, 12471) / size; n > 0; --n)
                        await Reply(9003, reply);
                await Reply(9003, 9121);
            }
            Assert.Equal(0, Equipment.HowMany(session, 12471));
            Assert.Equal(score, Equipment.HowMany(session, Cards));
            int claim = score < 40 ? 12683 : score < 80 ? 12684 : 9129;
            long xp = session.State.Experience;
            await Reply(9004, claim == 9129 ? 12684 : 9129);
            Assert.True(log.Active(tier));
            Assert.Equal(xp, session.State.Experience);
            await Reply(score == 0 ? 8998 : 9004, claim);
            Assert.False(log.Active(tier));
            Assert.Equal(score >= 40, log.Finished(tier));
            Assert.Equal(score >= 80, log.Finished(Stamp));
            Assert.Equal(score < 80, log.Active(Stamp));
            Assert.Equal(score >= 40, session.State.Experience > xp);
            Assert.Equal(0, Equipment.HowMany(session, Cards));
            Assert.Equal(0, Equipment.HowMany(session, 12470));
            Assert.Equal(lots, Enumerable.Range(12428, 20).Sum(i => Equipment.HowMany(session, i)));
            Assert.Equal(lots, Enumerable.Range(0, 5).Sum(i => Equipment.HowMany(session, 12428 + 4*i + tier - 727)));
            long paid = session.State.Experience;
            await Reply(9004, claim);
            Assert.Equal(paid, session.State.Experience);

            session.State.CharacterLevel = level <= 150 ? 185 : 50;
            int next = level <= 150 ? 730 : 727;
            now = DateTimeOffset.FromUnixTimeSeconds(start + 71990).LocalDateTime;
            Assert.False(QuestEngine.MayTake(next));
            now = DateTimeOffset.FromUnixTimeSeconds(start + 72000).LocalDateTime;
            Assert.True(QuestEngine.MayTake(next));
        }
        finally
        {
            QuestLog.Clock = clock;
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
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", character);
        command.ExecuteNonQuery();
    }
}
