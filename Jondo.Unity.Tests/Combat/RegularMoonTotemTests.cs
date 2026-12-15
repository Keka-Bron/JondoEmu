using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    public class RegularMoonTotemTests
    {
        [Theory]
        [InlineData(6165, 2818, "DE")]
        [InlineData(6166, 2817, "DA")]
        [InlineData(6167, 2816, "DW")]
        [InlineData(6163, 2815, "DF")]
        public void A_matching_elemental_hit_pulls_its_totem_towards_the_attacker(int behaviour, int template, string trigger)
        {
            Assert.NotEmpty(SpellEffects.De(behaviour, 1));
            const long map = 157290501;
            var fight = new FightInstance(9999158, map, map);
            var totem = new Fighter
            {
                Id = -6, TeamId = 1, CellId = 385, IsMonster = true, MonsterId = template,
                Level = 100, MaxHP = 500, CurrentHP = 500, Invocador = -5,
            };
            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = 412, Level = 200, MaxHP = 5000,
                CurrentHP = 5000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            fight.AddMonster(totem);
            fight.AddPlayer(player);
            fight.TriggeringAttacker = player;
            var result = EffectEngine.Resolver(fight, totem, behaviour, 1, totem, trigger, fight.RoundNumber,
                                               celdaApuntada: totem.CellId, soloAlObjetivo: true);
            Assert.True(result.Any(effect => effect.Sobre == totem && effect.Mueve), string.Join(" | ", result.Select(effect => $"effect={effect.Efecto?.EffectId}, bearer={effect.Sobre?.Id}, caster={effect.Caster?.Id}, move={effect.Mueve}, destination={effect.CasillaHasta}, spell={effect.HechizoOrigen}")));
        }
    }
}
