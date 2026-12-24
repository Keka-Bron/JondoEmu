using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using System.Text.Json;
using Jondo.Unity.World.Quests;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// What an objective asks for, and the bindings that close the ones the catalogue is silent on.
    /// </summary>
    public class QuestBindingTests
    {
        // These quest-only stations perform the recipe in a single interaction. Check
        // the output, station and every ingredient against the client's RecipeIngredients.
        private static bool PreservesStationRecipe(QuestObjective objective, QuestBinding binding)
        {
            if (objective.TypeId != QuestCatalogue.CraftItem || binding.Kind != QuestBindingKind.Click
                || !binding.SpendsRequired || binding.Gives.Count != 1 || objective.ItemCount != 1
                || binding.Gives[0] != (objective.ItemId, 1) || binding.Elements.Count != 1
                || binding.Elements[0].MapId != objective.MapId) return false;
            (int, int)[] recipe = (objective.ItemId, binding.Elements[0].ElementId) switch
            {
                (31609, 539095) => [(31747, 3), (31754, 5)],
                (31610, 539095) => [(31754, 10)],
                (31611, 539095) => [(31748, 3), (31754, 5)],
                (31870, 539169) => [(1730, 10), (31822, 1), (31828, 2), (31829, 1), (31830, 5), (31869, 1)],
                (31871, 539169) => [(1977, 10), (31820, 1), (31823, 1), (31825, 1), (31826, 5), (31827, 2)],
                (31872, 539169) => [(1974, 10), (31819, 1), (31821, 1), (31831, 1), (31832, 5), (31834, 1)],
                _ => []
            };
            return recipe.Length > 0 && binding.Requires.OrderBy(pair => pair.Item).SequenceEqual(recipe);
        }

        [Fact]
        public void An_arrival_can_name_both_celestial_realms()
        {
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
            try
            {
                File.WriteAllText(path, """
                    {"bindings":[{"quest":2191,"objective":17182,"kind":"enter","entrySubAreas":[956,957]}]}
                    """);
                var arrival = QuestBindingContent.Load(path).Of(17182);

                Assert.NotNull(arrival);
                Assert.Equal(QuestBindingKind.Enter, arrival.Kind);
                Assert.Equal(new[] { 956, 957 }, arrival.EntrySubAreas);
                Assert.Equal(0, arrival.MapId);
            }
            finally
            {
                File.Delete(path);
            }
        }
        private static QuestObjective Objective(int type, params int[] parameters)
            => new QuestObjective { Id = 1, StepId = 1, TypeId = type, Parameters = parameters };

        [Fact]
        public void Bringing_and_showing_read_the_item_out_of_parameter_one()
        {
            // The layout is measured, not assumed: parameter0 of types 2 and 3 is a real
            // NpcTemplates id 320 of 323 and 2,143 of 2,146 times, so the item cannot be there.
            // Reading it blind would send the player looking for an item numbered like an NPC.
            var bring = Objective(QuestCatalogue.BringItems, 119, 1746, 3);
            Assert.Equal(119, bring.NpcId);
            Assert.Equal(1746, bring.ItemId);
            Assert.Equal(3, bring.ItemCount);
            Assert.True(bring.ConsumesItems);

            var show = Objective(QuestCatalogue.ShowItems, 739, 1501, 1);
            Assert.Equal(739, show.NpcId);
            Assert.Equal(1501, show.ItemId);
            Assert.Equal(1, show.ItemCount);

            // The whole difference between the two types. Showing a ring and handing it over are
            // not the same thing, and getting it backwards either robs the player or lets one
            // objective be finished over and over with the same items.
            Assert.False(show.ConsumesItems);
        }

        [Fact]
        public void Bringing_souls_names_the_npc_the_monster_and_how_many()
        {
            // «Lleva 1 alma(s) de Jalató Real a Asistente de Otomai»: [6693, 147, 1]. It names an
            // NPC like the others, but wants no item: what it wants is souls, and a hello alone
            // used to close it.
            var souls = Objective(QuestCatalogue.BringSouls, 6693, 147, 1);
            Assert.Equal(6693, souls.NpcId);
            Assert.Equal(147, souls.SoulMonster);
            Assert.Equal(1, souls.SoulCount);
            Assert.Equal(0, souls.ItemId);

            Assert.Equal(0, Objective(QuestCatalogue.BringItems, 119, 1746, 3).SoulMonster);
        }

        [Fact]
        public void Crafting_reads_the_item_out_of_parameter_zero_instead()
        {
            // A different family with a different layout — [item, count] rather than
            // [npc, item, count] — which is why ItemId asks the type first.
            var craft = Objective(QuestCatalogue.CraftItem, 9953, 2);
            Assert.Equal(9953, craft.ItemId);
            Assert.Equal(2, craft.ItemCount);
            Assert.Equal(0, craft.NpcId);
        }

        [Fact]
        public void An_objective_that_wants_no_item_says_so()
        {
            // Zero and not "whatever is in parameter1". A talk objective's parameter1 is nothing in
            // particular, and returning it would make the server demand an item that does not exist
            // before it would let the player say hello.
            var talk = Objective(1, 447);
            Assert.Equal(0, talk.ItemId);
            Assert.Equal(0, talk.ItemCount);

            var kill = Objective(QuestCatalogue.BeatInOneFight, 182, 5);
            Assert.Equal(0, kill.ItemId);
        }

        [Fact]
        public void Discovering_a_map_reads_the_map_and_never_parameter_zero()
        {
            // parameter0 of type 4 is a TEXT id, not a map: all 874 of them resolve to a place
            // name — "Laboratoire Wabbit", "Souterrain de la Bibliothèque" — and none is a map id.
            // Taking it as a map would compare a text key against the map the player is standing
            // on and never match, or worse, match one by accident.
            var discover = new QuestObjective
            {
                Id = 1,
                TypeId = QuestCatalogue.DiscoverMap,
                MapId = 185862149,
                Parameters = new[] { 287243 },
            };

            Assert.Equal(185862149, discover.DiscoverMapId);

            // 109 of the 874 name the map only as text. Those stay open rather than being closed
            // on a guess.
            var nameless = new QuestObjective
            {
                Id = 2,
                TypeId = QuestCatalogue.DiscoverMap,
                Parameters = new[] { 287243 },
            };

            Assert.Equal(0, nameless.DiscoverMapId);
        }

        [Fact]
        public void Discovering_an_area_reads_the_subarea()
        {
            var area = Objective(QuestCatalogue.DiscoverArea, 165);
            Assert.Equal(165, area.DiscoverAreaId);

            // And nothing else claims to be a subarea: a talk objective's NPC is not one.
            Assert.Equal(0, Objective(1, 165).DiscoverAreaId);
        }

        [Fact]
        public void A_binding_is_reachable_by_objective_and_by_element()
        {
            var book = new QuestBindingBook();
            book.Add(new QuestBinding
            {
                ObjectiveId = 9820,
                QuestId = 1640,
                Elements = new List<(long, int)> { (153355272, 504674), (153355264, 504676) },
            });

            Assert.NotNull(book.Of(9820));
            Assert.Equal(2, book.ElementCount);

            // Either stele closes it. The objective says "un vestige", not "le vestige", and there
            // are two of them in the pastures — binding one would send whoever clicked the other
            // across the subarea with nothing to tell them why.
            Assert.Single(book.At(153355272, 504674));
            Assert.Single(book.At(153355264, 504676));
            Assert.Empty(book.At(153355272, 504676));

            Assert.Single(book.OnMap(153355272));
        }

        [Fact]
        public void An_element_that_only_takes_leaves_its_objective_to_the_closing_row()
        {
            // «Coloca los tótems y sopla en la caracola» (10070): the conch closes it, and each
            // pillar of the rock (490938 among them) only takes its totem.
            var book = new QuestBindingBook();
            var conch = new QuestBinding { ObjectiveId = 10070, QuestId = 1663, Kind = QuestBindingKind.Use, MapId = 154141187 };
            var pillar = new QuestBinding
            {
                ObjectiveId = 10070,
                QuestId = 1663,
                Kind = QuestBindingKind.Click,
                OnlyGives = true,
                SpendsRequired = true,
                Elements = new List<(long, int)> { (154141187, 490938) },
            };
            book.Add(conch);
            book.Add(pillar);

            Assert.Same(conch, book.Of(10070));
            Assert.Same(pillar, Assert.Single(book.At(154141187, 490938)));

            // Read the other way round, the closing row still wins the objective.
            var reversed = new QuestBindingBook();
            reversed.Add(pillar);
            reversed.Add(conch);
            Assert.Same(conch, reversed.Of(10070));
        }

        [Fact]
        public void A_row_that_says_nothing_about_type_gets_minus_one_and_not_zero()
        {
            // The one field where "not written" and "written as zero" cannot be told apart by
            // falling back on default(int): the measured default here is -1, and 0 is a legitimate
            // interactive type. Reading it the usual way would silently retype every quest element.
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
            File.WriteAllText(path, """
            { "bindings": [
              { "objective": 1, "quest": 2, "elements": [ {"map": 3, "element": 4} ] },
              { "objective": 5, "quest": 6, "type": 0, "elements": [ {"map": 7, "element": 8} ] }
            ] }
            """);

            try
            {
                var book = QuestBindingContent.Load(path);
                Assert.Equal(-1, book.Of(1)!.TypeId);
                Assert.Equal(0, book.Of(5)!.TypeId);
                Assert.Equal(QuestBinding.DefaultSkill, book.Of(1)!.SkillId);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void A_row_marked_all_asks_for_every_map_of_its_list_and_one_element_of_each()
        {
            // «Sigue la pista de las bayas» (2451, 18566): the bushes of four maps are inspected, and
            // the map with two berry bushes takes either; a row that does not say it keeps the
            // «any one of them» reading.
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
            File.WriteAllText(path, """
            { "bindings": [
              { "objective": 18566, "quest": 2451, "all": true, "elements": [
                  {"map": 1, "element": 10}, {"map": 2, "element": 20}, {"map": 2, "element": 21} ] },
              { "objective": 9820, "quest": 1, "elements": [ {"map": 3, "element": 30}, {"map": 4, "element": 40} ] }
            ] }
            """);

            try
            {
                var book = QuestBindingContent.Load(path);
                var all = book.Of(18566)!;
                Assert.True(all.AllMaps);
                Assert.Equal(2, all.Elements.Select(e => e.MapId).Distinct().Count());
                Assert.Single(book.At(2, 21));
                Assert.False(book.Of(9820)!.AllMaps);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void The_line_said_changes_while_its_item_is_carried()
        {
            // The Bontarian at Bonta's gates: thanks for the escort (440), or running off without
            // paying whoever holds the debt acknowledgement she signed (15121, 441).
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
            File.WriteAllText(path, """
            { "bindings": [
              { "objective": 8229, "quest": 1474, "kind": "enter", "map": 212602376, "says": 440,
                "saysCarrying": { "item": 15121, "says": 441 } },
              { "objective": 8225, "quest": 1474, "kind": "reply", "replies": [52072], "says": 439 }
            ] }
            """);

            try
            {
                var book = QuestBindingContent.Load(path);
                var escort = book.Of(8229)!;
                Assert.Equal(440, escort.SaysFor(_ => 0));
                Assert.Equal(441, escort.SaysFor(item => item == 15121 ? 1 : 0));
                Assert.Equal(439, book.Of(8225)!.SaysFor(_ => 1));
            }
            finally
            {
                File.Delete(path);
            }
        }

        // A reply replaces the engine's NPC auto-completion (Quests.CompleteNpcObjectiveAsync).
        // It must preserve the same NPC, map and hand-in, and name an actual authored reply.
        private static bool PreservesNativeNpcObjective(QuestObjective objective, QuestBinding binding,
                                                         IEnumerable<long> availableReplies)
        {
            if (binding.Kind != QuestBindingKind.Reply
                || objective.TypeId is not (QuestCatalogue.GoToSee or QuestCatalogue.GoBackToSee
                    or QuestCatalogue.ShowItems or QuestCatalogue.BringItems)
                || binding.NpcId <= 0 || binding.NpcId != objective.NpcId
                || binding.Replies.Count == 0 || binding.Replies.Any(r => r <= 0 || !availableReplies.Contains(r))
                || (objective.MapId != 0 && binding.MapId != objective.MapId && !binding.OverridesMap))
                return false;

            if (objective.ItemId == 0) return true;
            var required = binding.Requires.Where(r => r.Item == objective.ItemId).ToArray();
            return objective.ItemCount > 0 && required.Length == 1
                && required[0].Count == objective.ItemCount
                && (binding.SpendsRequired == objective.ConsumesItems || ReturnsWillfreysShownDaggers(objective, binding));
        }

        // The first of two hand-ins closed by one reply may leave its goods to the second, when that
        // one waits for it, asks for the very same things and takes them all.
        private static bool TakesWhatTheFirstOnlyAsksFor(QuestObjective objective, QuestBinding first, QuestBinding paying)
            => objective.TypeId == QuestCatalogue.BringItems && first.Kind == QuestBindingKind.Reply && !first.SpendsRequired
               && paying.Kind == QuestBindingKind.Reply && paying.SpendsRequired
               && paying.QuestId == first.QuestId && paying.NpcId == first.NpcId && paying.MapId == first.MapId
               && first.NpcId == objective.NpcId && first.Replies.Count > 0 && first.Replies.SequenceEqual(paying.Replies)
               && paying.AfterObjectives.Contains(objective.Id)
               && first.Requires.Any(r => r.Item == objective.ItemId && r.Count == objective.ItemCount)
               && first.Requires.Select(r => (r.Item, r.Count)).OrderBy(r => r)
                   .SequenceEqual(paying.Requires.Select(r => (r.Item, r.Count)).OrderBy(r => r));

        // Native11900 is "show the used daggers", but its final native reply30671
        // explicitly returns them. Keep that documented return exact, without relaxing
        // consumption for any other show-item objective.
        private static bool ReturnsWillfreysShownDaggers(QuestObjective objective, QuestBinding binding)
            => objective.Id == 11900 && objective.TypeId == QuestCatalogue.ShowItems
                && objective.NpcId == 3592 && objective.MapId == 173938178
                && objective.ItemId == 18414 && objective.ItemCount == 1
                && binding.QuestId == 1816 && binding.ObjectiveId == 11900
                && binding.Kind == QuestBindingKind.Reply && binding.NpcId == 3592
                && binding.MapId == 173938178 && !binding.OverridesMap
                && binding.Replies.SequenceEqual(new[] { 30671 })
                && binding.AfterObjectives.SequenceEqual(new[] { 11899 })
                && binding.Requires.Count == 1 && binding.Requires[0] == (18414, 1)
                && binding.SpendsRequired && !binding.OnlyGives && binding.Gives.Count == 0
                && binding.Worn.Count == 0 && binding.Starts == 0 && binding.ThenStarts == 0
                && binding.ShowsNpc == 0 && binding.SpawnsMonster == 0;

        [Fact]
        public void Willfreys_show_then_return_exception_is_bounded_to_the_exact_native_handover()
        {
            var objective = new QuestObjective { Id = 11900, TypeId = QuestCatalogue.ShowItems,
                MapId = 173938178, Parameters = new[] { 3592, 18414, 1 } };
            QuestBinding Reply(int quest = 1816, int objectiveId = 11900, int npc = 3592,
                long map = 173938178, int reply = 30671, int item = 18414, int count = 1,
                int after = 11899, bool overrides = false, bool extra = false) => new()
            {
                Kind = QuestBindingKind.Reply, QuestId = quest, ObjectiveId = objectiveId,
                NpcId = npc, MapId = map, Replies = new[] { reply }, AfterObjectives = new[] { after },
                Requires = extra ? new[] { (item, count), (18415, 1) } : new[] { (item, count) },
                SpendsRequired = true, OverridesMap = overrides,
            };
            long[] offered = { 30671, 30672 };
            Assert.True(PreservesNativeNpcObjective(objective, Reply(), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(quest: 1817), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(objectiveId: 11901), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(npc: 3593), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(map: 173938179), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(reply: 30672), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(item: 18415), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(count: 2), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(after: 11898), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(overrides: true), offered));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(extra: true), offered));
            Assert.False(PreservesNativeNpcObjective(new QuestObjective { Id = 11901,
                TypeId = QuestCatalogue.ShowItems, MapId = 173938178,
                Parameters = new[] { 3592, 18414, 1 } }, Reply(), offered));
        }

        // Some multi-NPC objectives intentionally expose no client reply id: a dialogue
        // completes them server-side after checking its own marks. Require that real path.
        private static bool HasAuthoredCompletion(QuestBinding binding, IEnumerable<DialogueChoice> choices)
            => choices.Any(c => c.Reply > 0 && c.Quest == binding.QuestId
                && (c.Completes == binding.ObjectiveId || c.CompletesAll.Contains(binding.ObjectiveId)));

        [Fact]
        public void Empty_reply_guard_requires_a_real_completion_of_the_same_quest_and_objective()
        {
            var binding = new QuestBinding { Kind = QuestBindingKind.Reply, QuestId = 2453, ObjectiveId = 18558 };
            Assert.True(HasAuthoredCompletion(binding, new[]
                { new DialogueChoice { Reply = 68147, Quest = 2453, Completes = 18558 } }));
            Assert.False(HasAuthoredCompletion(binding, System.Array.Empty<DialogueChoice>()));
            Assert.False(HasAuthoredCompletion(binding, new[]
                { new DialogueChoice { Reply = 68147, Quest = 2452, Completes = 18558 } }));
            Assert.False(HasAuthoredCompletion(binding, new[]
                { new DialogueChoice { Reply = 68147, Quest = 2453, Completes = 18559 } }));
            Assert.False(HasAuthoredCompletion(binding, new[]
                { new DialogueChoice { Reply = 0, Quest = 2453, Completes = 18558 } }));
        }

        // A walk on the native discovery map may keep that map's props in the redraw set.
        // It must not replace discovery by another location or add a handout or a hand-in.
        private static bool PreservesNativeDiscovery(QuestObjective objective, QuestBinding binding)
            => binding.Kind == QuestBindingKind.Walk && objective.TypeId == QuestCatalogue.DiscoverMap
                && objective.DiscoverMapId != 0 && binding.MapId == objective.DiscoverMapId
                && binding.Props.Count > 0 && binding.Props.All(p => p.MapId == binding.MapId && p.ElementId > 0)
                && binding.Cells.Count == 0 && binding.Elements.Count == 0
                && binding.Requires.Count == 0 && binding.Worn.Count == 0 && binding.Gives.Count == 0
                && !binding.SpendsRequired && !binding.OnlyGives && binding.SpawnsMonster == 0
                && binding.Starts == 0 && binding.ThenStarts == 0 && binding.ShowsNpc == 0;

        [Theory]
        [InlineData(QuestCatalogue.GoToSee)]
        [InlineData(QuestCatalogue.GoBackToSee)]
        public void Native_npc_reply_guard_rejects_wrong_actors_maps_and_replies(int type)
        {
            var objective = new QuestObjective { TypeId = type, Parameters = new[] { 3670 }, MapId = 174587905 };
            QuestBinding Reply(int npc = 3670, long map = 174587905, params int[] replies)
                => new() { Kind = QuestBindingKind.Reply, NpcId = npc, MapId = map, Replies = replies };
            long[] available = { 31707 };

            Assert.True(PreservesNativeNpcObjective(objective, Reply(3670, 174587905, 31707), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(3671, 174587905, 31707), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(3670, 174587906, 31707), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(3670, 174587905, 31708), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(3670, 174587905, 0), new long[] { 0 }));
        }

        [Theory]
        [InlineData(QuestCatalogue.ShowItems, false)]
        [InlineData(QuestCatalogue.BringItems, true)]
        public void Native_item_reply_guard_preserves_item_quantity_and_consumption(int type, bool spends)
        {
            var objective = Objective(type, 3692, 1974, 20);
            QuestBinding Reply(int item, int count, bool consume) => new()
            {
                Kind = QuestBindingKind.Reply, NpcId = 3692, Replies = new[] { 31835 },
                Requires = new[] { (item, count) }, SpendsRequired = consume,
            };
            long[] available = { 31835 };

            Assert.True(PreservesNativeNpcObjective(objective, Reply(1974, 20, spends), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(1975, 20, spends), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(1974, 19, spends), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(1974, 21, spends), available));
            Assert.False(PreservesNativeNpcObjective(objective, Reply(1974, 20, !spends), available));
            Assert.False(PreservesNativeNpcObjective(objective,
                new QuestBinding { Kind = QuestBindingKind.Reply, NpcId = 3692, Replies = new[] { 31835 } }, available));
            Assert.False(PreservesNativeNpcObjective(Objective(QuestCatalogue.BeatInOneFight, 3692, 1),
                Reply(1974, 20, spends), available));
        }

        [Fact]
        public void Discovery_prop_guard_rejects_another_map_missing_props_or_item_side_effects()
        {
            const long map = 175113218;
            var objective = new QuestObjective { TypeId = QuestCatalogue.DiscoverMap, MapId = map };
            QuestBinding Walk(long destination = map, long propMap = map, int cell = -1, bool gives = false) => new()
            {
                Kind = QuestBindingKind.Walk, MapId = destination,
                Props = new[] { (propMap, 509645) },
                Cells = cell < 0 ? System.Array.Empty<int>() : new[] { cell },
                Gives = gives ? new[] { (18582, 1) } : System.Array.Empty<(int, int)>(),
            };

            Assert.True(PreservesNativeDiscovery(objective, Walk()));
            Assert.False(PreservesNativeDiscovery(objective, Walk(destination: map + 1)));
            Assert.False(PreservesNativeDiscovery(objective, Walk(propMap: map + 1)));
            Assert.False(PreservesNativeDiscovery(objective, Walk(cell: 304)));
            Assert.False(PreservesNativeDiscovery(objective, Walk(gives: true)));
            Assert.False(PreservesNativeDiscovery(objective, new QuestBinding { Kind = QuestBindingKind.Walk, MapId = map }));
            Assert.False(PreservesNativeDiscovery(Objective(QuestCatalogue.DiscoverMap, 712140), Walk()));
        }

        [Fact]
        public void Every_binding_written_closes_a_real_objective_of_the_quest_it_names()
        {
            // The content, not the loader. A binding naming an objective that does not exist does
            // nothing for ever and says nothing; one naming the wrong quest makes the server look
            // up a run the player does not have, which looks exactly the same.
            string path = Paths.ContentFile(QuestBindingContent.AuthoredFile);
            if (!File.Exists(path) || !File.Exists(Paths.QuestsJson)) return;

            var book = new QuestCatalogue();
            if (!book.Ready) return;

            var bindings = QuestBindingContent.Load(path);
            var dialogues = NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile));
            using var dungeons = JsonDocument.Parse(File.ReadAllText(Paths.DungeonsJson));
            var admissionDungeons = dungeons.RootElement.EnumerateObject()
                .Select(dungeon => dungeon.Value)
                .Where(dungeon => dungeon.ValueKind == JsonValueKind.Object
                    && dungeon.TryGetProperty("admissionQuest", out _)
                    && dungeon.TryGetProperty("rooms", out _)
                    && dungeon.TryGetProperty("bosses", out _))
                .ToLookup(dungeon => dungeon.GetProperty("admissionQuest").GetInt32());
            var wrong = new List<string>();

            foreach (var quest in book.All())
            {
                foreach (var step in quest.Steps)
                {
                    foreach (var objective in step.Objectives)
                    {
                        var binding = bindings.Of(objective.Id);
                        if (binding == null) continue;

                        if (binding.QuestId != quest.Id)
                        {
                            wrong.Add($"objective {objective.Id} is bound to quest {binding.QuestId}, " +
                                      $"but belongs to {quest.Id} \"{quest.Name}\"");
                        }

                        // Binding one the engine already closes gives it a second way to finish,
                        // which is how a player ends up clicking a stele to hand in five ortie.
                        // A «discover the map» that names its map only as text (the tutorial's
                        // 19536 and 19538) does not close on its own, so it may be bound.
                        // An «order» row closes nothing: it only places the objective among its
                        // step's others (the visits of «Fiesta de la chocopepita» in any order).
                        bool namelessMap = objective.TypeId == QuestCatalogue.DiscoverMap && objective.DiscoverMapId == 0;
                        // Nor does a «beat» row whose element only brings the monsters out: the
                        // fight closes the objective as it would anyway (the white cart of «Tomber
                        // sur un bec» and its fat tofu).
                        // Or brings them out when its map is entered (the tame trool of Raxitik's pit).
                        bool bringsOut = binding.Kind == QuestBindingKind.Beat && binding.SpawnsMonster != 0
                                         && (binding.Elements.Count > 0 || binding.MapId != 0);
                        // Or whose element starts the fight on another board (the stele of the
                        // Purple Dofus and the Laberinto de las almas): the fight closes it too.
                        bringsOut |= binding.Kind == QuestBindingKind.Beat && binding.Fight != null && binding.Elements.Count > 0;
                        // Nor a click that only hands its item over (Hel Munster's jar of magic potion).
                        bringsOut |= binding.Kind == QuestBindingKind.Click && binding.OnlyGives;
                        // Nor a fight its row asks to be won with something worn (the Sankwa duel
                        // and its practice shield): the row only adds that condition.
                        bringsOut |= binding.Kind == QuestBindingKind.Beat && binding.Worn.Count > 0;
                        // Nor a map to discover that only counts with something carried or worn (the
                        // Gödelian scans and their cube detector): the arrival leaves it to the row.
                        bringsOut |= binding.Kind == QuestBindingKind.Enter
                                     && objective.TypeId == QuestCatalogue.DiscoverMap
                                     && (binding.Requires.Count > 0 || binding.Worn.Count > 0);
                        // Nor another alignment's errand, closed by a criterion when it is not the
                        // character's («¡Maldición!»): the engine would never close that one.
                        bringsOut |= binding.Kind == QuestBindingKind.Objectives && binding.Criterion.Length > 0;
                        // Nor a talk the guide makes a fight (1584's timorous Vintydés): the hello
                        // leaves it to the won fight (Quests.CompleteNpcObjectiveAsync).
                        bringsOut |= binding.Kind == QuestBindingKind.Beat && objective.NpcId != 0;
                        // Nor an arrival at the map a talk names when its NPC is gone from it (Ripley
                        // Scott's empty cabin): no hello there could close it.
                        bringsOut |= binding.Kind == QuestBindingKind.Enter && binding.NpcAway;
                        // An explicit reply replaces the automatic NPC objective, without dropping
                        // its actor, map or native item requirement. A prop-only walk stays on the
                        // catalogue's discovery map and keeps its interactive redraw reachable.
                        var dialogue = NpcDialogueContent.For(dialogues, binding.NpcId, binding.MapId);
                        var replies = dialogue?.Lines.SelectMany(l => l.Choices).Select(c => c.Reply)
                            ?? Enumerable.Empty<long>();
                        bringsOut |= PreservesNativeNpcObjective(objective, binding, replies);
                        // Two hand-ins paid at once: the first row only asks for the goods, and the
                        // one that follows it on the same reply takes them (Mamie Rexpress, 608).
                        bringsOut |= quest.Steps.SelectMany(step => step.Objectives)
                            .Select(o => bindings.Of(o.Id))
                            .Any(paying => paying != null && TakesWhatTheFirstOnlyAsksFor(objective, binding, paying));
                        bringsOut |= PreservesNativeDiscovery(objective, binding);
                        bringsOut |= PreservesStationRecipe(objective, binding);
                        // A repeat accepted at the dungeon door is credited by the actual boss
                        // room win. Its catalogue's discovery label does not describe that event.
                        bringsOut |= objective.TypeId == QuestCatalogue.DiscoverMap
                            && binding.Kind == QuestBindingKind.Beat && binding.FightMaps.Count > 0
                            && binding.FightMaps.All(map =>
                                admissionDungeons[quest.Id].Any(dungeon =>
                                    dungeon.GetProperty("rooms").EnumerateArray().Any(room => room.GetInt64() == map)
                                    && dungeon.GetProperty("bosses").EnumerateArray().Any(boss => boss.GetInt32() == binding.MonsterId)));
                        if (objective.TypeId != QuestCatalogue.FreeText && objective.TypeId != QuestCatalogue.Escort
                            && !namelessMap && !bringsOut
                            && binding.Kind != QuestBindingKind.Order)
                        {
                            wrong.Add($"objective {objective.Id} is of type {objective.TypeId}, " +
                                      "which the engine already closes on its own");
                        }

                        // Each kind carries a different thing, and a row missing its own is a row
                        // that does nothing at run time without a word of complaint.
                        string missing = binding.Kind switch
                        {
                            QuestBindingKind.Click when binding.Elements.Count == 0 => "no element",
                            QuestBindingKind.Talk when binding.NpcId == 0 => "no npc",
                            QuestBindingKind.Reply when binding.Replies.Any(r => r <= 0) => "nonpositive reply",
                            QuestBindingKind.Reply when binding.Replies.Count == 0
                                && !HasAuthoredCompletion(binding, dialogues.Rows.SelectMany(row =>
                                    row.Value.Value.Lines.SelectMany(line => line.Choices))) => "no reply nor authored completion",
                            QuestBindingKind.Enter when binding.MapId == 0 && binding.PickMaps.Count == 0 => "no map",
                            QuestBindingKind.Walk when binding.MapId == 0 => "no map",
                            QuestBindingKind.Objectives when binding.AfterObjectives.Count == 0 && binding.Criterion.Length == 0 => "no objectives nor criterion",
                            QuestBindingKind.Gather when binding.ItemId == 0 => "no item",
                            QuestBindingKind.Read when binding.Elements.Count == 0 && binding.ItemId == 0 => "no element nor book",
                            QuestBindingKind.Beat when binding.MonsterId == 0 && binding.AnyOfMonsters.Count == 0 => "no monster",
                            QuestBindingKind.Quests when binding.Quests.Count == 0 => "no quests",
                            _ => "",
                        };

                        if (missing.Length > 0)
                        {
                            wrong.Add($"objective {objective.Id} is bound as {binding.Kind} with {missing}");
                        }

                        // The one an "enter" row cannot get wrong quietly: the objective carries
                        // the map itself, so a row naming a different one was copied wrong.
                        if (binding.Kind == QuestBindingKind.Enter && objective.MapId != 0
                            && binding.MapId != objective.MapId && !binding.OverridesMap)
                        {
                            wrong.Add($"objective {objective.Id} is bound to map {binding.MapId}, " +
                                      $"but the objective itself carries {objective.MapId}");
                        }
                    }
                }
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        /// <summary>
        /// «Bricole Girl» (589) is handed over by Igoi Algueros's «Aceptar.» (7821) on his first
        /// line, as the official server does: the workshop's tree had it on «Marcharte.» (81633)
        /// one line further, so a character who accepted, read the directions and closed the
        /// window never had the quest.
        /// </summary>
        [Fact]
        public void Bricole_girl_starts_on_accepting_the_first_line()
        {
            var tree = Jondo.Unity.Server.Managers.NpcDialogues.For(1291, 54531097);
            if (tree == null) return;

            var accept = tree.Line(7792)?.Choices.SingleOrDefault(c => c.Reply == 7821);
            Assert.NotNull(accept);
            Assert.Equal(589, accept!.StartsQuest);
            Assert.Equal(7795, accept.Next);
            Assert.DoesNotContain(tree.Lines.SelectMany(l => l.Choices), c => c.StartsQuest == 589 && c.Reply != 7821);
        }
    }
}
