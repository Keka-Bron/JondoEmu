using System;
using System.Collections.Generic;
using System.Text;

namespace Jondo.Unity.World.Quests
{
    /// <summary>Where one character has got to on one quest.</summary>
    public sealed class QuestRun
    {
        public QuestRun(int questId, int stepId)
        {
            QuestId = questId;
            StepId = stepId;
        }

        public int QuestId { get; }

        /// <summary>
        /// What the run's random picks are drawn from (<see cref="QuestPicks"/>), chosen when the
        /// quest is started so that a quest taken again draws again, and saved with the run so that
        /// the draw survives a reconnect or a restart. Zero for a run saved before it existed, which
        /// still draws, always the same way.
        /// </summary>
        public int Seed { get; set; }

        // Resolution has five mutually exclusive interviews in a single step.
        // Store the selected objective in the existing persisted choice, as for other branches.
        public bool IncludesObjective(int id)
            => QuestId switch
            {
                // A simulation displays its assigned guardian and the return to its Tiwabbit.
                2103 when Seed is >= 15508 and <= 15534 or 15709 or 15710 or >= 19102 and <= 19106 => id == Seed || id == 15535,
                2104 when Seed is >= 15361 and <= 15387 or 15711 or >= 19096 and <= 19101 => id == Seed || id == 15388,
                2105 when Seed is >= 15478 and <= 15504 or 15712 or 15713 or >= 19091 and <= 19095 => id == Seed || id == 15505,
                // Lired's note points to one of four sculptors, each with a matching
                // bouquet, drink and local workbench. Keep that choice on reconnect.
                2108 when id is >= 15644 and <= 15663 => (id - 15644) / 5 == (Seed & 3),
                // Sbab accepts either delivery. The handed-in one persists across reconnects.
                399 when id == 9713 => !Done.Contains(9714),
                399 when id == 9714 => !Done.Contains(9713),
                750 => id is < 4811 or > 4815 || Seed is < 4811 or > 4815 || Seed == id,
                // The two employers in 936 ask to see the same supplies. The prior
                // choice in Tarad Bay determines which half of each pair is listed.
                936 when id is 5665 or 5675 or 5677 or 5679 or 5684 => Seed != 1451,
                936 when id is 5666 or 5676 or 5678 or 5680 or 5685 => Seed != 1453,
                _ => true
            };


        /// <summary>The step being worked on. Zero once the quest is over.</summary>
        public int StepId { get; internal set; }

        /// <summary>Whether the whole quest is done.</summary>
        public bool Finished { get; internal set; }

        /// <summary>
        /// When it was last done, which says when a daily or weekly quest comes back
        /// (<see cref="Quest.OpensAgain"/>). Default when the run ended before this was kept.
        /// </summary>
        public DateTime FinishedAt { get; internal set; }

        /// <summary>The saved start of a timed attempt, in Unix seconds.</summary>
        public long AttemptStartedAt { get; set; }

        /// <summary>A previous win to retain if a repeatable assignment is returned unfinished.</summary>
        public long PreviousCompletion { get; set; }

        /// <summary>
        /// The objectives ticked off on the step in hand.
        /// </summary>
        /// <remarks>
        /// Cleared when the step changes, on purpose: the client is told the objectives of the
        /// current step and nothing else, and keeping the old ones would mean a repeatable quest's
        /// second run started with everything already done.
        /// </remarks>
        public HashSet<int> Done { get; } = new HashSet<int>();

        /// <summary>
        /// How far along an objective that needs several of something is.
        /// </summary>
        /// <remarks>
        /// Only the objectives that count things ever appear here, and only while they are part
        /// way: as soon as one reaches what it needs it moves to <see cref="Done"/> and its tally
        /// is dropped. Keeping finished tallies would double the size of the row for no gain, and
        /// would make "is it done" answerable two different ways, which is how the two answers end
        /// up disagreeing.
        /// </remarks>
        public Dictionary<int, int> Counted { get; } = new Dictionary<int, int>();

        /// <summary>
        /// When each objective of the step in hand was ticked off, for the replies that have to
        /// wait a while after one: Trimpize needs some minutes to forge the pendulum once he has
        /// the chain, the ebony and the scalp.
        /// </summary>
        /// <remarks>
        /// Kept in memory only. A character who logs out in between comes back to an objective
        /// with no time against it, and that counts as time enough: the wait is a pause in a
        /// conversation, not something worth a column.
        /// </remarks>
        public Dictionary<int, DateTime> DoneAt { get; } = new Dictionary<int, DateTime>();

