using System.Collections.Generic;
using System.IO;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Achievements;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    public class AchievementObjectiveCriterionTests
    {
        private sealed class PlayerFacts : IQuestFacts
        {
            public HashSet<int> Items { get; } = new();
            public bool AssumeEverythingElse { get; set; }

            public int Level => 200;
            public long MapId => 0;
            public bool Finished(int questId) => AssumeEverythingElse;
            public bool Active(int questId) => AssumeEverythingElse;
            public bool ObjectiveDone(int objectiveId) => AssumeEverythingElse;

            public long? Count(string op, long key, string flag)
                => AssumeEverythingElse ? long.MaxValue
                    : op == "PO" ? (Items.Contains((int)key) ? 1 : 0) : null;
        }

        private static bool Met(string criterion, PlayerCriteria.Facts facts)
            => Criterion.Met(criterion, condition => PlayerCriteria.Resolve(condition, facts));

        private sealed class RathroskFacts : IQuestFacts
        {
            public bool SpokeWithRathrosk { get; set; }
            public int Level => 200;
            public long MapId => 192414726;
            public bool Finished(int questId) => false;
            public bool Active(int questId) => false;
            public bool ObjectiveDone(int objectiveId) => false;
            public long? Count(string op, long key, string flag)
                => op == "Ue" && key == 99001679
                    ? SpokeWithRathrosk ? 1 : 0 : null;
        }

        [Fact]
        public void Silver_Dofus_requires_Rathrosk_after_the_four_Astrub_achievements_and_is_paid_once()
        {
            if (!File.Exists(Paths.AchievementsJson) || !File.Exists(Paths.AchievementLinksJson))
                return;
            var book = new AchievementCatalogue();
            var silver = Assert.IsType<Achievement>(book.Of(1679));
            Assert.Contains(silver.Objectives, o => o.Id == 5379 && o.Criterion == "Ue=99001679");
            Assert.Contains(silver.Rewards, r => r.Items.Any(i => i.Item == 19629 && i.Count == 1));

            var facts = new RathroskFacts();
            var log = new AchievementLog(book, facts);
            foreach (int prerequisite in new[] { 1378, 644, 1678, 1677 })
                log.Restore(prerequisite, claimed: true);

            Assert.Equal(Answer.False, log.ObjectiveState(5379));
            Assert.False(log.Holds(1679));
            Assert.False(log.Check(1679).Earned);

            facts.SpokeWithRathrosk = true;
            Assert.Equal(Answer.True, log.ObjectiveState(5379));
            Assert.True(log.Holds(1679));
            Assert.True(log.Check(1679).Earned);
            Assert.False(log.Check(1679).Earned);
            Assert.True(log.MarkClaimed(1679));
            Assert.False(log.MarkClaimed(1679)); // no second Silver Dofus
        }

        /// <summary>
        /// The mark 5379 asks for is left by the reply that takes the silver egg, at the end of
        /// Rathrosk's own talk, and by no other: not by the hello, nor by declining it.
        /// </summary>
        [Fact]
        public void The_silver_egg_is_taken_by_the_reply_that_says_so()
        {
            var tree = NpcDialogues.For(4443, 192414726);
            if (tree == null) return;

            var hello = tree.Line(31266)!.Choice(38417);
            Assert.NotNull(hello);
            Assert.Equal("OA=1378&OA=644&OA=1678&OA=1677&OA!1679", hello!.Criterion);

            long line = hello.Next;
            foreach (int reply in new[] { 38425, 38424, 38423, 38422, 38421 })
            {
                var choice = tree.Line(line)!.Choice(reply);
                Assert.NotNull(choice);
                Assert.Equal(0, choice!.Marks);
                line = choice.Next;
            }

            Assert.Equal(31775, line);
            Assert.Equal(0, tree.Line(line)!.Choice(38420)!.Marks);
            var egg = tree.Line(line)!.Choice(38419)!;
            Assert.Equal(99001679, egg.Marks);
            Assert.Equal(31776, egg.Next);
        }

        [Fact]
        public void A_BI_objective_with_an_authored_criterion_is_judged_by_it()
        {
            if (!File.Exists(Paths.AchievementsJson) || !File.Exists(Paths.QuestsJson)
                || !File.Exists(Paths.AchievementLinksJson)) return;

            var facts = new PlayerFacts { AssumeEverythingElse = true };
            var book = new AchievementCatalogue();
            var log = new AchievementLog(book, facts);
            // 17380 is «BI=1» in the client; content/achievements/objectives.json judges it by the
            // tutorial step the capture earns it after, so «Primer tiempo» (8518) can be held.
            Assert.Equal(Answer.True, log.ObjectiveState(17380));
            Assert.True(log.Holds(8518));
        }

        private sealed class Births : IQuestFacts
        {
            public long Born { get; set; }

            public int Level => 200;
            public long MapId => 0;
            public bool Finished(int questId) => false;
            public bool Active(int questId) => false;
            public bool ObjectiveDone(int objectiveId) => false;
            public long? Count(string op, long key, string flag) => op == "EB" && key == 0 ? Born : 0;
        }

        [Fact]
        public void An_objective_the_client_lists_without_a_criterion_takes_the_authored_one()
        {
            if (!File.Exists(Paths.AchievementsJson) || !File.Exists(Paths.QuestsJson)
                || !File.Exists(Paths.AchievementLinksJson)) return;

            // «Primeriza» (107): its only objective, 79, has no criterion in the client and was left
            // out, so the achievement could not be earned. Authored, it is the first mount born.
            var births = new Births();
            var book = new AchievementCatalogue();
            Assert.Contains(book.Of(107)!.Objectives, objective => objective.Id == 79);
            var log = new AchievementLog(book, births);
            Assert.False(log.Holds(107));
            births.Born = 1;
            Assert.True(log.Holds(107));
        }

        [Fact]
        public void OO_uses_the_character_s_achievement_objective_state_with_negation()
        {
            if (!File.Exists(Paths.AchievementsJson) || !File.Exists(Paths.QuestsJson)
                || !File.Exists(Paths.AchievementLinksJson)) return;

            var session = GameSession.SinSocket();
            var player = new PlayerFacts();
            var log = new AchievementLog(new AchievementCatalogue(), player);
            session.State.Achievements = log;
            using (SessionContext.Push(session))
            {
                var facts = new PlayerCriteria.Facts(session.State, null, null, 0, _ => 0);

                // Objective 11281 asks for seven specific worn-looking items in inventory. A quest
                // objective with the same integer id must have no bearing on this result.
                Assert.False(Met("OO=11281", facts));
                Assert.True(Met("OO!11281", facts));

                foreach (int item in new[] { 26776, 26778, 26780, 26782, 26784, 26786, 26789 })
                    player.Items.Add(item);
                Assert.True(Met("OO=11281", facts));
                Assert.False(Met("OO!11281", facts));

                // Missing catalog state remains unknown under either polarity.
                Assert.False(Met("OO=999999999", facts));
                Assert.False(Met("OO!999999999", facts));
            }

            var noCharacter = new PlayerCriteria.Facts(null, null, null, 0, _ => 0);
            Assert.False(Met("OO=11281", noCharacter));
            Assert.False(Met("OO!11281", noCharacter));
        }

        [Fact]
        public void Oa_compares_the_character_s_achievement_points()
        {
            if (!File.Exists(Paths.AchievementsJson) || !File.Exists(Paths.QuestsJson)
                || !File.Exists(Paths.AchievementLinksJson)) return;

            var session = GameSession.SinSocket();
            var book = new AchievementCatalogue();
            var log = new AchievementLog(book, new PlayerFacts());
            session.State.Achievements = log;
            using (SessionContext.Push(session))
            {
                var facts = new PlayerCriteria.Facts(session.State, null, null, 0, _ => 0);
                Assert.True(Met("Oa<1", facts));
                Assert.False(Met("Oa>0", facts));

                int points = book.Of(8518)!.Points;
                Assert.True(points > 0);
                log.Restore(8518, true);
                Assert.True(Met("Oa>" + (points - 1), facts));
                Assert.False(Met("Oa>" + points, facts));
                Assert.True(Met("Oa=" + points, facts));
            }

            var noCharacter = new PlayerCriteria.Facts(null, null, null, 0, _ => 0);
            Assert.False(Met("Oa<1", noCharacter));
        }
    }
}
