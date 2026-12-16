using System;
using System.Collections.Generic;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// Which replies a character is actually shown.
    /// </summary>
    /// <remarks>
    /// The bug this exists to stop is one anybody can see by talking to Snori Nairb: he offers all
    /// thirty-nine of his replies at once, including the ones that only make sense halfway through
    /// a quest nobody has started, and the ones that belong to two other conversations entirely.
    ///
    /// The client cannot help — it renders whatever the server sends — so the whole of the rule is
    /// here, and every one of these cases is a way of getting it wrong that would look fine:
    /// showing a quest's replies before it starts, showing a later step's replies at the first
    /// step, and hiding the reply that starts the quest, which would make it unobtainable.
    /// </remarks>
    public class DialogueFilterTests
    {
        private static DialogueLine Line(params DialogueChoice[] choices)
            => new DialogueLine { Message = 100, Choices = choices };

        /// <summary>Nobody has done anything.</summary>
        private static long[] AsNobody(DialogueLine line)
            => line.RepliesFor(_ => false, _ => false, (_, _) => false);

        [Fact]
        public void A_reply_with_no_condition_is_always_offered()
        {
            var line = Line(new DialogueChoice { Reply = 1 });
            Assert.Equal(new long[] { 1 }, AsNobody(line));
        }

        [Fact]
        public void A_reply_that_belongs_to_a_quest_is_hidden_until_it_is_under_way()
        {
            var line = Line(new DialogueChoice { Reply = 1, Quest = 55 });

            Assert.Empty(AsNobody(line));
            Assert.Equal(new long[] { 1 },
                line.RepliesFor(q => q == 55, _ => false, (_, _) => true));
        }

        [Fact]
        public void A_reply_that_belongs_to_a_step_waits_for_that_step()
        {
            // The case that matters most: a quest with five steps whose replies all showed at once
            // would let a player answer the last question before being asked the first.
            var line = Line(new DialogueChoice { Reply = 1, Quest = 55, Step = 200 });

            Assert.Empty(line.RepliesFor(q => q == 55, _ => false, (_, s) => s == 199));
            Assert.Equal(new long[] { 1 },
                line.RepliesFor(q => q == 55, _ => false, (_, s) => s == 200));
        }

        [Fact]
        public void An_after_quest_reply_waits_for_it_to_be_finished()
        {
            var line = Line(new DialogueChoice { Reply = 1, Quest = 55, AfterQuest = true });

            Assert.Empty(line.RepliesFor(q => q == 55, _ => false, (_, _) => true));
            Assert.Equal(new long[] { 1 },
                line.RepliesFor(_ => false, q => q == 55, (_, _) => false));
        }

        [Fact]
        public void Debug_identifies_missing_objectives_and_completed_target()
        {
            var choice = new DialogueChoice
            {
                Reply = 20030, Quest = 1466, AfterObjectives = new[] { 8141, 8142 },
                BeforeObjective = 8144, Completes = 8143
            };
            string? Reason(params int[] done) => DialogueLine.BlockedBy(choice,
                _ => true, _ => false, (_, _) => true, (_, objective) => Array.IndexOf(done, objective) >= 0);

            Assert.Contains("8141,8142", Reason()!);
            Assert.Contains("8142", Reason(8141)!);
            Assert.Null(Reason(8141, 8142));
            Assert.Contains("beforeObjective 8144", Reason(8141, 8142, 8144)!);
            Assert.Contains("completes 8143", Reason(8141, 8142, 8143)!);
        }

        [Fact]
        public void Debug_uses_the_same_server_filter_and_the_no_journal_fallback()
        {
            var session = GameSession.SinSocket();
            session.State.CharacterLevel = 10;
            using var context = SessionContext.Push(session);
            var choice = new DialogueChoice { Quest = 55, MinLevel = 20 };

            Assert.Null(NpcHandler.DialogueDebugBlocker(choice, 123));
            session.State.Quests = new QuestLog(new QuestCatalogue(), () => 10, () => 1);
            Assert.Contains("quest 55", NpcHandler.DialogueDebugBlocker(choice, 123)!);
            Assert.False(NpcHandler.SeLeOfrece(choice));

            var levelChoice = new DialogueChoice { MinLevel = 20 };
            Assert.Contains("minLevel 20", NpcHandler.DialogueDebugBlocker(levelChoice, 123)!);
            Assert.False(NpcHandler.SeLeOfrece(levelChoice));
            session.State.CharacterLevel = 20;
            Assert.Null(NpcHandler.DialogueDebugBlocker(levelChoice, 123));
            Assert.True(NpcHandler.SeLeOfrece(levelChoice));
        }

        [Fact]
        public void The_reply_that_starts_a_quest_is_shown_to_somebody_who_has_not_got_it()
        {
            // The one that would break everything if it were treated like `quest`. Marking the
            // reply that HANDS a quest over as belonging to that quest would hide it until the
            // quest was under way, and the quest could then never be started by anybody.
            var line = Line(new DialogueChoice { Reply = 1, StartsQuest = 55 });

            Assert.Equal(new long[] { 1 }, AsNobody(line));
        }

        [Fact]
        public void The_ones_that_do_not_apply_are_dropped_and_the_rest_keep_their_order()
        {
            var line = Line(
                new DialogueChoice { Reply = 1 },
                new DialogueChoice { Reply = 2, Quest = 55 },
                new DialogueChoice { Reply = 3, Quest = 66, Step = 300 },
                new DialogueChoice { Reply = 4, StartsQuest = 77 },
                new DialogueChoice { Reply = 5 });

            Assert.Equal(new long[] { 1, 4, 5 }, AsNobody(line));

            Assert.Equal(new long[] { 1, 2, 4, 5 },
                line.RepliesFor(q => q == 55, _ => false, (_, _) => false));

            Assert.Equal(new long[] { 1, 2, 3, 4, 5 },
                line.RepliesFor(q => q is 55 or 66, _ => false, (_, s) => s == 300));
        }

        [Fact]
        public void A_line_can_end_up_with_nothing_to_say_back()
        {
            // Allowed now. The client draws its own Leave button and the X closes the window,
            // because the server answers the kla it sends — 192 of those in the captures, and it
            // was not handled at all, which is why a reply-less NPC used to trap the player.
            var line = Line(new DialogueChoice { Reply = 1, Quest = 55 });
            Assert.Empty(AsNobody(line));
        }

        [Fact]
        public void What_a_choice_reads_as_says_what_it_is_for()
        {
            Assert.Equal("1 → 2", new DialogueChoice { Reply = 1, Next = 2 }.ToString());
            Assert.Equal("1 ✕", new DialogueChoice { Reply = 1 }.ToString());
            Assert.Equal("1 ✕ (quest 55)", new DialogueChoice { Reply = 1, Quest = 55 }.ToString());
            Assert.Equal("1 ✕ (quest 55 step 200)",
                new DialogueChoice { Reply = 1, Quest = 55, Step = 200 }.ToString());
        }
    }
}
