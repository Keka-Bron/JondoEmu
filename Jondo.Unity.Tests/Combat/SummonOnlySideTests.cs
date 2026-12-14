using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A side whose only survivor is a summon has fallen, for the fight and for the handler alike: a
    /// wanted criminal (Moblibli, quest 1926) dead with his invulnerable summon still standing left
    /// FightInstance.CheckFightEnd saying «ended» and SigueVivo saying «standing», so the fight
    /// was never closed and its player was stuck in it.
    /// </summary>
    public class SummonOnlySideTests
    {
        [Fact]
        public void A_side_with_only_a_summon_left_is_not_standing()
        {
            var fight = new FightInstance(1, 1);
            var player = new Fighter { Id = 1, TeamId = FightInstance.Azules, CellId = 300, MaxHP = 1000, CurrentHP = 1000, Level = 200 };
            var boss = new Fighter { Id = -1, TeamId = FightInstance.Rojos, CellId = 330, MaxHP = 1000, CurrentHP = 1000, IsMonster = true, Level = 150 };
            var summon = new Fighter { Id = -2, TeamId = FightInstance.Rojos, CellId = 331, MaxHP = 3400, CurrentHP = 3400, IsMonster = true, Level = 150, Invocador = -1 };
            fight.AddPlayer(player);
            fight.AddMonster(boss);
            fight.AddMonster(summon);
            fight.StartFight();

            Assert.True(fight.SigueVivo(FightInstance.Rojos));
            boss.CurrentHP = 0;

            Assert.False(fight.SigueVivo(FightInstance.Rojos));
            Assert.True(fight.SigueVivo(FightInstance.Azules));
            fight.CheckFightEnd();
            Assert.Equal(FightState.Ended, fight.State);
        }
    }
}
