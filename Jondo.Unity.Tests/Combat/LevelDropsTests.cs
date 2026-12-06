using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>The soul splinters (31518-31522) drop off every monster of their level band.</summary>
    public sealed class LevelDropsTests
    {
        [Fact]
        public void A_level_40_monster_rolls_31518_and_a_level_120_one_does_not()
        {
            LevelDrops.Forget();
            Assert.Contains(LevelDrops.For(40), d => d.Item == 31518);
            Assert.DoesNotContain(LevelDrops.For(120), d => d.Item == 31518);
            Assert.Equal(new[] { 31520 }, LevelDrops.For(120).Select(d => d.Item).ToArray());
        }

        [Fact]
        public void The_rate_runs_linearly_between_the_two_ends()
        {
            LevelDrops.Forget();
            var row = LevelDrops.All.Single(r => r.Item == 31518);
            Assert.Equal(1.0, row.ChanceAt(1), 6);
            Assert.Equal(4.0, row.ChanceAt(50), 6);
            Assert.Equal(1.0 + 3.0 * 24 / 49, row.ChanceAt(25), 6);
            Assert.Equal(0.0, row.ChanceAt(51));
            Assert.All(LevelDrops.All.Where(r => r.Item == 31522), r => Assert.Equal(4.0, r.ChanceAt(195)));
        }

        [Fact]
        public void Every_level_from_1_to_200_has_exactly_one_splinter_band()
        {
            LevelDrops.Forget();
            for (int level = 1; level <= 200; level++)
                Assert.Single(LevelDrops.For(level));
        }

        [Fact]
        public void The_higher_splinters_give_two_of_the_lower_one_on_double_click()
        {
            var effect = new DatabaseManager.ItemEffectData { EffectId = BonusItemHandler.GainItems, DiceNum = 0, DiceSide = 2, Value = 31518 };
            var given = BonusItemHandler.GivenItems(new[] { effect }, 31519);
            Assert.Equal(new[] { (31518, 2) }, given!.ToArray());
        }
    }
}
