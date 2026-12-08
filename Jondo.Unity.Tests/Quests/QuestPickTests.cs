using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// The per-character random pick of a binding («pick», «pickGroup», «maps»). «The Hunt Is On!»
    /// (2526): five of the nine poacher traps of a map are live for each character; «Something Itchy»
    /// (2529): three of the six flea maps.
    /// </summary>
    public class QuestPickTests
    {
        private const long Field = 1000;
        private const int Quest = 2526, Objective = 9001;

        private static QuestBinding Traps(int pick = 5, string group = "") => new QuestBinding
        {
            ObjectiveId = Objective,
            QuestId = Quest,
            Pick = pick,
            PickGroup = group,
            Elements = Enumerable.Range(1, 9).Select(i => (Field, 500 + i)).ToArray(),
        };

        private static QuestBindingBook Book(params QuestBinding[] rows)
        {
            var book = new QuestBindingBook();
            foreach (var row in rows) book.Add(row);
            return book;
        }

        private static IReadOnlyList<string> Live(QuestBindingBook book, long character, int seed)
            => book.Picked(Quest, "o" + Objective, character, seed);

        [Fact]
        public void The_draw_is_stable_and_has_exactly_the_asked_size()
        {
            var book = Book(Traps());
            var first = Live(book, 11, 77);
            Assert.Equal(5, first.Count);
            Assert.Equal(first, Live(book, 11, 77));
            // A fresh book (a restart) says the same, whatever order the row lists its candidates in.
            var reversed = Traps();
            var shuffled = new QuestBinding
            {
                ObjectiveId = Objective, QuestId = Quest, Pick = 5,
                Elements = reversed.Elements.Reverse().ToArray(),
            };
            Assert.Equal(first, Live(Book(shuffled), 11, 77));
        }

        [Fact]
        public void Characters_and_runs_draw_differently()
        {
            var book = Book(Traps());
            var distinctByCharacter = Enumerable.Range(1, 40).Select(c => string.Join(",", Live(book, c, 5))).Distinct().Count();
            var distinctByRun = Enumerable.Range(1, 40).Select(s => string.Join(",", Live(book, 3, s))).Distinct().Count();
            Assert.True(distinctByCharacter > 10, "characters draw alike");
            Assert.True(distinctByRun > 10, "runs draw alike");
        }

        [Fact]
        public void Only_the_picked_candidates_count()
        {
            var row = Traps();
            var book = Book(row);
            var live = Live(book, 7, 9);
            int counted = 0;
            for (int i = 1; i <= 9; i++)
            {
                string key = QuestPicks.ElementKey(Field, 500 + i);
                Assert.Equal(live.Contains(key), book.Counts(row, key, 7, 9));
                if (book.Counts(row, key, 7, 9)) counted++;
            }
            Assert.Equal(5, counted);
            // A row without a pick counts everything.
            var plain = new QuestBinding { ObjectiveId = 1, QuestId = 1, Elements = row.Elements };
            Assert.True(Book(plain).Counts(plain, QuestPicks.ElementKey(Field, 501), 7, 9));
        }

        [Fact]
        public void Rows_of_a_group_share_one_draw()
        {
            // The poacher flees in one of four directions: each row has its map, one is live.
            var rows = Enumerable.Range(1, 4).Select(i => new QuestBinding
            {
                ObjectiveId = 100 + i, QuestId = Quest, Pick = 1, PickGroup = "poacher",
                Kind = QuestBindingKind.Enter, PickMaps = new long[] { 2000 + i },
            }).ToArray();
            var book = Book(rows);
            var seen = new HashSet<string>();
            for (int c = 1; c <= 60; c++)
            {
                var live = book.Picked(Quest, "poacher", c, 4);
                Assert.Single(live);
                Assert.Equal(1, rows.Count(r => book.Counts(r, QuestPicks.MapKey(r.PickMaps[0]), c, 4)));
                seen.Add(live[0]);
            }
            Assert.Equal(4, seen.Count);
        }

        [Fact]
        public void The_seed_is_saved_with_the_run_and_survives_old_columns()
        {
            var run = new QuestRun(Quest, 1) { Seed = 4242 };
            run.Done.Add(3);
            string packed = QuestLog.Pack(run);
            var back = new QuestRun(Quest, 1);
            QuestLog.Unpack(packed, back);
            Assert.Equal(4242, back.Seed);
            Assert.Contains(3, back.Done);

            run.Counted[8] = 2;
            var again = new QuestRun(Quest, 1);
            QuestLog.Unpack(QuestLog.Pack(run), again);
            Assert.Equal(4242, again.Seed);
            Assert.Equal(2, again.Counted[8]);

            // A column written before seeds existed keeps its shape and reads as seed zero.
            var old = new QuestRun(Quest, 1);
            QuestLog.Unpack("3|8:2", old);
            Assert.Equal(0, old.Seed);
            Assert.Equal("3", QuestLog.Pack(new QuestRun(Quest, 1) { Done = { 3 } }));
        }

        [Fact]
        public void A_pick_larger_than_its_pool_or_a_disagreeing_group_is_reported()
        {
            Assert.Single(Book(Traps(pick: 12)).PickProblems());
            var a = new QuestBinding { ObjectiveId = 1, QuestId = 5, Pick = 1, PickGroup = "g", PickMaps = new long[] { 1, 2 } };
            var b = new QuestBinding { ObjectiveId = 2, QuestId = 5, Pick = 2, PickGroup = "g", PickMaps = new long[] { 3 } };
            Assert.Single(Book(a, b).PickProblems());
            Assert.Empty(Book(Traps()).PickProblems());
        }

        [Fact]
        public void The_json_fields_are_read_and_a_bad_pick_is_complained_about()
        {
            string path = Path.Combine(Path.GetTempPath(), "pick-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, @"{ ""bindings"": [
              { ""objective"": 7, ""quest"": 2529, ""kind"": ""enter"", ""pick"": 3, ""pickGroup"": ""fleas"",
                ""maps"": [11, 12, 13, 14, 15, 16] },
              { ""objective"": 8, ""quest"": 2526, ""pick"": 4, ""elements"": [ { ""map"": 1, ""element"": 2 } ] } ] }");
            try
            {
                var complaints = new List<string>();
                var book = QuestBindingContent.Load(path, complaints.Add);
                var fleas = book.Of(7)!;
                Assert.Equal(3, fleas.Pick);
                Assert.Equal("fleas", fleas.PickGroup);
                Assert.Equal(6, fleas.PickMaps.Count);
                Assert.Equal(3, book.Picked(2529, "fleas", 1, 1).Count);
                Assert.Single(complaints);
            }
            finally { File.Delete(path); }
        }
    }
}
