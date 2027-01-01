using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;
using Xunit.Abstractions;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Replay.Tests
{
    [CollectionDefinition("Quest replay", DisableParallelization = true)]
    public sealed class QuestReplayCollection
    {
    }

    /// <summary>
    /// Every quest of the game played again from nothing (<see cref="QuestReplay"/>), against what
    /// the last replay could do (quest_replay.txt): an objective done by playing then has to be done
    /// by playing now. Nobody has to remember which quests an edit touches.
    /// </summary>
    /// <remarks>
    /// quest_replay.txt is written by this test with JONDO_REPLAY_WRITE=1, which only ever adds and
    /// improves: a line that gets worse is taken out by hand, with the reason in the commit.
    /// JONDO_REPLAY=1960,1991 replays those alone and says how each objective went.
    /// </remarks>
    [Collection("Quest replay")]
    public sealed class QuestReplayTests
    {
        private readonly ITestOutputHelper _output;

        public QuestReplayTests(ITestOutputHelper output) => _output = output;

        private static string Baseline([System.Runtime.CompilerServices.CallerFilePath] string here = "")
            => Path.Combine(Path.GetDirectoryName(here)!, "quest_replay.txt");

        private static void LoadTheWorld()
        {
            // A seasonal event's quests are played while it runs or the operator holds it open; the
            // replay's clock sits in June, so every event is held open here, as on the Events page.
            foreach (int season in SeasonalEvents.Events) SeasonalEvents.ForcedOn[season] = true;
            DatabaseManager.Initialize();
            // Scripted fights need monster templates even when the map has no roaming group.
            // Otherwise a valid NPC reply can leave the replay with no fight to resolve.
            MobSpawnManager.EnsureMonsterData();
            DungeonManager.Initialize();
            MobSpawnManager.EnsureMonsterData(); // NPC battles need templates even with no wild groups spawned.
            MapManager.Initialize();
            ExperienceTable.Initialize();
            SpellTable.Initialize();
            EffectTable.Initialize();
            ItemSets.Initialize();
            JobManager.Initialize();
            SkillManager.Initialize();
            RecipeManager.Initialize();
            Interactives.Initialize();
            Workshops.Initialize();
            Companions.Initialize();
            TeleportManager.Initialize();
            Resources.Initialize();
            InfoMessages.Initialize();
            Workshops.Initialize();
            InteractiveRegistry.Initialize();
            Npcs.Initialize();
            DungeonDoor.Initialize();
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            Readables.Load();
            InteractiveMessages.Load();
            Achievements.Load();
            Almanax.Load();
            Emotes.Load();
        }

        /// <summary>JONDO_MARKS_WORLD=file writes every quest mark of the world for a few new characters, and the flags astray beside it.</summary>
        [Fact]
        public void Every_mark_of_the_world_written_down()
        {
            if (Environment.GetEnvironmentVariable("JONDO_MARKS_WORLD") is not { Length: > 0 } file || !File.Exists(Paths.WorldDb)) return;
            var console = Console.Out;
            Console.SetOut(TextWriter.Null);
            long character = 0;
            var shift = Jondo.Unity.World.Quests.QuestCriterion.ClockShift;
            Jondo.Unity.World.Quests.QuestCriterion.ShiftClockTo(QuestReplay.Noon);
            try
            {
                LoadTheWorld();
                character = QuestReplay.NewCharacter();
                File.WriteAllLines(file, QuestReplay.WorldMarks(character));
                File.WriteAllLines(file + ".flags", QuestReplay.FlagsAstray());
                File.WriteAllLines(file + ".cost", QuestReplay.WhatMarksCost(character, veteran: false)
                    .Concat(QuestReplay.WhatMarksCost(character, veteran: true).Select(line => "veteran " + line)));
            }
            finally
            {
                Console.SetOut(console);
                Jondo.Unity.World.Quests.QuestCriterion.ClockShift = shift;
                if (character > 0) QuestReplay.Forget(character);
            }
        }

        /// <summary>Every quest a talk hands over can be begun still by whoever closed the window before taking it.</summary>
        [Fact]
        public async Task No_quest_is_lost_by_closing_the_talk_that_hands_it_over()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.QuestsJson)) return;
            var only = (Environment.GetEnvironmentVariable("JONDO_REPLAY") ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
            var lost = new List<string>();
            var console = Console.Out;
            long character = 0;
            var shift = Jondo.Unity.World.Quests.QuestCriterion.ClockShift;
            Jondo.Unity.World.Quests.QuestCriterion.ShiftClockTo(QuestReplay.Noon);
            Console.SetOut(TextWriter.Null);
            try
            {
                LoadTheWorld();
                character = QuestReplay.NewCharacter();
                foreach (var quest in QuestEngine.Book!.All().OrderBy(q => q.Id))
                    if ((only.Count == 0 || only.Contains(quest.Id)) && await QuestReplay.LostStartAsync(quest.Id, character) is { } why)
                        lost.Add($"{quest.Id}\t{why}");
            }
            finally
            {
                Console.SetOut(console);
                Jondo.Unity.World.Quests.QuestCriterion.ClockShift = shift;
                if (character > 0) QuestReplay.Forget(character);
            }
            if (Environment.GetEnvironmentVariable("JONDO_STARTS") is { Length: > 0 } file) File.WriteAllLines(file, lost);
            Assert.True(lost.Count == 0, string.Join("\n", lost));
        }

        /// <summary>
        /// Every quest again by somebody who shuts the window after each reply that takes, gives or does something:
        /// what the rest of that talk held has to be there when he comes back (<see cref="QuestReplay.Middle"/>).
        /// JONDO_MIDDLES=file writes the list, with the talks that were recovered beside it.
        /// </summary>
        [Fact]
        public async Task Nobody_is_stuck_by_closing_a_talk_half_way()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.QuestsJson)) return;
            var only = (Environment.GetEnvironmentVariable("JONDO_REPLAY") ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
            var console = Console.Out;
            long character = 0;
            var shift = Jondo.Unity.World.Quests.QuestCriterion.ClockShift;
            Jondo.Unity.World.Quests.QuestCriterion.ShiftClockTo(QuestReplay.Noon);
            Console.SetOut(TextWriter.Null);
            QuestReplay.ForgetMiddles();
            QuestReplay.HangsUp = true;
            try
            {
                LoadTheWorld();
                character = QuestReplay.NewCharacter();
                foreach (var quest in QuestEngine.Book!.All().OrderBy(q => q.Id))
                    if (only.Count == 0 || only.Contains(quest.Id))
                        try { await QuestReplay.PlayAsync(quest.Id, character); } catch (Exception error) when (error is not OutOfMemoryException) { }
                // And those he seemed stuck in, straight through.
                QuestReplay.HangsUp = false;
                foreach (int quest in QuestReplay.Stuck.Select(one => one.Quest).Distinct().ToList())
                    try { await QuestReplay.PlayAsync(quest, character); } catch (Exception error) when (error is not OutOfMemoryException) { }
            }
            finally
            {
                QuestReplay.HangsUp = false;
                Console.SetOut(console);
                Jondo.Unity.World.Quests.QuestCriterion.ClockShift = shift;
                if (character > 0) QuestReplay.Forget(character);
            }
            string Told(QuestReplay.Middle one) => $"{one.Quest}\t{one.Trying}\tNPC {one.Npc} on {one.Map}\tleft at {one.Said}\tlost {one.Lost}";
            var stuck = QuestReplay.Stuck.Where(one => !one.Lost.StartsWith("the ") || QuestReplay.Straight.GetValueOrDefault((one.Quest, one.Trying, one.Npc)))
                .Select(Told).Distinct().ToList();
            _output.WriteLine($"{QuestReplay.Recovered.Count} talks shut half way and taken up again, {stuck.Count} not.");
            if (Environment.GetEnvironmentVariable("JONDO_MIDDLES") is { Length: > 0 } file)
            {
                File.WriteAllLines(file, stuck);
                File.WriteAllLines(file + ".back", QuestReplay.Recovered.Select(Told).Distinct());
            }
            Assert.True(stuck.Count == 0, string.Join("\n", stuck));
        }

        [Fact]
        public async Task What_could_be_played_from_nothing_still_can()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.QuestsJson)) return;
            var only = (Environment.GetEnvironmentVariable("JONDO_REPLAY") ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
            bool write = Environment.GetEnvironmentVariable("JONDO_REPLAY_WRITE") == "1";
            var before = Read(Baseline());
            var console = Console.Out;
            var now = new SortedDictionary<int, QuestReplay.Outcome>();
            long character = 0;
            var shift = Jondo.Unity.World.Quests.QuestCriterion.ClockShift;
            Jondo.Unity.World.Quests.QuestCriterion.ShiftClockTo(QuestReplay.Noon);
            if (only.Count == 0) Console.SetOut(TextWriter.Null);
            try
            {
                LoadTheWorld();
                character = QuestReplay.NewCharacter();
                foreach (var quest in QuestEngine.Book!.All().OrderBy(q => q.Id))
                {
                    if (only.Count > 0 && !only.Contains(quest.Id)) continue;
                    now[quest.Id] = write ? await SurelyAsync(quest.Id, character) : await ReplayAsync(quest.Id, character, before.GetValueOrDefault(quest.Id), Environment.GetEnvironmentVariable("JONDO_REPLAY_LAST") == "1");
                }
            }
            finally
            {
                Console.SetOut(console);
                Jondo.Unity.World.Quests.QuestCriterion.ClockShift = shift;
                if (character > 0) QuestReplay.Forget(character);
            }

            if (only.Count > 0)
                foreach (var one in now.Values) _output.WriteLine(Line(one) + "    " + one.Trouble);
            var worse = now.Values.SelectMany(one => Worse(before.GetValueOrDefault(one.Quest), one)).ToList();
            var gone = only.Count > 0 ? new List<int>() : before.Keys.Where(id => !now.ContainsKey(id)).ToList();
            int played = now.Values.Sum(o => o.Objectives.Values.Count(h => h >= QuestReplay.How.WithItems));
            int all = now.Values.Sum(o => o.Objectives.Count);
            _output.WriteLine($"{now.Count} quests, {now.Values.Count(o => o.Taken)} taken from their giver, {played} of {all} objectives played, " +
                              $"{now.Values.Count(o => o.Taken && o.Objectives.Values.All(h => h >= QuestReplay.How.LooseFight))} quests whole.");
            if (Environment.GetEnvironmentVariable("JONDO_REPLAY_REPORT") is { Length: > 0 } report)
                File.WriteAllLines(report, now.Values.Select(one => Line(one) + "\t" + one.Trouble.ReplaceLineEndings(" ")));
            if (Environment.GetEnvironmentVariable("JONDO_REPLAY_MARKS") is { Length: > 0 } marks)
                File.WriteAllLines(marks + ".unmarked", QuestReplay.Unmarked);
            if (write) Write(Baseline(), before, now);
            Assert.True(worse.Count == 0 && gone.Count == 0,
                $"{worse.Count} steps that could be played no longer can:\n" + string.Join("\n", worse.Take(60)) +
                (gone.Count > 0 ? "\nquests gone: " + string.Join(", ", gone) : ""));
            // And nobody gave a quest or took what one asks for without his mark over his head first.
            Assert.Empty(QuestReplay.Unmarked);
        }

        /// <summary>
        /// Whatever a step lets be done ahead of its order, what was left open can still be done
        /// (<see cref="QuestReplay.HolesAsync"/>). JONDO_HOLES=1959 looks at those quests alone,
        /// JONDO_HOLES_EVERY=1 tries every order there is, JONDO_HOLES_REPORT writes the list.
        /// </summary>
        [Fact]
        public async Task Nothing_done_out_of_order_leaves_a_hole_behind()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.QuestsJson)) return;
            var only = (Environment.GetEnvironmentVariable("JONDO_HOLES") ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
            var console = Console.Out;
            var shift = Jondo.Unity.World.Quests.QuestCriterion.ClockShift;
            Jondo.Unity.World.Quests.QuestCriterion.ShiftClockTo(QuestReplay.Noon);
            if (only.Count == 0) Console.SetOut(TextWriter.Null);
            var holes = new List<QuestReplay.Hole>();
            bool every = Environment.GetEnvironmentVariable("JONDO_HOLES_EVERY") == "1";
            long character = 0;
            try
            {
                LoadTheWorld();
                character = QuestReplay.NewCharacter();
                foreach (var quest in QuestEngine.Book!.All().OrderBy(q => q.Id))
                    if (only.Count == 0 || only.Contains(quest.Id)) holes.AddRange(await QuestReplay.HolesAsync(quest.Id, character, every));
            }
            finally
            {
                Console.SetOut(console);
                Jondo.Unity.World.Quests.QuestCriterion.ClockShift = shift;
                if (character > 0) QuestReplay.Forget(character);
            }
            if (Environment.GetEnvironmentVariable("JONDO_HOLES_REPORT") is { Length: > 0 } report)
                File.WriteAllLines(report, holes.Select(one => $"{one.Key}\t{one.Before}->{one.After?.ToString() ?? "none"}\t{one.Trouble.ReplaceLineEndings(" ")}"));
            _output.WriteLine($"{holes.Count} holes in {holes.Select(one => one.Quest).Distinct().Count()} quests.");
            Assert.True(holes.Count == 0, "left open and no longer to be done:\n" + string.Join("\n", holes.Take(60).Select(one => $"{one.Key}: {one.Trouble}")));
        }

        /// <summary>
        /// The rest are played as one class: an objective written for another ("PG=15", "Consejo de
        /// clase") is played here as that one.
        /// </summary>
        [Fact]
        public async Task Each_class_does_the_objective_written_for_it()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.QuestsJson)) return;
            var console = Console.Out;
            Console.SetOut(TextWriter.Null);
            var shift = Jondo.Unity.World.Quests.QuestCriterion.ClockShift;
            Jondo.Unity.World.Quests.QuestCriterion.ShiftClockTo(QuestReplay.Noon);
            var left = new List<string>();
            long character = 0;
            int played = 0;
            try
            {
                LoadTheWorld();
                character = QuestReplay.NewCharacter();
                foreach (var quest in QuestEngine.Book!.All())
                    foreach (var objective in quest.Steps.SelectMany(step => step.Objectives))
                    {
                        string whose = Jondo.Unity.World.Quests.QuestCriteria.OfObjective(objective.Id) ?? "";
                        if (!whose.StartsWith("PG=") || !int.TryParse(whose[3..], out int breed)) continue;
                        var one = await QuestReplay.PlayAsync(quest.Id, character, breed: breed);
                        played++;
                        if (one.Objectives.GetValueOrDefault(objective.Id) < QuestReplay.How.WithItems)
                            left.Add($"{quest.Id}, {objective.Id} as class {breed}: {one.Trouble}");
                    }
            }
            finally
            {
                Console.SetOut(console);
                Jondo.Unity.World.Quests.QuestCriterion.ClockShift = shift;
                if (character > 0) QuestReplay.Forget(character);
            }
            _output.WriteLine($"{played} class objectives played.");
            Assert.True(left.Count == 0, string.Join("\n", left));
        }

        /// <summary>
        /// Whoever a reply is written for finds the NPC standing there. nobody_there.txt holds the
        /// replies that had nobody to say them when this was first asked; the list only gets shorter.
        /// </summary>
        [Fact]
        public void Somebody_is_there_to_say_every_reply()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.QuestsJson)) return;
            string path = Path.Combine(Path.GetDirectoryName(Baseline())!, "nobody_there.txt");
            var console = Console.Out;
            Console.SetOut(TextWriter.Null);
            var shift = Jondo.Unity.World.Quests.QuestCriterion.ClockShift;
            Jondo.Unity.World.Quests.QuestCriterion.ShiftClockTo(QuestReplay.Noon);
            List<string> now;
            try
            {
                // The operator opens Aerafal's season, which is shut: whoever is there then has to be there.
                EventSettings.UseForTests(new EventSettings { AerafalUntil = DateTimeOffset.MaxValue });
                LoadTheWorld();
                now = QuestReplay.SaidByNobody().Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            }
            finally
            {
                Console.SetOut(console);
                EventSettings.UseForTests(null);
                Jondo.Unity.World.Quests.QuestCriterion.ClockShift = shift;
            }
            if (Environment.GetEnvironmentVariable("JONDO_REPLAY_WRITE") == "1") File.WriteAllLines(path, now);
            var known = File.Exists(path) ? File.ReadAllLines(path).ToHashSet() : new HashSet<string>();
            var fresh = now.Where(one => !known.Contains(one)).ToList();
            _output.WriteLine($"{now.Count} replies with nobody there to say them, {fresh.Count} of them new.");
            Assert.True(fresh.Count == 0, "nobody is there to say (npc@map reply, for whoever has what it asks for):\n" + string.Join("\n", fresh.Take(60)));
        }

        /// <summary>What goes into the file is what three replays out of three can do, or a draw would fail the suite some day.</summary>
        private static async Task<QuestReplay.Outcome> SurelyAsync(int quest, long character)
        {
            var sure = await ReplayAsync(quest, character, null);
            for (int again = 0; again < 2; again++)
            {
                var other = await ReplayAsync(quest, character, null);
                sure = new QuestReplay.Outcome(quest, sure.Taken && other.Taken, sure.Objectives.Keys.Union(other.Objectives.Keys).ToDictionary(id => id,
                    id => (QuestReplay.How)Math.Min((int)sure.Objectives.GetValueOrDefault(id), (int)other.Objectives.GetValueOrDefault(id))), other.Trouble,
                    sure.Leans.Union(other.Leans).ToHashSet()) { LeantFor = LeantFor(sure, other) };
            }
            return sure;
        }

        /// <summary>
        /// A draw can go the wrong way: only what fails three times over is a step lost. And a week
        /// can be the wrong season: what still fails is tried in the two weeks after.
        /// </summary>
        private static async Task<QuestReplay.Outcome> ReplayAsync(int quest, long character, QuestReplay.Outcome? expected, bool last = false)
        {
            var best = await TryAsync();
            int draws = quest is >= 2103 and <= 2105 ? 34 : 4;
            for (int again = 0; again < draws && Worse(expected, best).Any(); again++)
            {
                // Then a week later, and two: each of Osavora's three seasons has its own quests and recipe.
                using var week = again < 2 || draws > 4 ? null : QuestReplay.InWeek(again - 1);
                // And each with a draw of its own, in turn: «To Follow One's Instinct» draws one prey of nine
                // from its run's seed (OsavoraSeasons.HuntApplies), and left to chance three tries
                // missed one of its three crafts (19382-19384) more often than not.
                using var draw = QuestReplay.Drawing(quest == 2108 ? 4 + again : 5 + 4 * again, turn: again + 1);
                var other = await TryAsync();
                best = new QuestReplay.Outcome(quest, best.Taken || other.Taken, Better(best.Objectives, other.Objectives), other.Trouble,
                                               best.Leans.Intersect(other.Leans).ToHashSet()) { LeantFor = LeantFor(best, other) };
            }
            return best;

            async Task<QuestReplay.Outcome> TryAsync()
            {
                try { return await QuestReplay.PlayAsync(quest, character, last); }
                catch (Exception error)
                {
                    return new QuestReplay.Outcome(quest, false, new Dictionary<int, QuestReplay.How>(), error.ToString(), new HashSet<string>());
                }
            }
        }

        private static Dictionary<int, QuestReplay.How> Better(IReadOnlyDictionary<int, QuestReplay.How> one, IReadOnlyDictionary<int, QuestReplay.How> other)
            => one.Keys.Union(other.Keys).ToDictionary(id => id,
                id => (QuestReplay.How)Math.Max((int)one.GetValueOrDefault(id), (int)other.GetValueOrDefault(id)));

        private static Dictionary<string, int> LeantFor(QuestReplay.Outcome one, QuestReplay.Outcome other)
            => one.LeantFor.Concat(other.LeantFor).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Value);

        /// <summary>
        /// Asked for by an objective the file only has ticked by hand and that is played now: it was
        /// always in the way, and nobody had come far enough to see it.
        /// </summary>
        private static bool OnlySeenNow(string lean, QuestReplay.Outcome before, QuestReplay.Outcome now)
            => now.LeantFor.GetValueOrDefault(lean) is var objective and not 0
               && before.Objectives.TryGetValue(objective, out var then) && then == QuestReplay.How.ByHand
               && now.Objectives.GetValueOrDefault(objective) != QuestReplay.How.ByHand;

        /// <summary>
        /// Played before only because an earlier objective ticked by hand had left its condition met: with that one
        /// played (1877's talk 12630), what it asks for is given when its turn comes, and it says so.
        /// </summary>
        private static bool OnceOneOpened(QuestReplay.Outcome before, QuestReplay.Outcome now, int objective)
            => before.Objectives.GetValueOrDefault(objective) == QuestReplay.How.Played && now.Objectives.GetValueOrDefault(objective) == QuestReplay.How.WithItems
               && before.Objectives.Any(one => one.Key < objective && one.Value == QuestReplay.How.ByHand
                    && now.Objectives.GetValueOrDefault(one.Key) >= QuestReplay.How.WithItems);

        internal static IEnumerable<string> Worse(QuestReplay.Outcome? before, QuestReplay.Outcome now)
        {
            if (before == null) yield break;
            if (before.Taken && !now.Taken) yield return $"quest {now.Quest}: its giver no longer hands it over ({now.Trouble})";
            foreach (var (objective, how) in before.Objectives)
            {
                if (how == QuestReplay.How.ByHand) continue;
                var today = now.Objectives.TryGetValue(objective, out var found) ? found : QuestReplay.How.ByHand;
                if (today < how && !OnceOneOpened(before, now, objective)) yield return $"quest {now.Quest}: objective {objective} was {how} and is {today} ({now.Trouble})";
            }
            foreach (string other in now.Leans.Except(before.Leans).Where(x => !OnlySeenNow(x, before, now)).OrderBy(x => x, StringComparer.Ordinal))
                yield return $"quest {now.Quest}: whoever has not done {(other[0] == 'a' ? "achievement " + other[1..] : "quest " + other)} gets stuck in it now";
        }

        // «1991 taken 14010 14011i 14068f 14069-»: nothing after it, played; i, with the items given;
        // f, in a fight made up; -, by hand, which promises nothing. «+1962», what else it took.
        private static string Line(QuestReplay.Outcome one)
        {
            var text = new StringBuilder().Append(one.Quest).Append(one.Taken ? " taken" : " -");
            foreach (var (objective, how) in one.Objectives.OrderBy(p => p.Key))
                text.Append(' ').Append(objective).Append(how switch
                {
                    QuestReplay.How.Played => "", QuestReplay.How.WithItems => "i", QuestReplay.How.LooseFight => "f", _ => "-",
                });
            foreach (string other in one.Leans.OrderBy(x => x, StringComparer.Ordinal)) text.Append(" +").Append(other);
            return text.ToString();
        }

        private static Dictionary<int, QuestReplay.Outcome> Read(string path)
        {
            var all = new Dictionary<int, QuestReplay.Outcome>();
            if (!File.Exists(path)) return all;
            foreach (string line in File.ReadLines(path))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !int.TryParse(parts[0], out int quest)) continue;
                var objectives = new Dictionary<int, QuestReplay.How>();
                foreach (string part in parts.Skip(2).Where(p => p[0] != '+'))
                    objectives[int.Parse(part.TrimEnd('i', 'f', '-'))] = part[^1] switch
                    {
                        'i' => QuestReplay.How.WithItems, 'f' => QuestReplay.How.LooseFight, '-' => QuestReplay.How.ByHand, _ => QuestReplay.How.Played,
                    };
                all[quest] = new QuestReplay.Outcome(quest, parts[1] == "taken", objectives, "",
                                                     parts.Where(p => p[0] == '+').Select(p => p[1..]).ToHashSet());
            }
            return all;
        }

        private static void Write(string path, Dictionary<int, QuestReplay.Outcome> before, SortedDictionary<int, QuestReplay.Outcome> now)
        {
            var all = new SortedDictionary<int, QuestReplay.Outcome>(before);
            foreach (var (quest, one) in now)
                all[quest] = before.TryGetValue(quest, out var old)
                    ? new QuestReplay.Outcome(quest, old.Taken || one.Taken, Better(old.Objectives, one.Objectives).ToDictionary(p => p.Key, p => OnceOneOpened(old, one, p.Key) ? one.Objectives[p.Key] : p.Value), "", one.Leans.Where(x => old.Leans.Contains(x) || OnlySeenNow(x, old, one)).ToHashSet())
                    : one;
            File.WriteAllLines(path, new[]
            {
                "# What QuestReplayTests can play of each quest, from nothing: «taken» from its giver, then its objectives.",
                "# No letter: played. i: with the items it asks for given. f: its monsters beaten in a fight made up. -: ticked by hand.",
                "# +1962: another quest it took, which its start condition does not ask for (a: an achievement).",
                "# JONDO_REPLAY_WRITE=1 only adds and improves. A line that gets worse is a broken quest: fix it, do not edit it here.",
            }.Concat(all.Values.Select(Line)));
        }
    }
}
