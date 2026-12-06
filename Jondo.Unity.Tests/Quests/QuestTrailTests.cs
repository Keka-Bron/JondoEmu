using System;
using System.Collections.Generic;
using System.IO;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// A trail («within»): elements followed map after map, each handing its clue over only while the
    /// previous one is fresh. «The Allegory of the Tavern» (1794): the Pile of Sheets, the tuft of
    /// grass (First Clue), the tree (Second Clue), then the White Shadow's cave.
    /// </summary>
    public class QuestTrailTests
    {
        private const int Sheets = 18320, First = 18321, Second = 18322;
        private const long Tuft = 173278721, Tree = 173278720, Cave = 173939200;

        private static QuestBinding Trail(int within = 2) => new QuestBinding
        {
            ObjectiveId = 11700,
            QuestId = 1794,
            Within = within,
            GivesEach = true,
            OnlyGives = true,
            Requires = new[] { (Sheets, 1) },
            Elements = new[] { (Tuft, 509358), (Tuft, 509519), (Tree, 509381) },
            ElementItems = new Dictionary<(long, int), int>
            {
                [(Tuft, 509358)] = First, [(Tuft, 509519)] = First, [(Tree, 509381)] = Second,
            },
        };

        private static Func<int, int> Carrying(params int[] items)
            => template => Array.IndexOf(items, template) >= 0 ? 1 : 0;

        private static Func<int, long> Minutes(long ago) => _ => ago;

        [Fact]
        public void The_maps_are_followed_in_the_order_the_row_lists_them()
        {
            var trail = Trail();
            Assert.Equal(new[] { Tuft, Tree }, trail.TrailMaps);
            Assert.Equal(First, trail.TrailItem(0));
            Assert.Equal(Second, trail.TrailItem(1));
            Assert.Equal(0, trail.TrailItem(2));
        }

        [Fact]
        public void Fresh_sheets_make_the_tuft_the_next_clue_and_stale_ones_leave_it_cold()
        {
            var trail = Trail();
            Assert.Equal(QuestTrail.Next, trail.Trail(Tuft, 509519, Carrying(Sheets), Minutes(1)));
            Assert.Equal(QuestTrail.Cold, trail.Trail(Tuft, 509358, Carrying(Sheets), Minutes(2)));
            // Without the sheets the trail has not begun at all.
            Assert.Equal(QuestTrail.Ahead, trail.Trail(Tuft, 509358, Carrying(), Minutes(0)));
        }

        [Fact]
        public void The_tree_waits_for_the_first_clue_and_its_freshness()
        {
            var trail = Trail();
            Assert.Equal(QuestTrail.Ahead, trail.Trail(Tree, 509381, Carrying(Sheets), Minutes(0)));
            Assert.Equal(QuestTrail.Next, trail.Trail(Tree, 509381, Carrying(Sheets, First), Minutes(1)));
            Assert.Equal(QuestTrail.Cold, trail.Trail(Tree, 509381, Carrying(Sheets, First), Minutes(5)));
            // The tuft once its clue is carried is behind the player, not given twice.
            Assert.Equal(QuestTrail.Followed, trail.Trail(Tuft, 509358, Carrying(Sheets, First), Minutes(0)));
        }

        [Fact]
        public void Elements_off_the_trail_and_rows_without_a_window_are_left_alone()
        {
            Assert.Equal(QuestTrail.Off, Trail().Trail(Cave, 509371, Carrying(Sheets), Minutes(0)));
            Assert.Equal(QuestTrail.Off, Trail(within: 0).Trail(Tuft, 509358, Carrying(Sheets), Minutes(0)));
        }

        [Fact]
        public void The_trail_is_warm_only_with_every_clue_and_the_last_one_fresh()
        {
            var trail = Trail();
            Assert.False(trail.TrailWarm(Carrying(Sheets, First), Minutes(0)));
            Assert.True(trail.TrailWarm(Carrying(Sheets, First, Second), Minutes(1)));
            Assert.False(trail.TrailWarm(Carrying(Sheets, First, Second), Minutes(2)));
            Assert.True(Trail(within: 0).TrailWarm(Carrying(), Minutes(99)));
        }

        [Fact]
        public void Within_is_read_and_the_clue_row_is_found_beside_the_arrival_row()
        {
            // The arrival in the cave closes «Follow the trace»; the clue row only hands items over,
            // yet the reply that rearms the trail must still find it by its objective.
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
            File.WriteAllText(path, """
            { "bindings": [
              { "objective": 11700, "quest": 1794, "kind": "enter", "map": 173939200 },
              { "objective": 11700, "quest": 1794, "onlyGives": true, "givesEach": true, "within": 2,
                "requires": [ {"item": 18320} ],
                "elements": [ {"map": 173278721, "element": 509358, "item": 18321},
                              {"map": 173278720, "element": 509381, "item": 18322} ] }
            ] }
            """);

            try
            {
                var book = QuestBindingContent.Load(path);
                Assert.Equal(QuestBindingKind.Enter, book.Of(11700)!.Kind);
                var trail = book.TrailOf(11700)!;
                Assert.Equal(2, trail.Within);
                Assert.Equal(new[] { (18320, 1) }, trail.Requires);
                Assert.Null(book.TrailOf(11701));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
