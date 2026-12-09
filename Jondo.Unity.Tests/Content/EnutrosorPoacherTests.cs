using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public class EnutrosorPoacherTests
{
    [Theory]
    [InlineData(128974850L, -2497001L, 3683, 1, 8420)]
    [InlineData(128975876L, -2497002L, 3684, 3, 8421)]
    [InlineData(128976898L, -2497003L, 3685, 5, 8422)]
    public void Quest1497HasItsExactConditionalEncounter(long map, long group, int monster, int count, int objective)
    {
        var store = MobGroupContent.Load(Paths.ContentFile(MobGroupContent.AuthoredFile));
        Assert.True(store.TryGet(new MobGroupKey(map, group), out var row));
        Assert.Equal(count, row.Value.Members.Count);
        Assert.All(row.Value.Members, member => Assert.Equal(monster, member.MonsterId));
        Assert.Equal($"Qa=1497&Qo<{objective}", row.Value.Criterion);
    }
}
