using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// The dialogue trees: which reply leads to which line.
    /// </summary>
    /// <remarks>
    /// This is the one piece of NPC data that cannot be checked against anything. Every other
    /// number in this project can be measured off a capture or read out of the client dump; this
    /// pairing exists nowhere but in what somebody decided, so the file is the only copy and a save
    /// that quietly drops a branch loses work nothing can rebuild.
    ///
    /// And a tree that is wrong fails in the nastiest way there is: a reply pointing at a line that
    /// is not there leaves the player looking at a window with no button that answers, on somebody
    /// else's machine, days later.
    /// </remarks>
    public class NpcDialogueContentTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(),
                                                     "jondo-dialogues-" + Guid.NewGuid().ToString("N") + ".json");

        public void Dispose()
        {
            try { File.Delete(_path); } catch (IOException) { }
        }

        private static DialogueChoice Choice(long reply, long next = 0)
            => new DialogueChoice { Reply = reply, Next = next };

        private static DialogueLine Line(long message, params DialogueChoice[] choices)
            => new DialogueLine { Message = message, Choices = choices };

        private static NpcDialogue Tree(int npc, long opening, params DialogueLine[] lines)
            => new NpcDialogue { NpcId = npc, MapId = 0, Opening = opening, Lines = lines };

        [Fact]
        public void Map_conditions_survive_saving_the_dialogue()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(331, 21163, Line(21163, new DialogueChoice { Reply = 25454, RequiresOpenElement = 523273, OtherPlayerCell = 0 })),
            });
            var tree = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 331, 0);
            Assert.Equal(523273, tree!.Line(21163)!.Choice(25454)!.RequiresOpenElement);
            Assert.Equal(0, Choice(1199).RequiresOpenElement);
            Assert.Equal(0, tree.Line(21163)!.Choice(25454)!.OtherPlayerCell);
            Assert.Equal(-1, Choice(1199).OtherPlayerCell);
        }

        [Fact]
        public void An_excess_hand_in_uses_the_entire_stack_without_changing_fixed_costs()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(6401, 48039, Line(48039,
                    new DialogueChoice { Reply = 63978, Takes = 1870, TakesStack = true },
                    new DialogueChoice { Reply = 63976, Takes = 1869 },
                    new DialogueChoice { Reply = 63949, Takes = 97, TakesCount = 10 })),
            });
            var line = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 6401, 0)!.Line(48039)!;
            var reset = line.Choice(63978)!;
            Assert.True(reset.TakesStack);
            Assert.Equal(0, reset.HandInCount(0));
            Assert.Equal(35, reset.HandInCount(35));
            Assert.Equal(1, line.Choice(63976)!.HandInCount(35));
            Assert.Equal(10, line.Choice(63949)!.HandInCount(35));
        }

        [Fact]
        public void Gate_requirement_survives_saving_the_dialogue()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(320, 1535, Line(1535, new DialogueChoice { Reply = 25439, RequiresOpenElement = 523242 })),
            });
            var tree = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 320, 0);
            Assert.Equal(523242, tree!.Line(1535)!.Choice(25439)!.RequiresOpenElement);
            Assert.Equal(0, Choice(1199).RequiresOpenElement);
        }

        [Fact]
        public void Item_on_each_plate_survives_saving_the_dialogue()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(962, 6236, Line(6236, new DialogueChoice { Reply = 5466, Cells = new[] { 10, 11, 12 }, PlateItem = 9935 })),
            });
            var tree = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 962, 0);
            var choice = tree!.Line(6236)!.Choice(5466)!;
            Assert.Equal(9935, choice.PlateItem);
            Assert.Equal(new[] { 10, 11, 12 }, choice.Cells);
            Assert.Equal(0, Choice(1199).PlateItem);
        }

        [Fact]
        public void A_passage_reference_survives_saving_the_dialogue()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(4398, 30638, Line(30638, new DialogueChoice { Reply = 36977, TeleportPassage = 806080 })),
            });
            var tree = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 4398, 0);
            Assert.Equal(806080, tree!.Line(30638)!.Choice(36977)!.TeleportPassage);
        }

        [Fact]
        public void A_reply_that_sends_the_npc_away_survives_saving()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(2293, 17255, Line(17255, new DialogueChoice { Reply = 20652, Leaves = true }, Choice(20653))),
            });
            var line = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 2293, 0)!.Line(17255)!;
            Assert.True(line.Choice(20652)!.Leaves);
            Assert.False(line.Choice(20653)!.Leaves);
        }

        [Fact]
        public void Those_who_go_with_the_npc_and_the_alteration_a_reply_puts_on_survive_saving()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(2386, 17584, Line(17584, new DialogueChoice { Reply = 21060, Leaves = true, AlsoLeaves = new[] { 2415 } })),
                Tree(2342, 60142, Line(60142, new DialogueChoice { Reply = 82556, GivesAlteration = 871 }, Choice(82557))),
            });
            var trees = NpcDialogueContent.Load(_path);
            var sacurador = NpcDialogueContent.For(trees, 2386, 0)!.Line(17584)!.Choice(21060)!;
            Assert.Equal(new[] { 2415 }, sacurador.AlsoLeaves);
            var max = NpcDialogueContent.For(trees, 2342, 0)!.Line(60142)!;
            Assert.Equal(871, max.Choice(82556)!.GivesAlteration);
            Assert.Equal(0, max.Choice(82557)!.GivesAlteration);
            Assert.Empty(max.Choice(82557)!.AlsoLeaves);
        }

        [Fact]
        public void The_spell_a_reply_teaches_survives_saving()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(4210, 1, Line(1, new DialogueChoice { Reply = 2, TeachesSpell = 9348 }, Choice(3))),
            });
            var line = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 4210, 0)!.Line(1)!;
            Assert.Equal(9348, line.Choice(2)!.TeachesSpell);
            Assert.Equal(0, line.Choice(3)!.TeachesSpell);
        }

        // ─── Round trip ───────────────────────────────────────────────────────────

        [Fact]
        public void A_reply_that_takes_alterations_writes_the_field_once()
        {
            File.WriteAllText(_path, """
                { "dialogues": [{ "npc": 1, "opening": 10, "lines": [
                    { "message": 10, "choices": [{ "reply": 20, "takesAlterations": [871, 872] }] }
                ] }] }
                """);

            var original = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 1, 0)!;
            NpcDialogueContent.Save(_path, [original]);
            var choice = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 1, 0)!.Line(10)!.Choice(20)!;

            using var saved = JsonDocument.Parse(File.ReadAllText(_path));
            var savedChoice = saved.RootElement.GetProperty("dialogues")[0]
                .GetProperty("lines")[0].GetProperty("choices")[0];
            Assert.Single(savedChoice.EnumerateObject(), field => field.NameEquals("takesAlterations"));
            Assert.Equal(new[] { 871, 872 }, choice.TakesAlterations);
            Assert.False(choice.ExtensionFields.ContainsKey("takesAlterations"));
        }

        [Fact]
        public void A_reply_that_rearms_a_trail_keeps_it_and_is_not_an_extension_field()
        {
            // Ave Centura's «It seems you took too long» (25043) starts the White Shadow's trail over
            // for «Follow the trace» (11700). An unknown field would fall into the extension fields,
            // which the reply handler reads as a trade.
            File.WriteAllText(_path, """
                { "dialogues": [{ "npc": 1, "opening": 10, "lines": [
                    { "message": 10, "choices": [{ "reply": 20, "rearms": 11700 }] }
                ] }] }
                """);

            var original = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 1, 0)!;
            NpcDialogueContent.Save(_path, [original]);
            var choice = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 1, 0)!.Line(10)!.Choice(20)!;

            Assert.Equal(11700, choice.Rearms);
            Assert.Empty(choice.ExtensionFields);
        }

        [Fact]
        public void Extension_fields_round_trip_without_loading_a_package()
        {
            File.WriteAllText(_path, """
                { "dialogues": [{ "npc": 1, "opening": 10, "lines": [
                    { "message": 10, "choices": [{ "reply": 20, "extensionPrice": 7,
                        "extensionMetadata": { "rule": "example" }, "trade": 8, "tradeCount": 2 }] }
                ] }] }
                """);

            var original = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 1, 0)!;
            NpcDialogueContent.Save(_path, [original]);
            var choice = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 1, 0)!.Line(10)!.Choice(20)!;

            Assert.Equal(7, choice.ExtensionFields["extensionPrice"].GetInt32());
            Assert.Equal("example", choice.ExtensionFields["extensionMetadata"].GetProperty("rule").GetString());
            Assert.Equal(2, choice.ExtensionFields.Count);
            Assert.Equal(8, choice.Trades);
            Assert.Equal(2, choice.TradeCount);
        }

        [Fact]
        public void A_tree_survives_being_written_and_read()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(1088, 3312,
                     Line(3312, Choice(6016, 6047), Choice(7846)),
                     Line(6047, Choice(7846))),
            });

            var store = NpcDialogueContent.Load(_path);
            var tree = NpcDialogueContent.For(store, 1088, 241438721);

            Assert.NotNull(tree);
            Assert.Equal(3312, tree!.Opening);
            Assert.Equal(2, tree.Lines.Count);

            var first = tree.Line(3312);
            Assert.NotNull(first);
            Assert.Equal(2, first!.Choices.Count);
            Assert.Equal(6047, first.Choice(6016)!.Next);
            Assert.True(first.Choice(7846)!.Ends);
        }

        [Fact]
        public void A_reply_that_ends_the_conversation_writes_no_destination()
        {
            NpcDialogueContent.Save(_path, new[] { Tree(1, 10, Line(10, Choice(20))) });

            // The key, not the word: the file's own header explains what "next" means, so looking
            // for the bare word finds the documentation and passes for the wrong reason.
            Assert.DoesNotContain("\"next\":", File.ReadAllText(_path));
        }

        /// <summary>
        /// The opening line matters and is not the same as the first one in the list: an editor
        /// that adds lines in the order somebody clicked them would otherwise silently reorder the
        /// conversation.
        /// </summary>
        [Fact]
        public void The_opening_line_is_kept_even_when_it_is_not_the_first()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(1, 20, Line(10, Choice(1)), Line(20, Choice(2))),
            });

            var tree = NpcDialogueContent.For(NpcDialogueContent.Load(_path), 1, 0);

            Assert.Equal(20, tree!.Opening);
            Assert.Equal(20, tree.First()!.Message);
        }

        [Fact]
        public void With_no_opening_written_it_starts_on_the_first_line()
        {
            var tree = new NpcDialogue
            {
                NpcId = 1,
                Lines = new[] { Line(10, Choice(1)), Line(20, Choice(2)) },
            };

            Assert.Equal(10, tree.First()!.Message);
        }

        // ─── One NPC, two places ──────────────────────────────────────────────────

        /// <summary>
        /// The opening line is per map — the same character in two places has no reason to say the
        /// same thing, and the real game does not make it. A conversation written for a map beats
        /// the one written for everywhere.
        /// </summary>
        [Fact]
        public void A_dialogue_for_one_map_beats_the_one_for_all_of_them()
        {
            NpcDialogueContent.Save(_path, new[]
            {
                Tree(1088, 10, Line(10, Choice(1))),
                new NpcDialogue
                {
                    NpcId = 1088, MapId = 241438721, Opening = 99,
                    Lines = new[] { Line(99, Choice(2)) },
                },
            });

            var store = NpcDialogueContent.Load(_path);

            Assert.Equal(99, NpcDialogueContent.For(store, 1088, 241438721)!.Opening);
            Assert.Equal(10, NpcDialogueContent.For(store, 1088, 555)!.Opening);
        }

        [Fact]
        public void An_npc_with_nothing_written_has_no_dialogue()
            => Assert.Null(NpcDialogueContent.For(NpcDialogueContent.Load(_path), 4242, 0));

        // ─── What the file has to survive ─────────────────────────────────────────

        [Fact]
        public void The_order_does_not_depend_on_the_order_they_were_added()
        {
            var one = new[] { Tree(30, 1, Line(1, Choice(9))), Tree(10, 1, Line(1, Choice(9))) };
            var other = new[] { Tree(10, 1, Line(1, Choice(9))), Tree(30, 1, Line(1, Choice(9))) };

            NpcDialogueContent.Save(_path, one);
            string first = File.ReadAllText(_path);
            NpcDialogueContent.Save(_path, other);

            Assert.Equal(first, File.ReadAllText(_path));
        }

        [Fact]
        public void Saving_leaves_no_half_written_file_behind()
        {
            NpcDialogueContent.Save(_path, new[] { Tree(1, 10, Line(10, Choice(1))) });

            Assert.True(File.Exists(_path));
            Assert.False(File.Exists(_path + ".writing"));
        }

        [Fact]
        public void A_broken_file_is_reported_rather_than_thrown()
        {
            File.WriteAllText(_path, "{ not json at all");

            string complaint = "";
            var store = NpcDialogueContent.Load(_path, message => complaint = message);

            Assert.Equal(0, store.Count);
            Assert.Contains("unreadable", complaint);
        }

        [Fact]
        public void A_line_with_no_message_is_skipped_and_said_out_loud()
        {
            File.WriteAllText(_path,
                "{ \"dialogues\": [ { \"npc\": 1, \"lines\": [ { \"choices\": [] }, " +
                "{ \"message\": 10, \"choices\": [ { \"reply\": 5 } ] } ] } ] }");

            var complaints = new List<string>();
            var store = NpcDialogueContent.Load(_path, complaints.Add);

            var tree = NpcDialogueContent.For(store, 1, 0);
            Assert.Single(tree!.Lines);
            Assert.Single(complaints);
        }

        [Fact]
        public void A_removed_dialogue_stays_removed()
        {
            File.WriteAllText(_path, "{ \"dialogues\": [ { \"npc\": 1088, \"remove\": true } ] }");

            var store = NpcDialogueContent.Load(_path);

            Assert.Equal(0, store.Count);
            Assert.Equal(1, store.ErasedCount);
        }

        // ─── Complaining before it reaches a player ───────────────────────────────

        [Fact]
        public void A_correct_tree_has_nothing_wrong_with_it()
        {
            var wrong = NpcDialogueContent.Complaints(
                Tree(1, 10, Line(10, Choice(1, 20)), Line(20, Choice(2))));

            Assert.Empty(wrong);
        }

        /// <summary>
        /// The one that matters. A reply aiming at a line that is not there leaves the player
        /// looking at a window that never closes.
        /// </summary>
        [Fact]
        public void A_reply_leading_nowhere_is_caught()
        {
            var wrong = NpcDialogueContent.Complaints(Tree(1, 10, Line(10, Choice(1, 999))));

            Assert.Contains(wrong, complaint => complaint.Contains("999"));
        }

        /// <summary>
        /// A line with no replies used to be a complaint, and is not one any more.
        /// </summary>
        /// <remarks>
        /// The reason it was one has gone away. With an empty list the client draws its own Leave
        /// button and that button does not answer back — but the X does, with <c>kla</c>, and the
        /// server did not use to handle it: the opcode was not even declared, so the packet fell
        /// into the unknown branch and nothing was sent back. That is why the angry Bontarian, who
        /// has one message and zero replies, used to trap the player in the conversation.
        ///
        /// <c>kla</c> is answered now, so a line with nothing to say back is a dead end somebody
        /// can still walk out of. The test is kept rather than deleted because the old rule had a
        /// good reason and somebody will want to know why it stopped applying.
        /// </remarks>
        [Fact]
        public void A_line_with_no_replies_is_no_longer_a_complaint()
        {
            var wrong = NpcDialogueContent.Complaints(Tree(1, 10, Line(10)));

            Assert.DoesNotContain(wrong, complaint => complaint.Contains("close the window"));
        }

        [Fact]
        public void Opening_on_a_line_that_is_not_there_is_caught()
        {
            var wrong = NpcDialogueContent.Complaints(Tree(1, 77, Line(10, Choice(1))));

            Assert.Contains(wrong, complaint => complaint.Contains("77"));
        }

        [Fact]
        public void The_same_message_twice_is_caught()
        {
            var wrong = NpcDialogueContent.Complaints(
                Tree(1, 10, Line(10, Choice(1)), Line(10, Choice(2))));

            Assert.Contains(wrong, complaint => complaint.Contains("twice"));
        }

        [Fact]
        public void The_same_reply_twice_under_one_line_is_caught()
        {
            var wrong = NpcDialogueContent.Complaints(Tree(1, 10, Line(10, Choice(1), Choice(1))));

            Assert.Contains(wrong, complaint => complaint.Contains("twice"));
        }

        /// <summary>
        /// A conversation that loops back on itself is fine and is not a complaint: walking away is
        /// always possible because every line has to offer a reply that ends it.
        /// </summary>
        [Fact]
        public void A_loop_is_allowed()
        {
            var wrong = NpcDialogueContent.Complaints(
                Tree(1, 10,
                     Line(10, Choice(1, 20), Choice(9)),
                     Line(20, Choice(2, 10), Choice(9))));

            Assert.Empty(wrong);
        }
    }
}
