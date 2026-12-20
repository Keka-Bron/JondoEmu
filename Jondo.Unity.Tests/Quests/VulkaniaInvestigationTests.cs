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
public sealed class VulkaniaInvestigationTests
{
    private const long Village = 76288010;

    [Fact]
    public async Task Five_distinct_samples_unlock_the_investigation_in_any_order()
    {
        const long character = 8_900_747_001L;
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Interactives.Initialize();
        Npcs.Initialize();
        Clean(character);
        bool forced = SeasonalEvents.ForcedOn.TryGetValue(SeasonalEvents.Vulkania, out bool original);
        try
        {
            SeasonalEvents.ForcedOn[SeasonalEvents.Vulkania] = true;
            await using var pipe = await ClientPipe.OpenAsync(character, character, Village);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = 175;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;

            async Task Reply(long map, int npc, int line, int reply)
            {
                session.State.MapId = session.State.OpenDialogueMapId = map;
                session.State.OpenDialogueNpcId = npc;
                session.State.OpenDialogueMessage = session.State.LastNpcQuestion = line;
                session.State.LastNpcReplies = new long[] { reply };
                await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(reply));
            }

            async Task Click(long map, int element)
            {
                session.State.MapId = map;
                await QuestEngine.OnInteractiveUsedAsync(session, map, element);
            }

            Task Stak(int line, int reply) => Reply(76283913, 1449, line, reply);
            Task Stok(int line, int reply) => Reply(76286475, 1448, line, reply);
            Task Otto(int line, int reply) => Reply(76808704, 1447, line, reply);
            Task Seb(int line, int reply) => Reply(76284934, 1450, line, reply);
            Task Liselle(int line, int reply) => Reply(76289036, 1446, line, reply);

            foreach (int previous in new[] { 723, 724, 725, 741, 742 })
                log.Restore(previous, 0, "", true);
            await Reply(Village, 1451, 9057, 9184);
            Assert.False(log.Active(747));
            log.Restore(726, 0, "", true);
            await Reply(Village, 1451, 9057, 9184);
            Assert.True(log.Active(747));

            await Otto(9099, 9247);
            Assert.True(log.Active(755));
            await Reply(76287498, 1452, 9122, 9288);
            await Click(76285958, 461883);
            await Reply(76288522, 1454, 9120, 9286);
            await Otto(9105, 9278);
            Assert.False(log.ObjectiveDone(4747));
            await Reply(76286474, 1453, 9117, 9283);
            await Otto(9105, 9278);
            await Otto(9112, 9276);
            Assert.True(log.Finished(755));
            Assert.True(log.ObjectiveDone(4719));
            Assert.False(log.ObjectiveDone(4718));
            await Otto(9112, 9276);
            Assert.Equal(1, Equipment.HowMany(session, 12516));

            await Stak(9244, 9477);
            Assert.True(log.Active(753));
            await Click(76286470, 461894);
            Assert.Equal(1, Equipment.HowMany(session, 12513));
            await Click(76283912, 461956);
            Assert.Equal(0, Equipment.HowMany(session, 12514));
            Assert.Single(Equipment.All(session), i => i.Template == 12512).Position = 1;
            await Click(76285444, 508021);
            await Click(76285444, 508021);
            await Click(76283912, 461956);
            Assert.Equal(2, Equipment.HowMany(session, 12514));
            Assert.True(log.ObjectiveDone(4762)); // Espartiate
            Assert.False(log.ObjectiveDone(4761)); // Etraktopel
            await Stak(9235, 9476);
            Assert.Equal(2, Equipment.HowMany(session, 12514));
            await Click(76285960, 461963);
            Assert.Equal(3, Equipment.HowMany(session, 12514));
            await Stak(9235, 9476);
            Assert.Equal(0, Equipment.HowMany(session, 12514));
            Assert.Equal(0, Equipment.HowMany(session, 12513));
            await Stak(9238, 9474);
            Assert.True(log.Finished(753));
            Assert.True(log.ObjectiveDone(4721));

            await Stok(9257, 9493);
            Assert.True(log.Active(754));
            await Click(76289281, 461884);
            await Click(76288257, 461892);
            await Click(76289546, 462090);
            Assert.False(log.ObjectiveDone(4775));
            await Click(76288257, 461891);
            await Click(76289546, 462090);
            Assert.True(log.ObjectiveDone(4775));
            await Stok(9248, 9497);
            await Stak(9234, 9499);
            await Reply(76808706, 1456, 9264, 9506);
            Assert.Equal(1, Equipment.HowMany(session, 12559));
            await Click(76289546, 462090);
            Assert.Equal(0, Equipment.HowMany(session, 12559));
            Assert.Equal(0, Equipment.HowMany(session, 12523));
            await Click(76289546, 462090);
            Assert.Equal(1, Equipment.HowMany(session, 12523));
            Assert.Equal(0, Enumerable.Range(12520, 3).Sum(i => Equipment.HowMany(session, i)));
            await Stok(9248, 9489);
            await Stok(9250, 9487);
            Assert.True(log.Finished(754));
            Assert.True(log.ObjectiveDone(4720));

            await Seb(9132, 9294);
            Assert.True(log.Active(752));
            await Click(76283911, 461990);
            await Click(76283911, 461991);
            await Click(76415495, 461988);
            await Click(76415495, 461989);
            await Click(76415494, 508032);
            await Seb(9127, 9293);
            Assert.False(log.ObjectiveDone(4755));
            await Click(76283910, 461992);
            await Seb(9127, 9293);
            Assert.True(log.ObjectiveDone(4755));
            await Seb(9135, 9305);
            Assert.Equal(9148, session.State.OpenDialogueMessage);
            await Seb(9148, 9327);
            await Seb(9133, 9299);
            foreach (var (line, reply) in new[] { (9135,9309), (9142,9305), (9143,9307), (9144,9306), (9145,9310), (9146,9308) })
            {
                await Seb(line, reply);
                Assert.NotEqual(9148, session.State.OpenDialogueMessage);
            }
            await Seb(9147, 9323);
            await Seb(9151, 9330);
            await Seb(9152, 9329);
            Assert.True(log.Finished(752));
            Assert.True(log.ObjectiveDone(4722));
            await Reply(Village, 1451, 9058, 9196);
            Assert.True(log.Active(747));

            await Liselle(9089, 9226);
            Assert.True(log.Active(751));
            await Reply(76288008, 1458, 9036, 9236);
            await Otto(9090, 9233);
            await Click(76283914, 461877);
            Assert.False(log.ObjectiveDone(4733));
            await Click(76416012, 461878);
            Assert.True(log.ObjectiveDone(4733));
            await Liselle(9070, 9216);
            Assert.True(log.ObjectiveDone(4734));
            // Simulate the fight result independently of the loot roll.
            Assert.True(await QuestEngine.CompleteByReplyAsync(session, 751, 4735));
            await Click(76416012, 461878);
            Assert.Equal(0, Equipment.HowMany(session, 12511));
            Assert.True(await Equipment.GiveAsync(session, 12510, 1));
            await Click(76416012, 461878);
            Assert.Equal(0, Equipment.HowMany(session, 12510));
            Assert.Equal(1, Equipment.HowMany(session, 12511));
            await Liselle(9073, 9221);
            Assert.Equal(0, Equipment.HowMany(session, 12511));
            await Liselle(9077, 9217);
            Assert.True(log.Finished(751));
            Assert.True(log.ObjectiveDone(4718));
            await Reply(Village, 1451, 9058, 9196);
            Assert.True(log.Finished(747));
            foreach (int sample in Enumerable.Range(12515, 5))
                Assert.Equal(1, Equipment.HowMany(session, sample));
        }
        finally
        {
            if (forced) SeasonalEvents.ForcedOn[SeasonalEvents.Vulkania] = original;
            else SeasonalEvents.ForcedOn.TryRemove(SeasonalEvents.Vulkania, out _);
            Clean(character);
        }
    }

    [Theory]
    [InlineData(0, 12534, 4, 9325, 9573, 9374, 9630)]
    [InlineData(1, 12535, 0, 9305, 9550, 9353, 9605)]
    [InlineData(2, 12536, 3, 9310, 9555, 9368, 9623)]
    [InlineData(3, 12537, 2, 9314, 9561, 9364, 9618)]
    [InlineData(4, 12539, 1, 9320, 9566, 9358, 9611)]
    public async Task The_analyser_chooses_one_alibi_and_only_its_interview_unlocks_the_medal(
        int first, int item, int culprit, int alibiLine, int alibi, int confessionLine, int confession)
    {
        long character = 8_900_748_001L + first;
        const long hut = 76811776;
        long[] maps = [76289036, 76808704, 76286475, 76283913, 76284934];
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Interactives.Initialize();
        Npcs.Initialize();
        Clean(character);
        bool forced = SeasonalEvents.ForcedOn.TryGetValue(SeasonalEvents.Vulkania, out bool original);
        try
        {
            SeasonalEvents.ForcedOn[SeasonalEvents.Vulkania] = true;
            await using var pipe = await ClientPipe.OpenAsync(character, character, Village);
            var session = pipe.Session;
            using var scope = SessionContext.Push(session);
            session.State.CharacterLevel = 175;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;

            async Task Reply(long map, int npc, int line, int reply)
            {
                session.State.MapId = session.State.OpenDialogueMapId = map;
                session.State.OpenDialogueNpcId = npc;
                session.State.OpenDialogueMessage = session.State.LastNpcQuestion = line;
                session.State.LastNpcReplies = new long[] { reply };
                await NpcHandler.ReplyAsync(session, new Game.NpcDialogReplyRequest(reply));
            }

            async Task Click(long map, int element)
            {
                session.State.MapId = map;
                await QuestEngine.OnInteractiveUsedAsync(session, map, element);
            }

            log.Restore(747, 0, "", true);
            foreach (int sample in Enumerable.Range(12515, 5))
                Assert.True(await Equipment.GiveAsync(session, sample, 1));
            await Reply(Village, 1451, 9059, 9195);
            Assert.True(log.Active(748));
            log.Run(748)!.Seed = first + 5;
            session.State.MapId = hut;
            await QuestEngine.OnMapEnteredAsync(session, hut, 762);
            Assert.True(log.ObjectiveDone(4729));
            await Reply(hut, 1451, 9061, 9198);
            Assert.True(log.ObjectiveDone(4730));
            await Click(hut, 461824);
            Assert.Equal(0, Enumerable.Range(12515, 5).Sum(i => Equipment.HowMany(session, i)));
            Assert.Equal(1, Equipment.HowMany(session, item));
            Assert.Equal(culprit + 4811, VulkaniaInvestigation.Interview(i => Equipment.HowMany(session, i)));
            await Click(hut, 461824);
            Assert.Equal(1, Equipment.HowMany(session, item));
            await Reply(hut, 1451, 9062, 9199 + ((first + 1) % 5));
            Assert.True(log.Active(748));
            await Reply(hut, 1451, 9062, 9199 + first);
            Assert.True(log.Finished(748));
            await Reply(hut, 1451, 9063 + first, 9204 + first);
            Assert.True(log.Active(749));
            await Reply(maps[first], 1446 + first, alibiLine, alibi);
            Assert.True(log.ObjectiveDone(4803));
            await Reply(Village, 1451, 9326, 9581);
            Assert.True(log.Finished(749));
            await Reply(Village, 1451, 9328, 9580);
            Assert.True(log.Active(750));
            var run = log.Run(750)!;
            Assert.Equal(4811 + culprit, run.Seed);
            await Reply(Village, 1451, 9332, 9591 + culprit);
            Assert.True(log.ObjectiveDone(4810));
            int[] interviews = [4811, 4812, 4813, 4814, 4815];
            Assert.Equal(4811 + culprit, Assert.Single(interviews.Where(run.IncludesObjective)));
            await Reply(Village, 1451, 9377, 9639);
            Assert.True(log.Active(750));
            await Reply(maps[culprit], 1446 + culprit, confessionLine, confession);
            Assert.True(log.ObjectiveDone(4811 + culprit));
            await Reply(Village, 1451, 9377, first % 2 == 0 ? 9634 + culprit : 9639);
            Assert.True(log.Finished(750));
            Assert.Equal(0, Equipment.HowMany(session, item));
            await Reply(Village, 1451, 9048, 9646);
            await Reply(Village, 1451, 9388, 9657);
            Assert.True(log.Finished(756));
            await Reply(Village, 1451, 9388, 9657);
            Assert.Equal(1, Equipment.HowMany(session, 12490));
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
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", character);
        command.ExecuteNonQuery();
    }
}
