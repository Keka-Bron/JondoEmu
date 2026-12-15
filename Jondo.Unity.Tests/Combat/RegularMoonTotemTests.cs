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

        /// <summary>
        /// The same holds for every forced push or pull whose mask names the creature it moves, pinned
        /// by its template or not: 6375 pulls the ones it names one cell, and nobody else.
        /// </summary>
        [Theory]
        [InlineData(1, 4302, true)]
        [InlineData(2, 4303, true)]
        [InlineData(3, 4304, true)]
        [InlineData(1, 4303, false)]
        public void A_forced_pull_moves_only_the_creature_its_mask_names(int grade, int template, bool moves)
        {
            Assert.False(MonsterFlags.AllowsPush(template));
            const long map = 157290501;
            var fight = new FightInstance(9999159, map, map);
            var named = new Fighter
            {
                Id = -6, TeamId = 1, CellId = 385, IsMonster = true, MonsterId = template,
                Level = 100, MaxHP = 500, CurrentHP = 500,
            };
            var caster = new Fighter
            {
                Id = 10, TeamId = 0, CellId = 412, Level = 200, MaxHP = 5000,
                CurrentHP = 5000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            fight.AddMonster(named);
            fight.AddPlayer(caster);

            var result = EffectEngine.Resolver(fight, caster, 6375, grade, named, "I", fight.RoundNumber,
                                               celdaApuntada: caster.CellId);

            Assert.Equal(moves, result.Any(effect => effect.Sobre == named && effect.Mueve));
        }
    }
}
