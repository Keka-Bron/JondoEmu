using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Grizmine's Roshambo (npc 80, issue 349): the three rounds of rock, paper and scissors, each hand a
    /// draw that goes one way or the other, the emotes taught for winning, and a fee that refuses.
    /// </summary>
    public class GrizmineRoshamboTests
    {
        private static NpcDialogue? Tree()
        {
            string path = Paths.ContentFile(NpcDialogueContent.AuthoredFile);
            if (!File.Exists(path)) return null;
            return NpcDialogueContent.For(NpcDialogueContent.Load(path), 80, 0);
        }

        [Fact]
        public void Every_hand_of_every_round_has_a_won_and_a_lost_line()
        {
            var tree = Tree();
            if (tree == null) return;   // no data
            foreach (int round in new[] { 1346, 1351, 1358 })
            {
                var hands = tree.Line(round)!.Choices;
                Assert.Equal(3, hands.Count);
                foreach (var hand in hands)
                {
                    Assert.Equal(50, hand.Chance);
                    Assert.NotNull(tree.Line(hand.Next));
                    Assert.Contains(hand.OtherwiseNext, new long[] { 1355, 1356, 1357 });
                }
            }
        }

        [Fact]
        public void The_fee_refuses_to_the_poor_line_and_winning_teaches_the_three_emotes()
        {
            var tree = Tree();
            if (tree == null) return;
            var fee = tree.Line(1345)!.Choices.Single(c => c.Reply == 1004);
            Assert.Equal(10, fee.BuysPrice);
            Assert.Equal(1359, fee.RefusedNext);
            foreach (var (m, next) in new[] { (1348L, 1351L), (1349L, 1351L), (1350L, 1351L), (1352L, 1358L), (1353L, 1358L), (1354L, 1358L) })
            {
                var go = tree.Line(m)!.Choices.Single(c => c.Next == next);
                Assert.Equal(10, go.BuysPrice);
                Assert.Equal(1359, go.RefusedNext);
            }
            foreach (long m in new long[] { 1360, 1361, 1362 })
            {
                var c = Assert.Single(tree.Line(m)!.Choices);
                var all = new[] { c.TeachesEmote }.Concat(c.TeachesEmotes).OrderBy(e => e).ToArray();
                Assert.Equal(new[] { 11, 12, 13 }, all);
            }
        }
    }
}
