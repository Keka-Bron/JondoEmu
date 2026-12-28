using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class DofousseProgressTests
{
    [Fact]
    public void ContactAndAlignmentAccumulateOnlyInOneRoom()
    {
        var p = new DofousseProgress();
        for (int i = 0; i < 14; i++)
        {
            Assert.False(p.End(2));
            Assert.False(p.Aligned(1));
        }
        Assert.True(p.End(2));
        Assert.True(p.Aligned(1));
        Assert.False(new DofousseProgress().End(1));
        Assert.False(new DofousseProgress().Aligned(1));
    }

    [Fact]
    public void HealthMustStayLowForFiveStarts()
    {
        var p = new DofousseProgress();
        for (int i = 0; i < 4; i++) Assert.False(p.Start(10,100));
        Assert.False(p.Start(11,100));
        for (int i = 0; i < 4; i++) Assert.False(p.Start(10,100));
        Assert.True(p.Start(1,100));
    }

    [Fact]
    public void YoyBonusesExpireSeparatelyEvenWithoutNewKills()
    {
        var p = new DofousseProgress();
        Assert.False(p.Kill(1,32385));
        Assert.False(p.Kill(1,32385));
        Assert.False(p.Kill(2,32369));
        Assert.Equal((40,100), p.Bonuses(3));
        Assert.Equal((0,100), p.Bonuses(4));
        Assert.Equal((0,0), p.Bonuses(5));
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void YoyNeedsFiveTrapsAndADirectKillBeforeExpiry(int round, bool succeeds)
    {
        var p = new DofousseProgress();
        for (int i = 0; i < 5; i++) Assert.False(p.Kill(1,32385));
        Assert.False(p.Kill(2,32371));
        Assert.Equal(succeeds, p.Kill(round,32536));
    }

    [Fact]
    public void SixTrapsAlsoWorkButFourAndTwoDirectDoNot()
    {
        var p = new DofousseProgress();
        for (int i = 0; i < 5; i++) Assert.False(p.Kill(1,32385));
        Assert.True(p.Kill(3,32385));
        p = new DofousseProgress();
        Assert.False(p.Kill(1,32368));
        Assert.False(p.Kill(2,32369));
        for (int i = 0; i < 4; i++) Assert.False(p.Kill(3,32385));
        Assert.False(p.Kill(2,32371));
        Assert.True(p.Kill(3,32385));
    }
}
