using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using QuestObjective = Jondo.Unity.World.Quests.QuestObjective;

namespace Jondo.Unity.Replay.Tests
{
    /// <summary>
    /// A step done out of its order: an objective left open while later ones of the same step are
    /// ticked, as a member of a group had who beat Nowa before talking to him («Treading on
    /// Eggshells», 1959). The one left open has to be playable still.
    /// </summary>
    internal sealed partial class QuestReplay
    {
        /// <param name="Done">What was ticked ahead of <paramref name="Open"/>, in the step's order.</param>
        public sealed record Hole(int Quest, int Step, int Open, IReadOnlyList<int> Done, How Before, How? After, string Trouble)
        {
            public string Key => $"{Quest} {Open} after {string.Join(",", Done)}";
        }

        /// <summary>
        /// The objectives a character can have ticked while <paramref name="open"/> is not: a later
        /// one waits for whatever its row names and, when no row of its own closes it, for any earlier
        /// one that is neither a visit nor, for a fight, another fight. The widest order there has ever
        /// been here, so the characters of an older version are covered too.
        /// </summary>
        internal static List<int> Ahead(QuestStep step, QuestRun run, QuestObjective open)
        {
            var objectives = step.Objectives.Where(o => run.IncludesObjective(o.Id)).ToList();
            var done = objectives.TakeWhile(o => o.Id != open.Id).Select(o => o.Id).ToHashSet();
            var ahead = new List<int>();
            foreach (var objective in objectives.SkipWhile(o => o.Id != open.Id).Skip(1))
            {
                var row = QuestEngine.Bindings.Of(objective.Id);
                if (row != null && row.AfterObjectives.Any(before => step.Objectives.Any(o => o.Id == before) && !done.Contains(before))) continue;
                // A reply's row waits like a talk: its conversation asks for what comes before it.
                bool closesItself = row != null && row.Kind is not (QuestBindingKind.Order or QuestBindingKind.Objectives
                    or QuestBindingKind.Quests or QuestBindingKind.Lineage or QuestBindingKind.Reply);
                bool waits = !closesItself && objectives.TakeWhile(o => o.Id != objective.Id).Any(before => !done.Contains(before.Id)
                    && !(row?.AnyOrder == true && QuestEngine.Bindings.Of(before.Id)?.AnyOrder == true)
                    && (objective.TypeId == QuestCatalogue.GoBackToSee
                        || before.TypeId != QuestCatalogue.GoToSee && !(before.MonsterId != 0 && objective.MonsterId != 0)));
                if (waits || HandedOverWith(open.Id, objective.Id)) continue;
                done.Add(objective.Id);
                ahead.Add(objective.Id);
            }
            return ahead;
        }

        /// <summary>Whether one reply does both at once, or neither: three tokens shown together.</summary>
        private static bool HandedOverWith(int one, int other)
            => RepliesFor(one).Any(way => way.Choice.CompletesAll.Contains(one) && way.Choice.CompletesAll.Contains(other) && !way.Choice.Partial);

        /// <summary>Every objective of a quest that can no longer be played once later ones of its step are done.</summary>
        /// <param name="everyOrder">Each way of getting there, and not only the first one ahead and all of them.</param>
        public static async Task<List<Hole>> HolesAsync(int questId, long character, bool everyOrder)
        {
            var found = new List<Hole>();
            var quest = Book.Of(questId)!;
            foreach (var step in quest.Steps)
                foreach (var open in step.Objectives)
                {
                    var ahead = Ahead(step, new QuestRun(questId, step.Id), open);
                    if (ahead.Count == 0) continue;
                    // Whether it can be played in its order at all is asked only when it cannot out of it.
                    How? before = null;
                    async Task<bool> InOrderAsync() => (before ??= (await LeftOpenAsync(quest, step, open, Array.Empty<int>(), character)).How) != null;
                    var orders = !everyOrder
                        ? new[] { ahead.Take(1).ToArray(), ahead.ToArray() }.DistinctBy(some => some.Length)
                        : Enumerable.Range(1, ahead.Count).Select(some => ahead.Take(some).ToArray()).Concat(ahead.Skip(1).Where(one => QuestEngine.Bindings.Of(one)?.AfterObjectives.Any(ahead.Contains) != true).Select(one => new[] { one }));
                    foreach (var done in orders)
                    {
                        var (after, trouble) = await LeftOpenAsync(quest, step, open, done, character);
                        if (after is not (null or How.LooseFight)) continue;
                        if (!await InOrderAsync()) break;
                        // A made-up fight stands for a monster of the open world, not for one only a reply brings out.
                        if (after == null || before != How.LooseFight)
                            found.Add(new Hole(questId, step.Id, open.Id, done, before!.Value, after, trouble));
                    }
                }
            return found;
        }

