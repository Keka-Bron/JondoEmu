using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Refortalecimiento (15167), cast by the first of the family that «L'union sacrée» sets on the
    /// player (8169): an ally of his gets 100% resistance and he gets a counter (state 1555). Each
    /// blow an enemy lands on him casts Renfortiche Compteur (15168), which steps the counter down
    /// 1555, 1554, 1553; on the third the ally's resistance goes, and the counter with it.
    /// </summary>
    public class ReinforcementCounterTests
    {
        private const int Refortalecimiento = 15167;

        private static (FightInstance, Fighter player, Fighter caster, Fighter ally) Board()
        {
            var fight = new FightInstance(1, 1);
            var player = new Fighter { Id = 1, TeamId = 0, CellId = 299, MaxHP = 5000, CurrentHP = 5000, Level = 200,
                                       MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6 };
            var caster = new Fighter { Id = -1, TeamId = 1, CellId = 300, MaxHP = 50000, CurrentHP = 50000, Level = 200,
                                       MaxAP = 11, CurrentAP = 11, MaxMP = 5, CurrentMP = 5, IsMonster = true, MonsterId = 8169 };
            var ally = new Fighter { Id = -2, TeamId = 1, CellId = 301, MaxHP = 50000, CurrentHP = 50000, Level = 200,
                                     MaxAP = 11, CurrentAP = 11, MaxMP = 5, CurrentMP = 5, IsMonster = true, MonsterId = 8170 };
            fight.AddPlayer(player); fight.AddOpponent(caster); fight.AddOpponent(ally);
            return (fight, player, caster, ally);
        }

        private static async Task<int> Hit(FightInstance fight, Fighter player, Fighter target)
        {
            int life = target.CurrentHP;
            var blow = new SpellEffect { EffectId = 97, EffectUid = 900401, DiceNum = 200, DiceSide = 200, TargetMask = "A" };
            await FightHandler.HurtAsync(null, fight, player, 24003, 1, target, target.CellId, tirada: new[] { blow });
            return life - target.CurrentHP;
        }

        [Fact]
        public async Task Three_blows_on_the_caster_lift_the_ally_s_resistance()
        {
            var (fight, player, caster, ally) = Board();
            Assert.True(await Hit(fight, player, ally) > 0);

            await FightHandler.CastEffectsAsync(null, fight, caster, Refortalecimiento, 1, ally, ally.CellId, false,
                                                EffectEngine.EfectosSorteados(Refortalecimiento, 1, false));
            Assert.Equal(0, await Hit(fight, player, ally));
            Assert.True(caster.Buffs.TieneEstado(1555));

            Assert.True(await Hit(fight, player, caster) > 0);
            Assert.True(caster.Buffs.TieneEstado(1554));
            Assert.Equal(0, await Hit(fight, player, ally));
            Assert.True(await Hit(fight, player, caster) > 0);
            Assert.True(caster.Buffs.TieneEstado(1553));
            Assert.Equal(0, await Hit(fight, player, ally));
            Assert.True(await Hit(fight, player, caster) > 0);

            Assert.True(await Hit(fight, player, ally) > 0);
        }
    }
}
