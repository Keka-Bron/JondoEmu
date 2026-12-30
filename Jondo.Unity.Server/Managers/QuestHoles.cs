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

        /// <summary>Whether a placement his later objectives hide is needed there for one left open.</summary>
        internal static bool StillWaits(Npcs.Spawn spawn, Func<bool> visible)
        {
            if (Quests.Log is not { } log) return false;
            foreach (int open in OwedBy(spawn.NpcId, log).ToList())
            {
                using var then = log.RewoundTo(open);
                if (visible()) return true;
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
                using var then = log.RewoundTo(open);
                // Only where he stood then: in his cell he has no password to hear.
                if (!Npcs.Of(mapId).Any(spawn => spawn.NpcId == tree.NpcId && Npcs.VisibleAsThingsStand(spawn))) continue;
                foreach (var line in NpcHandler.OpeningsFor(tree).Select(one => one.Line).Append(tree.First()).OfType<DialogueLine>())
                    if (LeadsTo(session, tree, line.Choices, open, mapId, log)) return (line, open);
            }
            return null;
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
            using var then = log.RewoundTo(open);
            return NpcHandler.Blocker(session, choice, npcId) == null && LeadsTo(session, tree, new[] { choice }, open, map, log);
        }

        /// <summary>What was asked, or what it was when the objective the open talk is about was in hand.</summary>
        internal static T? OrAsItWas<T>(Func<T?> ask) where T : class
        {
            if (ask() is { } now) return now;
            int open = SessionContext.State.DialogueBehind;
            if (open == 0 || SessionContext.State.Quests is not { } log || log.ObjectiveDone(open)) return null;
            using var then = log.RewoundTo(open);
            return ask();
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
