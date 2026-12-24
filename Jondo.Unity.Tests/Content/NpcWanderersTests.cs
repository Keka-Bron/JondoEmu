using System;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>The NPCs drawn on one map out of several (content/npcs/wanderers.json).</summary>
    public class NpcWanderersTests
    {
        private const string Text = """
            { "wanderers": [
              { "npc": 5743, "quest": 2157, "maps": [1, 2, 3, 4, 5, 6], "daily": true, "monsters": [6278], "count": 8, "marks": -7 },
              { "npc": 5752, "quest": 2157, "maps": [1, 2, 3] },
              { "npc": 5752, "quest": 2157 } ] }
            """;

        [Fact]
        public void A_row_without_maps_is_left_out()
        {
            var rows = NpcWanderers.Parse(Text);
            Assert.Equal(2, rows.Length);
            Assert.Equal((8, -7, true), (rows[0].Count, rows[0].Marks, rows[0].Daily));
        }

        [Fact]
        public void The_draw_holds_for_the_run_and_a_daily_one_changes_with_the_day()
        {
            var rows = NpcWanderers.Parse(Text);
            var run = new QuestRun(2157, 1);
            var day = new DateTime(2026, 12, 23, 1, 0, 0);

            Assert.Equal(0, NpcWanderers.Drawn(rows[0], 10, null, day));
            Assert.Single(Enumerable.Range(0, 30).Select(d => NpcWanderers.Drawn(rows[1], 10, run, day.AddDays(d))).Distinct());
            Assert.Equal(NpcWanderers.Drawn(rows[0], 10, run, day), NpcWanderers.Drawn(rows[0], 10, run, day.AddHours(20)));
            Assert.True(Enumerable.Range(0, 30).Select(d => NpcWanderers.Drawn(rows[0], 10, run, day.AddDays(d))).Distinct().Count() > 1);
            Assert.True(Enumerable.Range(1, 30).Select(c => NpcWanderers.Drawn(rows[1], c, run, day)).Distinct().Count() > 1);
        }
    }
}
