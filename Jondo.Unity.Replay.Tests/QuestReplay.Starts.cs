using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Replay.Tests
{
    /// <summary>
    /// A quest handed over at the end of the talk that closes another one: whoever shut the window between
    /// the two has to be able to begin it still, or it is lost to him for good. The replay of a quest
    /// (<see cref="PlayAsync(int, long, bool, int)"/>) never sees it, for it holds the whole talk at once.
    /// </summary>
    internal sealed partial class QuestReplay
    {
        /// <summary>
        /// Takes a quest as it is taken, and with all the talk did besides left as it is but the quest itself
        /// not in hand, asks those who hand it over whether they offer it: null when one does, or when it is
        /// not taken from anybody; else what each of them says.
        /// </summary>
        public static async Task<string?> LostStartAsync(int questId, long character)
        {
            // The shell hunts of Vulkania: the ticket spent on one has a wait of its own before the next.
            if (!Said.Value.Gives[questId].Any() || questId is >= 726 and <= 730) return null;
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
            var replay = new QuestReplay(session, character) { _playing = questId };
            try
            {
                Wipe(character);
                Equipment.LoadFrom(session);
                Achievements.LoadFrom(character);
                QuestEngine.LoadFrom(character);
                if (!await replay.TakeAsync(Book.Of(questId)!)) return null;
                await NpcHandler.CloseAsync(session);
                await replay.LeaveFightAsync();
                replay.Log.Forget(questId);
                // A quest put in hand for the talk to close it lacks what came before its last objective: with that
                // one done it is over, as it is for whoever played it.
                foreach (var run in replay.Log.Runs.Values.Where(run => !run.Finished).ToList())
                    if (Book.Of(run.QuestId)?.Steps.LastOrDefault() is { } last && last.Id == run.StepId && last.Objectives.LastOrDefault() is { } end && run.Done.Contains(end.Id))
                        replay.Log.Restore(run.QuestId, last.Id, "", finished: true, finishedAt: QuestLog.Clock().AddDays(-2));
                // Nor does a quest neither his own condition nor the reply names have to be in hand: the one that lent
                // its greeting to the talk of «Presa de las verdades» (2517) is a side quest most never have then.
                int QuestOf(int objective) => Book.Step(Book.Objective(objective)?.StepId ?? 0)?.QuestId ?? 0;
                var ways = Said.Value.Gives[questId].Select(way => way.Choice).ToList();
                var named = ways.Select(choice => choice.Criterion).Append(Book.Of(questId)!.Criterion).SelectMany(Ways).SelectMany(way => way)
                    .Where(one => one.Code is "Qa" or "Qo").Select(one => one.Code == "Qa" ? (int)one.Value : QuestOf((int)one.Value))
                    .Concat(ways.Select(choice => choice.Quest))
                    .Concat(ways.SelectMany(choice => choice.AfterObjectives.Append(choice.AfterObjective).Concat(choice.Objectives())).Select(QuestOf)).ToHashSet();
                foreach (var run in replay.Log.Runs.Values.Where(run => !run.Finished && !named.Contains(run.QuestId)).ToList()) replay.Log.Forget(run.QuestId);
                var left = replay.Log.Runs.Values.Select(run => (run.QuestId, run.StepId, Done: string.Join(",", run.Done), run.Finished)).ToList();
                var said = new List<string>();
                foreach (var (npc, written, choice) in Said.Value.Gives[questId])
                {
                    await replay.UnsayAsync(choice, questId);
                    foreach (long map in written != 0 ? new[] { written } : MapsFor(npc, 0))
                    {
                        session.State.MapId = map;
                        foreach (var spawn in Npcs.Of(map).Where(one => one.NpcId == npc).ToArray())
                            if (!Npcs.OnMap(map).Any(one => one.NpcId == npc))
                                foreach (var one in Ways(spawn.Criterion ?? "").FirstOrDefault() ?? []) if (!one.Code.StartsWith('Q')) replay.Grant(one, questId);
                        if (!Npcs.OnMap(map).Any(one => one.NpcId == npc)) { said.Add($"NPC {npc} not seen on {map}"); continue; }
                        if (QuestEngine.OfferedRightNowBy(npc, map).Contains(questId)) return null;
                        said.Add($"NPC {npc} on {map} reply {choice.Reply}: {NpcHandler.ChoiceBlocker(session, choice, npc, anywhere: true) ?? "no way leads to it"}");
                    }
                    foreach (var run in left) replay.Log.Restore(run.QuestId, run.StepId, run.Done, run.Finished, QuestLog.Clock().AddDays(-2));
                }
                return string.Join("; ", said.Distinct().Take(4)) + $" [done: {string.Join(",", replay.Log.Runs.Values.Where(run => run.Finished).Select(run => run.QuestId).TakeLast(6))}"
                    + $" | in hand: {string.Join(",", replay.Log.Runs.Values.Where(run => !run.Finished).Select(run => run.QuestId))}]";
            }
            finally
            {
                await replay.LeaveFightAsync();
                SessionRegistry.Unregister(session);
            }
        }

        /// <summary>
        /// The character as he was before saying a reply: what it ticks is open again, what it takes is in his bag
        /// and what it hands over is not, for a reply does all of its own at once or nothing.
        /// </summary>
        private async Task UnsayAsync(DialogueChoice choice, int questId)
        {
            foreach (int objective in choice.Objectives())
            {
                if (Book.Step(Book.Objective(objective)?.StepId ?? 0) is not { } step || step.QuestId == questId || !Log.ObjectiveDone(objective)) continue;
                Log.Restore(step.QuestId, step.Id, string.Join(",", step.Objectives.TakeWhile(one => one.Id != objective).Select(one => one.Id)), finished: false);
            }
            foreach (int item in choice.AlsoGives.Append(choice.Gives).Where(item => item != 0))
                await Equipment.TakeAsync(_session, item, Equipment.HowMany(_session, item));
            foreach (int item in choice.TakesAll.Append(choice.Takes).Append(choice.Holds)) await CarryAsync(item, 1);
            foreach (var one in Ways(choice.Criterion)[0]) if (!one.Code.StartsWith('Q')) Grant(one, questId);
        }
    }
}
