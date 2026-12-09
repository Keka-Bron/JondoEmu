using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    public class CrocuzkoRepellentTests
    {
        [Fact]
        public void Skeleton_inspection_consumes_the_quest_click_without_taking_a_passage()
        {
            var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
            var skeleton = Assert.IsType<QuestBinding>(book.Of(15095));
            Assert.Equal(QuestBindingKind.Click, skeleton.Kind);
            Assert.True(skeleton.StayOnMap);
            Assert.Contains((197918724L, 517388), skeleton.Elements);
            Assert.False(Assert.IsType<QuestBinding>(book.Of(15143)).StayOnMap);
        }

        [Fact]
        public void Ingredients_are_used_in_the_native_order_with_exact_amounts_and_persistent_marks()
        {
            var inventory = new Dictionary<int, int>
            {
                [21306] = 1, [2318] = 5, [15076] = 4, [17992] = 20, [17995] = 15, [13942] = 2,
            };
            var marks = new HashSet<int>();
            int Held(int id) => inventory.GetValueOrDefault(id);
            Assert.Equal(new[] { 69, 68, 63, 61, 66 }, CrocuzkoRepellent.Recipe.Select(i => i.Name));
            Assert.Equal(new[] { 5, 4, 20, 15, 2 }, CrocuzkoRepellent.Recipe.Select(i => i.Count));
            Assert.False(CrocuzkoRepellent.CanCollect(0, Held));
            for (int i = 0; i < CrocuzkoRepellent.Recipe.Count; i++)
            {
                var ingredient = CrocuzkoRepellent.Recipe[i];
                Assert.Equal(i, CrocuzkoRepellent.Stage(marks.Contains));
                Assert.False(CrocuzkoRepellent.CanMix(i, ingredient.Name % 2 == 0 ? ingredient.Name - 1 : ingredient.Name + 1, Held));
                Assert.False(CrocuzkoRepellent.CanMix(i, ingredient.Name, item => item == ingredient.Item ? ingredient.Count - 1 : Held(item)));
                Assert.True(CrocuzkoRepellent.CanMix(i, ingredient.Name, Held));
                inventory[ingredient.Item] -= ingredient.Count;
                marks.Add(CrocuzkoRepellent.Mark(i));
                Assert.False(CrocuzkoRepellent.CanMix(i + 1, ingredient.Name, Held));
            }
            Assert.Equal(5, CrocuzkoRepellent.Stage(marks.Contains));
            Assert.True(CrocuzkoRepellent.CanCollect(5, Held));
            inventory[21306] = 0;
            inventory[21307] = 1;
            Assert.False(CrocuzkoRepellent.CanCollect(5, Held));
            Assert.All(CrocuzkoRepellent.Recipe, i => Assert.Equal(0, Held(i.Item)));
            Assert.All(marks, mark => Assert.InRange(mark, -2090999, -2090000));
        }

        [Fact]
        public void Every_clutch_has_its_own_named_action_and_objective_and_the_report_requires_all_five()
        {
            var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
            var preparation = Assert.IsType<QuestBinding>(book.Of(15142));
            Assert.Equal(QuestBindingKind.Reply, preparation.Kind);
            Assert.Contains(47425, preparation.Replies);
            Assert.Contains((21307, 1), preparation.Requires);
            Assert.Contains((198447106L, 517391), preparation.Props);
            Assert.Equal(5, CrocuzkoRepellent.Eggs.Select(e => e.Element).Distinct().Count());
            foreach (var egg in CrocuzkoRepellent.Eggs)
            {
                var binding = Assert.IsType<QuestBinding>(book.Of(egg.Objective));
                Assert.Equal(2090, binding.QuestId);
                Assert.Equal(QuestBindingKind.Click, binding.Kind);
                Assert.True(binding.AnyOrder);
                Assert.Equal(72, binding.SkillName);
                Assert.Contains((egg.Map, egg.Element), binding.Elements);
                Assert.Contains((21307, 1), binding.Requires);
                Assert.Contains(15142, binding.AfterObjectives);
            }
            var report = Assert.IsType<QuestBinding>(book.Of(15148));
            Assert.Equal(QuestBindingKind.Order, report.Kind);
            Assert.Equal(CrocuzkoRepellent.Eggs.Select(e => e.Objective), report.AfterObjectives);
            Assert.Contains((21307, 1), report.Requires);
            var declarations = CrocuzkoRepellent.Declarations().ToArray();
            Assert.Equal(6, declarations.Length);
            Assert.Equal(Enumerable.Range(61, 11), declarations[0].Names);
            Assert.All(declarations.Skip(1), d => Assert.Equal(new[] { 72 }, d.Names));
        }

        [Fact]
        public void Native_giver_starts_the_quest_and_only_hands_over_prepared_items_at_the_right_replies()
        {
            var tree = NpcDialogueContent.For(NpcDialogueContent.Load(Path.Combine(Paths.ContentDir, "npcs", "dialogues.json")), 5030, 198447106)!;
            Assert.NotNull(tree);
            Assert.Equal(2090, tree.Line(35859)!.Choice(47414)!.StartsQuest);
            Assert.True(tree.HasReplyFor(15142));
            Assert.True(tree.HasReplyFor(15148));
            Assert.Equal(new[] { 15143, 15144, 15145, 15146, 15147 }, tree.Line(35853)!.Choice(47427)!.AfterObjectives);
        }
        [Fact]
        public void Goblin_hunt_only_finishes_after_all_four_counts_and_the_correct_map_is_empty()
        {
            var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
            foreach (int objective in Enumerable.Range(15129, 4))
            {
                var hunt = Assert.IsType<QuestBinding>(book.Of(objective));
                Assert.Equal(2088, hunt.QuestId);
                Assert.True(hunt.AnyOrder);
                Assert.Equal(QuestBindingKind.Order, hunt.Kind);
            }
            var report = Assert.IsType<QuestBinding>(book.Of(15133));
            Assert.Equal(197919748L, report.MapId);
            Assert.True(report.MapCleared);
            Assert.Contains(report, book.OnMap(197919748));
            Assert.Equal(Enumerable.Range(15129, 4), report.AfterObjectives);
            Assert.False(Jondo.Unity.Server.Managers.Quests.MapClearForReply(report, 197919748, _ => true));
            Assert.False(Jondo.Unity.Server.Managers.Quests.MapClearForReply(report, 198447106, _ => false));
            Assert.True(Jondo.Unity.Server.Managers.Quests.MapClearForReply(report, 197919748, _ => false));
            Assert.True(Jondo.Unity.Server.Managers.Quests.MapClearForReply(null, 197919748, _ => true));
            var tree = NpcDialogueContent.For(NpcDialogueContent.Load(Path.Combine(Paths.ContentDir, "npcs", "dialogues.json")), 5011, 197919748)!;
            Assert.Equal(2088, tree.Line(35867)!.Choice(47428)!.StartsQuest);
            Assert.True(tree.HasReplyFor(15133));
        }
    }
}
