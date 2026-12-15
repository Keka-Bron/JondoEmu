using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// A weapon's damage is a range, also on an item made straight from its template: the Arco de
    /// vueloceronte (19986) given by a command came out as four lone 15s, and the client drew
    /// three of its lines as "0 de daños".
    /// </summary>
    public class WeaponDamageRangeTests
    {
        private const int ArcoDeVueloceronte = 19986;

        [Fact]
        public void An_item_from_its_template_keeps_its_weapon_damage_range()
        {
            Assert.True(DatabaseManager.TryGetItemTemplateEffects(ArcoDeVueloceronte, out string effects));
            var lines = Equipment.ParseEffects(effects);

            foreach (int element in new[] { 96, 97, 98, 99 })
            {
                var line = Assert.Single(lines, e => e.Effect == element);
                Assert.Equal((0L, 11L, 15L), (line.Value, line.DiceNum, line.DiceSide));
            }

            // The rest still rolls to its top: 350 vitality.
            Assert.Equal(350, Assert.Single(lines, e => e.Effect == 125).Value);
        }

        [Fact]
        public void A_lone_weapon_damage_gets_its_range_back()
        {
            var ranges = new Dictionary<int, (long Min, long Max)> { [97] = (11, 15), [98] = (11, 15) };

            string repaired = DatabaseManager.WithWeaponDamageRanges(
                "[[97,15,0,0],[98,0,11,15],[125,350,0,0],[988,0,0,0,\"Tester\"]]", ranges);

            Assert.Equal("[[97,0,11,15],[98,0,11,15],[125,350,0,0],[988,0,0,0,\"Tester\"]]", repaired);
        }

        [Fact]
        public void Nothing_to_repair_gives_nothing()
        {
            var ranges = new Dictionary<int, (long Min, long Max)> { [97] = (11, 15) };

            Assert.Null(DatabaseManager.WithWeaponDamageRanges("[[97,0,11,15],[125,350,0,0]]", ranges));
            Assert.Null(DatabaseManager.WithWeaponDamageRanges("[[125,350,0,0]]", ranges));
            Assert.Null(DatabaseManager.WithWeaponDamageRanges("not json", ranges));
        }

        [Theory]
        [InlineData(2440, 96, 8, true)]
        [InlineData(2440, 96, 7, false)]
        [InlineData(2440, 96, 9, false)]
        [InlineData(2440, 125, 8, false)]
        [InlineData(0, 96, 8, false)]
        public void Weapon_roll_matching_the_critical_bonus_keeps_its_preview_range(
            int itemId, int action, int maximum, bool usesDice)
        {
            var messages = new ItemEffectMessages(
                (_, _, min, max) => (EffectFields.AsRange, max, min, 0),
                id => id == 2440 ? 4 : 0);

            var effect = Assert.Single(messages.Effects([new(action, 0, 4, maximum)], itemId: itemId));

            Assert.Equal(action, effect.Action);
            if (usesDice)
            {
                var dice = Assert.IsType<ObjectEffectCaseValueDice>(effect.EffectCase).Value;
                Assert.Equal((0, 4L, maximum), (dice.Const, dice.Num, dice.Side));
            }
            else
            {
                var range = Assert.IsType<ObjectEffectCaseValueMinMax>(effect.EffectCase).Value;
                Assert.Equal((4, maximum), (range.Min, range.Max));
            }
        }
    }
}
