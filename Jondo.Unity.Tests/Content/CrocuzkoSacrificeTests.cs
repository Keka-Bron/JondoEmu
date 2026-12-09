using System.IO;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    public sealed class CrocuzkoSacrificeTests
    {
        [Theory]
        [InlineData(35732, 47251, 500)]
        [InlineData(35732, 47252, 500)]
        [InlineData(35734, 47253, 1500)]
        [InlineData(35734, 47254, 1500)]
        [InlineData(35735, 47255, 3000)]
        [InlineData(35735, 47256, 3000)]
        [InlineData(35736, 47272, 3000)]
        [InlineData(35736, 47273, 3000)]
        public void OnlyTheAltarPriestsDanceAnswersCostEnergy(long line, long reply, int expected)
        {
            Assert.Equal(expected, CrocuzkoSacrifice.EnergyCost(4988, 198444040, line, reply));
            Assert.Equal(0, CrocuzkoSacrifice.EnergyCost(4988, 197918722, line, reply));
            Assert.Equal(0, CrocuzkoSacrifice.EnergyCost(4989, 198444040, line, reply));
            Assert.Equal(0, CrocuzkoSacrifice.EnergyCost(4988, 198444040, 35730, reply));
        }

        [Fact]
        public void CorrectDanceChargesEightThousandAndExhaustionCannotOverdraw()
        {
            int energy = 10000;
            int total = 0;
            foreach (var (line, reply) in new[] { (35732, 47252), (35734, 47253), (35735, 47256), (35736, 47272) })
            {
                var (spent, remaining) = CrocuzkoSacrifice.Charge(energy,
                    CrocuzkoSacrifice.EnergyCost(4988, 198444040, line, reply));
                total += spent;
                energy = remaining;
            }
            Assert.Equal(8000, total);
            Assert.Equal(2000, energy);
            Assert.Equal((1500, 0), CrocuzkoSacrifice.Charge(1500, 3000));
            Assert.Equal((0, 0), CrocuzkoSacrifice.Charge(0, 500));
            Assert.Equal((0, 1000), CrocuzkoSacrifice.Charge(1000, -1));
        }

        [Fact]
        public void AllSacrificeBindingsAndTheFiveSeparateAlgaeArePresent()
        {
            var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
            foreach (int objective in Enumerable.Range(15111, 16).Append(15128))
            {
                var binding = Assert.IsType<QuestBinding>(book.Of(objective));
                Assert.Equal(2087, binding.QuestId);
            }
            var algae = book.Of(15116)!;
            Assert.True(algae.AllElements);
            Assert.True(algae.GivesEach);
            Assert.Equal(5, algae.Elements.Distinct().Count());
            Assert.Contains((21258, 5), algae.Gives);
            Assert.Contains((21255, 1), book.Of(15115)!.Requires);
            Assert.True(book.Of(15115)!.SpendsRequired);
            Assert.Contains((21258, 5), book.Of(15117)!.Requires);
            Assert.True(book.Of(15117)!.SpendsRequired);
            Assert.Equal(QuestBindingKind.Order, book.Of(15113)!.Kind); // native map discovery
            Assert.Equal(QuestBindingKind.Order, book.Of(15126)!.Kind); // real Zaap journey only
        }

        [Fact]
        public void TheSanctuaryRemainsAccessibleWithKeyAndKeyringDuringTheQuest()
        {
            var store = NpcDialogueContent.Load(Path.Combine(Paths.ContentDir, "npcs", "dialogues.json"));
            var door = NpcDialogueContent.For(store, 4976, 197918722)!;
            var first = door.Line(35704)!;
            Assert.Equal("key", first.Choice(47194)!.Door);
            Assert.Equal("keyring", first.Choice(47197)!.Door);
            var returnChoice = Assert.Single(first.Choices.Where(c => c.Reply == 47200 && c.Quest == 2087));
            Assert.Equal(208701, returnChoice.TeleportPassage);
            Assert.Equal(15119, returnChoice.AfterObjective);
            Assert.Equal(15122, returnChoice.BeforeObjective);
            var altar = NpcDialogueContent.For(store, 4988, 198444040)!;
            Assert.True(altar.HasReplyFor(15119));
            var priest = NpcDialogueContent.For(store, 4988, 197918722)!;
            Assert.Contains(priest.Line(35726)!.Choices, c => c.StartsQuest == 2087);
            Assert.True(priest.HasReplyFor(15108)); // previous quest remains available
            Assert.True(NpcDialogueContent.For(store, 4963, 191105026)!.HasReplyFor(15128));
        }

        [Theory]
        [InlineData(0, 197920772, 191105026, true)]
        [InlineData(1, 197920772, 191105026, false)]
        [InlineData(0, 197918722, 191105026, false)]
        [InlineData(0, 191105026, 197920772, false)]
        [InlineData(0, 197920772, 197920772, false)]
        public void EscortRequiresTheSpecificNativeZaapRoute(int kind, long from, long to, bool expected)
            => Assert.Equal(expected, CrocuzkoSacrifice.IsEscortTrip(kind, from, to));
    }
}
