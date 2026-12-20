using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class BontaTrialsTests
{
    [Theory]
    [InlineData(278)]
    [InlineData(277)]
    [InlineData(276)]
    [InlineData(341)]
    public void The_tomb_needs_all_four_distinct_steles(int last)
    {
        var fight = new FightInstance(7, 163840002);
        var tomb = new Fighter { Id = -1, MonsterId = 4383, IsMonster = true, CurrentHP = 4800, CellId = 342 };
        fight.AddMonster(tomb);
        foreach (var state in new[] { 278, 277, 276, 341 })
            if (state != last) tomb.Buffs.PonerEstado(state);
        Assert.False(FightHandler.LeorictusReleased(fight));
        tomb.Buffs.PonerEstado(last);
        Assert.True(FightHandler.LeorictusReleased(fight));
        fight.RoleplayMapId = 163841026;
        Assert.False(FightHandler.LeorictusReleased(fight));
    }
}