        public override string ToString()
            => Finished ? $"quest {QuestId} finished" : $"quest {QuestId} on step {StepId}";
    }

    /// <summary>What ticking an objective off changed.</summary>
    /// <remarks>
    /// <see cref="FinishedStep"/> is carried rather than worked out afterwards on purpose. The
    /// packet that tells the client a step is done names the step that <em>was</em> in hand, and
    /// by the time the caller sees this the log has already moved on — so the caller would have to
    /// find it by walking the quest's step list backwards from the new one, which is both fiddly
    /// and wrong for the last step of a quest, where there is no new one to walk back from.
    /// </remarks>
    public readonly struct QuestMove
    {
        public QuestMove(bool objectiveTicked, int finishedStep, int nextStep, bool questFinished,
                         int tickedObjective = 0)
        {
            ObjectiveTicked = objectiveTicked;
            TickedObjective = tickedObjective;
            FinishedStep = finishedStep;
            NextStep = nextStep;
            QuestFinished = questFinished;
        }

        /// <summary>False when the objective was already done, or was not part of this step.</summary>
        public bool ObjectiveTicked { get; }

        /// <summary>The objective that was just finished, when one was; zero for a partial count or a whole step.</summary>
        public int TickedObjective { get; }

        /// <summary>The step that was just completed. Zero when none was.</summary>
        public int FinishedStep { get; }

        /// <summary>True when that was the last objective the step wanted.</summary>
        public bool StepFinished => FinishedStep != 0;

        /// <summary>The step now in hand. Zero when the quest is over.</summary>
        public int NextStep { get; }

        public bool QuestFinished { get; }

        /// <summary>Nothing happened, so nothing needs sending to the client.</summary>
        public bool Nothing => !ObjectiveTicked && !StepFinished && !QuestFinished;

        public static QuestMove None => new QuestMove(false, 0, 0, false);
    }

    /// <summary>
    /// One character's quest log: what is under way, how far, and what is over.
    /// </summary>
    /// <remarks>
    /// Deliberately knows nothing about the server, the database or the wire. It is the piece that
    /// decides <em>what happened</em>, and everything about telling the client and writing it down
    /// is somebody else's job — which is what lets the whole thing be tested without a running
    /// server, and lets the editor show a character's progress without linking against one.
    ///
    /// It implements <see cref="IQuestFacts"/> so that a start condition can be judged straight
    /// against it. Level and map are not its business, so they come in from outside.
    ///
    /// <b>Not thread-safe, on purpose.</b> One of these belongs to one character and is touched
    /// from that character's connection. Locking it would suggest it can be shared, which would be
    /// a worse mistake than the one the lock prevents.
    /// </remarks>
    public sealed class QuestLog : IQuestFacts
    {
        private readonly Dictionary<int, QuestRun> _runs = new Dictionary<int, QuestRun>();
        private readonly QuestCatalogue _book;

        public QuestLog(QuestCatalogue book, Func<int> level, Func<long> map,
                        Func<string, long?>? scalar = null, Func<int, bool>? achievement = null,
                        Func<string, long, string, long?>? count = null)
        {
            _book = book;
            _level = level;
            _map = map;
            _scalar = scalar;
            _achievement = achievement;
            _count = count;
        }

        /// <summary>
        /// The server's time, which a test can set to see a day or a week go by. Moved by
        /// <see cref="QuestCriterion.ClockShift"/> like the clock the criteria read, so the test
        /// harness can also let the days between two quests pass.
        /// </summary>
        public static Func<DateTime> Clock { get; set; } = () => DateTime.Now + QuestCriterion.ClockShift;

        /// <summary>Where a started run's <see cref="QuestRun.Seed"/> comes from; a test can fix it.</summary>
        public static Func<int> SeedSource { get; set; } = () => Random.Shared.Next(1, int.MaxValue);

        private readonly Func<int> _level;
        private readonly Func<long> _map;
        private readonly Func<string, long?>? _scalar;
        private readonly Func<int, bool>? _achievement;
        private readonly Func<string, long, string, long?>? _count;

        public int Level => _level();
        public long MapId => _map();

