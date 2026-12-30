using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// What the journal lists of a step: what a talk or an element closes waits its turn like the
    /// dialogue does, and fights side by side stay on screen together, since any of them can be won.
    /// </summary>
    public class JournalRevealTests
    {
        private static List<int> Shown(QuestStep step, params int[] done)
        {
            var run = new QuestRun(step.QuestId, step.Id);
            foreach (int id in done) run.Done.Add(id);
            return QuestEngine.Shown(step, run, step.Objectives.Select(o => o.Id).ToList(), _ => false);
        }

        [Fact]
        public void Talks_wait_their_turn()
        {
            QuestEngine.Load();
            var step = QuestEngine.Book!.Step(1510)!;
            Assert.Equal(new[] { 5510, 5511 }, Shown(step));
        }

        [Fact]
        public void Things_to_hand_one_person_are_listed_together()
        {
            // «Le repos est dans le champ» (2008): five lots for Nistracolamus, then the first spirit.
            QuestEngine.Load();
            var step = QuestEngine.Book!.Step(2651)!;
            var shown = Shown(step);
            Assert.Equal(new[] { 14177, 14176, 14146, 14147, 14148 }, shown.Take(5));
            Assert.DoesNotContain(14178, shown);
        }

        /// <summary>
        /// A fight waits for the talk before it, on the journal as when it is won: Nowa's (1959). But
        /// not for what is itself waiting for the fight: Mirleen's twig (2035) is handed over after the
        /// three crystal cracklers listed behind it.
        /// </summary>
        [Fact]
        public void A_fight_waits_for_the_talk_before_it()
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            var nowa = QuestEngine.Book!.Step(2629)!;
            Assert.DoesNotContain(13854, Shown(nowa, 13851, 13852));
            Assert.Contains(13854, Shown(nowa, 13851, 13852, 13853));

            // «Bajo la mirada de los dioses» (1630): both fights once Ganymed has been seen.
            Assert.Equal(new[] { 9680, 9685, 9720, 10121 }, Shown(QuestEngine.Book!.Step(2250)!, 9680, 9685));

            var sword = QuestEngine.Book!.Step(QuestEngine.Book.Objective(14586)!.StepId)!;
            var before = sword.Objectives.Select(o => o.Id).TakeWhile(id => id != 14586).ToArray();
            var shown = Shown(sword, before);
            Assert.DoesNotContain(14586, shown);
            Assert.Contains(14587, shown);
            Assert.Contains(14589, shown);
        }

        [Fact]
        public void Fights_side_by_side_are_all_listed()
        {
            QuestEngine.Load();
            var steps = QuestEngine.Book!.All().SelectMany(q => q.Steps)
                .Where(s => s.Objectives.Count >= 2
                            && s.Objectives.Take(2).All(o => o.MonsterId != 0 && QuestEngine.Bindings.Of(o.Id) == null))
                .ToList();
            Assert.NotEmpty(steps);
            foreach (var step in steps)
            {
                var shown = Shown(step);
                Assert.Contains(step.Objectives[0].Id, shown);
                Assert.Contains(step.Objectives[1].Id, shown);
            }
        }
    }
}
