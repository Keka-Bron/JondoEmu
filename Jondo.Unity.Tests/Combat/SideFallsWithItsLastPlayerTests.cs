using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// «Woodcutters in Distress»: the character dies with Artand (an allied monster) still
    /// standing. The side has lost: the fight ends and the client is told (it was left with its
    /// turn button on, a fight the server held ended but nobody had closed).
    /// </summary>
    public sealed class SideFallsWithItsLastPlayerTests
    {
        private static Fighter Monster(int id, int team) => new()
        {
            Id = id, TeamId = team, IsMonster = true, MaxHP = 500, CurrentHP = 500, CellId = 300 + id * -1,
        };

        [Fact]
        public void A_side_with_only_allied_monsters_left_has_lost()
        {
            var fight = new FightInstance(9_999_160, 1, 1);
            var player = new Fighter { Id = 10, TeamId = 0, CellId = 200, MaxHP = 300, CurrentHP = 300, Level = 30 };
            var artand = Monster(-1, 0);
            var bear = Monster(-2, 1);
            fight.AddPlayer(player); fight.AddPlayer(artand); fight.AddOpponent(bear);

            Assert.True(fight.SigueVivo(FightInstance.Azules));
            player.CurrentHP = 0;

            Assert.False(fight.SigueVivo(FightInstance.Azules));
            Assert.True(fight.SigueVivo(FightInstance.Rojos));
            Assert.False(fight.HaGanado(10));
            Assert.False(fight.HaGanado(-1));
            Assert.True(fight.HaGanado(-2));
        }

        [Fact]
        public void A_side_of_monsters_only_stands_while_one_lives()
        {
            var fight = new FightInstance(9_999_161, 1, 1);
            var player = new Fighter { Id = 10, TeamId = 0, CellId = 200, MaxHP = 300, CurrentHP = 300, Level = 30 };
            var a = Monster(-2, 1);
            var b = Monster(-3, 1);
            fight.AddPlayer(player); fight.AddOpponent(a); fight.AddOpponent(b);

            a.CurrentHP = 0;
            Assert.True(fight.SigueVivo(FightInstance.Rojos));
            b.CurrentHP = 0;
            Assert.False(fight.SigueVivo(FightInstance.Rojos));
        }
    }
}