        /// <summary>
        /// A number the server knows about the world rather than the character — today's Almanax
        /// entry, for <c>Ad</c>. Null, and so let through, when nothing was handed in.
        /// </summary>
        public long? Scalar(string op) => _scalar?.Invoke(op);

        /// <summary>
        /// How many of one thing the character has, for the <c>OP&gt;key,n</c> terms the server
        /// answers -- a job's level, an item held. Null, and so let through, when nothing was handed in.
        /// </summary>
        public long? Count(string op, long key, string flag) => _count?.Invoke(op, key, flag);

        /// <summary>
        /// Whether an achievement is earned, for the eight quests whose start condition names one.
        /// False when nothing was handed in, which is what it always was.
        /// </summary>
        public bool AchievementDone(int achievementId) => _achievement?.Invoke(achievementId) ?? false;

        /// <summary>Every quest this character has touched, finished or not.</summary>
        public IReadOnlyDictionary<int, QuestRun> Runs => _runs;

        public bool Finished(int questId) => _runs.TryGetValue(questId, out var run) && run.Finished;

        public bool Active(int questId) => _runs.TryGetValue(questId, out var run) && !run.Finished;

        /// <summary>Whether the objective is on the step a quest under way is on, and not ticked off.</summary>
        public bool ObjectivePending(int objectiveId)
        {
            foreach (var run in _runs.Values)
            {
                if (run.Finished || run.Done.Contains(objectiveId)) continue;
                var step = _book.Step(run.StepId);
                if (step == null) continue;
                foreach (var objective in step.Objectives)
                {
                    if (objective.Id == objectiveId)
                        return run.QuestId is not (2103 or 2104 or 2105 or 2108) || run.IncludesObjective(objectiveId);
                }
            }
            return false;
        }

        /// <summary>
        /// Whether the objective is done and at least that many minutes have gone by since. An
        /// objective done with no time against it -- before a logout, or on a step already left --
        /// has waited long enough. One of a quest already finished waits from its end, which is kept.
        /// </summary>
        public bool WaitedSince(int objectiveId, int minutes)
        {
            if (!ObjectiveDone(objectiveId)) return false;
            foreach (var run in _runs.Values)
            {
                if (run.DoneAt.TryGetValue(objectiveId, out var at))
                    return Clock() - at >= TimeSpan.FromMinutes(minutes);
                if (run.Finished && run.FinishedAt != default && Passed(run, objectiveId))
                    return Clock() - run.FinishedAt >= TimeSpan.FromMinutes(minutes);
            }
            return true;
        }

        [ThreadStatic] private static (QuestLog Log, HashSet<int> Undone)? _rewound;

        /// <summary>
        /// The journal as it was when that objective was in hand, until it is given back: the later ones
        /// of its step read as not done, whatever was ticked ahead of it. For the one who still has to
        /// be asked about it (Server.Managers.QuestHoles): what is really done is not touched, and no
        /// await may come in between.
        /// </summary>
        public IDisposable RewoundTo(int objectiveId)
        {
            var before = _rewound;
            var later = _book.Step(_book.Objective(objectiveId)?.StepId ?? 0)?.Objectives
                .SkipWhile(o => o.Id != objectiveId).Select(o => o.Id).ToHashSet() ?? new HashSet<int>();
            _rewound = (this, later);
            return new Rewind(before);
        }

        private sealed class Rewind : IDisposable
        {
            private readonly (QuestLog, HashSet<int>)? _before;
            public Rewind((QuestLog, HashSet<int>)? before) => _before = before;
            public void Dispose() => _rewound = _before;
        }

        public bool ObjectiveDone(int objectiveId)
        {
            if (_rewound is { } held && ReferenceEquals(held.Log, this) && held.Undone.Contains(objectiveId)) return false;

            // An objective belongs to one quest. Going through every one the character has done, objective by
            // objective, was most of what a veteran's map took to draw: each «Qo» of each placement and reply.
            if (_book.Step(_book.Objective(objectiveId)?.StepId ?? 0) is { } step)
                return _runs.TryGetValue(step.QuestId, out var own) && (own.Done.Contains(objectiveId) || Passed(own, objectiveId));
            foreach (var run in _runs.Values)
                if (run.Done.Contains(objectiveId)) return true;
            return false;
        }

