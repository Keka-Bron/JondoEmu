using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The alignment level counts the quests whose start condition content/quests/criteria.json
    /// rewrote: the authored one drops the catalogue's «Pa» so the quest can still be offered once
    /// the level has moved on, but the level the quest leaves is still the catalogue's.
    /// </summary>
    /// <remarks>
    /// Brâkmar's 377 «Lash» and 378 «The Demented Dentist» (catalogue Pa=2 and Pa=3) and 311, 312,
    /// 313 (Pa=65, 65, 66) are written there without it. Read off the authored condition, finishing
    /// 377 and 378 raised nothing, the level stayed at 2 and 379 (Pa=4) never opened. Bonta has no
    /// such quest in that file.
    /// </remarks>
    public sealed class AlignmentAuthoredCriteriaTests
    {
        private static bool Available => File.Exists(Paths.QuestsJson);

        private static Alignments.Progression Index()
        {
            QuestEngine.Load();
            return Alignments.Index();
        }

        [Theory]
        [InlineData(377, 2)]
        [InlineData(378, 3)]
        [InlineData(311, 65)]
        [InlineData(312, 65)]
        [InlineData(313, 66)]
        public void An_authored_criterion_keeps_its_start_and_the_catalogue_s_level(int quest, int asks)
        {
            if (!Available) return;
            var index = Index();
            var book = QuestEngine.Book!.Of(quest)!;

            // What starts it is still the authored condition, with no Pa in it...
            Assert.DoesNotContain("Pa=", book.Criterion);
            Assert.Contains($"Pa={asks}", book.CatalogueCriterion);

            // ...and finishing it leaves Brâkmar's level where the catalogue says.
            Assert.Equal((2, asks + 1), index.Levels[quest]);
            Assert.Equal((true, false), Alignments.Moves(quest));
            Assert.Equal(2, index.SideOf(quest));
        }

#if !JONDO_MODERN_PROTOCOL
        [Fact]
        public void Offline_card_counts_finished_steps_for_the_current_side_only()
        {
            if (!Available) return;
            Index();
            DatabaseManager.QuestRow[] rows =
            [
                new(375, 0, "", true), new(376, 0, "", true),
                new(377, 0, "", true), new(378, 0, "", false)
            ];
            Assert.Equal(3, PlayerCardMessages.SavedAlignmentLevel(Alignments.Brakmar, rows));
            Assert.Equal(0, PlayerCardMessages.SavedAlignmentLevel(Alignments.Bonta, rows));
        }

#endif
        [Fact]
        public void Brakmar_s_level_goes_past_the_authored_quests()
        {
            if (!Available) return;
            var index = Index();
            Assert.Equal(4, index.Level(2, new[] { 375, 376, 377, 378 }));
            Assert.Equal(67, index.Level(2, new[] { 309, 310, 311, 313 }));

            // No Bontarian is raised by them.
            Assert.Equal(0, index.Level(1, new[] { 375, 376, 377, 378 }));
        }

        [Fact]
        public async Task Finishing_the_dentist_opens_the_next_Brakmarian_quest()
        {
            if (!Available) return;
            Index();
            const long me = 9_400_300_013;
            Alignments.Set(me, Alignments.Brakmar, 0);
            await using var pipe = await ClientPipe.OpenAsync(me, me, 990_100_122, "Milicien");
            using (SessionContext.Push(pipe.Session))
            {
                pipe.Session.State.CharacterLevel = 50;
                var log = Log(pipe, 375, 376, 377);
                Assert.Equal(3, Alignments.Level());
                Assert.True(log.CanStart(378, out _));      // Ps=2&PL>29&Qf=377, as authored
                Assert.False(log.CanStart(379, out _));     // Pa=4&Qf=378

                log.Restore(378, QuestEngine.Book!.Of(378)!.Steps[0].Id, null, finished: true);
                Assert.Equal(4, Alignments.Level());
                Assert.True(log.CanStart(379, out _));      // Ps=2&Pa=4&PL>29&Qf=378
            }
        }

        [Fact]
        public async Task The_authored_start_still_holds_once_the_level_has_moved_on()
        {
            if (!Available) return;
            Index();
            const long me = 9_400_300_014;
            Alignments.Set(me, Alignments.Brakmar, 0);
            await using var pipe = await ClientPipe.OpenAsync(me, me, 990_100_123, "Espia");
            using (SessionContext.Push(pipe.Session))
            {
                pipe.Session.State.CharacterLevel = 160;
                // 310 (Pa=65) leaves 66, where the catalogue's Pa=65 for 311 and 312 would fail.
                var log = Log(pipe, 309, 310);
                Assert.Equal(66, Alignments.Level());
                Assert.True(log.CanStart(311, out _));
                Assert.True(log.CanStart(312, out _));

                log.Restore(311, QuestEngine.Book!.Of(311)!.Steps[0].Id, null, finished: true);
                Assert.True(log.CanStart(313, out _));      // Qf=310&(Qf=311|Qf=312)
                log.Restore(313, QuestEngine.Book!.Of(313)!.Steps[0].Id, null, finished: true);
                Assert.Equal(67, Alignments.Level());
                Assert.True(log.CanStart(314, out _));      // Ps=2&Pa=67&PL>149&Qf=313
            }
        }

        /// <summary>A log of these quests finished, as the session's.</summary>
        private static QuestLog Log(ClientPipe pipe, params int[] finished)
        {
            var facts = new Achievements.CharacterFacts();
            var log = new QuestLog(QuestEngine.Book!, () => pipe.Session.State.CharacterLevel,
                                   () => pipe.Session.State.MapId, facts.Scalar);
            foreach (int quest in finished)
                log.Restore(quest, QuestEngine.Book!.Of(quest)?.Steps.FirstOrDefault()?.Id ?? 0, null, finished: true);
            pipe.Session.State.Quests = log;
            return log;
        }
    }
}
