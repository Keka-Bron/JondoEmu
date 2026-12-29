using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public class SapikTests
{
    [Fact]
    public void Five_live_kipiks_fill_the_capacity_until_one_dies()
    {
        if (!Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", System.StringComparison.Ordinal)) return;
        MonsterSummonCaps.Reload();
        var fight = new FightInstance(75001, 1);
        var boss = new Fighter { Id = -1, MonsterId = 1179, IsMonster = true, CurrentHP = 100, MaxHP = 100 };
        fight.AddMonster(boss);
        Assert.Equal(5, FightHandler.SummonLimitFor(boss, 1));
        for (int i = 0; i < 5; i++)
        {
            Assert.True(FightHandler.FitsTheSummonLimit(fight, boss, 849, 1));
            fight.AddMonster(new Fighter { Id = -2-i, MonsterId = 849, IsMonster = true,
                Invocador = -1, SummonCost = 1, MaxHP = 10, CurrentHP = 10 });
        }
        Assert.False(FightHandler.FitsTheSummonLimit(fight, boss, 849, 1));
        fight.Rojo[1].CurrentHP = 0;
        Assert.True(FightHandler.FitsTheSummonLimit(fight, boss, 849, 1));
    }
}