        /// <summary>
        /// Whether the objective belongs to a step the run has left behind -- or to a quest it has
        /// finished --, which is done whatever the run's own list says.
        /// </summary>
        /// <remarks>
        /// The list holds the step in hand only: it is emptied on moving on. So «Qo>19250»,
        /// 1629's start condition, went false the moment 19250 closed its step, and the quest
        /// could not be taken while 2502 was still under way, which is when the tutorial capture
        /// hands it over.
        /// </remarks>
        private bool Passed(QuestRun run, int objectiveId)
        {
            var quest = _book.Of(run.QuestId);
            if (quest == null) return false;
            foreach (var step in quest.Steps)
            {
                if (!run.Finished && step.Id == run.StepId) return false;
                foreach (var objective in step.Objectives)
                {
                    if (objective.Id == objectiveId) return true;
                }
            }
            return false;
        }

        public QuestRun? Run(int questId) => _runs.TryGetValue(questId, out var run) ? run : null;

        /// <summary>
        /// A quest taken out of the log, so that it can be offered anew: the treasure hunts' daily
        /// quests, which the catalogue's repeat flags do not let come back. True when it was there.
        /// </summary>
        public bool Forget(int questId) => _runs.Remove(questId);

        public static bool IsShellHunt(int questId) => questId is >= 727 and <= 730;
        public const int ShellHuntSeconds = 15 * 60;

        // DPLN Les documents avant tout. INFERRED ten-minute limit. Compare arrival with
        // acceptance, so a reconnect or a second visit cannot change the chosen branch.
        // Old saves without a timestamp keep the original on-time route.
        public int WoundedSpyFollowup()
        {
            if (Run(310) is not { Finished: true } trip || Run(311) != null || Run(312) != null) return 0;
            return trip.AttemptStartedAt > 0 && trip.FinishedAt != default &&
                   new DateTimeOffset(trip.FinishedAt).ToUnixTimeSeconds() - trip.AttemptStartedAt >= 600
                ? 312 : 311;
        }
        public const int ShellTicketSeconds = 20 * 60 * 60;

        public static bool IsVulkaniaDen(int questId) => questId is 732 or 921 or 922 or 923;

        /// <summary>The quests under way, for the list the client asks for on login.</summary>
        public IEnumerable<QuestRun> Doing()
        {
            foreach (var run in _runs.Values)
            {
                if (!run.Finished) yield return run;
            }
        }

        /// <summary>
        /// Whether this character could be offered a quest right now.
        /// </summary>
        /// <remarks>
        /// Three questions, in the order that costs least: is it already in hand or over, does the
        /// quest exist and have a step to start on, and only then the condition, which is the
        /// expensive one because it walks a parsed expression.
        ///
        /// A finished quest can be offered again only when it says it is repeatable. Ankama's own
        /// repeat limit is not enforced here beyond that, because the count of how many times a
        /// character has done a quest is not kept — a deliberate gap, noted rather than faked.
        /// </remarks>
        public bool CanStart(int questId, out CriterionVerdict verdict, bool ignoreCriteria = false)
        {
            verdict = new CriterionVerdict(false, Array.Empty<string>());

            var quest = _book.Of(questId);
            if (quest == null || quest.Steps.Count == 0) return false;

            // All four levels share the ticket. Its twenty hours start at acceptance,
            // even if the hunter changes level or waits overnight before cashing in.
            if (IsShellHunt(questId))
            {
                long now = new DateTimeOffset(Clock()).ToUnixTimeSeconds();
                foreach (var hunt in _runs.Values)
                    if (IsShellHunt(hunt.QuestId) && (!hunt.Finished ||
                        (hunt.AttemptStartedAt > 0 && now - hunt.AttemptStartedAt < ShellTicketSeconds)))
                        return false;
            }

            // Malikila offers four versions of the same daily fight. The return pad lets
            // players change difficulty until one of them has paid out.
            if (IsVulkaniaDen(questId))
            {
                var reset = QuestResets.Daily(Clock());
                foreach (var other in _runs.Values)
                    if (IsVulkaniaDen(other.QuestId) && other.Finished && other.FinishedAt >= reset)
                        return false;
            }

            if (_runs.TryGetValue(questId, out var run))
            {
                if (!run.Finished) return false;
                if ((!IsShellHunt(questId) || run.AttemptStartedAt == 0) && !quest.OpensAgain(run.FinishedAt, Clock())) return false;
            }

            verdict = ignoreCriteria
                ? new CriterionVerdict(true, Array.Empty<string>())
                : QuestCriterion.Judge(quest.Criterion, this);
            return verdict.Met;
        }