        private static async Task<(How? How, string Trouble)> LeftOpenAsync(Quest quest, QuestStep step, QuestObjective open,
                                                                            IReadOnlyList<int> ahead, long character)
        {
            var session = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask);
            session.BindAccount(Account, 1);
            session.State.CharacterId = character;
            session.State.CharacterName = "Repite-Todo";
            session.State.CharacterLevel = 200;
            session.State.Breed = 8;
            session.State.Kamas = 1_000_000;
            session.State.MapId = 191105026;
            session.EnterWorld();
            SessionRegistry.Register(session);
            using var context = SessionContext.Push(session);
            var replay = new QuestReplay(session, character);
            try
            {
                Wipe(character);
                Equipment.LoadFrom(session);
                Achievements.LoadFrom(character);
                QuestEngine.LoadFrom(character);
                replay._playing = quest.Id;
                foreach (int before in quest.Requires) replay.Finish(before);
                foreach (var one in Ways(quest.Criterion).FirstOrDefault() ?? new List<Condition>()) replay.Grant(one, quest.Id);
                replay._owed = true;
                var done = step.Objectives.TakeWhile(o => o.Id != open.Id).Select(o => o.Id).Concat(ahead);
                var run = replay.Log.Restore(quest.Id, step.Id, string.Join(",", done), finished: false);
                // One of two ways, and the other was taken: nothing is left open.
                if (!run.IncludesObjective(open.Id) || !QuestEngine.AppliesTo(replay.Log, open.Id)) return (ahead.Count == 0 ? null : How.Played, "");
                replay._trying = open.Id;
                // What doing the others put in his bag.
                foreach (int other in ahead)
                {
                    foreach (var (_, _, choice) in RepliesFor(other).Take(1))
                        foreach (int item in choice.AlsoGives.Append(choice.Gives)) await replay.CarryAsync(item, 1);
                    foreach (var (item, count) in QuestEngine.Bindings.Of(other)?.Gives ?? Array.Empty<(int, int)>()) await replay.CarryAsync(item, count);
                }
                var how = await replay.DoAsync(quest, step, open);
                if (how == null)
                {
                    // And what the one he looks for asks to be carried before he shows himself.
                    var askers = RepliesFor(open.Id).Select(way => way.Npc).Append(open.NpcId).Where(npc => npc != 0).Distinct();
                    foreach (var asked in askers.SelectMany(npc => MapsFor(npc, open.MapId).SelectMany(map => Npcs.Of(map).ToArray().Where(n => n.NpcId == npc)))
                                                .SelectMany(spawn => Ways(spawn.Criterion ?? "")).SelectMany(way => way).Where(one => one.Code == "PO" && one.Operator == '=').ToList())
                        await replay.CarryAsync((int)asked.Value, 1);
                    how = await replay.DoAsync(quest, step, open);
                }
                return (how, how == null ? await replay.WhyNotAsync(open) : "");
            }
            catch (Exception error) { return (null, error.GetType().Name + " " + error.Message); }
            finally
            {
                await replay.LeaveFightAsync();
                SessionRegistry.Unregister(session);
            }
        }
    }
}
