using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// A conversation left half way. A talk often does two things one after another: a reply ends one
    /// objective and the line it leads to holds the reply of the next one, or the one that hands over
    /// the following quest. The first reply goes once its objective is done, so whoever closed the
    /// window between the two, or lost the connection there, never got back to the second.
    /// </summary>
    /// <remarks>
    /// The reply already said is offered again while nothing else leads from here to what is left, and
    /// saying it again only goes on to its next line: nothing is given, taken or marked twice.
    /// </remarks>
    internal static class DialogueResume
    {
        private static readonly Regex Before = new(@"(Qo<|Qo=|Qa!|Qf!)(\d+)", RegexOptions.Compiled);
        private static readonly Regex Named = new(@"(Q[afo])[=!<>](\d+)", RegexOptions.Compiled);

        /// <summary>
        /// What an NPC has to say about other quests when the greeting of one covers it. He is greeted
        /// with one line at a time, so an opening written for one quest -- «after 575», for good -- left
        /// without their replies all the other quests he has a part in: Eric Azaraille stopped
        /// answering eight of them to whoever had gathered his flowers.
        /// </summary>
        /// <returns>The replies of his other openings, and of his plain greeting, that do something
        /// for a quest the greeting shown is not about and that nothing leads to from it.</returns>
        public static IReadOnlyList<(DialogueLine Line, DialogueChoice Choice)> Elsewhere(NpcDialogue tree, DialogueLine shown, int npcId)
        {
            var log = SessionContext.State.Quests;
            var openings = log == null ? Array.Empty<(DialogueOpening Opening, DialogueLine Line)>() : NpcHandler.OpeningsFor(tree);
            if (openings.Count == 0 || openings[0].Line.Message != shown.Message) return Array.Empty<(DialogueLine, DialogueChoice)>();
            var about = About(openings[0].Opening);
            if (about.Count == 0) return Array.Empty<(DialogueLine, DialogueChoice)>();

            var covered = Reached(tree, shown.Choices, npcId, log!).SelectMany(choice => Does(choice, log!)).ToHashSet();
            var found = new List<(DialogueLine, DialogueChoice)>();
            foreach (var line in openings.Skip(1).Select(one => one.Line).Append(tree.First()).OfType<DialogueLine>().DistinctBy(one => one.Message))
            {
                if (line.Message == shown.Message) continue;
                foreach (var choice in line.Choices)
                {
                    if (!Offered(choice, npcId) || shown.Choices.Any(other => other.Reply == choice.Reply)) continue;
                    var does = Reached(tree, new[] { choice }, npcId, log!).SelectMany(one => Does(one, log!)).ToHashSet();
                    if (!does.Any(one => !about.Contains(one.Quest) && !covered.Contains(one))) continue;
                    covered.UnionWith(does);
                    found.Add((line, choice));
                }
            }
            return found;
        }

        /// <summary>Puts the talk on the line a reply on screen belongs to, when it is one of <see cref="Elsewhere"/>.</summary>
        public static void GoToItsLine(SessionState state, long reply)
        {
            if (!state.LastNpcReplies.Contains(reply) || NpcDialogues.For(state.OpenDialogueNpcId, state.OpenDialogueMapId) is not { } tree
                || tree.Line(state.OpenDialogueMessage) is not { } shown || shown.Choices.Any(choice => choice.Reply == reply)) return;
            foreach (var (line, choice) in Elsewhere(tree, shown, state.OpenDialogueNpcId))
                if (choice.Reply == reply) { state.OpenDialogueMessage = line.Message; return; }
        }

        private static HashSet<int> About(DialogueOpening opening)
        {
            var quests = new HashSet<int> { opening.Quest, opening.After, opening.Before, opening.CanStart };
            foreach (Match named in Named.Matches(opening.Criterion))
            {
                int id = int.Parse(named.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                quests.Add(named.Groups[1].Value == "Qo" ? QuestOf(id) : id);
            }
            quests.Remove(0);
            return quests;
        }

        private static int QuestOf(int objective) => Quests.Book?.Step(Quests.Book.Objective(objective)?.StepId ?? 0)?.QuestId ?? 0;

        /// <summary>Some replies and all they lead to in the same talk, of those offered.</summary>
        private static IEnumerable<DialogueChoice> Reached(NpcDialogue tree, IEnumerable<DialogueChoice> from, int npcId, Jondo.Unity.World.Quests.QuestLog log)
        {
            var seen = new HashSet<long>();
            var left = new Queue<DialogueChoice>(from);
            while (left.TryDequeue(out var choice))
            {
                if (!Offered(choice, npcId) && !Said(choice, log)) continue;
                yield return choice;
                if (choice.Next != 0 && seen.Add(choice.Next) && tree.Line(choice.Next) is { } line)
                    foreach (var next in line.Choices) left.Enqueue(next);
            }
        }

        /// <summary>The objectives in hand a reply does and the quests it hands over now, each with its quest.</summary>
        internal static IEnumerable<(int Quest, int Objective)> Does(DialogueChoice choice, Jondo.Unity.World.Quests.QuestLog log)
        {
            foreach (int quest in choice.QuestsItStarts()) if (Quests.MayTake(quest)) yield return (quest, 0);
            foreach (var run in log.Runs.Values)
            {
                if (run.Finished || Quests.Book?.Step(run.StepId) is not { } step) continue;
                foreach (var objective in step.Objectives)
                    if (!run.Done.Contains(objective.Id)
                        && (choice.Objectives().Contains(objective.Id) || Quests.Bindings.Of(objective.Id)?.Replies.Contains((int)choice.Reply) == true))
                        yield return (run.QuestId, objective.Id);
            }
        }

        /// <summary>
        /// The quests a talk with an NPC can hand over as things stand: from the line he greets this character
        /// with, through the replies the talk itself would offer, or offer again. Each reply is asked what the
        /// talk asks it, so the mark over his head (<see cref="Quests.OfferedRightNowBy"/>) goes by the same
        /// rule: 628 of the 1,963 replies that hand a quest over have a condition of their own, and the mark
        /// stood there whatever it said.
        /// </summary>
        public static HashSet<int> HandsOver(NpcDialogue tree, int npcId, long mapId)
        {
            var quests = new HashSet<int>();
            if (SessionContext.State.Quests is not { } log || NpcHandler.OpeningFor(tree) is not { } greeting) return quests;
            greeting = TalksLeft.LineFor(SessionContext.Current, tree, greeting, mapId) ?? greeting;

            var seen = new HashSet<(int, long)> { (npcId, greeting.Message) };
            var left = new Queue<(NpcDialogue Tree, int Npc, DialogueChoice Choice)>(
                greeting.Choices.Concat(Elsewhere(tree, greeting, npcId).Select(one => one.Choice)).Select(choice => (tree, npcId, choice)));
            while (left.TryDequeue(out var said))
            {
                bool offered = NpcHandler.ChoiceBlocker(SessionContext.Current, said.Choice, said.Npc, anywhere: true) == null;
                if (offered) quests.UnionWith(said.Choice.QuestsItStarts());
                else if (!Said(said.Choice, log)) continue;
                if (After(said.Tree, said.Npc, said.Choice) is not { } next || !seen.Add((next.Npc, next.Line))) continue;
                foreach (var choice in next.Tree.Line(next.Line)?.Choices ?? []) left.Enqueue((next.Tree, next.Npc, choice));
            }
            return quests;
        }

        /// <summary>The replies of a line the character has already said and needs to say again to go on.</summary>
        public static IReadOnlyList<DialogueChoice> SaidAgain(NpcDialogue tree, DialogueLine line, int npcId)
        {
            var log = SessionContext.State.Quests;
            if (log == null || !line.Choices.Any(choice => Said(choice, log) && !Offered(choice, npcId))) return Array.Empty<DialogueChoice>();

            // The ways from this line, those with nothing said again first: what they do needs no second way.
            var again = new List<DialogueChoice>();
            var covered = new HashSet<(int, int)>();
            var seen = new HashSet<long>();
            var open = new LinkedList<(NpcDialogue Tree, int Npc, long Line, DialogueChoice? First)>();
            open.AddLast((tree, npcId, line.Message, null));
            while (open.First is { } node)
            {
                open.RemoveFirst();
                var (spoken, npc, at, first) = node.Value;
                if (!seen.Add(at) || spoken.Line(at) is not { } here) continue;
                foreach (var choice in here.Choices)
                {
                    bool offered = Offered(choice, npc);
                    if (offered && first == null) covered.UnionWith(Does(choice, log));
                    else if (offered && !again.Contains(first!) && Does(choice, log).Any(one => !covered.Contains(one))) again.Add(first!);
                    if (After(spoken, npc, choice) is not { } next) continue;
                    if (offered) open.AddFirst((next.Tree, next.Npc, next.Line, first));
                    else if (Said(choice, log)) open.AddLast((next.Tree, next.Npc, next.Line, first ?? (at == line.Message ? choice : null)));
                }
            }
            return again;
        }

        /// <summary>Where a reply leads: to another line of the same talk, or to another NPC who comes in and goes on with it.</summary>
        private static (NpcDialogue Tree, int Npc, long Line)? After(NpcDialogue tree, int npc, DialogueChoice choice)
        {
            if (choice.Next != 0) return (tree, npc, choice.Next);
            if (choice.ThenNpc == 0 || NpcDialogues.For(choice.ThenNpc, SessionContext.State.MapAsked) is not { } other) return null;
            long line = choice.ThenLine != 0 ? choice.ThenLine : NpcHandler.OpeningFor(other)?.Message ?? 0;
            return line == 0 ? null : (other, choice.ThenNpc, line);
        }

        private static bool Offered(DialogueChoice choice, int npcId) => NpcHandler.ChoiceBlocker(SessionContext.Current, choice, npcId) == null;

        /// <summary>
        /// Whether a reply has been said already: what it does is done, or what it comes before has
        /// come. A reply that waits for anything else has not, whatever the rest of it says.
        /// </summary>
        internal static bool Said(DialogueChoice choice, Jondo.Unity.World.Quests.QuestLog log)
        {
            if ((choice.Next == 0 && choice.ThenNpc == 0) || choice.AfterQuest) return false;
            bool Under(int quest) => log.Active(quest) || log.Finished(quest);
            if (choice.Quest != 0 && !Under(choice.Quest)) return false;
            if (choice.Quest != 0 && log.Finished(choice.Quest)) return true;
            if (choice.BeforeObjective != 0 && log.ObjectiveDone(choice.BeforeObjective)) return true;
            if (choice.BeforeQuest != 0 && Under(choice.BeforeQuest)) return true;
            if (choice.Objectives().Any() && choice.Objectives().All(log.ObjectiveDone)) return true;
            if (choice.QuestsItStarts().Any() && choice.QuestsItStarts().All(Under)) return true;
            foreach (Match past in Before.Matches(choice.Criterion))
            {
                int id = int.Parse(past.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (past.Groups[1].Value switch { "Qo<" or "Qo=" => log.ObjectiveDone(id), "Qa!" => log.Active(id), _ => log.Finished(id) }) return true;
            }
            return false;
        }
    }
}