        /// <summary>
        /// Puts a quest in hand at its first step. Returns null when it could not be started.
        /// </summary>
        public QuestRun? Start(int questId, bool ignoreCriteria = false)
        {
            if (!CanStart(questId, out _, ignoreCriteria)) return null;

            var quest = _book.Of(questId)!;
            var run = new QuestRun(questId, quest.Steps[0].Id) { Seed = SeedSource() };
            if (questId == 310 || IsShellHunt(questId)) run.AttemptStartedAt = new DateTimeOffset(Clock()).ToUnixTimeSeconds();
            _runs[questId] = run;
            return run;
        }

        /// <summary>
        /// Puts a quest in hand without asking whether it is allowed. For loading from the database.
        /// </summary>
        /// <remarks>
        /// Separate from <see cref="Start"/> and named so that the difference is impossible to miss.
        /// Loading has to be unconditional: a character who started a quest at level 30 and has
        /// since been reset, or whose quest's condition has changed under them in a patch, still
        /// has that quest in their log, and silently dropping it on login would lose their
        /// progress with no message anywhere.
        /// </remarks>
        public QuestRun Restore(int questId, int stepId, string? packed, bool finished, DateTime finishedAt = default)
        {
            var run = new QuestRun(questId, stepId) { Finished = finished, FinishedAt = finished ? finishedAt : default };
            Unpack(packed, run);
            _runs[questId] = run;
            return run;
        }

        /// <summary>
        /// Ticks one objective off, and works out what that finished.
        /// </summary>
        /// <remarks>
        /// The whole cascade lives here rather than in the handler because it is the part that has
        /// to be right and the part nothing else can check: an objective completes a step, a step
        /// completes a quest, and each of those has a packet the client is waiting for. Splitting
        /// it across the two handlers that can trigger it — the dialogue one and the fight one —
        /// would mean two copies of a rule that must not differ.
        /// </remarks>
        public QuestMove Tick(int questId, int objectiveId, int amount = 0)
        {
            if (!_runs.TryGetValue(questId, out var run) || run.Finished) return QuestMove.None;

            var step = _book.Step(run.StepId);
            if (step == null) return QuestMove.None;

            // Only an objective of the step in hand counts. One from a step already passed, or from
            // a step still to come, is the client being wrong or a handler being confused, and
            // either way accepting it would move a quest on for the wrong reason.
            QuestObjective? wanted = null;
            foreach (var objective in step.Objectives)
            {
                if (objective.Id == objectiveId) { wanted = objective; break; }
            }

            if (wanted == null || !run.IncludesObjective(objectiveId) || run.Done.Contains(objectiveId)) return QuestMove.None;

            // An objective that wants several of something is not finished by one of them. The
            // count comes from the objective itself, so a caller cannot get it wrong by passing
            // the number it happens to have to hand.
            if (amount > 0 && wanted.Needed > 1)
            {
                run.Counted.TryGetValue(objectiveId, out int already);
                int now = already + amount;

                if (now < wanted.Needed)
                {
                    run.Counted[objectiveId] = now;
                    return new QuestMove(true, 0, run.StepId, false);
                }

                run.Counted.Remove(objectiveId);
            }

            if (!run.Done.Add(objectiveId)) return QuestMove.None;
            run.DoneAt[objectiveId] = Clock();

            foreach (var objective in step.Objectives)
            {
                if (run.IncludesObjective(objective.Id) && !run.Done.Contains(objective.Id))
                {
                    return new QuestMove(true, 0, run.StepId, false, objectiveId);
                }
            }

            int finished = run.StepId;
            return new QuestMove(true, finished, Advance(run), run.Finished, objectiveId);
        }

