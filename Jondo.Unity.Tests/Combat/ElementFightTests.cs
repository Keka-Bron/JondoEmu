using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    public class ElementFightTests
    {
        [Fact]
        public void An_element_reported_as_zero_starts_no_reply_fight_of_its_map()
        {
            // Vantarde Smis (3763) is fought by a reply to his NPC on this map; those rows carry no
            // element, and an element id of 0 used to match them and start the fight on its own.
            const long map = 137367552;
            Assert.Null(NpcFights.ForElement(map, 0, _ => false));
        }

        /// <summary>
        /// A row with «chance» breaks out that many times out of a hundred, and one without it always;
        /// what it takes and what it gives when it does not are read beside it.
        /// </summary>
        [Fact]
        public void A_fight_with_a_chance_breaks_out_only_now_and_then()
        {
            var fight = Read("""{"map": 1, "element": 2, "monsters": [{"monster": 5424, "grade": 0}], "chance": 50, "takes": [20280, 20281], "spared": [20159]}""");
            Assert.True(fight.BreaksOut(_ => 49));
            Assert.False(fight.BreaksOut(_ => 50));
            Assert.Equal(new[] { 20280, 20281 }, fight.Takes);
            Assert.Equal(new[] { 20159 }, fight.Spared);

            var always = Read("""{"map": 1, "element": 2, "monsters": [{"monster": 5424, "grade": 0}]}""");
            Assert.True(always.BreaksOut(_ => 99));
            Assert.Empty(always.Takes);
        }

        /// <summary>
        /// A row with «reach» starts when a walk passes that close to its NPC, wherever it ends, and
        /// no longer once its mark is left; a reply to that NPC does not start it.
        /// </summary>
        [Fact]
        public void A_guard_on_watch_attacks_whoever_walks_close_by()
        {
            var guard = Read("""{"npc": 4755, "map": 7, "reach": 1, "marks": -5, "monsters": [{"monster": 5437, "grade": 0}]}""");
            Assert.Equal(1, guard.Reach);

            const int post = 300;
            int beside = Jondo.Unity.World.Maps.MapGeometry.GetNeighbors(post).First();
            int apart = Enumerable.Range(0, 560).First(c => Jondo.Unity.World.Maps.MapGeometry.Distance(c, post) == 2);
            NpcFights.Fight? Walk(long map, int[] crossed, bool beaten = false, bool met = true)
                => NpcFights.WatchAmong(new[] { guard }, map, crossed, _ => beaten, _ => met, npc => npc == 4755 ? new[] { post } : []);

            Assert.Same(guard, Walk(7, [beside, apart]));
            Assert.Null(Walk(7, [apart]));
            Assert.Null(Walk(8, [beside]));
            Assert.Null(Walk(7, [beside], beaten: true));
        }

        private static NpcFights.Fight Read(string row)
        {
            using var doc = JsonDocument.Parse(row);
            return NpcFights.Parse(doc.RootElement);
        }
    }
}
