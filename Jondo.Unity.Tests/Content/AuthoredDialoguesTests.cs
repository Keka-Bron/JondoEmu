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
    /// The dialogue trees that are actually written, checked against the catalogue they serve.
    /// </summary>
    /// <remarks>
    /// These are not tests of the loader — that has its own — but of the <em>content</em>. Most of
    /// the trees in <c>content/npcs/dialogues.json</c> were built by a tool that reads a fan site,
    /// matches French reply text against the client's own table, and guesses the ordering; every
    /// step of that can produce a file that loads perfectly and is wrong.
    ///
    /// What goes wrong looks like nothing. A reply pointing at a line that is not in the tree ends
    /// the conversation instead of continuing it. A <c>startsQuest</c> naming a quest that is not
    /// in the catalogue silently hands out nothing. A tree whose quest line is not the one the step
    /// declares means the quest can be walked to and never given. None of those throw.
    /// </remarks>
    public class AuthoredDialoguesTests
    {
        private static string Path => Paths.ContentFile(NpcDialogueContent.AuthoredFile);

        private static bool Available => File.Exists(Path) && File.Exists(Paths.QuestsJson);

        private static List<NpcDialogue> Trees()
        {
            var store = NpcDialogueContent.Load(Path);
            var trees = new List<NpcDialogue>();
            foreach (var row in store.Rows) trees.Add(row.Value.Value);
            return trees;
        }

        [Fact]
        public void The_whole_file_loads_without_a_word_and_every_entry_is_read()
        {
            if (!Available) return;

            // A file the loader cannot read to the end is logged and kept half-read: every tree
            // written after the bad one went missing, and the NPC fell back to his catch-all tree
            // without a sign anywhere but the console. This is how the tutorial's Ganymed came to
            // open with the wrong line.
            var said = new List<string>();
            var store = NpcDialogueContent.Load(Path, said.Add);
            Assert.True(said.Count == 0, string.Join("\n", said));

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path));
            int written = doc.RootElement.GetProperty("dialogues").EnumerateArray()
                .Count(e => !(e.TryGetProperty("remove", out var gone) && gone.ValueKind == System.Text.Json.JsonValueKind.True));
            Assert.Equal(written, store.Rows.Count());
        }

        [Fact]
        public void The_tutorial_opens_by_quest_and_by_class_as_its_capture_does()
        {
            if (!Available) return;
            var store = NpcDialogueContent.Load(Path);

            // The voice: 60352 before 2545, the class's god pushed once step 3226 is walked.
            var voice = NpcDialogueContent.For(store, 8002, 241437185)!;
            Assert.Equal(60352, voice.OpeningFor(8, _ => false, _ => false, (_, _) => false, (_, _) => false)!.Message);
            var push = Assert.Single(voice.Pushes);
            Assert.Equal(3226, push.AfterStep);
            Assert.Equal(60327, push.Line.MessageFor(8));   // Iop: Yopuka
            Assert.Equal(60333, push.Line.MessageFor(11));  // Sacrier: the capture's own
            Assert.Equal(60349, push.Line.MessageFor(20));  // Forgelance

            // Ganymed on his platform: 57134 while 2545 waits on him, 57133 after the first fight,
            // whose reply shows quest 2511 beside it (34 with 2511).
            var ganymed = NpcDialogueContent.For(store, 7581, 241438721)!;
            Assert.Equal(57134, ganymed.OpeningFor(8, q => q == 2545, _ => false, (_, _) => false, (_, _) => false)!.Message);
            var welcome = ganymed.OpeningFor(8, q => q == 2502, _ => false, (q, s) => q == 2502 && s == 3169, (_, _) => false)!;
            Assert.Equal(57133, welcome.Message);
            var equip = welcome.Choice(77737)!;
            Assert.Equal(new long[] { 193, 193, 193, 193, 193, 193, 34, 2192 }, equip.Parameters);
            Assert.Equal(new long[] { 2511 }, equip.ParameterArgs[6]);
        }

        [Fact]
        public void Every_tree_that_is_written_is_coherent()
        {
            if (!Available) return;

            var wrong = new List<string>();
            foreach (var tree in Trees())
            {
                foreach (string complaint in NpcDialogueContent.Complaints(tree))
                {
                    wrong.Add($"npc {tree.NpcId}: {complaint}");
                }
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        [Fact]
        public void A_reply_that_leads_somewhere_leads_to_a_line_that_is_there()
        {
            if (!Available) return;

            // The failure this catches is the quiet one: a `next` pointing at a line the tree does
            // not carry does not error, it just ends the conversation, and the quest behind it can
            // never be reached.
            var wrong = new List<string>();
            foreach (var tree in Trees())
            {
                var known = new HashSet<long>(tree.Lines.Select(l => l.Message));
                foreach (var line in tree.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        if (!choice.Ends && !known.Contains(choice.Next))
                        {
                            wrong.Add($"npc {tree.NpcId}: reply {choice.Reply} on line {line.Message} " +
                                      $"leads to {choice.Next}, which is not in the tree");
                        }
                    }
                }
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        /// <summary>
        /// The quests the content names outside the dialogues: those its objectives are bound for
        /// ("quest": n) and those a criterion asks about (Qa, Qf).
        /// </summary>
        private static HashSet<int> NamedOutsideTheDialogues()
        {
            var named = new HashSet<int>();
            var mention = new System.Text.RegularExpressions.Regex(@"""quest"":\s*(\d+)|\bQ[af][=!<>](\d+)");
            foreach (string file in Directory.EnumerateFiles(Paths.ContentDir, "*.json", SearchOption.AllDirectories))
            {
                if (string.Equals(System.IO.Path.GetFullPath(file), System.IO.Path.GetFullPath(Path), System.StringComparison.OrdinalIgnoreCase)) continue;
                foreach (System.Text.RegularExpressions.Match m in mention.Matches(File.ReadAllText(file)))
                    named.Add(int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value));
            }
            return named;
        }

        [Fact]
        public void Every_quest_a_reply_hands_over_is_a_real_quest_given_by_that_npc()
        {
            if (!Available) return;

            // Two mistakes in one check. A startsQuest naming a quest that does not exist hands out
            // nothing at all; one naming a quest somebody ELSE gives out is a tree built from the
            // wrong page — which is a live risk, because the site was caught serving one quest's
            // walkthrough under another quest's URL.
            //
            // A quest the catalogue names NOBODY for is a third case and it is allowed. There are
            // 155 of them, so the catalogue has no opinion to contradict, and the client's own data
            // often knows better: "Mort au rat !" has no giver, and Grobid the tavern keeper
            // declares the reply "Dire que vous avez vu l'affiche placardée dehors" — which is the
            // poster the quest starts from. Refusing that would throw away the only evidence there
            // is.
            var book = new QuestCatalogue();
            if (!book.Ready) return;
            var ofALaterClient = NamedOutsideTheDialogues();

            var wrong = new List<string>();
            foreach (var tree in Trees())
            {
                // An NPC this world does not have (the Source's, client 3.8, on the 3.6 base) is
                // checked by the world that has him: this catalogue knows neither his quests nor
                // what he gives.
                if (!KnownHere(tree.NpcId)) continue;
                foreach (var line in tree.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        foreach (int started in choice.QuestsItStarts())
                        {
                            var quest = book.Of(started);
                            // A quest of a later client (the Source's, client 3.8, on the 3.6 base):
                            // the world that has it checks the reply. A mistyped id is named nowhere else.
                            if (quest == null && ofALaterClient.Contains(started)) continue;
                            if (quest == null)
                            {
                                wrong.Add($"npc {tree.NpcId}: reply {choice.Reply} hands over quest " +
                                          $"{started}, which is not in the catalogue");
                                continue;
                            }

                            if (quest.Givers.Count == 0) continue;

                            // A giver standing on the same map is the same scene, not another quest's
                            // page: the catalogue names Volkaragnar 3922 for 2037 at his forge, while the
                            // replies that hand it over (39477, 39480) are in the template of 3923 there.
                            // And the line the quest's own step names is somebody's: 906 gives 1579 as its
                            // giver and 55946 as its line, which only the template of 1578 has.
                            bool his = quest.Givers.Any(g => g.NpcId == tree.NpcId
                                                            || (tree.MapId != 0 && g.MapId == tree.MapId))
                                       || quest.Steps.Any(step => step.DialogId != 0 && step.DialogId == line.Message);
                            if (!his)
                            {
                                wrong.Add($"npc {tree.NpcId}: reply {choice.Reply} hands over quest " +
                                          $"{started} \"{quest.Name}\", which that NPC does not give");
                            }
                        }
                    }
                }
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        [Fact]
        public void The_line_a_quest_is_handed_over_on_is_the_one_its_step_declares()
        {
            if (!Available) return;

            // The whole point of a tree. A quest step names the line it is given on, and a tree
            // that hands the quest over somewhere else means the player reaches a conversation the
            // client renders perfectly and the quest is never the one it looks like.
            var book = new QuestCatalogue();
            if (!book.Ready) return;

            // An NPC may say the same offer twice, on two ways through his conversation: Ternette
            // hands «Transporte único» over on 20808, the line the catalogue names, and on 20801,
            // the same words said straight after her welcome. So the rule is that the declared line
            // is among those that hand it over, not that it is the only one.
            var wrong = new List<string>();
            foreach (var tree in Trees())
            {
                var handedOn = new Dictionary<int, List<long>>();
                foreach (var line in tree.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        foreach (int started in choice.QuestsItStarts())
                        {
                            if (!handedOn.TryGetValue(started, out var lines))
                                handedOn[started] = lines = new List<long>();
                            lines.Add(line.Message);
                            // The old quests' declared line is the one said once it is accepted:
                            // Monabella's «Gracias por querer ayudar a una pobre cortesana» follows the
                            // reply that hands «La belle ermite» over.
                            if (choice.Next != 0) lines.Add(choice.Next);
                        }
                    }
                }

                foreach (var (questId, lines) in handedOn)
                {
                    var quest = book.Of(questId);
                    if (quest == null || quest.Steps.Count == 0) continue;
                    if (DeclaredOnAnUnauthoredBranch.Contains(questId)) continue;

                    long declared = SaidIn36.TryGetValue(questId, out long said) ? said : quest.Steps[0].DialogId;
                    // A line the NPC no longer says is the catalogue being older than the
                    // game: 3.6 hands 1629 over on Ganymed's 60411 (the tutorial capture),
                    // and the step still names 20673, which is none of his lines.
                    if (declared != 0 && !lines.Contains(declared) && !Leads(tree, declared, lines)
                        && !AcknowledgedAfterAcceptance(tree, questId, declared, lines)
                        && SaysLine(tree.NpcId, declared))
                    {
                        wrong.Add($"npc {tree.NpcId}: quest {questId} is handed over on " +
                                  $"line {string.Join(", ", lines)}, but its first step declares {declared}");
                    }
                }
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        /// <summary>
        /// Steps whose declared line is the one an older quest shared: the Forgelance devotion's
        /// step names the Twelve's 30471, while 3.6 gives the class its own, 51447 «como forjalanza
        /// no entras en esta categoría».
        /// </summary>
        // «Mazmorra veraniega» (896) names 11444, and Penelop says 11445, a line with the same text.
        // 2519 starts with reply 80838 on 59050. The step's 59060 sends the player to
        // the temple after the conversation with Mûnir (19460), inside that same step.
        // «Meanwhile, a Rebirth» (2420) names 49163, and Draconiros says 49176, a line with
        // the same text: the talk follows the reply of the guide's picture (65669 -> 49171 -> 65668
        // -> 49176), the copy the client's template files with it; 49162 and 49163 close the talk
        // of 2422 (https://www.dofuspourlesnoobs.com/entretemps-une-renaissance.html).
        // The client uses separate answers for returning the previous mission
        // and taking the next one. See the runs in classic-quest-validation.md.
        // 46679, 46753 and 39769 belong to the preceding conversations.
        private static readonly Dictionary<int, long> SaidIn36 = new()
        {
            [2467] = 51447, [896] = 11445, [2519] = 59050, [2420] = 49176,
            [2412] = 46680, [2413] = 46757, [2132] = 39746, [2091] = 55333
        };

        /// <summary>
        /// Quests whose declared line sits on a branch the tree does not author yet.
        /// </summary>
        private static readonly HashSet<int> DeclaredOnAnUnauthoredBranch = new();

        /// <summary>
        /// Whether the declared line leads, reply after reply, to one that hands the quest over:
        /// Haraquiri's offer (3053, the line the step names) asks first about the meat's quality and
        /// hands «De la viande pour la tablée d'Allister» over on the answer, 60431.
        /// </summary>
        private static bool Leads(Jondo.Unity.World.Content.NpcDialogue tree, long from, List<long> handing)
        {
            var seen = new HashSet<long>();
            var queue = new Queue<long>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                long message = queue.Dequeue();
                if (!seen.Add(message)) continue;
                if (message != from && handing.Contains(message)) return true;
                var line = tree.Line(message);
                if (line == null) continue;
                foreach (var choice in line.Choices)
                {
                    if (choice.QuestsItStarts().Any() && message != from && handing.Contains(message)) return true;
                    if (choice.Next != 0) queue.Enqueue(choice.Next);
                }
            }
            return false;
        }

        /// <summary>
        /// An old quest may name a line spoken after its acceptance and another
        /// explicitly quest-gated acknowledgment. Jano's 1847 native sequence
        /// accepts on 26949, says 26950, then reaches 26951 via reply 32374.
        /// Follow only replies gated to the quest just accepted, not unrelated
        /// branches, and keep the original test of the offer itself.
        /// </summary>
        private static bool AcknowledgedAfterAcceptance(Jondo.Unity.World.Content.NpcDialogue tree,
            int quest, long declared, List<long> handing)
        {
            var queue = new Queue<long>(handing);
            var seen = new HashSet<long>();
            while (queue.Count > 0)
            {
                long message = queue.Dequeue();
                if (!seen.Add(message)) continue;
                if (message == declared) return true;
                var line = tree.Line(message);
                if (line == null) continue;
                foreach (var choice in line.Choices)
                    if (choice.Quest == quest && !choice.AfterQuest && choice.Next != 0
                        && !choice.QuestsItStarts().Any())
                        queue.Enqueue(choice.Next);
            }
            return false;
        }

        [Fact]
        public void Acceptance_acknowledgment_can_continue_through_active_quest_lines()
        {
            var tree = new NpcDialogue
            {
                Lines = new[]
                {
                    new DialogueLine { Message = 10, Choices = new[]
                        { new DialogueChoice { Reply = 1, Quest = 1847, Next = 20 } } },
                    new DialogueLine { Message = 20, Choices = new[]
                        { new DialogueChoice { Reply = 2, Quest = 1847, Next = 30 },
                          new DialogueChoice { Reply = 3, Quest = 1847, Next = 10 } } },
                    new DialogueLine { Message = 30 }
                }
            };
            Assert.True(AcknowledgedAfterAcceptance(tree, 1847, 30, new List<long> { 10 }));
            Assert.False(AcknowledgedAfterAcceptance(tree, 1847, 99, new List<long> { 10 }));
        }

        [Theory]
        [InlineData(0, false, 0, false)]
        [InlineData(1848, false, 0, false)]
        [InlineData(1847, true, 0, false)]
        [InlineData(1847, false, 1848, false)]
        [InlineData(1847, false, 0, true)]
        public void Unrelated_or_completed_quest_branches_cannot_acknowledge_acceptance(
            int gate, bool after, int starts, bool drawsAnother)
        {
            var tree = new NpcDialogue
            {
                Lines = new[]
                {
                    new DialogueLine
                    {
                        Message = 10,
                        Choices = new[]
                        {
                            new DialogueChoice
                            {
                                Reply = 1, Quest = gate, AfterQuest = after, Next = 20,
                                StartsQuest = starts,
                                StartsQuestOneOf = drawsAnother ? new[] { 1848 } : System.Array.Empty<int>()
                            }
                        }
                    },
                    new DialogueLine { Message = 20 }
                }
            };
            Assert.False(AcknowledgedAfterAcceptance(tree, 1847, 20, new List<long> { 10 }));
        }

        /// <summary>Whether this world.db has the NPC at all (true without a world.db).</summary>
        private static bool KnownHere(int npcId)
        {
            if (!File.Exists(Paths.WorldDb)) return true;
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Paths.WorldDb};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM NpcTemplates WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", npcId);
            return command.ExecuteScalar() != null;
        }

        /// <summary>Whether the NPC's own template, in world.db, declares this line.</summary>
        private static bool SaysLine(int npcId, long message)
        {
            if (!File.Exists(Paths.WorldDb)) return true;
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Paths.WorldDb};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Data FROM NpcTemplates WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", npcId);
            if (command.ExecuteScalar() is not string data) return true;
            using var doc = System.Text.Json.JsonDocument.Parse(data);
            if (!doc.RootElement.TryGetProperty("dialogMessages", out var messages)) return true;
            foreach (var pair in messages.GetProperty("Array").EnumerateArray())
            {
                var values = pair.GetProperty("values").GetProperty("Array");
                if (values.GetArrayLength() > 0 && values[0].GetInt64() == message) return true;
            }
            return false;
        }

        [Fact]
        public void A_tree_that_carries_a_quests_line_marks_a_reply_on_it()
        {
            if (!Available) return;

            // Writing a tree TAKES A QUEST AWAY unless the tree says otherwise, and that is easy to
            // walk into. With nothing written, any reply on the line a step names hands the quest
            // over; the moment a tree exists for that NPC, NpcHandler stops asking the catalogue
            // and only a reply marked startsQuest gives anything. So a tree that carries the line
            // and marks nothing on it leaves a conversation that reads perfectly and hands over
            // nothing — and the NPC used to give the quest before the tree was written.
            var book = new QuestCatalogue();
            if (!book.Ready) return;

            var wrong = new List<string>();
            foreach (var tree in Trees())
            {
                var marked = new HashSet<int>();
                foreach (var line in tree.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        marked.UnionWith(choice.QuestsItStarts());
                    }
                }

                var carried = new HashSet<long>(tree.Lines.Select(l => l.Message));
                foreach (var quest in book.All())
                {
                    if (quest.Steps.Count == 0) continue;
                    if (!quest.Givers.Any(g => g.NpcId == tree.NpcId)) continue;

                    // Use the same hand-over as the line check above. In particular
                    // 49163 is used for 2423, while 2420 starts on 49176.
                    long declared = SaidIn36.TryGetValue(quest.Id, out long said) ? said : quest.Steps[0].DialogId;
                    if (declared == 0 || !carried.Contains(declared)) continue;
                    if (marked.Contains(quest.Id)) continue;

                    wrong.Add($"npc {tree.NpcId}: line {declared} is where quest {quest.Id} " +
                              $"\"{quest.Name}\" is handed over, and the tree carries it, but no " +
                              "reply on it says startsQuest — so nobody can take it");
                }
            }

            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        [Fact]
        public void A_reply_that_does_a_hand_over_leaves_its_item_to_the_objective()
        {
            if (!Available) return;

            // An objective that asks for an item to be handed over takes it itself, and only if it
            // is carried. A reply that also takes it takes it first, so the objective finds the bag
            // empty and stays open, with the item gone: the Minotot's «Toma la máscara» kept the
            // mask of Totankama and never counted it.
            var book = new QuestCatalogue();
            if (!book.Ready) return;

            var wrong = new List<string>();
            foreach (var tree in Trees())
            {
                foreach (var line in tree.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        if (choice.Completes == 0 || choice.Takes == 0) continue;
                        var objective = book.Objective(choice.Completes);
                        if (objective == null || !objective.ConsumesItems || objective.ItemId != choice.Takes) continue;
                        wrong.Add($"npc {tree.NpcId}: reply {choice.Reply} takes {choice.Takes}, " +
                                  $"which its objective {choice.Completes} takes itself");
                    }
                }
            }

            Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        }

        [Fact]
        public void A_reply_that_starts_a_quest_completes_its_objective_in_the_quest_that_owns_it()
        {
            if (!Available) return;

            // A reply can close the quest it is written in and hand over the next one: Pandawelo's
            // last reply in «Main dans la main» completes 16994 and starts 2201. The objective is
            // completed in the quest it belongs to, which the reply must name.
            var book = new QuestCatalogue();
            if (!book.Ready) return;

            var wrong = new List<string>();
            foreach (var tree in Trees())
            {
                foreach (var line in tree.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        if (choice.Completes == 0 || choice.StartsQuest == 0) continue;
                        var objective = book.Objective(choice.Completes);
                        int owner = objective == null ? 0 : book.Step(objective.StepId)?.QuestId ?? 0;
                        if (owner == 0 || owner == choice.StartsQuest || owner == choice.Quest) continue;
                        wrong.Add($"npc {tree.NpcId}: reply {choice.Reply} completes {choice.Completes} of quest {owner}, " +
                                  $"but names quest {choice.Quest}");
                    }
                }
            }

            Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        }

        [Fact]
        public void A_reply_is_never_both_the_way_in_and_gated_behind_the_quest()
        {
            if (!Available) return;

            // Marking the reply that STARTS a quest as belonging to it would hide it until the
            // quest was under way, and the quest could then never be started by anybody. It is the
            // one combination of the two fields that cannot mean anything.
            foreach (var tree in Trees())
            {
                foreach (var line in tree.Lines)
                {
                    foreach (var choice in line.Choices)
                    {
                        Assert.False(choice.StartsQuest != 0 && choice.Quest == choice.StartsQuest,
                            $"npc {tree.NpcId}: reply {choice.Reply} both starts quest " +
                            $"{choice.StartsQuest} and waits for it");
                    }
                }
            }
        }

        /// <summary>
        /// Zrons's hand-over in «Mas alla de la costa» (1943): reply 35622 sends him to line 29643,
        /// which was not written, so the talk closed on an empty question instead of his advice.
        /// The line is there now, and it takes the template's 35621 («Suivre son conseil»).
        /// </summary>
        [Fact]
        public void Zrons_s_hand_over_leads_to_his_advice()
        {
            if (!Available) return;

            var zrons = Trees().Where(t => t.NpcId == 4216).ToList();
            Assert.NotEmpty(zrons);
            var lines = zrons.SelectMany(t => t.Lines).ToList();
            Assert.Contains(lines, l => l.Choices.Any(c => c.Reply == 35622 && c.Next == 29643));
            var advice = lines.Single(l => l.Message == 29643);
            Assert.Equal(new long[] { 35621 }, advice.Choices.Select(c => c.Reply).ToArray());
            Assert.Contains(lines, l => l.Message == 29645);
        }
    }
}
