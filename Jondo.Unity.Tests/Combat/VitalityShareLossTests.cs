using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// «Presencia de ánima», Uwabami (6335): invulnerable for the whole fight, he loses 20 % of his
    /// vitality for each of his ten bottles (6378) the character breaks, and the character the same
    /// for each one Uwabami eats (Dofus pour les noobs). Spell 17205, on the real data: the death
    /// (X) has the killer cast grade 2, which gives his enemies "2845, 20".
    /// </summary>
    [Collection("MapManager")]
    public class VitalityShareLossTests
    {
        private const int Bottle = 6378, BottleSpell = 17205;

        private static (FightInstance fight, Fighter boss, Fighter bottle, Fighter hero) Setup()
        {
            var fight = new FightInstance(1, 1);
            var boss = new Fighter
            {
                Id = -1, TeamId = 1, CellId = 300, MaxHP = 3000, CurrentHP = 3000, Level = 120,
                IsMonster = true, MonsterId = 6335, MaxAP = 8, CurrentAP = 8, MaxMP = 4, CurrentMP = 4,
            };
            var bottle = new Fighter
            {
                Id = -2, TeamId = 1, CellId = 330, MaxHP = 2000, CurrentHP = 0, Level = 120,
                IsMonster = true, MonsterId = Bottle,
            };
            var hero = new Fighter { Id = 10, TeamId = 0, CellId = 344, MaxHP = 4000, CurrentHP = 4000, Level = 200 };
            fight.AddMonster(boss); fight.AddMonster(bottle); fight.AddPlayer(hero);
            return (fight, boss, bottle, hero);
        }

        private static List<Outcome> Shares(FightInstance fight, Fighter killer)
            => EffectEngine.Resolver(fight, killer, BottleSpell, 2, killer, EffectEngine.AlLanzar,
                                     fight.RoundNumber, celdaApuntada: killer.CellId).ToList();

        [Fact]
        public void A_bottle_the_character_breaks_costs_Uwabami_a_fifth_and_five_are_his_life()
        {
            var (fight, boss, _, hero) = Setup();
            for (int broken = 1; broken <= 4; broken++)
            {
                Shares(fight, hero);
                Assert.Equal(3000 - 600 * broken, boss.MaxHP);
                Assert.Equal(boss.MaxHP, boss.CurrentHP);
                Assert.False(boss.PendingDeath);
            }
            Shares(fight, hero);
            Assert.True(boss.PendingDeath);
            Assert.Equal(4000, hero.MaxHP);
        }

        [Fact]
        public void A_bottle_Uwabami_eats_costs_the_character_the_fifth()
        {
            var (fight, boss, _, hero) = Setup();
            Shares(fight, boss);
            Assert.Equal(3200, hero.MaxHP);
            Assert.Equal(3200, hero.CurrentHP);
            Assert.Equal(3000, boss.MaxHP);
        }
    }
}
