using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Bear-Man of «Woodcutters in Distress» (2000, monster 5270) holds an invulnerability (56)
    /// from its behaviour spell. Artand (5272), at the character's side, takes it off with «The
    /// Dice Are Cast» (10287): thrown at the Bear-Man's summon (5271), its first grade casts the
    /// second (792), whose 952 56 strips the Bear-Man for four turns. The tactics have to see
    /// that through the throw, or Artand never casts it.
    /// </summary>
    public class ArtandDiceTests
    {
        [Fact]
        public void The_dice_strip_the_bear_man_through_their_second_grade_aimed_at_its_summon()
        {
            Assert.NotEmpty(SpellEffects.De(10287, 1));
            Assert.Empty(FightHandler.StrippingRows(10287, 1));
            var through = FightHandler.StrippingRowsThroughChild(10287, 1);
            Assert.Contains(through, t => t.Row.EffectId == 952 && t.Row.Value == 56
                                          && t.Row.TargetMask!.Contains("F5270") && t.AimMask.Contains("F5271"));
        }

        [Fact]
        public void A_blow_throws_no_strip()
        {
            if (SpellEffects.De(10290, 1).Count == 0) return;
            Assert.Empty(FightHandler.StrippingRowsThroughChild(10290, 1));
        }

        /// <summary>
        /// The guide's «Instinct meurtrier» invokes one bear: uncapped, the Bear-Man summoned one every
        /// other turn and the swarm killed Artand before his strip could come back (cooldown 4).
        /// </summary>
        [Fact]
        public void The_bear_man_keeps_a_single_bear_summoned()
        {
            Assert.Equal(1, MonsterSummonCaps.For(5270));
        }
    }
}