        /// <summary>
        /// Finishes the step in hand outright, whatever its objectives say.
        /// </summary>
        /// <remarks>
        /// Needed because the client decides some objectives for itself. In the tutorial capture the
        /// client sends the server "objective 19163 is done" and the server takes its word: those
        /// are free-text objectives — 5,670 of the 15,547 — that ask the player to click something
        /// the server never sees.
        /// </remarks>
        public QuestMove FinishStep(int questId)
        {
            if (!_runs.TryGetValue(questId, out var run) || run.Finished) return QuestMove.None;

            var step = _book.Step(run.StepId);
            if (step != null)
            {
                foreach (var objective in step.Objectives) run.Done.Add(objective.Id);
            }

            int finished = run.StepId;
            return new QuestMove(true, finished, Advance(run), run.Finished);
        }

        /// <summary>Moves a run on to the step after the one it is on, or ends it.</summary>
        private int Advance(QuestRun run)
        {
            var quest = _book.Of(run.QuestId);
            if (quest == null)
            {
                run.Finished = true;
                run.FinishedAt = Clock();
                run.StepId = 0;
                return 0;
            }

            int at = -1;
            for (int i = 0; i < quest.Steps.Count; i++)
            {
                if (quest.Steps[i].Id == run.StepId) { at = i; break; }
            }

            if (at < 0 || at + 1 >= quest.Steps.Count)
            {
                run.Finished = true;
                run.FinishedAt = Clock();
                run.StepId = 0;
                run.Done.Clear();
                run.Counted.Clear();
                run.DoneAt.Clear();
                return 0;
            }

            run.StepId = quest.Steps[at + 1].Id;
            run.Done.Clear();
            run.Counted.Clear();
            run.DoneAt.Clear();
            return run.StepId;
        }

        // ─── Writing it down ──────────────────────────────────────────────────────

        /// <summary>
        /// One run's progress, as the database column holds it.
        /// </summary>
        /// <remarks>
        /// Two halves separated by a bar: the objectives already finished, and then the ones part
        /// way through with their tally. <c>18390,18391|18392:3</c> is two done and a third three
        /// of the way to whatever it needs.
        ///
        /// Text rather than a table of its own because it is only ever read and written whole, for
        /// one quest of one character, and a second table would be a join to maintain for a column
        /// nothing will ever query by.
        /// </remarks>
        public static string Pack(QuestRun run)
        {
            var text = new StringBuilder();
            foreach (int objective in run.Done)
            {
                if (text.Length > 0) text.Append(',');
                text.Append(objective);
            }

            if (run.Counted.Count == 0 && run.Seed == 0 && run.AttemptStartedAt == 0) return text.ToString();

            text.Append('|');
            bool first = true;
            foreach (var pair in run.Counted)
            {
                if (!first) text.Append(',');
                text.Append(pair.Key).Append(':').Append(pair.Value);
                first = false;
            }

            if (run.Seed != 0 || run.AttemptStartedAt > 0) text.Append('|').Append(run.Seed);
            if (run.AttemptStartedAt > 0)
            {
                text.Append('|').Append(run.AttemptStartedAt);
                if (!run.Finished && run.PreviousCompletion > 0) text.Append('|').Append(run.PreviousCompletion);
            }

            return text.ToString();
        }

        /// <summary>
        /// Reads that column back into a run. Anything unreadable in it is dropped, not thrown.
        /// </summary>
        /// <remarks>
        /// It is a text column in a database people poke at by hand, and it is read on login. A
        /// parse that threw would take somebody's character out of the game over a stray comma.
        /// </remarks>
        public static void Unpack(string? packed, QuestRun into)
        {
            if (string.IsNullOrEmpty(packed)) return;

            string[] halves = packed.Split('|');

            foreach (string piece in halves[0].Split(','))
            {
                if (int.TryParse(piece, out int objective)) into.Done.Add(objective);
            }

            if (halves.Length >= 3 && int.TryParse(halves[2], out int seed)) into.Seed = seed;

            if (halves.Length < 2) return;

            if (halves.Length >= 4 && long.TryParse(halves[3], out long started) && started > 0)
                into.AttemptStartedAt = started;

            if (into.AttemptStartedAt > 0 && halves.Length >= 5 && long.TryParse(halves[4], out long previous)
                && previous > 0 && previous <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
                into.PreviousCompletion = previous;

            foreach (string piece in halves[1].Split(','))
            {
                string[] pair = piece.Split(':');
                if (pair.Length == 2 && int.TryParse(pair[0], out int objective)
                                     && int.TryParse(pair[1], out int count) && count > 0)
                {
                    into.Counted[objective] = count;
                }
            }
        }
    }
}
