using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using QuestObjective = Jondo.Unity.World.Quests.QuestObjective;

namespace Jondo.Unity.Replay.Tests
{
    /// <summary>
    /// Plays a quest from nothing, with no client: a character who has only what the quest asks for
    /// goes to its giver, takes it, and does each objective through the handlers a client's messages
    /// reach -- the NPC has to be standing there for that character, the reply has to be offered, the
    /// element has to answer, the written fight has to start. Fights are won at once: what a monster
    /// does is another matter.
    /// </summary>
    /// <remarks>
    /// What it cannot do it does not call broken: the objective is ticked by hand and marked so. The
    /// point is the comparison with the last time (<see cref="QuestReplayTests"/>): an objective that
    /// was done by playing and is not any more is a quest somebody broke.
    /// </remarks>
    internal sealed class QuestReplay
    {
        /// <summary>How an objective was done, from worst to best.</summary>
        public enum How
        {
            /// <summary>Nothing the replay knows does it: ticked by hand.</summary>
            ByHand = 0,

            /// <summary>Its monsters, beaten in a fight made up here: the ones of the open world.</summary>
            LooseFight = 1,

            /// <summary>Played, once the items it asks for were put in the bag.</summary>
            WithItems = 2,

            /// <summary>Played with what the quest itself gives.</summary>
            Played = 3,
        }

        /// <param name="Leans">
        /// What it took besides: another quest, or an achievement («a1378»), that its start condition
        /// does not ask for. A player without it can take the quest and not finish it.
        /// </param>
        public sealed record Outcome(int Quest, bool Taken, IReadOnlyDictionary<int, How> Objectives, string Trouble, IReadOnlySet<string> Leans);

        // Its own for each way of running it, so that two runs at once do not share the character.
        private static readonly long Account = 8_907_171_201 + (Environment.GetEnvironmentVariable("JONDO_REPLAY_LAST") == "1" ? 1 : 0);

        /// <summary>The same moment every time, or a quest of the evening would pass or fail with the hour the suite runs at.</summary>
        public static DateTime Noon => new DateTime(2026, 6, 10, 12, 0, 0).AddDays(7 * Week);
        public static DateTime Night => Noon.Date.AddHours(22);

        /// <summary>
        /// The week it is played in, counted from the first. Osavora has one season a week
        /// (OsavoraSeasons): «The Hunt Is On!» (2526) is only handed over in Naissance, and «The Lone
        /// Foodie» (2528) draws the season's recipe, so a quest is tried again in the next weeks.
        /// </summary>
        public static int Week { get; private set; }

        /// <summary>The clock at noon of that week, until it is given back to the first.</summary>
        public static IDisposable InWeek(int week)
        {
            Week = week;
            QuestCriterion.ShiftClockTo(Noon);
            return new Undo(() => { Week = 0; QuestCriterion.ShiftClockTo(Noon); });
        }

        /// <summary>The draws of the quests started until it is given back, all from this seed (QuestLog.SeedSource).</summary>
        public static IDisposable Drawing(int seed, int turn = 0)
        {
            var before = QuestLog.SeedSource;
            QuestLog.SeedSource = () => seed;
            Turn = turn;
            return new Undo(() => { QuestLog.SeedSource = before; Turn = 0; });
        }

        /// <summary>
        /// Which try this is, counted from nought. A quest some carry one way and some another is
        /// taken the next way on each try: Régisse opens «A Torturous Enquiry - Resolution» (750) to whoever
        /// holds one of five analyses, and the analysis picks the one interview of the run
        /// (QuestRun.IncludesObjective); «Thunderheart» (936) goes to Matt or to Régisse as the
        /// Broken Heart was kept or not.
        /// </summary>
        public static int Turn { get; private set; }

        private static IReadOnlyList<T> InTurn<T>(IReadOnlyList<T> all)
            => all.Count < 2 ? all : all.Skip(Turn % all.Count).Concat(all.Take(Turn % all.Count)).ToList();

        private sealed class Undo : IDisposable
        {
            private readonly Action _undo;
            public Undo(Action undo) => _undo = undo;
            public void Dispose() => _undo();
        }

        private static readonly Lazy<Dictionary<int, long[]>> MapsOfNpc = new(() =>
            Npcs.Maps.SelectMany(map => Npcs.Of(map).ToArray())
                .GroupBy(npc => npc.NpcId)
                .ToDictionary(group => group.Key, group => group.Select(npc => npc.MapId).Distinct().ToArray()));

        /// <summary>Who says the replies that do an objective, and who hands a quest over.</summary>
        private static readonly Lazy<(ILookup<int, (int Npc, long Map, DialogueChoice Choice)> Does,
                                      ILookup<int, (int Npc, long Map, DialogueChoice Choice)> Gives,
                                      ILookup<long, (int Npc, long Map, DialogueChoice Choice)> Says)> Said = new(() =>
        {
            var all = Written.Value.SelectMany(row => row.Tree.Lines.SelectMany(line => line.Choices)
                .Select(choice => (Npc: row.NpcId, Map: row.MapId, Choice: choice))).ToList();
            return (all.SelectMany(one => one.Choice.Objectives().Select(id => (id, one))).ToLookup(p => p.id, p => p.one),
                    all.SelectMany(one => one.Choice.QuestsItStarts().Select(id => (id, one))).ToLookup(p => p.id, p => p.one),
                    all.ToLookup(one => one.Choice.Reply));
        });

        /// <summary>The replies that do an objective: the ones written with it, and the ones its own row names.</summary>
        private static List<(int Npc, long Map, DialogueChoice Choice)> RepliesFor(int objective)
        {
            var all = Said.Value.Does[objective].ToList();
            foreach (int reply in QuestEngine.Bindings.Of(objective)?.Replies ?? Array.Empty<int>())
                all.AddRange(Said.Value.Says[reply].Where(one => QuestEngine.Bindings.Of(objective) is { } row && (row.NpcId <= 0 || row.NpcId == one.Npc)));
            return all;
        }

        private readonly GameSession _session;
        private readonly long _character;
        private readonly List<string> _trouble = new();
        private bool _handed;
        private HashSet<int>? _openingVictories;
        private int _stand;   // the cell a reply wants him on
        private int _playing;
        private bool _owed;   // past the quest's own start condition: no other quest is owed from here on
        private readonly HashSet<string> _leans = new();
        private readonly HashSet<(int Objective, int Npc, long Map)> _guessed = new();
        private Dictionary<(string Code, long Key), long>? _pretended;   // with no character: what he is only taken to carry or be under

        private QuestReplay(GameSession session, long character)
        {
            _session = session;
            _character = character;
        }

        private SessionState State => _session.State;
        private static QuestCatalogue Book => QuestEngine.Book!;
        private QuestLog Log => State.Quests!;

        /// <summary>A character to replay with, his row in the database included; one serves every quest.</summary>
        public static long NewCharacter()
        {
            foreach (var left in DatabaseManager.GetCharactersByAccountId(Account)) DatabaseManager.DeleteCharacter(left.Id, Account);
            return DatabaseManager.CreateCharacter(Account, 1, "Repite-Todo", 8, 0, 1, new long[] { -1, -1, -1, -1, -1 },
                                                   191105026, 200, 1_000_000, 0, Array.Empty<(int, int)>());
        }

        public static void Forget(long character) => DatabaseManager.DeleteCharacter(character, Account);

        /// <summary>The quests each one needs before it, all the way back, by its start condition.</summary>
        private static readonly Lazy<Dictionary<int, HashSet<int>>> Before = new(() =>
        {
            var near = Book.All().ToDictionary(quest => quest.Id, quest => quest.Requires.Concat(Ways(quest.Criterion).SelectMany(way => way)
                .Where(one => one.Code is "Qf" or "Qa" or "Qo" && one.Operator is '=' or '>')
                .Select(one => one.Code == "Qo" ? Book.Step(Book.Objective((int)one.Value)?.StepId ?? 0)?.QuestId ?? 0 : (int)one.Value)).ToHashSet());
            var all = new Dictionary<int, HashSet<int>>();
            foreach (int quest in near.Keys)
            {
                var found = new HashSet<int>();
                var left = new Stack<int>(near[quest]);
                while (left.TryPop(out int one)) if (one != 0 && found.Add(one) && near.TryGetValue(one, out var more)) foreach (int next in more) left.Push(next);
                all[quest] = found;
            }
            return all;
        });

        /// <summary>
        /// Whoever comes to this quest last of all: every other one finished, but those that only
        /// open behind it and those its own start condition does not want.
        /// </summary>
        private void DoEverythingElse(Quest quest)
        {
            var unwanted = Ways(quest.Criterion).SelectMany(way => way).Where(one => one.Code is "Qf" or "Qa" && (one.Operator == '!' || one.Code == "Qa"))
                                                .Select(one => (int)one.Value).ToHashSet();
            // Nor those of a side, which nobody does for both.
            unwanted.UnionWith(Alignments.Index().Levels.Keys);
            unwanted.UnionWith(Alignments.Index().Ranks.Keys);
            foreach (var other in Book.All())
                if (other.Id != quest.Id && !unwanted.Contains(other.Id) && !Before.Value[other.Id].Contains(quest.Id))
                    Log.Restore(other.Id, other.Steps.LastOrDefault()?.Id ?? 0, "", finished: true, finishedAt: DateTime.Now.AddDays(-40));
        }

        // A separate Adepte des Douleurs stands at the altar during the ritual.
        // Leave the live NPC gate in charge of checking the order and position.
        private static IDisposable RitualHelper(bool hunter = false)
        {
            long account = Account + (hunter ? 110 : 100);
            string name = hunter ? "Ritual-Hunter" : "Ritual-Adept";
            var helper = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask);
            helper.BindAccount(account, 1);
            long id = DatabaseManager.CreateCharacter(account, 1, name, 8, 0, 1, new long[] { -1, -1, -1, -1, -1 },
                                                      215744518, 200, 0, 0, Array.Empty<(int, int)>());
            helper.State.CharacterId = id;
            helper.State.CharacterName = name;
            helper.State.CharacterLevel = 200;
            helper.State.MapId = 215744518;
            helper.State.CellId = hunter ? 343 : 341;
            helper.EnterWorld();
            SessionRegistry.Register(helper);
            var cleanup = new Undo(() =>
            {
                SessionRegistry.Unregister(helper);
                DatabaseManager.DeleteCharacter(id, account);
            });
            try
            {
                using var push = SessionContext.Push(helper);
                Alignments.Set(id, Alignments.Brakmar, 0);
                Equipment.LoadFrom(helper);
                Achievements.LoadFrom(id);
                QuestEngine.LoadFrom(id);
                var partner = new QuestReplay(helper, id);
                foreach (int q in hunter ? new[] { 438, 113, 125 } : new[] { 437, 114, 124 }) partner.Sworn(q);
                return cleanup;
            }
            catch { cleanup.Dispose(); throw; }
        }

