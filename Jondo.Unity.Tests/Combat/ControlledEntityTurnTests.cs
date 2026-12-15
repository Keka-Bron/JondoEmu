using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Effect 2883 on a controlled entity: Bethel's freed Dagon (5123, spell 9571) carries a row whose
    /// dice are the seconds its player has for each of its turns.
    /// </summary>
    public class ControlledEntityTurnTests
    {
        [Fact]
        public void A_2883_row_gives_the_controlled_entity_its_turn_length()
        {
            var dagon = new Fighter { Id = -12, Level = 200 };
            dagon.Buffs.Poner(new Buff { EffectId = EffectSupport.EntityTurnDuration, Dado = 30, CaducaEnRonda = -1 }, () => 1);

            Assert.Equal(300, FightHandler.ControlledTurnDeciseconds(dagon));
        }

        [Fact]
        public void Without_a_2883_row_the_summon_keeps_the_default_turn()
        {
            var summon = new Fighter { Id = -13, Level = 200 };

            Assert.Null(FightHandler.ControlledTurnDeciseconds(summon));
        }
    }
}
