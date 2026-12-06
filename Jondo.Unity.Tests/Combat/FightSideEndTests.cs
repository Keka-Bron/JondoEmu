using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// When a fight is over: a side with players on it falls with its last player, whatever allied
    /// monsters still stand beside them.
    /// </summary>
    public class FightSideEndTests
    {
        private static FightInstance Fight(int playerHp, int allyHp, int foeHp)
        {
            var fight = new FightInstance(7_100_001, 0);
            fight.Azul.Add(new Fighter { Id = 1, CurrentHP = playerHp, MaxHP = 100 });
            fight.Azul.Add(new Fighter { Id = -2, IsMonster = true, CurrentHP = allyHp, MaxHP = 100 });
            fight.Rojo.Add(new Fighter { Id = -3, IsMonster = true, CurrentHP = foeHp, MaxHP = 100 });
            return fight;
        }

        [Fact]
        public void A_dead_player_loses_even_with_an_allied_monster_standing()
        {
            var fight = Fight(playerHp: 0, allyHp: 80, foeHp: 80);
            fight.CheckFightEnd();
            Assert.Equal(FightState.Ended, fight.State);
            Assert.Equal(FightInstance.Rojos, fight.WinnerTeamId);
        }

        [Fact]
        public void A_living_player_keeps_the_fight_going_after_the_ally_falls()
        {
            var fight = Fight(playerHp: 50, allyHp: 0, foeHp: 80);
            fight.CheckFightEnd();
            Assert.NotEqual(FightState.Ended, fight.State);
        }

        [Fact]
        public void The_players_win_when_the_last_foe_falls()
        {
            var fight = Fight(playerHp: 50, allyHp: 80, foeHp: 0);
            fight.CheckFightEnd();
            Assert.Equal(FightState.Ended, fight.State);
            Assert.Equal(FightInstance.Azules, fight.WinnerTeamId);
        }
    }
}
