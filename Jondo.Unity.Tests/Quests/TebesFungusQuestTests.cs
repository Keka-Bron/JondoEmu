using System;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// Champallucination's pre-quest mushrooms: native map assets and real
    /// inventory trade, not a magic quest flag or a free finished stew.
    /// </summary>
    [Collection("MapManager")]
    public sealed class TebesFungusQuestTests
    {
        private static void Load()
        {
            MapManager.Initialize();
            InteractiveMessages.Forget();
            Interactives.Initialize();
            TeleportManager.Initialize();
            Resources.Initialize();
            InteractiveRegistry.Initialize();
        }

        [Theory]
        [InlineData(180357120L, 510426, 18840)]
        [InlineData(181145600L, 510424, 18841)]
        [InlineData(181142536L, 510425, 18842)]
        public void Every_distinct_fungus_is_harvested_on_its_native_client_map(long map, int element, int item)
        {
            Load();
            var station = InteractiveMessages.Of(map, element);
            Assert.NotNull(station);
            Assert.Equal(new[] { (item, 1) }, station!.Gives);
            Assert.Empty(station.Takes);
            Assert.Contains("Qa!1863", station.Criterion);
            Assert.Empty(InteractiveMessages.HandOut(station, i => i == item ? 1 : 0));
            var declared = MapInteractiveMessages.Snapshot(map, 0).Elements.Single(x => x.ElementId == element);
            Assert.Contains(InteractiveMessages.Skill, declared.EnabledSkills.Select(s => s.SkillId));
        }

        [Fact]
        public void Stew_requires_and_spends_all_three_mushrooms_and_cannot_be_conjured_twice()
        {
            Load();
            var stew = InteractiveMessages.Of(180356612L, 510427);
            Assert.NotNull(stew);
            Assert.Equal(new[] { (18843, 1) }, stew!.Gives);
            Assert.Equal(new[] { (18840, 1), (18841, 1), (18842, 1) }, stew.Takes);
            Assert.Contains("PO=18840&PO=18841&PO=18842", stew.Criterion);
            Assert.Equal(new[] { (18843, 1) }, InteractiveMessages.HandOut(stew, _ => 0));
            Assert.Empty(InteractiveMessages.HandOut(stew, i => i == 18843 ? 1 : 0));
            var declared = MapInteractiveMessages.Snapshot(180356612L, 0).Elements.Single(x => x.ElementId == 510427);
            Assert.Contains(InteractiveMessages.Skill, declared.EnabledSkills.Select(s => s.SkillId));
        }

        [Fact]
        public void Twenty_fungus_remains_are_required_before_the_quest_12405_collection_objective_closes()
        {
            Jondo.Unity.Server.Managers.Quests.Load();
            Jondo.Unity.Server.Managers.Quests.ReloadContent();
            var binding = Jondo.Unity.Server.Managers.Quests.Bindings.Of(12405);
            Assert.NotNull(binding);
            Assert.Equal(1863, binding!.QuestId);
            Assert.Equal(Jondo.Unity.World.Quests.QuestBindingKind.Gather, binding.Kind);
            Assert.Equal(18812, binding.ItemId);
            Assert.Equal(20, binding.GatherCount);
            Assert.Equal(new[] { 12404 }, binding.AfterObjectives);
        }

        [Fact]
        public void Lost_remains_can_be_earned_again_only_after_collection_and_before_delivery()
        {
            var drop = Assert.Single(QuestFightDrops.All, d => d.Item == 18812);
            Assert.Equal(100, drop.Percent);
            Assert.Equal(new[]{1155,1156,1157,1158}, drop.Monsters);
            Assert.False(drop.From(1159));
            var book = new Jondo.Unity.World.Quests.QuestCatalogue();
            var log = new Jondo.Unity.World.Quests.QuestLog(book, () => 200, () => 0);
            int held = 0;
            long map = 181141512;
            bool Met() => Jondo.Unity.World.Content.Criterion.Met(drop.Criterion,
                c => PlayerCriteria.Resolve(c, new PlayerCriteria.Facts(null, log, book, map, _ => held)));
            Assert.False(Met());
            log.Restore(1863, 2503, "12403,12404", false);
            Assert.False(Met());
            log.Restore(1863, 2503, "12403,12404,12405", false);
            Assert.True(Met());
            held = 19; Assert.True(Met());
            held = 20; Assert.False(Met());
            held = 0; map = 181141508; Assert.False(Met());
            map = 181141514; Assert.True(Met());
            map = 181142538; Assert.True(Met());
            log.Restore(1863, 2503, "12403,12404,12405,12406", false);
            Assert.False(Met());
        }

        [Fact]
        public void Twenty_remains_are_not_taken_until_the_matching_ougah_reply()
        {
            var tree = NpcDialogues.For(3884, 181146624L);
            Assert.NotNull(tree);
            var handIn = tree!.Line(27474)?.Choice(32965);
            Assert.NotNull(handIn);
            Assert.Equal(0, handIn!.Takes);
            Jondo.Unity.Server.Managers.Quests.Load();
            var objective = Jondo.Unity.Server.Managers.Quests.Book!.Objective(12406)!;
            Assert.Equal(18812, objective.ItemId);
            Assert.Equal(20, objective.ItemCount);
            Assert.True(objective.ConsumesItems);
            Assert.Equal(12406, handIn.Completes);
            Assert.Equal(27475, handIn.Next);
            Assert.Equal(12405, handIn.AfterObjective);
            Assert.True(Jondo.Unity.World.Content.DialogueLine.Shows(handIn, _ => true, _ => false, (_, _) => true, (_, o) => o == 12405));
            Assert.False(Jondo.Unity.World.Content.DialogueLine.Shows(handIn, _ => true, _ => false, (_, _) => true, (_, _) => false));
            Assert.False(Jondo.Unity.World.Content.DialogueLine.Shows(handIn, _ => true, _ => false, (_, _) => true, (_, o) => o == 12405 || o == 12406));
        }

        [Theory]
        [InlineData(3885, 181143562L, 32987, 12407)]
        [InlineData(3886, 181145600L, 32989, 12408)]
        [InlineData(3887, 181141510L, 32993, 12409)]
        [InlineData(3888, 181143554L, 32997, 12410)]
        [InlineData(3889, 180357125L, 33001, 12411)]
        [InlineData(3890, 180486658L, 33004, 12412)]
        public void Each_mushroom_researcher_has_a_distinct_authored_investigation(
            int npc, long map, int reply, int objective)
        {
            var tree = NpcDialogues.For(npc, map);
            Assert.NotNull(tree);
            var answer = tree!.Lines.SelectMany(line => line.Choices).Single(c => c.Reply == reply);
            Assert.Equal(objective, answer.Completes);
            var binding = Jondo.Unity.Server.Managers.Quests.Bindings.Of(objective);
            Assert.NotNull(binding);
            Assert.Equal(Jondo.Unity.World.Quests.QuestBindingKind.Reply, binding!.Kind);
            Assert.True(binding.AnyOrder);
            Assert.Equal(new[] { 12406 }, binding.AfterObjectives);
        }

        [Theory]
        [InlineData(3886, 181145600L, 32991, 12413, 18850, 1)]
        [InlineData(3887, 181141510L, 32995, 12414, 18850, 2)]
        [InlineData(3888, 181143554L, 32999, 12415, 18850, 1)]
        [InlineData(3889, 180357125L, 33003, 12416, 18851, 2)]
        [InlineData(3890, 180486658L, 33009, 12417, 18850, 2)]
        public void Researcher_handover_takes_the_correct_real_quest_item_quantity(
            int npc, long map, int reply, int objective, int item, int count)
        {
            var tree = NpcDialogues.For(npc, map);
            Assert.NotNull(tree);
            var answer = tree!.Lines.SelectMany(line => line.Choices).Single(c => c.Reply == reply);
            Assert.Equal(objective, answer.Completes);
            Assert.Equal(0, answer.Takes);
            Jondo.Unity.Server.Managers.Quests.Load();
            var native = Jondo.Unity.Server.Managers.Quests.Book!.Objective(objective)!;
            Assert.Equal(item, native.ItemId);
            Assert.Equal(count, native.ItemCount);
            Assert.True(native.ConsumesItems);
            var binding = Jondo.Unity.Server.Managers.Quests.Bindings.Of(objective);
            Assert.NotNull(binding);
            Assert.Equal(Jondo.Unity.World.Quests.QuestBindingKind.Order, binding!.Kind);
            Assert.True(binding!.AnyOrder);
        }

        [Fact]
        public void Final_research_requires_all_researchers_and_the_real_luis_gore_victory()
        {
            var binding = Jondo.Unity.Server.Managers.Quests.Bindings.Of(12418);
            Assert.NotNull(binding);
            Assert.Equal(Enumerable.Range(12407, 11), binding!.AfterObjectives);
            var choice = NpcDialogues.For(3890, 180486658L)?.Line(27501)?.Choice(33008);
            Assert.NotNull(choice);
            Assert.Equal(-1863001, choice!.AfterElement);
            Assert.Equal(Enumerable.Range(12407, 11), choice.AfterObjectives);
        }

        [Fact]
        public void Miniature_village_well_consumes_the_real_bramble_drink_and_reveals_avatar()
        {
            var binding = Jondo.Unity.Server.Managers.Quests.Bindings.Of(12419);
            Assert.NotNull(binding);
            Assert.Contains((181404680L, 510886), binding!.Elements);
            Assert.Contains((18848, 1), binding.Requires);
            Assert.True(binding.SpendsRequired);
            Assert.Equal(3892, binding.ShowsNpc);
            var escape = NpcDialogues.For(3892, 181404680)?.Line(27503)?.Choice(33010);
            Assert.NotNull(escape);
            Assert.Equal(12420, escape!.Completes);
            var last = NpcDialogues.For(3891, 181404680)?.Line(27505)?.Choice(33011);
            Assert.NotNull(last);
            Assert.Equal(12421, last!.Completes);
        }

        [Theory]
        [InlineData(180486657L,510413,18850)]
        [InlineData(180355589L,510416,18850)]
        [InlineData(180356100L,510417,18850)]
        [InlineData(180356101L,510416,18850)]
        [InlineData(180356608L,510411,18850)]
        [InlineData(180356612L,510417,18850)]
        [InlineData(180357120L,510411,18850)]
        [InlineData(180355075L,510415,18851)]
        [InlineData(180355587L,510415,18851)]
        [InlineData(180356610L,510410,18851)]
        public void Native_agrypnite_sites_give_one_of_the_right_resource_without_allowing_farming_the_same_site(
            long map, int element, int item)
        {
            Load();
            var site=InteractiveMessages.Of(map,element);
            Assert.NotNull(site);
            Assert.Equal(new[] { (item, 1) }, site!.Gives);
            int max=item==18850?8:2;
            Assert.Equal(max,site.UpTo[item]);
            Assert.Contains("Qa=1863",site.Criterion);
            Assert.Equal(new[] { (item, 1) },InteractiveMessages.HandOut(site,_=>0));
            Assert.Empty(InteractiveMessages.HandOut(site, i=>i==item?max:0));
            Assert.Empty(InteractiveMessages.HandOut(site, _=>0, alreadyTook:true));
            var declared=MapInteractiveMessages.Snapshot(map,0).Elements.Single(x=>x.ElementId==element);
            Assert.Contains(InteractiveMessages.Skill,declared.EnabledSkills.Select(s=>s.SkillId));
        }

        [Fact]
        public void Stew_is_the_client_item_that_transforms_into_first_hallucination()
        {
            Assert.Equal(202, DatabaseManager.GetItemTemplateType(18843));
            var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(18843));
            Assert.Contains(effects, e => e.EffectId == 209 && e.Value == 18844);
            Assert.Equal(202, DatabaseManager.GetItemTemplateType(18844));
        }
    }
}
