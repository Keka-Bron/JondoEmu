using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Rathrosk's trial in «En las fauces del dragón»: the fight counts as won (EnemiesAllHoldTheWinState, which the fight handler asks after every blow) once he is down to half his life
    /// (content/monsters/half_life_ends.json).
    /// </summary>
    public class HalfLifeEndTests
    {
        private static FightInstance Fight(int foeHp)
        {
            var fight = new FightInstance(7_100_002, 0);
            fight.Azul.Add(new Fighter { Id = 1, CurrentHP = 50, MaxHP = 100 });
            fight.Rojo.Add(new Fighter { Id = -1, IsMonster = true, MonsterId = 5378, CurrentHP = foeHp, MaxHP = 22000 });
            fight.EndsAtHalfLife.Add(5378);
            return fight;
        }

        [Fact]
        public void The_fight_goes_on_above_half_life()
        {
            var fight = Fight(11001);
            Assert.False(fight.EnemiesAllHoldTheWinState());
        }

        [Fact]
        public void The_players_win_at_half_life()
        {
            var fight = Fight(11000);
            Assert.True(fight.EnemiesAllHoldTheWinState());
        }

        [Fact]
        public void A_monster_without_a_row_does_not_end_the_fight()
        {
            var fight = Fight(100);
            fight.EndsAtHalfLife.Clear();
            Assert.False(fight.EnemiesAllHoldTheWinState());
        }

        [Fact]
        public void The_file_names_rathrosk_and_only_him()
        {
            Assert.Equal(new[] { 5378 }, MonsterHalfLife.Parse(
                "{\"monsters\":[{\"monster\":5378,\"why\":\"x\"},{\"why\":\"no monster\"}]}"));
        }
    }
}