        public static async Task<Outcome> PlayAsync(int questId, long character, bool last = false, int breed = 8)
        {
            var session = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask);
            session.BindAccount(Account, 1);
            session.State.CharacterId = character;
            session.State.CharacterName = "Repite-Todo";
            session.State.CharacterLevel = 200;
            session.State.Breed = breed;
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
                // A fresh run of the treasure hunt must present all five stones.
                // Play their sources on this same inventory: just marking the
                // prerequisite quests finished loses the three earlier stones.
                // Likewise, play the source of the book and earn Fallanster's
                // audience before testing the reconciliation in Amakna.
                // Uk hands out two stones. Collect the other three on the same inventory.
                // Get the book from its source and earn Archie's audience in Astrub.
                int[] preparation = questId switch
                {
                    1721 => new[] { 1715, 1717, 1719 },
                    1728 => new[] { 1988, 1962 },
                    1730 => new[] { 1729 }, // fragments carried from the Gisgoul guards
                    1895 => new[] { 1893 }, // bring Hogmeiser’s coded document to Bowisse
                    1722 => new[] { 1716, 1718, 1720 },
                    1896 => new[] { 1894 }, // carry the coded document to Bowisse
                    1725 => new[] { 1988, 1960 },
                    _ => Array.Empty<int>()
                };
                if (!last)
                    foreach (int previous in preparation)
                        await new QuestReplay(session, character).PlayAsync(Book.Of(previous)!);
                if (last) replay.DoEverythingElse(Book.Of(questId)!);
                using var partner = questId is 320 or 323 ? RitualHelper() : null;
                using var hunter = questId == 323 ? RitualHelper(hunter: true) : null;
                if (questId == 324)
                    session.State.Jobs[44] = new Jondo.Unity.Server.Managers.JobExperience.Progress
                        { JobId = 44, Experience = Jondo.Unity.Server.Managers.JobExperience.Floor(176) };
                return await replay.PlayAsync(Book.Of(questId)!);
            }
            finally
            {
                await replay.LeaveFightAsync();
                SessionRegistry.Unregister(session);
            }
        }

        private static void Wipe(long character)
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                DELETE FROM CharacterQuests WHERE CharacterId = $c;
                DELETE FROM CharacterItems WHERE CharacterId = $c;
                DELETE FROM CharacterAchievements WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", character);
            command.ExecuteNonQuery();
            Alignments.Set(character, Alignments.Neutral, 0);
        }

        private async Task<Outcome> PlayAsync(Quest quest)
        {
            var done = new Dictionary<int, How>();
            _playing = quest.Id;
            // Later order quests specify only Pr and Pa. Those criteria can
            // prepare an earlier rank and level only after choosing its side.
            if (_character != 0 && Alignments.CriterionSide(_character) == 0 &&
                Alignments.Index().Ranks.TryGetValue(quest.Id, out var apprenticeship))
                Alignments.Set(_character, Alignments.Neutral + apprenticeship.Side, 0);
            _handed = false;
            // Accepting a quest can start and finish a real fight before TakeAsync returns.
            // Finished steps no longer carry their list of checked objectives.
            _openingVictories = new HashSet<int>();
            bool taken = await TakeAsync(quest);
            if (taken)
                foreach (int id in _openingVictories) Note(done, id, _handed ? How.WithItems : How.Played);
            _openingVictories = null;
            // The previous mission hands over the unfinished blade. Replays
            // restore completed prerequisites but do not inherit their bags.
            if (taken && quest.Id == 324 && Equipment.HowMany(_session, 10068) == 0 &&
                NpcDialogues.For(365, 214435844)?.Line(6687)?.Choices.Any(c => c.Quest == 327 && c.Gives == 10068) == true)
                await Equipment.GiveAsync(_session, 10068, 1);
            if (!taken) Trouble("not taken: " + await WhyNotTakenAsync(quest));
            // What the hand-over itself does: «A Torturous Enquiry - Identification» (748) is handed over in Tony
            // Bleurgh's Barnacabin, which is objective 4729, reaching it, done at once.
            if (taken && Log.Run(quest.Id) is { } begun)
            {
                foreach (int id in begun.Done.ToList()) Note(done, id, _handed ? How.WithItems : How.Played);
                // A fight launched by the offer can already have finished the first
                // step. The new step's Done set no longer contains that victory.
                foreach (var first in quest.Steps.TakeWhile(s => s.Id != begun.StepId))
                    foreach (var objective in first.Objectives)
                        if (objective.MonsterId != 0 && Log.ObjectiveDone(objective.Id))
                            Note(done, objective.Id, _handed ? How.WithItems : How.Played);
            }
            if (!taken && Log.Run(quest.Id) is null && !await QuestEngine.StartAsync(_session, quest.Id, ignoreCriteria: true))
            {
                Trouble("cannot be started at all");
                return new Outcome(quest.Id, false, done, string.Join("; ", _trouble), _leans);
            }

            for (int guard = 0; guard < 400; guard++)
            {
                var run = Log.Run(quest.Id);
                if (run == null || run.Finished) break;
                var step = Book.Step(run.StepId);
                if (step == null) break;
                // Not those the run's draw leaves out: they belong to another run, played on another try (Turn).
                var pending = step.Objectives.Where(o => !run.Done.Contains(o.Id) && run.IncludesObjective(o.Id)).ToList();
                if (pending.Count == 0) break;

                bool moved = false;
                // What the journal shows first; then the rest, for a step whose objectives are not done in their order.
                foreach (var objective in pending.OrderBy(o => QuestEngine.NotYetRevealed(o.Id)))
                {
                    if (Done(quest.Id, step.Id, objective.Id)) { moved = true; Note(done, objective.Id, How.Played); continue; }
                    if (await DoAsync(quest, step, objective) is not { } how) continue;
                    Note(done, objective.Id, how);
                    // Several at once, as a hand-over does, or the whole step behind him.
                    foreach (var along in pending) if (Done(quest.Id, step.Id, along.Id)) Note(done, along.Id, how);
                    moved = true;
                    break;
                }
                if (moved) continue;

                var stuck = pending.FirstOrDefault(o => !QuestEngine.NotYetRevealed(o.Id)) ?? pending[0];
                Trouble($"{stuck.Id} by hand ({await WhyNotAsync(stuck)})");
                done[stuck.Id] = How.ByHand;
                await QuestEngine.TickAsync(_session, quest.Id, stuck.Id);
                if (!Done(quest.Id, step.Id, stuck.Id)) Log.Tick(quest.Id, stuck.Id);
                if (!Done(quest.Id, step.Id, stuck.Id)) { Trouble($"{stuck.Id} cannot even be ticked"); break; }
            }
            return new Outcome(quest.Id, taken, done, string.Join("; ", _trouble), _leans);
        }

        private static void Note(Dictionary<int, How> done, int objective, How how)
        {
            if (!done.ContainsKey(objective)) done[objective] = how;
        }

        private void Trouble(string what) => _trouble.Add(what);

        private bool Done(int quest, int step, int objective)
        {
            var run = Log.Run(quest);
            return run != null && (run.Finished || run.StepId != step || run.Done.Contains(objective));
        }

        // ---------------------------------------------------------------- taking the quest

        private async Task<bool> TakeAsync(Quest quest)
        {
            using var dawn = new Undo(() => QuestCriterion.ShiftClockTo(Noon));
            foreach (int before in quest.Requires) Finish(before);
            // A guardian hands his quest over with the door he opens: the key to it.
            foreach (var giver in quest.Givers)
                foreach (var (key, count) in DungeonManager.AtEntrance(giver.MapId, giver.NpcId)?.Required ?? new())
                    await CarryAsync(key, count);
            foreach (var way in Ways(quest.Criterion))
            {
                foreach (var one in way) Grant(one, quest.Id);
                if (QuestEngine.MayTake(quest.Id)) break;
            }
            _owed = true;
            var book = Book;
            Func<bool> has = () => Log.Run(quest.Id) != null;

            for (int opened = 0; opened < 2; opened++)
                foreach (var (npc, map, choice) in InTurn(Said.Value.Gives[quest.Id].Take(6).ToList()))
                {
                    // What the reply that hands it over asks for is no quest it leans on: whoever lacks
                    // it is not handed the quest, so he is never stuck in it. Malikila sends to the den
                    // («Heroes Never Get Tired», 732) only whoever has done «Admission Crater» (741).
                    var asked = _leans.ToHashSet();
                    if (opened == 1) await OpenTheWayAsync(npc, map, choice);
                    else
                    {
                        if (choice.AfterQuest && choice.Quest != 0) Finish(choice.Quest);
                        else if (choice.Quest != 0 && choice.Quest != quest.Id && Log.Run(choice.Quest) == null) UpTo(choice.Quest, choice.Completes, included: false);
                        foreach (int objective in choice.AfterObjectives.Append(choice.AfterObjective)) if (objective != 0) UpTo(objective);
                        foreach (var one in InTurn(Ways(choice.Criterion))[0]) Grant(one, quest.Id);
                    }
                    // One drawn among several: until the draw is this one.
                    for (int draw = 0; draw < 60; draw++)
                    {
                        if (await TalkAsync(npc, map != 0 ? new[] { map } : MapsFor(npc, quest.Givers.FirstOrDefault(g => g.NpcId == npc).MapId),
                                            c => c.QuestsItStarts().Contains(quest.Id), has)) { _leans.IntersectWith(asked); return true; }
                        if (choice.StartsQuestOneOf.Count(other => Log.Forget(other)) == 0) break;
                    }
                }
            foreach (var giver in quest.Givers)
                if (await TalkAsync(giver.NpcId, MapsFor(giver.NpcId, giver.MapId), c => c.QuestsItStarts().Contains(quest.Id), has)) return true;

            // Handed over by a map, or along with another quest.
            foreach (var binding in Rows().Where(b => b.Starts == quest.Id && b.MapId != 0))
            {
                await GoAsync(binding.MapId);
                if (has()) return true;
            }
            return false;
        }

        /// <summary>
        /// What the conversation wants on the way to a reply: the opening that leads to it and every
        /// reply before it, each with its criterion, its mark and the items it looks for.
        /// </summary>
        private async Task OpenTheWayAsync(int npc, long map, DialogueChoice wanted)
        {
            if (Trees.Value.GetValueOrDefault((npc, map)) is not { } tree) return;
            var from = new Queue<(long Line, List<DialogueChoice> Path, DialogueOpening? Opening)>();
            from.Enqueue((tree.Opening, new(), null));
            // The same line can be both an unrelated quest's greeting and the next
            // line of a reply for our quest. In that case prefer the current reply:
            // it can require a particular cell, with no need to start the other quest.
            // Both alignments reach the same lines of NPC 4031. The search visits a line
            // once, so try openings the character already meets before preparing another one.
            foreach (var opening in tree.Openings.OrderByDescending(o => Ways(o.Criterion)[0].All(Holds)))
            {
                if (tree.Line(tree.Opening)?.Choices.Any(c => c.Next == opening.Message
                        && c.Quest == _playing && c.Cells.Count > 0) == true
                    && !Ways(opening.Criterion).Any(way => way.All(Holds))) continue;
                from.Enqueue((opening.Message, new(), opening));
            }
            var seen = new HashSet<long>();
            while (from.TryDequeue(out var here))
            {
                if (!seen.Add(here.Line) || tree.Line(here.Line) is not { } line) continue;
                // A shared reply can lead to the same next message with different prerequisites.
                // Prefer the requested quest's route so we never grant the opposite alignment first.
                foreach (var choice in line.Choices.OrderByDescending(c => wanted.Quest != 0 && c.Quest == wanted.Quest))
                {
                    var path = here.Path.Append(choice).ToList();
                    if (!ReferenceEquals(choice, wanted)) { if (choice.Next != 0) from.Enqueue((choice.Next, path, here.Opening)); continue; }
                    _stand = path.SelectMany(step => step.Cells).Concat(here.Opening?.Cells ?? Array.Empty<int>()).FirstOrDefault();
                    // Nothing but items monsters drop on the way, and every step already reached: that is played.
                    bool onlyFought = here.Opening is not { } first
                        || first.AfterElement == 0 && Fought(first.HoldsItem) && Ways(first.Criterion)[0].All(Holds);
                    onlyFought &= path.All(step => step.AfterElement == 0 && !(step.AfterQuest && step.Quest != 0)
                        && step.AfterObjectives.Append(step.AfterObjective).All(objective => objective == 0 || Log.ObjectiveDone(objective))
                        && Fought(step.Holds) && Fought(step.Takes) && Ways(step.Criterion)[0].All(Holds));
                    if (here.Opening is { } opening)
                    {
                        if (opening.AfterElement != 0) State.ElementsUsed.Add(opening.AfterElement);
                        await CarryAsync(opening.HoldsItem, 1);
                        foreach (var one in Ways(opening.Criterion)[0]) Grant(one, _playing);
                    }
                    foreach (var step in path)
                    {
                        if (step.AfterElement != 0) State.ElementsUsed.Add(step.AfterElement);
                        if (step.AfterQuest && step.Quest != 0) Finish(step.Quest);
                        foreach (int objective in step.AfterObjectives.Append(step.AfterObjective)) if (objective != 0) UpTo(objective);
                        await CarryAsync(step.Holds, step.HoldsCount);
                        await CarryAsync(step.Takes, step.TakesCount);
                        foreach (var one in Ways(step.Criterion)[0]) Grant(one, _playing);
                    }
                    if (!onlyFought) _handed = true;
                    return;
                }
            }
        }

        /// <summary>
        /// The NPCs of an objective who wait for something before they show themselves: an item, a
        /// mark, a side quest that starts from this one. A place that asks for any other quest, or for
        /// a later moment of this one, is left shut: nobody playing it would find them there.
        /// </summary>
        private bool ShowThem(QuestObjective objective, QuestBinding? binding)
        {
            bool shown = false;
            long where = binding?.MapId > 0 ? binding.MapId : objective.MapId;
            foreach (var (npc, map) in RepliesFor(objective.Id).Select(one => (one.Npc, one.Map))
                         .Append((binding?.NpcId > 0 ? binding.NpcId : objective.NpcId, where)).Distinct())
            {
                if (npc <= 0) continue;
                var places = MapsFor(npc, 0).Where(at => map == 0 || at == map).SelectMany(Npcs.Of).Where(spawn => spawn.NpcId == npc).ToList();
                if (places.Any(Npcs.VisibleNow)) continue;
                var way = places.SelectMany(spawn => Ways(spawn.Criterion)).FirstOrDefault(one => one.All(c => Holds(c) || CanBeBrought(c)));
                if (way == null) continue;
                foreach (var one in way.Where(c => !Holds(c))) Grant(one, _playing);
                _handed = shown = true;
            }
            return shown;
        }

        private bool Holds(Condition one)
            => QuestCriterion.Judge(one.Code + one.Operator + string.Join(",", one.Args), Log) is { Broke: false, Met: true };

        private bool CanBeBrought(Condition one) => one.Code switch
        {
            "PO" => one.Operator is '=' or '>' or 'E',
            "Ue" or "HA" or "PT" => one.Operator == '=',
            "PJ" or "Pj" or "CS" or "CI" or "CC" or "CA" or "CW" or "CV" => one.Operator == '>',
            "Qf" => one.Operator == '=' && Book.Of((int)one.Value)?.Criterion.Contains($"Qa={_playing}&", StringComparison.Ordinal) == true
                    || one.Operator == '=' && Book.Of((int)one.Value)?.Criterion.EndsWith($"Qa={_playing}", StringComparison.Ordinal) == true,
            _ => false,
        };

        private async Task CarryAsync(int item, int count)
        {
            int missing = item == 0 ? 0 : Math.Max(1, count) - Equipment.HowMany(_session, item);
            // An item some monster drops is fought for, which is playing; only the others are handed.
            if (missing > 0 && await Equipment.GiveAsync(_session, item, missing) && !Fought(item)) _handed = true;
        }

        private static readonly Lazy<HashSet<int>> Gatherable = new(() =>
            Interactives.MapIds.SelectMany(Resources.On).Select(r => r.ItemId).ToHashSet());

        private static bool Fought(int item) => item == 0 || Dropped.Value.Contains(item) || Sold.Value.Contains(item);

        /// <summary>
        /// The items an NPC who stands somewhere sells for kamas: bought, which is playing too. The
        /// people of «Friends You Can Count On» (758) each want a souvenir from Ivan Hartvigg's stall.
        /// </summary>
        private static readonly Lazy<HashSet<int>> Sold = new(() =>
        {
            if (NpcShops.Count == 0) NpcShops.Initialize();
            return MapsOfNpc.Value.Keys.Where(npc => NpcShops.Sells(npc) && NpcShops.AuthoredPricingOf(npc) == null)
                .SelectMany(NpcShops.CatalogueOf).ToHashSet();
        });

        /// <summary>The items a monster drops in a fight, from the monsters' own drop tables.</summary>
        private static readonly Lazy<HashSet<int>> Dropped = new(() =>
        {
            var items = new HashSet<int>();
            var monsters = new List<int>();
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id FROM MonsterTemplates;";
                using var rows = command.ExecuteReader();
                while (rows.Read()) monsters.Add(rows.GetInt32(0));
            }
            foreach (int monster in monsters)
                foreach (var drop in DatabaseManager.GetMonsterDrops(monster, 0))
                    if (drop.PercentDrop > 0) items.Add(drop.ObjectId);
            return items;
        });

        private static readonly Lazy<List<(int NpcId, long MapId, NpcDialogue Tree)>> Written = new(() =>
            NpcDialogueContent.Load(Paths.ContentFile(NpcDialogueContent.AuthoredFile)).Rows
                .Select(row => (row.Key.NpcId, row.Key.MapId, row.Value.Value)).ToList());

        private static readonly Lazy<Dictionary<(int, long), NpcDialogue>> Trees = new(() =>
            Written.Value.ToDictionary(row => (row.NpcId, row.MapId), row => row.Tree));

        private static IEnumerable<QuestBinding> Rows()
            => Book.All().SelectMany(q => q.Steps).SelectMany(s => s.Objectives).Select(o => QuestEngine.Bindings.Of(o.Id)).OfType<QuestBinding>();

        private static long[] MapsFor(int npc, long preferred)
        {
            var known = MapsOfNpc.Value.GetValueOrDefault(npc) ?? Array.Empty<long>();
            return preferred > 0 ? known.OrderBy(map => map == preferred ? 0 : 1).ToArray() : known;
        }

        // ---------------------------------------------------------------- who is there to say it

        /// <summary>
        /// The replies nobody is there to say: for each reply something is asked for -- a quest under
        /// way, a criterion --, a character who has exactly that, and none of the places of its NPC
        /// showing him. Rathrosk's silver egg was one: his talk asked for four achievements and his
        /// place for a quest, so whoever had the achievements alone found the spot empty.
        /// </summary>
        public static IEnumerable<string> SaidByNobody()
        {
            var own = Written.Value;
            var written = own.Select(o => (o.NpcId, o.MapId)).ToHashSet();
            foreach (var (npc, treeMap, tree) in own)
            {
                var places = MapsFor(npc, 0).Where(map => treeMap != 0 ? map == treeMap : !written.Contains((npc, map))).ToArray();
                if (places.Length == 0) continue;
                // Somebody always there says everything he has to say.
                if (places.Any(map => Npcs.Of(map).Any(n => n.NpcId == npc && string.IsNullOrEmpty(n.Criterion)))) continue;
                var doors = Doors(tree);
                foreach (var line in tree.Lines)
                foreach (var choice in line.Choices)
                {
                    if (choice.Quest == 0 && choice.Criterion.Length == 0 && !choice.QuestsItStarts().Any()) continue;
                    var through = (doors.GetValueOrDefault(line.Message) ?? new List<string>()).Where(door => door.Length > 0)
                        .Select(door => Ways(door).FirstOrDefault() ?? new List<Condition>()).Where(door => door.Count > 0).Take(4).ToList();
                    foreach (var way in Ways(choice.Criterion).Take(8))
                    {
                        if (Contradicts(way)) continue;
                        if (places.Any(map => StandsThere(npc, map, choice, way, through))) continue;
                        yield return $"{npc}@{treeMap} {choice.Reply}" + (way.Count == 0 ? "" : " " + string.Join("&", way));
                    }
                }
            }
        }

        /// <summary>
        /// What the way to each line asks, one entry for each opening that leads there: the opening's
        /// own condition and those of the replies on the shortest way from it. A reply said further
        /// in is said only to whoever came that way: the tastings of «Divine Nectar» (2527, NPC 7698,
        /// 81364-81367) follow an opening that asks for alteration 762, which they do not repeat.
        /// </summary>
        private static Dictionary<long, List<string>> Doors(NpcDialogue tree)
        {
            var doors = new Dictionary<long, List<string>>();
            var starts = tree.Openings.Select(opening => (opening.Message, Asked: Both(Both(Both(
                    opening.Quest != 0 ? "Qa=" + opening.Quest : "", opening.Objective != 0 ? "Qo>" + opening.Objective : ""),
                    Both(opening.After != 0 ? "Qf=" + opening.After : "", opening.HoldsItem != 0 ? "PO=" + opening.HoldsItem : "")), opening.Criterion)))
                .Append((tree.First()?.Message ?? 0, ""));
            foreach (var (message, asked) in starts)
            {
                var seen = new HashSet<long>();
                var from = new Queue<(long Line, string Asked)>();
                from.Enqueue((message, asked));
                while (from.TryDequeue(out var here))
                {
                    if (!seen.Add(here.Line) || tree.Line(here.Line) is not { } line) continue;
                    if (!doors.TryGetValue(here.Line, out var known)) doors[here.Line] = known = new List<string>();
                    if (!known.Contains(here.Asked)) known.Add(here.Asked);
                    foreach (var choice in line.Choices)
                        if (choice.Next != 0) from.Enqueue((choice.Next, Both(here.Asked, choice.Criterion)));
                }
            }
            return doors;

            static string Both(string one, string other)
                => one.Length == 0 ? other : other.Length == 0 ? one : "(" + one + ")&(" + other + ")";
        }

        private static bool Contradicts(List<Condition> way)
            => way.Any(a => a.Operator == '=' && way.Any(b => b.Operator == '!' && a.Code == b.Code && a.Value == b.Value));

        private static bool StandsThere(int npc, long map, DialogueChoice choice, List<Condition> way, IReadOnlyList<List<Condition>> through)
        {
            if (way.Any(one => one.Code == "Pm" && (one.Operator == '=' ? one.Value != map : one.Operator == '!' && one.Value == map))) return false;
            if (StandsThere(npc, map, choice, way, new List<Condition>())) return true;
            // Said further in a talk: whoever says it came the way to its line, with what that asked.
            return through.Any(door => !Contradicts(way.Concat(door).ToList()) && StandsThere(npc, map, choice, way, door));
        }

        private static bool StandsThere(int npc, long map, DialogueChoice choice, List<Condition> way, List<Condition> door)
        {
            var session = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask);
            using var context = SessionContext.Push(session);
            var state = session.State;
            state.CharacterLevel = 200;
            state.MapId = map;
            state.Breed = 8;
            var facts = new Achievements.CharacterFacts();
            // There is no character to put things on: what he carries, the alteration he is under and
            // the world event going on are pretended, and asked here first.
            var pretended = new Dictionary<(string Code, long Key), long>();
            state.Achievements = new Jondo.Unity.World.Achievements.AchievementLog(Achievements.Book!, facts);
            state.Quests = new QuestLog(Book, () => state.CharacterLevel, () => state.MapId, op => facts.Scalar(op),
                                        id => state.Achievements?.Has(id) ?? false,
                                        (op, key, flag) => pretended.TryGetValue((op, key), out long held) ? held : facts.Count(op, key, flag));
            var replay = new QuestReplay(session, 0) { _pretended = pretended };
            using var day = new Undo(() => QuestCriterion.ShiftClockTo(Noon));
            replay.Prepare(choice, way.Concat(door).ToList());
            if (Stands()) return true;
            if (way.Any(one => one.Code == "SH")) return false;
            // Some come only at night, or go round the clock from place to place.
            foreach (int hour in new[] { 22, 4 })
            {
                QuestCriterion.ShiftClockTo(Noon.Date.AddHours(hour));
                if (Stands()) return true;
            }
            return false;

            // Or whoever passes him the word there: the companions of the «Destroyer of Worlds»
            // (2519) scene only speak through the one who stands there, never on their own.
            bool Stands() => Npcs.Of(map).Any(spawn => (spawn.NpcId == npc || Passers(npc, map).Contains(spawn.NpcId)) && Npcs.VisibleNow(spawn));
        }

        /// <summary>Who passes the word to this NPC on the map, or to whoever passes it to him.</summary>
        private static HashSet<int> Passers(int npc, long map)
        {
            var found = new HashSet<int>();
            var next = new Queue<int>();
            next.Enqueue(npc);
            while (next.TryDequeue(out int one) && found.Count < 12)
                foreach (var by in PassesTo.Value[one])
                    if ((by.Map == 0 || by.Map == map) && by.Npc != npc && found.Add(by.Npc)) next.Enqueue(by.Npc);
            return found;
        }

        /// <summary>The character as the reply wants him: its quest at the point it is said, and what its criterion asks.</summary>
        private void Prepare(DialogueChoice choice, List<Condition> way)
        {
            foreach (var one in way) Grant(one, choice.Quest);
            foreach (int quest in choice.QuestsItStarts().Take(1))
            {
                foreach (int before in Book.Of(quest)?.Requires ?? Array.Empty<int>()) Finish(before);
                foreach (var one in Ways(Book.Of(quest)?.Criterion ?? "").First()) Grant(one, quest);
            }
            foreach (int objective in choice.AfterObjectives.Append(choice.AfterObjective)) if (objective != 0) UpTo(objective);
            if (choice.Quest == 0) return;
            if (choice.AfterQuest) { Finish(choice.Quest); return; }
            if (Log.Run(choice.Quest) != null) return;
            int next = choice.Completes != 0 ? choice.Completes : choice.BeforeObjective;
            if (next == 0 && choice.Step != 0) next = Book.Step(choice.Step)?.Objectives.FirstOrDefault()?.Id ?? 0;
            UpTo(choice.Quest, next, included: false);
        }

        // ---------------------------------------------------------------- what came before

        private void Finish(int questId, int depth = 0)
        {
            var quest = Book.Of(questId);
            if (quest == null || Log.Finished(questId) || depth > 60 || questId == _playing) return;
            if (_owed && depth == 0) _leans.Add(questId.ToString());
            Log.Restore(questId, quest.Steps.LastOrDefault()?.Id ?? 0, "", finished: true, finishedAt: DateTime.Now.AddDays(-40));
            foreach (int before in quest.Requires) Finish(before, depth + 1);
            foreach (var one in Ways(quest.Criterion).FirstOrDefault() ?? new List<Condition>())
                if (one.Code == "Qf" && one.Operator == '=') Finish((int)one.Value, depth + 1);
        }

        private void UpTo(int objectiveId) => UpTo(Book.Step(Book.Objective(objectiveId)?.StepId ?? 0)?.QuestId ?? 0, objectiveId, included: true);

        /// <summary>The other quest in hand with everything before that objective done, and the objective itself when asked.</summary>
        private void UpTo(int questId, int objectiveId, bool included)
        {
            var quest = Book.Of(questId);
            if (quest == null || Log.Finished(questId) || (included && Log.ObjectiveDone(objectiveId))) return;
            if (questId == _playing) return;   // the one being played goes its own way
            var step = quest.Steps.FirstOrDefault(s => s.Objectives.Any(o => o.Id == objectiveId)) ?? quest.Steps.FirstOrDefault();
            if (step == null) return;
            if (_owed) _leans.Add(questId.ToString());
            foreach (int before in quest.Requires) Finish(before, 1);
            var done = step.Objectives.TakeWhile(o => o.Id != objectiveId).Select(o => o.Id).ToList();
            if (!step.Objectives.Any(o => o.Id == objectiveId)) done.Clear();
            else if (included) done.Add(objectiveId);
            if (done.Count == step.Objectives.Count && step.Id == quest.Steps[^1].Id) { Finish(questId); return; }
            Log.Restore(questId, step.Id, string.Join(",", done), finished: false);
        }

        private void Grant(Condition one, int forQuest)
        {
            int value = (int)one.Value;
            if (_pretended != null && one.Code == "PO" && one.Operator == 'E')
            {
                int itemId = one.Args.Count > 0 && int.TryParse(one.Args[0], out int id) ? id : value;
                _pretended[("POE", itemId)] = 1;
                _pretended[("PO", itemId)] = Math.Max(1L, _pretended.GetValueOrDefault(("PO", itemId)));
                return;
            }
            if (_pretended != null && one.Code is "PO" or "HA" or "WE" && one.Operator is '=' or '>')
            {
                bool counted = one.Code == "PO" && one.Args.Count > 1;
                long key = counted && int.TryParse(one.Args[0], out int named) ? named : value;
                long some = counted && int.TryParse(one.Args[1], out int asked) ? asked + (one.Operator == '>' ? 1 : 0) : 1;
                _pretended[(one.Code, key)] = Math.Max(some, _pretended.GetValueOrDefault((one.Code, key)));
                return;
            }
            if (_pretended != null && one.Code == "Qo" && one.Operator == '>' && LeftOut(value)) return;
            switch (one.Code)
            {
                case "Qf" when one.Operator == '=': Finish(value); break;
                case "Pm" when one.Operator == '=': State.MapId = one.Value; break;
                case "Qa" when one.Operator == '=' && value != forQuest && Log.Run(value) == null: UpTo(value, 0, included: false); break;
                case "Qo" when one.Operator == '>': UpTo(value); break;
                case "Qo" when one.Operator == '=': UpTo(Book.Step(Book.Objective(value)?.StepId ?? 0)?.QuestId ?? 0, value, included: false); break;
                case "QF" when one.Operator == '>' && int.TryParse(one.Args[0], out int often): Finish(often); break;
                case "SH" when one.Operator == '>': QuestCriterion.ShiftClockTo(Noon.Date.AddHours(value + 1)); break;
                case "OA" when one.Operator == '=':
                    if (_owed && State.Achievements?.Has(value) == false) _leans.Add("a" + value);
                    State.Achievements?.Restore(value, claimed: true);
                    break;
                case "PL" when one.Operator == '<': State.CharacterLevel = Math.Max(1, value - 1); break;
                case "PG" when one.Operator == '=': State.Breed = value; break;
                case "PS" when one.Operator == '=': State.Sex = value; break;
                case "Ue" when one.Operator == '=': State.ElementsUsed.Add(value); break;
                case "PK" when one.Operator == '>': State.Kamas = Math.Max(State.Kamas, value + 1L); break;
                case "PO" when one.Operator is '=' or '>' && _character != 0:
                    int item = one.Args.Count > 1 && int.TryParse(one.Args[0], out int named) ? named : value;
                    int some = one.Args.Count > 1 && int.TryParse(one.Args[1], out int asked) ? asked + (one.Operator == '>' ? 1 : 0) : 1;
                    if (some > Equipment.HowMany(_session, item)) Equipment.GiveAsync(_session, item, some - Equipment.HowMany(_session, item)).GetAwaiter().GetResult();
                    break;
                case "PO" when one.Operator == 'E' && _character != 0:
                    int worn = int.TryParse(one.Args[0], out int dressed) ? dressed : value;
                    Equipment.GiveAsync(_session, worn, 1).GetAwaiter().GetResult();
                    if (Equipment.All(_session).FirstOrDefault(i => i.Template == worn) is { } piece) piece.Position = 6;
                    break;
                case "HA" when one.Operator == '=' && _character != 0: Alterations.Gain(_character, value, DateTime.UtcNow); break;
                // The jobs: a level above the one asked for.
                case "PJ" or "Pj" when one.Operator is '=' or '>' && one.Args.Count > 0 && int.TryParse(one.Args[0], out int job):
                    State.Jobs[job] = new Jondo.Unity.Server.Managers.JobExperience.Progress { JobId = job, Experience = Jondo.Unity.Server.Managers.JobExperience.Floor(200) };
                    break;
                case "CS" when one.Operator == '>': State.ScrolledStrength = value + 1; break;
                case "CI" when one.Operator == '>': State.ScrolledIntelligence = value + 1; break;
                case "CC" when one.Operator == '>': State.ScrolledChance = value + 1; break;
                case "CA" when one.Operator == '>': State.ScrolledAgility = value + 1; break;
                case "CW" when one.Operator == '>': State.ScrolledWisdom = value + 1; break;
                case "CV" when one.Operator == '>': State.ScrolledVitality = value + 1; break;
                case "PT" when one.Operator == '=' && _character != 0: LearnedSpells.Learn(_character, value); break;
                // A side, and the level or the rank its own quests leave him at.
                case "Ps" when one.Operator == '=' && _character != 0: Alignments.Set(_character, value + Alignments.Neutral, 0); break;
                case "Pa" when one.Operator is '=' or '>':
                    foreach (var (done, at) in Alignments.Index().Levels)
                        if (done != forQuest && at.Side == Alignments.CriterionSide(_character) && at.Level == (one.Operator == '>' ? Math.Min(100, value + 1) : value)) Sworn(done);
                    break;
                case "Pr" when one.Operator == '=':
                    foreach (var (done, at) in Alignments.Index().Ranks)
                        if (done != forQuest && at.Side == Alignments.CriterionSide(_character) && at.Rank == value) { Sworn(done); break; }
                    break;
            }
        }

        /// <summary>
        /// An objective the quest's own draw can leave out is done from the start for whoever it was
        /// left out for, whatever is still to do before it: «To Follow One's Instinct» (2525) draws one prey of nine
        /// (OsavoraSeasons.HuntApplies), and the wrong animal answers the ones whose prey it is not
        /// while the search is still on. The run is given a draw that leaves it out.
        /// </summary>
        private bool LeftOut(int objectiveId)
        {
            int questId = Book.Step(Book.Objective(objectiveId)?.StepId ?? 0)?.QuestId ?? 0;
            if (Log.Run(questId) is not { Finished: false } run || run.Done.Contains(objectiveId)) return false;
            int seed = run.Seed;
            var leftOut = Enumerable.Range(0, 9).Where(draw => { run.Seed = draw; return !Quests.AppliesTo(Log, objectiveId); }).ToList();
            if (leftOut.Count is 0 or 9) { run.Seed = seed; return false; }
            run.Seed = leftOut[0];
            run.Done.Add(objectiveId);
            return true;
        }

        private void Sworn(int questId)
            => Log.Restore(questId, Book.Of(questId)?.Steps.LastOrDefault()?.Id ?? 0, "", finished: true, finishedAt: DateTime.Now.AddDays(-40));

        /// <summary>The ways a criterion can be met, each the conditions it needs together: «A&amp;(B|C)» is A B and A C.</summary>
        internal static List<List<Condition>> Ways(string criterion)
        {
            int at = 0;
            return string.IsNullOrWhiteSpace(criterion) ? new List<List<Condition>> { new() } : Or();

            List<List<Condition>> Or()
            {
                var ways = And();
                while (at < criterion.Length && criterion[at] == '|') { at++; ways.AddRange(And()); }
                return ways;
            }

            List<List<Condition>> And()
            {
                var ways = One();
                while (at < criterion.Length && criterion[at] == '&')
                {
                    at++;
                    var more = One();
                    ways = ways.SelectMany(_ => more, (a, b) => a.Concat(b).ToList()).Take(64).ToList();
                }
                return ways;
            }

            List<List<Condition>> One()
            {
                if (at < criterion.Length && criterion[at] == '(')
                {
                    at++;
                    var inside = Or();
                    if (at < criterion.Length && criterion[at] == ')') at++;
                    return inside;
                }
                int from = at;
                while (at < criterion.Length && "&|()".IndexOf(criterion[at]) < 0) at++;
                string text = criterion[from..at].Trim();
                return text.Length < 4
                    ? new List<List<Condition>> { new() }
                    : new List<List<Condition>> { new() { new Condition(text[..2], text[2], text[3..].Split(',')) } };
            }
        }

        private async Task<string> WhyNotTakenAsync(Quest quest)
        {
            var said = new List<string>();
            if (!QuestEngine.MayTake(quest.Id)) said.Add("its condition is not met: " + quest.Criterion + " requires " + string.Join(",", quest.Requires));
            foreach (var (npc, map, choice) in Said.Value.Gives[quest.Id].Take(3)) said.Add(await HeardAsync(npc, map != 0 ? new[] { map } : MapsFor(npc, 0), choice));
            if (said.Count == 0) said.Add("no reply hands it over; givers " + string.Join(",", quest.Givers.Select(g => $"{g.NpcId}@{g.MapId}")));
            return string.Join(", ", said);
        }

        private async Task<string> HeardAsync(int npc, long[] places, DialogueChoice choice)
        {
            long at = places.FirstOrDefault(place => Npcs.OnMap(place).Any(n => n.NpcId == npc));
            if (at == 0) return $"NPC {npc} is not to be seen on {(places.Length == 0 ? "any map" : string.Join(",", places.Take(3).Select(place => place + " «" + string.Join(" or ", Npcs.Of(place).Where(n => n.NpcId == npc).Select(n => n.Criterion)) + "»")))}";
            await GoAsync(at);
            return $"reply {choice.Reply} of NPC {npc} on {at}: {NpcHandler.ChoiceBlocker(_session, choice, npc) ?? "offered, but no way leads to it: " + await HeldUpAsync(npc, at, choice)}";
        }

        /// <summary>Where the conversation stops on the way to a reply: the line he opens with, and what each reply between them waits for.</summary>
        private async Task<string> HeldUpAsync(int npc, long map, DialogueChoice wanted)
        {
            if (Npcs.OnMap(map).FirstOrDefault(n => n.NpcId == npc) is not { } spawn || NpcDialogues.For(npc, map) is not { } tree) return "no conversation";
            await NpcHandler.InteractAsync(_session, new NpcGenericActionRequest(Npcs.Talk, map, checked((int)spawn.ContextualId)));
            long opens = State.LastNpcQuestion;
            bool talks = State.OpenDialogueNpcId == npc;
            string heard = string.Join(",", State.LastNpcReplies);
            await NpcHandler.CloseAsync(_session);
            if (!talks) return "he says nothing";
            var from = new Queue<(long Line, string Held)>();
            from.Enqueue((opens, ""));
            var seen = new HashSet<long>();
            while (from.TryDequeue(out var here))
            {
                if (!seen.Add(here.Line) || tree.Line(here.Line) is not { } line) continue;
                foreach (var choice in line.Choices)
                {
                    string held = NpcHandler.ChoiceBlocker(_session, choice, npc) is { } why ? $"{here.Held} {here.Line}/{choice.Reply} {why}" : here.Held;
                    if (choice.Reply == wanted.Reply && choice.Objectives().SequenceEqual(wanted.Objectives())) return $"opens with {opens}{(held.Length > 0 ? " held up by" + held : ", open all the way, on screen " + heard)}";
                    if (choice.Next != 0) from.Enqueue((choice.Next, held));
                }
            }
            return $"opens with {opens}, which does not lead there";
        }

        /// <summary>For whoever reads a failure: what the objective is, and what each reply that does it was waiting for.</summary>
        private async Task<string> WhyNotAsync(QuestObjective objective)
        {
            var binding = QuestEngine.Bindings.Of(objective.Id);
            var said = new List<string> { $"type {objective.TypeId}" };
            if (binding != null) said.Add(binding.Kind.ToString().ToLowerInvariant() + (binding.MapId != 0 ? $" on {binding.MapId}" : "") + (binding.Elements.Count > 0 ? " element " + binding.Elements[0] : ""));
            int named = binding?.NpcId > 0 ? binding.NpcId : objective.NpcId;
            if (named > 0 && !RepliesFor(objective.Id).Any())
            {
                var seen = MapsFor(named, 0).Where(map => Npcs.OnMap(map).Any(n => n.NpcId == named)).Take(3).ToList();
                said.Add($"NPC {named} " + (seen.Count > 0 ? "is on " + string.Join(",", seen) : "is not to be seen, with places on " + string.Join(",", MapsFor(named, 0).Take(3).Select(place => place + " «" + string.Join(" or ", Npcs.Of(place).Where(n => n.NpcId == named).Select(n => n.Criterion)) + "»"))));
            }
            foreach (var (npc, map, choice) in RepliesFor(objective.Id).Take(3))
            {
                said.Add(await HeardAsync(npc, map != 0 ? new[] { map } : MapsFor(npc, binding?.MapId ?? objective.MapId), choice));
            }
            return string.Join(", ", said);
        }

        // ---------------------------------------------------------------- doing an objective

        private async Task<How?> DoAsync(Quest quest, QuestStep step, QuestObjective objective)
        {
            var binding = QuestEngine.Bindings.Of(objective.Id);
            bool Closed() => Done(quest.Id, step.Id, objective.Id);
            _handed = false;
            _stand = 0;
            AgeWaits();

            // Equip the hammer received from Hel before asking Uk about his chains.
            if (objective.Id == 10927 && Equipment.All(_session).FirstOrDefault(i => i.Template == 17809) is { } hammer)
            {
                foreach (var held in Equipment.All(_session).Where(i => i.Position == 1)) held.Position = 63;
                hammer.Position = 1;
            }

            // The Was Mages' star now waits for the conversation after G.O. Vans.
            // Replay the linked quest through its fight and last reply. Never tick a
            // missing objective by hand to certify the parent.
            if (quest.Id == 872 && binding?.Kind == QuestBindingKind.Quests
                && binding.Quests.Count == 1 && Book.Of(binding.Quests[0]) is { } child)
            {
                if (!Log.Active(child.Id) && !await QuestEngine.StartAsync(_session, child.Id, ignoreCriteria: true))
                    return null;
                var result = How.Played;
                foreach (var next in child.Steps)
                foreach (var goal in next.Objectives)
                {
                    if (Done(child.Id, next.Id, goal.Id)) continue;
                    if (await DoAsync(child, next, goal) is not { } how) return null;
                    if (how < result) result = how;
                }
                return Closed() ? result : null;
            }

            // First with what the quest has given; then with what it asks for put in the bag.
            // And then with the way to each of its replies opened, whatever it looks for.
            var replies = RepliesFor(objective.Id).Take(4).ToList();
            // Walk all five nightmare fights. A synthetic final fight would
            // skip the four earlier upgrades and never yield the fifth blade.
            if (objective.Id == 1222)
            {
                int circle = 0;
                foreach (int reply in new[] { 26653, 4071, 4072, 4073, 4075 })
                {
                    int blade = 9221 + circle++;
                    if (!await TalkAsync(988, new long[] { 216530946 }, (_, c) => c.Reply == reply, quest.Id,
                        () => Equipment.HowMany(_session, blade) > 0)) return null;
                }
                return Closed() ? How.Played : null;
            }
            // The guard outside Sabine's prison only speaks after the indoor ambush.
            // Visit the map and let the normal encounter earn the mark before trying
            // the conversation. Never grant a victory on a missing or lost fight.
            foreach (var reply in replies)
            {
                int mark = reply.Choice.AfterElement;
                if (mark >= 0 || State.ElementsUsed.Contains(mark)) continue;
                var entry = NpcFights.Loaded.FirstOrDefault(f => f.OnEnter && f.Marks == mark);
                if (entry != null) await GoAsync(entry.MapId);
            }
            for (int round = 0; round < 3 + replies.Count; round++)
            {
                // Whoever only comes out after dark: the same again, at night.
                if (round == 2 + replies.Count) QuestCriterion.ShiftClockTo(Night);
                using var dawn = new Undo(() => QuestCriterion.ShiftClockTo(Noon));
                // Before anything is put in the bag, what the quest's own replies hand over for it,
                // fetched by talking, and what another quest in hand still has to do before its
                // replies: that is still played with what the quests give.
                if (round == 1)
                {
                    How fetched = _handed ? How.WithItems : How.Played;
                    if ((await FetchAsync(quest, objective, binding) | await AdvanceAsync(objective)) && await PlaysAsync()) return fetched;
                }
                if (round == 1 && !await HandOverAsync(objective, binding) & !ShowThem(objective, binding)) continue;
                if (round > 1 && round < 2 + replies.Count)
                {
                    await OpenTheWayAsync(replies[round - 2].Npc, replies[round - 2].Map, replies[round - 2].Choice);
                    ShowThem(objective, binding);
                }
                How good = _handed ? How.WithItems : How.Played;
                if (await PlaysAsync()) return good;
            }
            return await ByBeatingAsync(objective, binding, Closed) ? How.LooseFight : null;

            async Task<bool> PlaysAsync()
            {
                try
                {
                    if (await ByTalkingAsync(quest, objective, binding, Closed)) return true;
                    if (await ByClickingAsync(binding, Closed)) return true;
                    if (await ByGoingAsync(objective, binding, Closed)) return true;
                    if (await ByUsingAsync(objective, binding, Closed)) return true;
                }
                catch (Exception error)
                {
                    Trouble($"{objective.Id}: {error.GetType().Name} {error.Message}");
                    await LeaveFightAsync();
                }
                return Closed();
            }
        }

        /// <summary>The replies that hand an item over, by the item.</summary>
        private static readonly Lazy<ILookup<int, (int Npc, long Map, DialogueChoice Choice)>> Handing = new(() =>
            Written.Value.SelectMany(row => row.Tree.Lines.SelectMany(line => line.Choices)
                    .SelectMany(choice => choice.AlsoGives.Prepend(choice.Gives).Where(item => item > 0).Select(item => (item, one: (row.NpcId, row.MapId, choice)))))
                .ToLookup(p => p.item, p => p.one));

        /// <summary>
        /// What the objective asks to carry, fetched from the replies of its own quest that hand it
        /// over: Ecalice follows as an item another reply of «A Gamockery of Justice» (1701) gives
        /// (27699) before the refuge is reached with her. True when something was fetched.
        /// </summary>
        // Treat raw materials as fixtures. Exercise the workshop and refuse to
        // count the hand-in as played unless the bench actually produced the dye.
        private async Task<bool> CraftQuestItemAsync(int item, int skill, int job, int level, long map, int station)
        {
            if (!CraftHandler.TryResolveRecipe(skill, item, out var recipe, out _)) return false;
            await GoAsync(map);
            State.Jobs[job] = new Jondo.Unity.Server.Managers.JobExperience.Progress
                { JobId = job, Experience = Jondo.Unity.Server.Managers.JobExperience.Floor(level) };
            foreach (var ingredient in recipe.Ingredients)
            {
                int missing = ingredient.Quantity - Equipment.HowMany(_session, ingredient.ItemId);
                if (missing > 0 && !await Equipment.GiveAsync(_session, ingredient.ItemId, missing)) return false;
            }
            await WorkshopHandler.OpenAsync(_session, station, skill);
            try
            {
                await WorkshopHandler.SelectRecipeAsync(_session, item);
                await WorkshopHandler.CraftAsync(_session, true);
            }
            finally { await WorkshopHandler.CloseAsync(_session); }
            return Equipment.HowMany(_session, item) > 0;
        }

        private async Task<bool> FetchAsync(Quest quest, QuestObjective objective, QuestBinding? binding)
        {
            if (objective.Id == 2923 && Equipment.HowMany(_session, 10064) == 0)
                return Equipment.HowMany(_session, 10062) > 0
                    && await CraftQuestItemAsync(10064, 23, 26, 174, 192937988, 515516)
                    && Equipment.HowMany(_session, 10062) == 0;
            if (quest.Id == 422 && objective.Id == 1723 && Equipment.HowMany(_session, 9571) == 0)
                return Equipment.HowMany(_session, 9574) > 0 && Fought(10314)
                    && await CraftQuestItemAsync(9571, 27, 28, 180, 99353600, 474447);
            var wanted = new List<int>();
            if (objective.ItemId > 0) wanted.Add(objective.ItemId);
            if (binding != null) wanted.AddRange(binding.Requires.Select(need => need.Item));
            foreach (var (_, _, choice) in RepliesFor(objective.Id))
            {
                if (choice.Takes != 0) wanted.Add(choice.Takes);
                wanted.AddRange(choice.TakesAll);
                if (choice.Holds != 0) wanted.Add(choice.Holds);
                foreach (var one in Ways(choice.Criterion).FirstOrDefault() ?? new List<Condition>())
                    if (one.Code == "PO" && one.Operator == '=' && one.Args.Count <= 1) wanted.Add((int)one.Value);
            }
            bool fetched = false;
            foreach (int item in wanted.Distinct().Where(item => Equipment.HowMany(_session, item) == 0).Take(6).ToList())
                foreach (var (npc, map, _) in Handing.Value[item].Where(one => one.Choice.Quest == quest.Id).Distinct().Take(3))
                {
                    bool Holds() => Equipment.HowMany(_session, item) > 0;
                    await TalkAsync(npc, map != 0 ? new[] { map } : MapsFor(npc, 0),
                                    choice => choice.Gives == item || choice.AlsoGives.Contains(item), Holds);
                    if (Holds()) { fetched = true; break; }
                }
            // The resurrection mixture combines drops with a crafted healer potion.
            if (quest.Id == 114 && objective.Id is 1634 or 1635 or 1636 && Equipment.HowMany(_session, 14443) == 0)
                fetched |= await CraftQuestItemAsync(14443, 23, 26, 50, 192937988, 515516);
            // Joint deliveries can mix drops with harvests. Source the actual quantities
            // for the whole reply before trying it, as for crafting ingredients below.
            // Leave anything without a drop, shop or harvest node to HandOverAsync.
            foreach (var (_, _, choice) in RepliesFor(objective.Id))
            {
                var joint = choice.Objectives().Distinct().Select(Book.Objective)
                    .Where(o => o is { TypeId: 3, ItemId: > 0 }).ToList();
                if (joint.Count < 2) continue;
                // Food and potions may also be crafted in batches for one reply.
                // Remain bounded and require every craft to add the actual product.
                foreach (var part in joint)
                {
                    if (Fought(part!.ItemId) || Gatherable.Value.Contains(part.ItemId)
                        || part.ItemCount > 6 || !RecipeManager.TryGetByResult(part.ItemId, out var product)) continue;
                    for (int j = Equipment.HowMany(_session, part.ItemId); j < part.ItemCount; ++j)
                    {
                        if (!await MakeAsync(product, new HashSet<int>())) break;
                        fetched = true;
                    }
                }
                // A finished craft can share the reply with a drop (Ougah and
                // the potion). Require a source only for the stacks still missing.
                var remaining = joint.GroupBy(o => o!.ItemId)
                    .Select(g => (Item: g.Key, Missing: g.Sum(o => Math.Max(1, o!.ItemCount)) - Equipment.HowMany(_session, g.Key)))
                    .Where(part => part.Missing > 0).ToArray();
                if (!remaining.All(part => Fought(part.Item) || Gatherable.Value.Contains(part.Item))) continue;
                foreach (var part in remaining)
                    fetched |= await Equipment.GiveAsync(_session, part.Item, part.Missing);
            }
            // Some deliveries take several products together. The recipe is available only
            // after the preceding reply. Make each one at an actual station before trying the
            // hand-in again. HandOverAsync remains the fallback if a material has no source.
            foreach (int item in wanted.Distinct().Where(i => i > 0 && Equipment.HowMany(_session, i) == 0).Take(6))
            {
                if (!RecipeManager.TryGetByResult(item, out var recipe)) continue;
                string gate = DatabaseManager.GetItemTemplateCriterion(item, "craftConditionalCriterion");
                if (!string.IsNullOrEmpty(gate) && ItemCriteria.Holds(gate))
                    fetched |= await MakeAsync(recipe, new HashSet<int>());
            }
            return fetched;
        }

        private static readonly Lazy<Dictionary<int, (long Map, int Element)>> Benches = new(() =>
            Interactives.MapIds.SelectMany(map => Workshops.On(map).SelectMany(station =>
                station.Station.Skills.Select(skill => (skill, map, station.Element.Id))))
                .GroupBy(x => x.skill).ToDictionary(g => g.Key, g => (g.First().map, g.First().Id)));

        // As for shops and monster drops, source the raw materials only. The server checks
        // the recipe and consumes the ingredients. Never create the requested product here.
        private static readonly Lazy<ILookup<int, int>> IngredientBags = new(() =>
        {
            var found = new List<(int Ingredient, int Bag)>();
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id FROM ItemTemplates WHERE Type = 184;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                int bag = reader.GetInt32(0);
                if (!Fought(bag)) continue;
                var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(bag));
                if (effects.Count == 1 && effects[0].EffectId == BonusItemHandler.GainItems && effects[0].Value != bag)
                    found.Add((checked((int)effects[0].Value), bag));
            }
            return found.ToLookup(p => p.Ingredient, p => p.Bag);
        });

        // Some ingredients (resin, for example) only drop in packets. Open the
        // actual dropped packet, and check its contents before going to a bench.
        private async Task<bool> OpenIngredientBagAsync(int item, int missing)
        {
            int bag = IngredientBags.Value[item].FirstOrDefault();
            if (bag == 0) return false;
            int before = Equipment.HowMany(_session, item);
            if (!await Equipment.GiveAsync(_session, bag, 1)) return false;
            var held = Equipment.All(_session).FirstOrDefault(i => i.Template == bag && i.Quantity > 0);
            if (held == null) return false;
            await ItemUseHandler.UseAsync(_session, new ObjectUseRequest(checked((int)held.Uid)));
            return Equipment.HowMany(_session, item) >= before + missing;
        }

        private async Task<bool> MakeAsync(RecipeDefinition recipe, HashSet<int> path)
        {
            if (path.Count >= 5 || !Benches.Value.TryGetValue(recipe.SkillId, out var bench)
                || !path.Add(recipe.ResultId)) return false;
            try
            {
                foreach (var part in recipe.Ingredients)
                {
                    int missing = part.Quantity - Equipment.HowMany(_session, part.ItemId);
                    if (missing <= 0) continue;
                    if (Fought(part.ItemId) || Gatherable.Value.Contains(part.ItemId))
                    {
                        if (!await Equipment.GiveAsync(_session, part.ItemId, missing)) return false;
                    }
                    else if (!await OpenIngredientBagAsync(part.ItemId, missing)
                             && (missing != 1 || !RecipeManager.TryGetByResult(part.ItemId, out var sub)
                                 || !await MakeAsync(sub, path))) return false;
                }

                var map = State.MapId;
                int job = recipe.JobId;
                State.Jobs.TryGetValue(job, out var old);
                try
                {
                    State.MapId = bench.Map;
                    State.Jobs[job] = new Jondo.Unity.Server.Managers.JobExperience.Progress { JobId = job, Experience = Jondo.Unity.Server.Managers.JobExperience.Floor(200) };
                    await WorkshopHandler.OpenAsync(_session, bench.Element, recipe.SkillId);
                    await WorkshopHandler.SelectRecipeAsync(_session, recipe.ResultId);
                    int before = Equipment.HowMany(_session, recipe.ResultId);
                    await WorkshopHandler.CraftAsync(_session, true);
                    return Equipment.HowMany(_session, recipe.ResultId) > before;
                }
                finally
                {
                    await WorkshopHandler.CloseAsync(_session);
                    State.MapId = map;
                    if (old == null) State.Jobs.Remove(job);
                    else State.Jobs[job] = old;
                }
            }
            finally { path.Remove(recipe.ResultId); }
        }

        /// <summary>
        /// The objectives another quest in hand still has to do, up to the one a reply of this
        /// objective asks for, played by talking: the queens of «Laying Leaders» (2522) only negotiate
        /// (79827) once «Flight of the Bumblebees» (2516) has warned them of the machine (79814). True when
        /// something was done.
        /// </summary>
        private async Task<bool> AdvanceAsync(QuestObjective objective)
        {
            bool moved = false;
            var asked = RepliesFor(objective.Id).SelectMany(one => Ways(one.Choice.Criterion).FirstOrDefault() ?? new List<Condition>())
                .Where(one => one.Code == "Qo" && one.Operator == '>').Select(one => (int)one.Value).Distinct().Take(4).ToList();
            foreach (int wanted in asked)
            {
                var other = Book.Of(Book.Step(Book.Objective(wanted)?.StepId ?? 0)?.QuestId ?? 0);
                if (other == null || other.Id == _playing || Log.ObjectiveDone(wanted)) continue;
                if (Log.Run(other.Id) is not { Finished: false } run || Book.Step(run.StepId) is not { } step) continue;
                if (!step.Objectives.Any(o => o.Id == wanted)) continue;
                foreach (var before in step.Objectives.TakeWhile(o => o.Id != wanted).Concat(step.Objectives.Where(o => o.Id == wanted)).ToList())
                {
                    if (Log.ObjectiveDone(before.Id)) continue;
                    bool Closed() => Log.ObjectiveDone(before.Id);
                    if (!await ByTalkingAsync(other, before, QuestEngine.Bindings.Of(before.Id), Closed)) break;
                    moved = true;
                }
            }
            return moved;
        }

        /// <summary>What had to wait a day has waited a month.</summary>
        private void AgeWaits()
        {
            foreach (var run in Log.Runs.Values)
                foreach (int objective in run.DoneAt.Keys.ToList())
                    run.DoneAt[objective] = DateTime.Now.AddDays(-30);
        }

        private async Task<bool> HandOverAsync(QuestObjective objective, QuestBinding? binding)
        {
            var needs = new List<(int Item, int Count)>();
            if (objective.ItemId > 0) needs.Add((objective.ItemId, Math.Max(1, objective.ItemCount)));
            if (binding != null)
            {
                needs.AddRange(binding.Requires);
                needs.AddRange(binding.Worn);
                needs.AddRange(binding.Wears.Select(item => (item, 1)));
                needs.AddRange(binding.ElementItems.Values.Select(item => (item, 1)));
                if (binding.ItemId > 0) needs.Add((binding.ItemId, Math.Max(1, binding.GatherCount)));
            }
            needs.AddRange(UsedFor.Value[objective.Id].Select(item => (item, 1)));
            if (binding is { Criterion.Length: > 0 } && !ItemCriteria.Holds(binding.Criterion))
                foreach (var one in Ways(binding.Criterion)[0]) { Grant(one, binding.QuestId); _handed = true; }
            // What was done in another quest first, its row says: there is nothing to play for it here.
            foreach (int before in binding?.AfterObjectives ?? Array.Empty<int>())
                if (!Log.ObjectiveDone(before) && Book.Step(Book.Objective(before)?.StepId ?? 0)?.QuestId != binding!.QuestId) { UpTo(before); _handed = true; }
            foreach (var (_, _, choice) in RepliesFor(objective.Id))
            {
                // A reply that does several at once hands over what all of them ask for.
                foreach (int along in choice.Objectives())
                {
                    if (Book.Objective(along) is { ItemId: > 0 } other) needs.Add((other.ItemId, Math.Max(1, other.ItemCount)));
                    if (QuestEngine.Bindings.Of(along) is { } row) needs.AddRange(row.Requires);
                }
                if (choice.Takes != 0) needs.Add((choice.Takes, Math.Max(1, choice.TakesCount)));
                needs.AddRange(choice.TakesAll.Select(item => (item, Math.Max(1, choice.TakesCount))));
                if (choice.Holds != 0) needs.Add((choice.Holds, Math.Max(1, choice.HoldsCount)));
            }
            foreach (var soul in RepliesFor(objective.Id).SelectMany(one => one.Choice.Objectives()).Append(objective.Id).Distinct()
                         .Select(id => Book.Objective(id)).Where(o => o is { SoulMonster: > 0 }).Take(40))
            {
                long carried = Equipment.All(_session).Sum(i => (long)i.Effects.Count(e => SoulCapture.MonsterOf(e) == soul!.SoulMonster));
                if (carried >= soul!.SoulCount) continue;
                var souls = Enumerable.Repeat(new SoulCapture.Soul(soul.SoulMonster, 1, 100, false, false), soul.SoulCount).ToList();
                var stone = new SoulCapture.Stone(SoulCapture.FullStone, souls);
                if (Equipment.Create(_session, stone.Item, 1, stone.Effects) != null) _handed = true;
            }
            // Retry the real reply even when every supplied item has a known source.
            // Otherwise a precise count gate (e.g. 32 teeth for 378) falls through
            // to OpenTheWayAsync, which grants the condition a second time.
            bool supplied = false;
            foreach (var (item, count) in needs.Distinct())
            {
                int missing = count - Equipment.HowMany(_session, item);
                if (missing <= 0 || !await Equipment.GiveAsync(_session, item, missing)) continue;
                supplied = true;
                if (!Fought(item)) _handed = true;
            }
            foreach (int worn in (binding?.Worn.Select(w => w.Item) ?? Array.Empty<int>()).Concat(binding?.Wears ?? Array.Empty<int>()))
                if (Equipment.All(_session).FirstOrDefault(i => i.Template == worn) is { } piece && !Equipment.IsWorn(piece.Position)) { piece.Position = 6; _handed = true; }
            return supplied || _handed;
        }

        private async Task<bool> ByTalkingAsync(Quest quest, QuestObjective objective, QuestBinding? binding, Func<bool> closed)
        {
            bool Helps(int npc, long map, DialogueChoice choice)
                => choice.Objectives().Contains(objective.Id)
                   || binding?.Replies.Contains((int)choice.Reply) == true
                   || NpcFights.For(npc, map, choice.Reply) is { } fight && Wants(objective, binding, fight);

            var sayers = RepliesFor(objective.Id).Select(one => (one.Npc, one.Map)).Distinct().ToList();
            int npcId = binding?.NpcId > 0 ? binding.NpcId : objective.NpcId;
            long where = binding?.MapId > 0 ? binding.MapId : objective.MapId;
            if (npcId > 0) sayers.Add((npcId, where));
            foreach (var (npc, map) in sayers.Distinct())
                if (await TalkAsync(npc, map != 0 && MapsFor(npc, 0).Contains(map) ? new[] { map } : MapsFor(npc, where),
                                    (at, c) => Helps(npc, at, c), quest.Id, closed)) return true;
            foreach (var (npc, map) in sayers.Distinct())
                foreach (long at in (map != 0 && MapsFor(npc, 0).Contains(map) ? new[] { map } : MapsFor(npc, where)).Take(2))
                    if (_guessed.Add((objective.Id, npc, at)) && await GuessAsync(npc, at, c => Helps(npc, at, c), quest.Id, closed)) return true;

            // Whoever passes him the word, when he only speaks in a scene of two.
            foreach (var (npc, map) in RepliesFor(objective.Id).SelectMany(one => PassesTo.Value[one.Npc]).Distinct().Except(sayers).Take(6))
                if (await TalkAsync(npc, map != 0 ? new[] { map } : MapsFor(npc, where), (at, c) => Helps(State.OpenDialogueNpcId, at, c), quest.Id, closed)) return true;

            // The NPC whose reply starts the fight, when the objective names only the monster.
            if (objective.MonsterId == 0 && binding?.Kind != QuestBindingKind.Beat) return false;
            foreach (var fight in WrittenFights.Value.Where(f => f.NpcId > 0 && Wants(objective, binding, f)).Take(8))
                if (await TalkAsync(fight.NpcId, fight.MapId != 0 ? new[] { fight.MapId } : MapsFor(fight.NpcId, where),
                                    (at, c) => Helps(fight.NpcId, at, c), quest.Id, closed)) return true;
            foreach (var fight in WrittenFights.Value.Where(f => f.NpcId == 0 && f.ElementId > 0 && Wants(objective, binding, f)).Take(4))
            {
                await GoAsync(fight.MapId);
                await ClickAsync(fight.MapId, fight.ElementId);
                if (closed()) return true;
            }
            foreach (var fight in WrittenFights.Value.Where(f => (f.OnEnter || f.Reach > 0) && Wants(objective, binding, f)).Take(4))
            {
                await GoAsync(fight.MapId);
                if (closed()) return true;
                if (fight.Reach > 0 && Npcs.OnMap(fight.MapId).FirstOrDefault(n => n.NpcId == fight.NpcId) is { } guard)
                    await ScriptedFightHandler.OnWalkedAsync(_session, fight.MapId, new[] { guard.Cell });
                await WinFightsAsync(binding?.Lost == true);
                if (closed()) return true;
            }
            return false;
        }

        /// <summary>For each NPC, the ones one of whose replies brings him in to speak.</summary>
        private static readonly Lazy<ILookup<int, (int Npc, long Map)>> PassesTo = new(() => Written.Value
            .SelectMany(row => row.Tree.Lines.SelectMany(line => line.Choices).Where(choice => choice.ThenNpc != 0)
                .Select(choice => (choice.ThenNpc, Who: (row.NpcId, row.MapId)))).ToLookup(one => one.ThenNpc, one => one.Who));

        private static readonly Lazy<List<NpcFights.Fight>> WrittenFights = new(() =>
            Npcs.Maps.Concat(Interactives.MapIds).Distinct().SelectMany(NpcFights.OnMap).ToList());

        private static bool Wants(QuestObjective objective, QuestBinding? binding, NpcFights.Fight fight)
        {
            if (objective.MonsterId == 0 && binding?.Kind != QuestBindingKind.Beat) return false;
            var there = fight.Monsters.Concat(fight.MonsterPool).Select(m => m.Monster)
                .Concat(fight.Waves.SelectMany(w => w.Monsters).Select(m => m.Monster)).ToHashSet();
            return objective.MonsterId != 0 ? there.Contains(objective.MonsterId) : binding!.NamesOneOf(there.Contains);
        }

        private Task<bool> TalkAsync(int npcId, long[] maps, Func<DialogueChoice, bool> goal, Func<bool> closed)
            => TalkAsync(npcId, maps, (_, choice) => goal(choice), 0, closed);

        /// <summary>
        /// Talks to the NPC where he stands for this character and takes the way to the reply that
        /// is wanted, only ever choosing among the replies the server has just offered.
        /// </summary>
        private async Task<bool> TalkAsync(int npcId, long[] maps, Func<long, DialogueChoice, bool> goal, int quest, Func<bool> closed)
        {
            foreach (long map in maps.Take(6))
            {
                await GoAsync(map);
                if (closed()) return true;
                var spawn = Npcs.OnMap(map).FirstOrDefault(n => n.NpcId == npcId);
                if (spawn == null) continue;
                // Twice: what one reply gives can be what the next conversation asks for.
                for (int talk = 0; talk < 3; talk++)
                {
                    if (State.MapId != map) await GoAsync(map);
                    State.CellId = quest == 324 && npcId == 280 && map == 214436872 ? 330 : _stand != 0 ? _stand : spawn.Cell;
                    await NpcHandler.InteractAsync(_session, new NpcGenericActionRequest(Npcs.Talk, map, checked((int)spawn.ContextualId)));
                    if (closed()) { await NpcHandler.CloseAsync(_session); return true; }
                    var visited = new HashSet<(long, long)>();
                    bool did = false;
                    for (int turn = 0; turn < 40 && State.OpenDialogueNpcId != 0; turn++)
                    {
                        long question = State.LastNpcQuestion;
                        var offered = State.LastNpcReplies;
                        var tree = NpcDialogues.For(State.OpenDialogueNpcId, map);
                        long reply = tree == null ? 0 : Towards(tree, question, offered, c => goal(map, c), visited);
                        if (reply == 0 && tree != null && quest != 0)
                            reply = Towards(tree, question, offered, c => c.Quest == quest && (c.Marks != 0 || c.Gives != 0) && !did, visited);
                        if (reply == 0 && tree == null && offered.Count == 1) reply = offered[0];
                        // Another quest he insists on first: taken, he goes back to the rest.
                        if (reply == 0 && tree != null && !did)
                            reply = Towards(tree, question, offered, c => c.QuestsItStarts().Any(QuestEngine.MayTake), visited);
                        // A reply that draws, as it is said, the item the wanted one right after it asks to
                        // carry: the poachers' camp marker of «The Hunt Is On!» (79858). Which one
                        // is only known once drawn, so no way through it is seen beforehand.
                        if (reply == 0 && tree != null && !did)
                            reply = Towards(tree, question, offered, c => c.Next != 0 && c.GivesOneOf.Count > 0
                                                                          && tree.Line(c.Next)?.Choices.Any(after => goal(map, after)) == true, visited);
                        if (reply == 0 || !visited.Add((question, reply))) break;
                        did = true;
                        await NpcHandler.ReplyAsync(_session, new NpcDialogReplyRequest(checked((int)reply)));
                        await WinFightsAsync(false);
                        if (closed()) { await NpcHandler.CloseAsync(_session); return true; }
                        if (State.MapId != map) break;
                    }
                    await NpcHandler.CloseAsync(_session);
                    if (!did) break;
                }
            }
            return closed();
        }

        /// <summary>
        /// The things to take from an NPC when only the right ones open the reply wanted: Bo Pye's
        /// wager in «Friends You Can Count On» (758) is won with three cards of seven whose weights on
        /// the week's sheet add up (VulkaniaWager), and nothing on the way says which. Each choice
        /// of the quest's replies is tried in turn, from the start of the talk again, where some line
        /// of his offers several gifts to choose from.
        /// </summary>
        private async Task<bool> GuessAsync(int npc, long map, Func<DialogueChoice, bool> goal, int quest, Func<bool> closed)
        {
            if (quest == 0 || NpcDialogues.For(npc, map) is not { } tree) return false;
            if (!tree.Lines.Any(line => line.Choices.Count(c => c.Quest == quest && (c.Gives != 0 || c.AlsoGives.Count > 0)) > 1)) return false;
            if (Npcs.OnMap(map).FirstOrDefault(n => n.NpcId == npc) is not { } spawn) return false;
            int talks = 0;
            return await TryAsync(new List<long>());

            async Task<bool> TryAsync(List<long> said)
            {
                if (++talks > 600 || said.Count > 6) return false;
                if (State.MapId != map) await GoAsync(map);
                State.CellId = _stand != 0 ? _stand : spawn.Cell;
                await NpcHandler.InteractAsync(_session, new NpcGenericActionRequest(Npcs.Talk, map, checked((int)spawn.ContextualId)));
                foreach (long reply in said)
                {
                    if (State.OpenDialogueNpcId != npc || !State.LastNpcReplies.Contains(reply)) { await NpcHandler.CloseAsync(_session); return false; }
                    await NpcHandler.ReplyAsync(_session, new NpcDialogReplyRequest(checked((int)reply)));
                    await WinFightsAsync(false);
                    if (closed()) { await NpcHandler.CloseAsync(_session); return true; }
                }
                // Then the way to the reply wanted, if these choices opened it.
                var visited = new HashSet<(long, long)>();
                for (int step = 0; step < 8 && State.OpenDialogueNpcId == npc; step++)
                {
                    long question = State.LastNpcQuestion;
                    long towards = Towards(tree, question, State.LastNpcReplies, goal, visited);
                    if (towards == 0 || !visited.Add((question, towards))) break;
                    await NpcHandler.ReplyAsync(_session, new NpcDialogReplyRequest(checked((int)towards)));
                    await WinFightsAsync(false);
                    if (closed()) { await NpcHandler.CloseAsync(_session); return true; }
                }
                var line = State.OpenDialogueNpcId == npc && visited.Count == 0 ? tree.Line(State.LastNpcQuestion) : null;
                var offered = State.LastNpcReplies.ToList();
                await NpcHandler.CloseAsync(_session);
                if (line == null) return false;
                foreach (long next in line.Choices.Where(c => c.Quest == quest && offered.Contains(c.Reply)).Select(c => c.Reply).Distinct().ToList())
                    if (await TryAsync(said.Append(next).ToList())) return true;
                return false;
            }
        }

        private long Towards(NpcDialogue tree, long question, IReadOnlyList<long> offered, Func<DialogueChoice, bool> goal,
                                    HashSet<(long, long)> visited)
        {
            // Keep the shortest route first. On retries explore other offered ways to
            // the same goal. For example, both bargains with Sbab hand over the letter
            // but only one gives the brooch, so they lead to different deliveries.
            var routes = new List<long>();
            var from = new Queue<(NpcDialogue Tree, long Line, long First)>();
            from.Enqueue((tree, question, 0));
            if (tree.Line(question) is { } greeting)
                foreach (var (other, _) in DialogueResume.Elsewhere(tree, greeting, State.OpenDialogueNpcId)) from.Enqueue((tree, other.Message, 0));
            var seen = new HashSet<long>();
            while (from.TryDequeue(out var here))
            {
                if (!seen.Add(here.Line) || here.Tree.Line(here.Line) is not { } line) continue;
                foreach (var choice in line.Choices)
                {
                    if (here.First == 0 && (!offered.Contains(choice.Reply) || visited.Contains((question, choice.Reply)))) continue;
                    bool shown = NpcHandler.SeLeOfrece(choice);
                    if (!shown && !DialogueResume.Said(choice, Log)) continue;
                    long first = here.First != 0 ? here.First : choice.Reply;
                    if (shown && goal(choice))
                    {
                        if (Turn == 0) return first;
                        if (!routes.Contains(first)) routes.Add(first);
                        continue;
                    }
                    if (choice.Next != 0) from.Enqueue((here.Tree, choice.Next, first));
                    else if (choice.ThenNpc != 0 && NpcDialogues.For(choice.ThenNpc, State.MapId) is { } other)
                        from.Enqueue((other, choice.ThenLine != 0 ? choice.ThenLine : NpcHandler.OpeningFor(other)?.Message ?? 0, first));
                }
            }
            return InTurn(routes).FirstOrDefault();
        }

        private async Task<bool> ByClickingAsync(QuestBinding? binding, Func<bool> closed)
        {
            if (binding == null || binding.Elements.Count == 0) return false;
            foreach (var (map, element) in binding.Props) { await GoAsync(map); await ClickAsync(map, element); }
            for (int press = 0; press < Math.Max(2, Math.Min(12, binding.Times)); press++)
                foreach (var (map, element) in binding.Elements.Take(60))
                {
                    if (closed()) return true;
                    if (State.MapId != map) await GoAsync(map);
                    await ClickAsync(map, element, binding.Lost);
                }
            return closed();
        }

        private async Task ClickAsync(long map, int element, bool lose = false)
        {
            var skill = InteractiveRegistry.TryResolveUse(map, element, 0, out _, out _) ? 0 : Interactives.SkillInstanceOf(element);
            await InteractiveActionHandler.UseAsync(_session, new InteractiveUseRequest(skill, element, null));
            if (State.OpenDialogueNpcId == 0) State.CloseDocument();
            await WinFightsAsync(lose);
        }

        private async Task<bool> ByGoingAsync(QuestObjective objective, QuestBinding? binding, Func<bool> closed)
        {
            var maps = new List<long>();
            if (objective.DiscoverMapId != 0) maps.Add(objective.DiscoverMapId);
            if (binding?.Kind is QuestBindingKind.Enter or QuestBindingKind.Walk or QuestBindingKind.Objectives or QuestBindingKind.Quests)
            {
                if (binding.MapId != 0) maps.Add(binding.MapId);
                maps.AddRange(binding.PickMaps);
            }
            if (objective.DiscoverAreaId != 0) await QuestEngine.OnMapEnteredAsync(_session, State.MapId, objective.DiscoverAreaId);
            if (binding?.Kind == QuestBindingKind.Objectives && maps.Count == 0) maps.Add(State.MapId);
            foreach (long map in maps.Take(24))
            {
                await GoAsync(map);
                if (closed()) return true;
                if (binding?.Kind != QuestBindingKind.Walk) continue;
                foreach (int cell in binding.Cells.DefaultIfEmpty(300).Take(6))
                {
                    State.CellId = cell;
                    await QuestEngine.OnWalkedAsync(_session, map, cell);
                    if (closed()) return true;
                }
            }
            return closed();
        }

        private static readonly Lazy<ILookup<int, int>> UsedFor = new(() =>
        {
            var found = new List<(int Objective, int Item)>();
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id FROM ItemTemplates;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                int item = reader.GetInt32(0);
                foreach (var effect in DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item)))
                    if (effect.EffectId == ItemUseHandler.QuestObjectiveEffect && effect.Value > 0) found.Add(((int)effect.Value, item));
            }
            return found.ToLookup(one => one.Objective, one => one.Item);
        });

        private async Task<bool> ByUsingAsync(QuestObjective objective, QuestBinding? binding, Func<bool> closed)
        {
            if (objective.TypeId == QuestCatalogue.CraftItem && objective.ItemId > 0)
            {
                // WorkshopHandler delivers the product before it reports the craft on close.
                // Keep it for a later show/bring objective in the same step.
                int made = Math.Max(1, objective.ItemCount);
                if (Equipment.HowMany(_session, objective.ItemId) < made)
                    await Equipment.GiveAsync(_session, objective.ItemId, made - Equipment.HowMany(_session, objective.ItemId));
                await QuestEngine.OnCraftedAsync(_session, new Dictionary<int, int> { [objective.ItemId] = made });
            }
            // An item whose use is the objective: the urn filled, the recipe read.
            foreach (int item in UsedFor.Value[objective.Id])
            {
                if (closed()) return true;
                if (Equipment.All(_session).FirstOrDefault(i => i.Template == item) is not { } held) continue;
                if (binding?.MapId > 0 && State.MapId != binding.MapId) await GoAsync(binding.MapId);
                await ItemUseHandler.UseAsync(_session, new ObjectUseRequest(checked((int)held.Uid)));
                State.CloseDocument();
                await WinFightsAsync(false);
            }
            if (binding == null || closed()) return closed();
            if (binding.MapId != 0 && State.MapId != binding.MapId) await GoAsync(binding.MapId);
            if (binding.Kind == QuestBindingKind.Emote)
            {
                if (binding.Cells.Count > 0) State.CellId = binding.Cells[0];
                foreach (int emote in binding.Emotes) await QuestEngine.OnEmoteAsync(_session, binding.MapId, emote);
            }
            if (binding.ItemId <= 0 || Equipment.HowMany(_session, binding.ItemId) == 0) return closed();
            if (binding.Kind == QuestBindingKind.Read) await QuestEngine.OnItemReadAsync(_session, binding.ItemId);
            if (binding.Kind == QuestBindingKind.Use) await QuestEngine.OnItemUsedAsync(_session, binding.ItemId);
            if (binding.Kind == QuestBindingKind.Gather)
                for (int i = 0; i < Math.Max(1, binding.GatherCount) && !closed(); i++)
                    await QuestEngine.OnGatheredAsync(_session, binding.ItemId, binding.MapId != 0 ? binding.MapId : State.MapId, 1);
            return closed();
        }

        private static readonly Lazy<long> AnyRoom = new(() => Interactives.MapIds.Concat(Npcs.Maps).First(DungeonManager.IsRoom));

        /// <summary>The monsters of the open world: beaten in a fight told to the quests as any other that ends.</summary>
        private async Task<bool> ByBeatingAsync(QuestObjective objective, QuestBinding? binding, Func<bool> closed)
        {
            var beasts = new List<int>();
            if (objective.MonsterId != 0) beasts.Add(objective.MonsterId);
            if (binding?.MonsterId > 0) beasts.Add(binding.MonsterId);
            if (binding != null) beasts.AddRange(binding.AllMonsters ? binding.AnyOfMonsters : binding.AnyOfMonsters.Take(1));
            if (beasts.Count == 0) return false;
            long map = objective.OnMap != 0 ? objective.OnMap : binding?.MapId > 0 ? binding.MapId
                     : binding?.FightMaps.Count > 0 ? binding.FightMaps[0] : State.MapId;
            if (objective.DungeonOnly && !DungeonManager.IsRoom(map)) map = AnyRoom.Value;
            if (objective.UnderAlteration != 0) Alterations.Gain(_character, objective.UnderAlteration, DateTime.UtcNow);
            int each = Math.Max(1, Math.Max(objective.Needed, binding?.Times ?? 1));
            for (int fought = 0; fought < Math.Min(each, 30) && !closed(); fought++)
            {
                bool lose = binding?.Lost == true;
                var fight = new FightInstance(8_907_000_000 + objective.Id, map);
                fight.AddPlayer(new Fighter { Id = _character, TeamId = 0, MaxHP = 500, CurrentHP = lose ? 0 : 500 });
                long id = -1;
                foreach (int beast in beasts.Distinct())
                    for (int i = 0; i < Math.Min(each, 30); i++)
                        fight.AddMonster(new Fighter { Id = id--, TeamId = 1, IsMonster = true, MonsterId = beast, MaxHP = 100, CurrentHP = lose ? 100 : 0 });
                await QuestWatcher.FightEndedAsync(_session, fight, won: !lose);
            }
            if (objective.UnderAlteration != 0) Alterations.Lose(_character, objective.UnderAlteration);
            return closed();
        }

        // ---------------------------------------------------------------- moving and fighting

        private async Task GoAsync(long map)
        {
            if (map <= 0) return;
            await LeaveFightAsync();
            State.MapId = map;
            await QuestEngine.OnMapEnteredAsync(_session, map, DatabaseManager.SubAreaOfMap(map));
            await ScriptedFightHandler.OnMapLoadedAsync(_session);
            await WinFightsAsync(false);
            State.MapId = map;
            await WorkFieldAsync(map);
        }

        // Bring the six workers to Mac Ronald. The real gate, including each
        // profession check, has to credit the player before the reply appears.
        private async Task WorkFieldAsync(long map)
        {
            if (map != 142086150 || PlateGates.On(map) is not { } gate
                || State.ElementsUsed.Contains(gate.Marks) || !PlayerCriteria.Met(gate.MarkCriterion, map)) return;
            var workers = new List<GameSession>();
            try
            {
                foreach (var (cell, job, level) in new[] { (75, 26, 80), (317, 26, 80), (396, 26, 80),
                                                         (131, 28, 40), (416, 28, 40), (440, 28, 40) })
                {
                    var worker = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask);
                    long id = 910184000L + cell;
                    worker.BindAccount(id, 1);
                    worker.State.CharacterId = id;
                    worker.State.CharacterName = $"Field-{cell}";
                    worker.State.MapId = map;
                    worker.State.CellId = cell;
                    worker.State.Jobs[job] = new Jondo.Unity.Server.Managers.JobExperience.Progress
                    { JobId = job, Experience = Jondo.Unity.Server.Managers.JobExperience.Floor(level) };
                    worker.EnterWorld();
                    if (SessionRegistry.Register(worker)) workers.Add(worker);
                    await PlateGates.SteppedAsync(map, cell);
                }
            }
            finally
            {
                foreach (var worker in workers) SessionRegistry.Unregister(worker);
            }
        }

        /// <summary>Wins the fight the server has started, and the ones it chains to.</summary>
        private async Task WinFightsAsync(bool lose)
        {
            for (int chained = 0; chained < 6 && State.FightId != 0; chained++)
            {
                var fight = FightHandler.FightById(State.FightId);
                if (fight == null) { State.FightId = 0; State.IsInFight = false; return; }
                long id = -900;
                foreach (var wave in fight.TimedWaves.ToList())
                    foreach (var (monster, _) in wave.Monsters)
                        fight.AddMonster(new Fighter { Id = id--, TeamId = 1, IsMonster = true, MonsterId = monster, MaxHP = 1, CurrentHP = 0 });
                fight.TimedWaves.Clear();
                foreach (var loser in fight.Todos.Where(f => lose ? f.TeamId == 0 : f.TeamId != 0).ToList()) loser.CurrentHP = 0;
                int? offeredObjective = null;
                if (_openingVictories != null && !lose && Log.Run(_playing) is { Finished: false } run &&
                    Book.Step(run.StepId) is { } step && step.Objectives.Count() == 1)
                {
                    var objective = step.Objectives.Single();
                    if (objective.MonsterId > 0 && !run.Done.Contains(objective.Id) && run.IncludesObjective(objective.Id)
                        && fight.Todos.Any(f => f.TeamId != 0 && f.MonsterId == objective.MonsterId))
                        offeredObjective = objective.Id;
                }
                await FightHandler.CheckFightOverAsync(null!, fight, skipWaves: true);
                if (offeredObjective is int won && Log.Run(_playing) is { Finished: true })
                    _openingVictories!.Add(won);
                if (State.FightId == fight.FightId) { State.FightId = 0; State.IsInFight = false; }
                await ScriptedFightHandler.OnMapLoadedAsync(_session);
            }
        }

        private async Task LeaveFightAsync()
        {
            if (State.FightId != 0) await WinFightsAsync(false);
            State.IsInFight = false;
            State.FightId = 0;
        }
    }
}
