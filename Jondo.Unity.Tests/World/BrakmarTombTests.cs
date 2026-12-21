using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class BrakmarTombTests
{
    [Fact]
    public void The_egg_draws_one_family_and_renews_a_live_brood_every_eight_turns()
    {
        for (int round = 1; round <= 17; round++)
            Assert.Equal(round is 1 or 9 or 17, FightHandler.EggHatches(round));
        foreach (var (monster, grade) in new[] { (4404, 1), (4408, 2), (4412, 3), (4416, 4) })
            for (int g = 1; g <= 4; g++)
                Assert.Equal(g == grade, FightHandler.ArakneFamily(monster, g));
    }

    [Theory]
    [InlineData(278)]
    [InlineData(277)]
    [InlineData(276)]
    [InlineData(341)]
    public void The_tomb_needs_all_four_distinct_steles(int last)
    {
        var fight = new FightInstance(7, 178521090);
        var tomb = new Fighter { Id = -1, MonsterId = 4383, IsMonster = true, CurrentHP = 4800, CellId = 342 };
        fight.AddMonster(tomb);
        foreach (var state in new[] { 278, 277, 276, 341 })
            if (state != last) tomb.Buffs.PonerEstado(state);
        Assert.False(FightHandler.RoyalTombReleased(fight));
        tomb.Buffs.PonerEstado(last);
        Assert.True(FightHandler.RoyalTombReleased(fight));
        fight.RoleplayMapId = 163841026;
        Assert.False(FightHandler.RoyalTombReleased(fight));
    }
}
