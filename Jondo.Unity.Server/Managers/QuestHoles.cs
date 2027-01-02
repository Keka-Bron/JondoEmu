using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// An objective left open behind others of its step that are done. Whoever fought beside a friend
    /// had Nowa beaten before talking to him («Treading on Eggshells», 1959), and Nowa, who greets by
    /// how far the quest has gone, no longer had the talk to offer: the quest could not end.
    /// </summary>
    /// <remarks>
    /// Nothing is ticked for him. The one who has the objective to give is there again and talks as
    /// he did when it was in hand (<see cref="QuestLog.RewoundTo"/>), only while nothing he says as
    /// things stand leads to it, and of his replies only those on the way to it come back.
    /// </remarks>
    internal static class QuestHoles
    {
        /// <summary>The objectives in hand with a later one of their step done already.</summary>
        internal static IEnumerable<int> LeftOpen(QuestLog log)
        {
            if (Quests.Book is not { } book) yield break;
            foreach (var run in log.Runs.Values)
            {
                if (run.Finished || run.Done.Count == 0 || book.Step(run.StepId) is not { } step) continue;
                int last = -1;
                for (int i = 0; i < step.Objectives.Count; i++) if (run.Done.Contains(step.Objectives[i].Id)) last = i;
                for (int i = 0; i < last; i++)
                {
                    int id = step.Objectives[i].Id;
                    if (!run.Done.Contains(id) && run.IncludesObjective(id) && !Quests.NotYetRevealed(id) && Quests.AppliesTo(log, id)) yield return id;
                }
            }
        }

        /// <summary>Those of them this NPC has a part in: the visit, one of his replies, or a fight one starts.</summary>
        private static IEnumerable<int> OwedBy(int npcId, QuestLog log)
            => LeftOpen(log).Where(id => Quests.Book!.Objective(id)?.NpcId == npcId || Quests.Bindings.Of(id)?.NpcId == npcId
                || NpcDialogues.AnyHasReplyFor(npcId, id)
                || Quests.Bindings.Of(id)?.Replies.Any(reply => NpcDialogues.AnyOffers(npcId, reply)) == true
                || NpcFights.Loaded.Any(fight => fight.NpcId == npcId && Wins(fight, id)));

        private static bool Wins(NpcFights.Fight fight, int objectiveId)
        {
            int monster = Quests.Book?.Objective(objectiveId)?.MonsterId ?? 0;
            var row = Quests.Bindings.Of(objectiveId);
            bool Has(int wanted) => fight.Monsters.Concat(fight.MonsterPool).Any(m => m.Monster == wanted);
            return monster != 0 ? Has(monster) : row?.Kind == QuestBindingKind.Beat && row.NamesOneOf(Has);
        }

        /// <summary>
        /// What is asked as it was when that objective was in hand: with the journal of then
        /// (<see cref="QuestLog.RewoundTo"/>) and the bag as it is, and failing that without what the quest hands
        /// over from then on. Nowa's place asks that the character has him not along (PO!19653), and whoever
        /// still had him, given after the visit that was missing, never found him there. The bag as it is goes
        /// first: another NPC may ask to be shown one of those very items (826).
        /// </summary>
        private static T? AsItWas<T>(QuestLog log, int open, Func<T?> ask) where T : class
        {
            using var then = log.RewoundTo(open);
            if (ask() is { } answer) return answer;
            int quest = Quests.Book?.Step(Quests.Book.Objective(open)?.StepId ?? 0)?.QuestId ?? 0;
            var later = NpcDialogues.HandedBy(quest).Where(one => !one.After.Any(log.ObjectiveDone)).Select(one => one.Item)
                .Where(item => Equipment.HowMany(SessionContext.Current, item) > 0).ToHashSet();
            if (later.Count == 0) return null;
            using var without = Equipment.SupposingWithout(SessionContext.Current, later);
            return ask();
        }

        private static bool HeldThen(QuestLog log, int open, Func<bool> ask) => AsItWas(log, open, () => ask() ? "yes" : null) != null;

        /// <summary>Whether a placement his later objectives hide is needed there for one left open.</summary>
        internal static bool StillWaits(Npcs.Spawn spawn, Func<bool> visible)
        {
            if (Quests.Log is not { } log) return false;
            foreach (int open in OwedBy(spawn.NpcId, log).ToList())
            {
                if (HeldThen(log, open, visible)) return true;
            }
            return false;
        }

        /// <summary>
        /// The line he opens on for an objective left open, when nothing <paramref name="greeting"/>
        /// leads to does it, and that objective.
        /// </summary>
        internal static (DialogueLine Line, int Open)? Greeting(NpcDialogue tree, DialogueLine? greeting, long mapId)
        {
            var session = SessionContext.Current;
            if (session.State.Quests is not { } log) return null;
            foreach (int open in OwedBy(tree.NpcId, log).ToList())
            {
                if (greeting != null)
                {
                    var now = greeting.Choices.Concat(DialogueResume.Elsewhere(tree, greeting, tree.NpcId).Select(one => one.Choice));
                    if (LeadsTo(session, tree, now, open, mapId, log)) continue;
                }
                // Only where he stood then: in his cell he has no password to hear.
                if (AsItWas(log, open, () => !Npcs.Of(mapId).Any(spawn => spawn.NpcId == tree.NpcId && Npcs.VisibleAsThingsStand(spawn)) ? null
                        : NpcHandler.OpeningsFor(tree).Select(one => one.Line).Append(tree.First()).OfType<DialogueLine>()
                            .FirstOrDefault(line => LeadsTo(session, tree, line.Choices, open, mapId, log))) is { } said) return (said, open);
            }
            return null;
        }

        /// <summary>
        /// The line on which he hands over a quest item he was to give in a talk the character has
        /// already had, for whoever went away before it or was not given his own: Ramane Hitoo's leather
        /// case («De vrais rats de bibliothèque»), two lines behind the visit it comes after. Only while
        /// a quest in hand asks for it and it is not carried, and when nothing he says leads to it. One he sells
        /// counts as well (Estefan Dor's kokoko oil), and so do several handed over together when one is missing.
        /// </summary>
        internal static DialogueLine? OwedGift(GameSession session, NpcDialogue tree, DialogueLine? greeting)
        {
            if (session.State.Quests is not { } log) return null;
            foreach (var line in tree.Lines)
            {
                if (line.Message == greeting?.Message) continue;
                foreach (var choice in line.Choices)
                {
                    var gifts = choice.AlsoGives.Append(choice.Gives).Append(choice.BuysItem).Where(item => item != 0).ToList();
                    var beside = choice.BuysItem != 0 && choice.Trades == 0 ? ServerMods.QuestReplyEffects.Purchase : ServerMods.QuestReplyEffects.None;
                    if (gifts.Count == 0 || choice.Objectives().Any() || choice.QuestsItStarts().Any()
                        || choice.GiftStacks.Count > 0 || choice.GivesOneOf.Count > 0 || choice.GivesKamas != 0
                        || SharedReply.Effects(choice) != beside
                        || !gifts.All(FightHandler.StaysWithWinner)) continue;
                    // Of several, or of one he sells, only one not had at all: the rest may have come from somebody else.
                    if (gifts.Count > 1 || choice.BuysItem != 0) gifts.RemoveAll(item => Equipment.HowMany(session, item) > 0);
                    if (gifts.Count == 1 && HasHis(session, log, choice.Quest, gifts[0])) continue;
                    var asking = gifts.SelectMany(item => Quests.AsksFor(session, item)).Where(one => choice.Quest == 0 || one.Quest == choice.Quest).ToList();
                    if (asking.Count == 0 || NpcHandler.ChoiceBlocker(session, choice, tree.NpcId) != null) continue;
                    if (asking.Any(one => WasOnTheWayTo(tree, line.Message, one.Quest, log))
                        && !(greeting != null && Leads(session, tree, greeting, line.Message))) return line;
                }
            }
            return null;
        }

        /// <summary>
        /// Whether he carries as many of an item as those he has been to give between them: the ransom (1738) asks
        /// for three jewels, one from each, and Shani Sings handed hers over again until he had the three.
        /// </summary>
        private static bool HasHis(GameSession session, QuestLog log, int quest, int item)
        {
            int has = Equipment.HowMany(session, item);
            if (has == 0 || quest == 0) return false;
            var handed = NpcDialogues.HandedAfter(quest, item);
            return handed.All(one => one.After != 0) && has >= handed.Where(one => log.ObjectiveDone(one.After)).Sum(one => one.Count);
        }

        /// <summary>Whether a reply that began that quest, or did an objective of it, leads to a line with nothing else left to do on the way.</summary>
        private static bool WasOnTheWayTo(NpcDialogue tree, long to, int quest, QuestLog log)
        {
            var seen = new HashSet<long>();
            var left = new Queue<long>();
            foreach (var choice in tree.Lines.SelectMany(line => line.Choices))
            {
                if (choice.Next == 0) continue;
                bool Did(IReadOnlyCollection<int> ids) => ids.Count > 0 && ids.All(log.ObjectiveDone)
                    && ids.Any(id => Quests.Book?.Step(Quests.Book.Objective(id)?.StepId ?? 0)?.QuestId == quest);
                if (choice.QuestsItStarts().Contains(quest) || Did(choice.Objectives().ToList()) || Did(Quests.Bindings.NamedBy(choice.Reply))) left.Enqueue(choice.Next);
            }
            while (left.TryDequeue(out long at))
            {
                if (at == to) return true;
                if (!seen.Add(at) || tree.Line(at) is not { } line) continue;
                foreach (var choice in line.Choices)
                    if (choice.Next != 0 && !choice.Objectives().Any(id => !log.ObjectiveDone(id))) left.Enqueue(choice.Next);
            }
            return false;
        }

        /// <summary>Whether what he says from a line on, as things stand, comes to another.</summary>
        private static bool Leads(GameSession session, NpcDialogue tree, DialogueLine from, long to)
        {
            var again = DialogueResume.SaidAgain(tree, from, tree.NpcId);
            var seen = new HashSet<long>();
            var left = new Queue<DialogueChoice>(from.Choices);
            while (left.TryDequeue(out var choice))
            {
                if (NpcHandler.ChoiceBlocker(session, choice, tree.NpcId) != null && !again.Contains(choice)) continue;
                if (choice.Next == to) return true;
                if (choice.Next != 0 && seen.Add(choice.Next) && tree.Line(choice.Next) is { } next)
                    foreach (var more in next.Choices) left.Enqueue(more);
            }
            return false;
        }

        /// <summary>
        /// Whether a reply the character is past comes back in the talk about an objective left open
        /// (<see cref="SessionState.DialogueBehind"/>): one offered then, and on the way to it.
        /// </summary>
        internal static bool Reopens(GameSession session, DialogueChoice choice, int npcId)
        {
            int open = session.State.DialogueBehind;
            if (open == 0 || session.State.Quests is not { } log || log.ObjectiveDone(open)) return false;
            long map = session.State.OpenDialogueMapId != 0 ? session.State.OpenDialogueMapId : session.MapId;
            if (NpcDialogues.For(npcId, map) is not { } tree) return false;
            return HeldThen(log, open, () => NpcHandler.Blocker(session, choice, npcId) == null && LeadsTo(session, tree, new[] { choice }, open, map, log));
        }

        /// <summary>What was asked, or what it was when the objective the open talk is about was in hand.</summary>
        internal static T? OrAsItWas<T>(Func<T?> ask) where T : class
        {
            if (ask() is { } now) return now;
            int open = SessionContext.State.DialogueBehind;
            if (open == 0 || SessionContext.State.Quests is not { } log || log.ObjectiveDone(open)) return null;
            return AsItWas(log, open, ask);
        }

        private static bool LeadsTo(GameSession session, NpcDialogue from, IEnumerable<DialogueChoice> choices, int open, long mapId, QuestLog log)
        {
            var seen = new HashSet<(int, long)>();
            var left = new Queue<(NpcDialogue Tree, DialogueChoice Choice)>(choices.Select(choice => (from, choice)));
            while (left.TryDequeue(out var here))
            {
                var (tree, choice) = here;
                bool offered = NpcHandler.Blocker(session, choice, tree.NpcId) == null;
                if (!offered && !DialogueResume.Said(choice, log)) continue;
                if (offered && (choice.Objectives().Contains(open) || Quests.Bindings.Of(open)?.Replies.Contains((int)choice.Reply) == true
                    || NpcFights.For(tree.NpcId, mapId, choice.Reply) is { } fight && Wins(fight, open))) return true;
                var next = choice.Next != 0 ? tree : choice.ThenNpc != 0 ? NpcDialogues.For(choice.ThenNpc, mapId) : null;
                long line = choice.Next != 0 ? choice.Next : choice.ThenLine != 0 ? choice.ThenLine : next?.First()?.Message ?? 0;
                if (next == null || !seen.Add((next.NpcId, line)) || next.Line(line) is not { } said) continue;
                foreach (var more in said.Choices) left.Enqueue((next, more));
            }
            return false;
        }
    }
}
