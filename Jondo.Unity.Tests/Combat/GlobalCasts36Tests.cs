using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public class GlobalCasts36Tests
{
    [Theory]
    [InlineData(12787, 6)]
    [InlineData(12810, 6)]
    [InlineData(32093, 3)]
    public void Target_and_round_limits_are_independent(int spell, int limit)
    {
        var casts = new GlobalCasts36();
        for (int i = 1; i <= limit; i++)
        {
            Assert.True(casts.Allowed(1, 0, spell, -i));
            casts.Record(1, 0, spell, -i);
            Assert.False(casts.Allowed(1, 0, spell, -i));
        }
        Assert.False(casts.Allowed(1, 0, spell, 99));
        Assert.True(casts.Allowed(1, 1, spell, -1));
        Assert.True(casts.Allowed(2, 0, spell, -1));
        casts.Record(2, 0, spell, -1);
        Assert.True(casts.Allowed(2, 0, spell, -2));
    }

    [Theory]
    [InlineData(12743, 1)]
    [InlineData(13144, 2)]
    [InlineData(23392, 3)]
    [InlineData(13514, 4)]
    public void Empty_cells_count_toward_team_total_only(int spell, int limit)
    {
        var casts = new GlobalCasts36();
        for (int i = 0; i < limit; i++)
        {
            Assert.True(casts.Allowed(3, 0, spell, 0));
            casts.Record(3, 0, spell, 0);
        }
        Assert.False(casts.Allowed(3, 0, spell, 0));
        Assert.True(casts.Allowed(3, 0, 13444, 0));
        Assert.True(new GlobalCasts36().Allowed(3, 0, spell, 0));
    }
}
