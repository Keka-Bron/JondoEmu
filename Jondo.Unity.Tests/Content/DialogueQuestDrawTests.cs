using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// A reply that hands over one of several quests, drawn at random among those whose start condition
    /// holds («startsQuestOneOf»): Darwin Chester's «Me presento voluntario» gives one of his five hunts
    /// 1294-1298 (Dofus pour les noobs, «Pousse mousse»: «il vous confiera au hasard l'une des cinq quêtes
    /// de chasse qu'il propose»). Each hunt asks that none of the others is under way, and «Siniestrado»
    /// (1298) also wants 1309 finished.
    /// </summary>
    public class DialogueQuestDrawTests
    {
        private static readonly int[] Hunts = { 1294, 1295, 1296, 1297, 1298 };

        private const string Tree = @"{ ""dialogues"": [ {
            ""npc"": 2000, ""map"": 108791296, ""opening"": 59687,
            ""lines"": [ { ""message"": 59687, ""choices"": [
                { ""reply"": 81653, ""next"": 59690, ""startsQuestOneOf"": [1294, 1295, 1296, 1297, 1298] },
                { ""reply"": 7, ""startsQuest"": 55 }
            ] } ] } ] }";

        private static NpcDialogue Read(string json)
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, json);
                return NpcDialogueContent.Load(path).Rows.Single().Value.Value;
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static DialogueChoice Volunteer => Read(Tree).Lines.Single().Choices[0];

        /// <summary>Every quest a reply drew over many draws.</summary>
        private static HashSet<int> Drawn(DialogueChoice choice, Func<int, bool> mayTake)
        {
            var random = new Random(1294);
            var drawn = new HashSet<int>();
            for (int i = 0; i < 400; i++) drawn.Add(choice.DrawQuest(mayTake, random));
            return drawn;
        }

        [Fact]
        public void The_list_is_read_and_written_back()
        {
            var volunteer = Volunteer;
            Assert.Equal(Hunts, volunteer.StartsQuestOneOf);
            Assert.Equal(0, volunteer.StartsQuest);
            Assert.True(volunteer.Gated);
            Assert.Equal(Hunts, volunteer.QuestsItStarts());

            string path = Path.GetTempFileName();
            try
            {
                NpcDialogueContent.Save(path, new[] { Read(Tree) });
                Assert.Contains("\"startsQuestOneOf\"", File.ReadAllText(path));
                var again = NpcDialogueContent.Load(path).Rows.Single().Value.Value.Lines.Single().Choices;
                Assert.Equal(Hunts, again[0].StartsQuestOneOf);
                Assert.Equal(59690, again[0].Next);
                Assert.Empty(again[1].StartsQuestOneOf);
                Assert.Equal(55, again[1].StartsQuest);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void The_draw_is_only_among_the_quests_that_may_be_taken()
        {
            var open = new HashSet<int> { 1295, 1297 };
            Assert.Equal(open, Drawn(Volunteer, open.Contains));
        }

        [Fact]
        public void With_one_quest_open_it_is_always_that_one()
        {
            Assert.Equal(new HashSet<int> { 1296 }, Drawn(Volunteer, q => q == 1296));
        }

        [Fact]
        public void With_none_open_nothing_is_started()
        {
            Assert.Equal(new HashSet<int> { 0 }, Drawn(Volunteer, _ => false));
        }

        [Fact]
        public void A_plain_startsQuest_reply_is_not_drawn()
        {
            var plain = Read(Tree).Lines.Single().Choices[1];
            Assert.Equal(55, plain.DrawQuest(_ => false));
            Assert.Equal(new[] { 55 }, plain.QuestsItStarts());
        }

        [Fact]
        public void The_drawn_reply_names_that_quest_alone_and_keeps_the_rest()
        {
            var drawn = Volunteer.Drawn(1297);
            Assert.Equal(1297, drawn.StartsQuest);
            Assert.Empty(drawn.StartsQuestOneOf);
            Assert.Equal(81653, drawn.Reply);
            Assert.Equal(59690, drawn.Next);
        }

        /// <summary>The hunts' own criteria, through the quest log: the condition decides who is in the draw.</summary>
        [Fact]
        public void The_hunts_criteria_decide_the_draw()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            var book = new QuestCatalogue();
            if (Hunts.Any(q => book.Of(q) == null) || book.Of(626) == null) return;

            int level = 200;
            var log = new QuestLog(book, () => level, () => 108791296);
            bool MayTake(int q) => log.CanStart(q, out _);

            // 626 not done: no hunt at all.
            Assert.Equal(new HashSet<int> { 0 }, Drawn(Volunteer, MayTake));

            // 626 done, 1309 not: four hunts, «Siniestrado» left out.
            log.Restore(626, book.Of(626)!.Steps.Last().Id, null, finished: true, DateTime.UtcNow);
            Assert.Equal(new HashSet<int> { 1294, 1295, 1296, 1297 }, Drawn(Volunteer, MayTake));

            // 1309 done too: all five.
            if (book.Of(1309) is { } final)
            {
                log.Restore(1309, final.Steps.Last().Id, null, finished: true, DateTime.UtcNow);
                Assert.Equal(Hunts.ToHashSet(), Drawn(Volunteer, MayTake));
            }

            // A hunt under way: none of the others, and not that one again.
            log.Restore(1295, book.Of(1295)!.Steps[0].Id, null, finished: false);
            Assert.Equal(new HashSet<int> { 0 }, Drawn(Volunteer, MayTake));

            // Too low a level: nothing either.
            log.Forget(1295);
            level = 150;
            Assert.Equal(new HashSet<int> { 0 }, Drawn(Volunteer, MayTake));
        }

        /// <summary>
        /// Darwin Chester's tree in the content: the volunteer reply draws the five hunts, and each hunt has
        /// its own hand-over of 50 items that the objective takes (no «takes» on the reply).
        /// </summary>
        [Fact]
        public void Darwin_Chester_draws_his_hunts_and_takes_each_one_s_materials()
        {
            string file = Paths.ContentFile(NpcDialogueContent.AuthoredFile);
            if (!File.Exists(file)) return;
            var darwin = NpcDialogueContent.Load(file).Rows.Select(r => r.Value.Value)
                .Single(t => t.NpcId == 2000 && t.MapId == 108791296);

            var volunteer = darwin.Lines.SelectMany(l => l.Choices).Single(c => c.Reply == 81653);
            Assert.Equal(Hunts, volunteer.StartsQuestOneOf.OrderBy(q => q));
            Assert.Equal(0, volunteer.StartsQuest);

            var objectives = new[] { 7154, 7155, 7156, 7157, 7158 };
            var items = new[] { 14136, 14137, 14138, 14139, 14140 };
            var handOvers = darwin.Lines.SelectMany(l => l.Choices).Where(c => c.Reply == 16808).ToList();
            for (int i = 0; i < Hunts.Length; i++)
            {
                var handOver = Assert.Single(handOvers, c => c.Quest == Hunts[i]);
                Assert.Equal(objectives[i], handOver.Completes);
                Assert.Equal(0, handOver.Takes);
                Assert.Empty(handOver.TakesAll);
                Assert.Contains($"PO>{items[i]},49", handOver.Criterion);
            }
        }
    }
}
