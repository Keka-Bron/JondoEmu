using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The companions a conversation has moved on with whoever leads it, and what its replies have
    /// handed them already. One for each conversation, kept when another NPC comes in to go on with it.
    /// </summary>
    internal sealed class TalkFollowing
    {
        internal HashSet<long> Companions { get; } = new();
        internal HashSet<(long Companion, int Npc, long Line, long Reply)> Settled { get; } = new();
    }

    /// <summary>
    /// A reply said by whoever leads the group, for the companions who are where he is in the quest:
    /// each of them hands over his own items and is given his own.
    /// </summary>
    /// <remarks>
    /// Only what moves a quest on is shared, and only with a companion the NPC would offer the very
    /// same reply. What costs kamas, trades by quality, leaves a mark or takes the character somewhere
    /// of his own stays with the one who said it. A reply with no objective is shared with those the
    /// talk has just moved on, once each, or when all it gives is what their quest is asking them for:
    /// a trade or a present anybody can repeat belongs to neither.
    /// </remarks>
    internal sealed class SharedReply
    {
        private readonly GameSession _leader;
        private readonly int _npc;
        private readonly long _line;
        private readonly HashSet<long> _accepted = new();
        private readonly HashSet<long> _paid = new();
        private readonly HashSet<long> _given = new();

        internal SharedReply(GameSession leader, int npc, DialogueChoice choice)
        {
            _leader = leader;
            _npc = npc;
            _line = leader.State.OpenDialogueMessage;
            Choice = choice;
            Talk = leader.State.TalkFollowing;
        }

        /// <summary>The reply, or its copy with the quest it has drawn.</summary>
        internal DialogueChoice Choice { get; set; }

        internal TalkFollowing Talk { get; }

        internal static QuestReplyEffects Effects(DialogueChoice choice)
        {
            var effects = QuestReplyEffects.None;
            if (choice.BuysItem != 0 || choice.BuysPrice != 0 || choice.Trades != 0) effects |= QuestReplyEffects.Purchase;
            if (choice.Takes != 0 || choice.TakesAll.Count != 0) effects |= QuestReplyEffects.RemovesItems;
            if (choice.QualityTrade != null) effects |= QuestReplyEffects.QualityTrade;
            if (choice.Marks != 0 || choice.Unmarks.Count != 0) effects |= QuestReplyEffects.Marks;
            if (choice.Door.Length != 0) effects |= QuestReplyEffects.DungeonDoor;
            if (choice.ReturnsHome) effects |= QuestReplyEffects.ReturnsHome;
            if (choice.PhantomPhoenix != 0 || choice.Dies) effects |= QuestReplyEffects.Phoenix;
            if (choice.GivesMutation != 0 || choice.EndsMutation) effects |= QuestReplyEffects.Mutation;
            return effects;
        }

        private bool Allowed(Func<bool> offered)
            => QuestSharing.Policy?.CanShareQuestReply(_npc, Effects(Choice), offered) == true;

        /// <summary>
        /// Whether the reply is this companion's to say too. Once it has done something for him it
        /// stays his until it is over: what it takes, or an objective it does, hides it from him.
        /// </summary>
        internal bool Follows(GameSession companion)
            => _accepted.Contains(companion.CharacterId) || Allowed(() => NpcHandler.ChoiceBlocker(companion, Choice, _npc) == null);

        /// <summary>What the reply itself takes: «takes» and «takesAll».</summary>
        private IEnumerable<(int Item, int Count)> Takes()
        {
            if (Choice.Takes != 0) yield return (Choice.Takes, Choice.TakesCount);
            foreach (int item in Choice.TakesAll) yield return (item, Choice.TakesCount);
        }

        /// <summary>
        /// Before anything is taken from the leader: what the companions at his step lack, out of the
        /// team's bags. False when the team has not enough for all of them, and then nobody hands
        /// anything over (<see cref="IQuestSharingPolicy.PoolQuestItemsAsync"/>).
        /// </summary>
        internal async Task<bool> PoolAsync()
        {
            if (QuestSharing.Policy == null || _leader.State.Quests is not { } log || Quests.Book is not { } book) return true;
            var steps = new List<(int Quest, int Step, int Objective)>();
            var wants = Takes().ToList();
            foreach (int id in Choice.Objectives())
            {
                if (book.Objective(id) is not { } objective || book.Step(objective.StepId) is not { } step || !InHand(log, step.QuestId, step.Id, id)) continue;
                int asked = objective.ConsumesItems ? Quests.DeliveryItem(_leader, objective) : 0;
                // Of a hand-over by parts, those he can do now.
                if (Choice.Partial && asked != 0 && Equipment.HowMany(_leader, asked) < objective.ItemCount) continue;
                steps.Add((step.QuestId, step.Id, id));
                if (asked != 0) wants.Add((asked, objective.ItemCount));
            }
            foreach (var (binding, step) in Quests.BoundToReply(_leader, Choice.Reply, _npc))
            {
                if (steps.Any(one => one.Objective == binding.ObjectiveId)) continue;
                steps.Add((binding.QuestId, step, binding.ObjectiveId));
                if (binding.SpendsRequired) wants.AddRange(binding.Requires);
            }
            var total = wants.GroupBy(want => want.Item).ToDictionary(same => same.Key, same => same.Sum(want => want.Count));
            // A reply that does no objective holds nobody back, and one the leader cannot pay goes as it goes without companions.
            if (steps.Count == 0 || total.Count == 0 || total.Any(want => Equipment.HowMany(_leader, want.Key) < want.Value)) return true;

            return await QuestSharing.PoolQuestItemsAsync(_leader, total.Select(want => (want.Key, want.Value)), companion =>
            {
                if (companion.State.Quests is not { } his || !steps.All(one => InHand(his, one.Quest, one.Step, one.Objective))) return false;
                using var supposed = Equipment.Supposing(companion, total);
                return Follows(companion);
            });
        }

        private static bool InHand(QuestLog log, int quest, int step, int objective)
            => log.Run(quest) is { Finished: false } run && run.StepId == step && !run.Done.Contains(objective) && Quests.AppliesTo(log, objective);

        /// <summary>Whether a companion carries his own share: what the reply takes, and what the objective does.</summary>
        internal bool CanPay(GameSession companion, QuestObjective? objective = null) => Missing(companion, objective) == null;

        private LagCause? Missing(GameSession companion, QuestObjective? objective)
        {
            var wants = _paid.Contains(companion.CharacterId) ? new List<(int Item, int Count)>() : Takes().ToList();
            if (objective is { ItemId: not 0 }) wants.Add((Quests.DeliveryItem(companion, objective), Math.Max(1, objective.ItemCount)));
            foreach (var want in wants.GroupBy(one => one.Item))
            {
                int lacking = want.Sum(one => one.Count) - Equipment.HowMany(companion, want.Key);
                if (lacking > 0) return new LagCause(QuestLagReason.MissingItems, want.Key, lacking);
            }
            return null;
        }

        /// <summary>The reply has moved this companion on: he hands over what it takes, his own, once.</summary>
        internal async Task MovedOnAsync(GameSession companion)
        {
            long id = companion.CharacterId;
            _accepted.Add(id);
            Talk.Companions.Add(id);
            if (!_paid.Add(id)) return;
            if (Choice.Takes != 0) await NpcHandler.TakeFromReplyAsync(companion, Choice);
            if (Choice.TakesAll.Count > 0) await NpcHandler.TakeAllAsync(companion, Choice);
        }

        /// <summary>And is given what it gives, once.</summary>
        internal async Task GiveAsync(GameSession companion)
        {
            if (!_given.Add(companion.CharacterId)) return;
            Talk.Settled.Add((companion.CharacterId, _npc, _line, Choice.Reply));
            await NpcHandler.GiveFromReplyAsync(companion, Choice);
        }

        /// <summary>
        /// What the leader has been given, or has handed over, by a reply that does no objective of its
        /// own: a present two lines after the one that did it, or the shown parchment kept at last.
        /// </summary>
        internal Task ShareTheRestAsync()
            => QuestSharing.ShareQuestActionAsync(_leader, async companion =>
            {
                long id = companion.CharacterId;
                if (_given.Contains(id) || Talk.Settled.Contains((id, _npc, _line, Choice.Reply))) return;
                if (!Talk.Companions.Contains(id) && !IsAskedForIt(companion)) return;
                if (!Follows(companion) || !CanPay(companion)) return;
                await MovedOnAsync(companion);
                await GiveAsync(companion);
            });

        /// <summary>
        /// Whether all the reply gives is what a quest asks this companion for and he does not carry,
        /// at the same step of it as the leader.
        /// </summary>
        private bool IsAskedForIt(GameSession companion)
        {
            if (Choice.GivesKamas != 0 || Choice.GivesOneOf.Count > 0 || (Choice.Quest == 0 && Takes().Any())) return false;
            var gifts = (Choice.Gives != 0 ? new[] { Choice.Gives } : Array.Empty<int>())
                .Concat(Choice.AlsoGives).Concat(Choice.GiftStacks.Select(one => one.Item)).ToList();
            return gifts.Count > 0 && gifts.All(gift => Quests.AsksFor(companion, gift)
                .Any(asking => (Choice.Quest == 0 || asking.Quest == Choice.Quest)
                    && _leader.State.Quests?.Run(asking.Quest) is { Finished: false } run && run.StepId == asking.Step));
        }

        /// <summary>Why the reply left a companion behind; null when it is where his quest stands.</summary>
        internal LagCause? Why(GameSession companion, QuestObjective? objective)
        {
            // An NPC he does not see yet is a matter of how far he has come, not of what the reply does.
            if (Quests.CanShareNpc(_npc) && !Allowed(() => true)) return new LagCause(QuestLagReason.NotShared);
            if (objective != null && Quests.Book?.Step(objective.StepId) is { } step
                && !Quests.SharedObjective(step.QuestId, step.Id, objective.Id, out _)) return null;
            return Missing(companion, objective);
        }
    }
}
