using System.Collections.Generic;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class IvoryColumnTests
{
    [Fact]
    public void VisitEachSiteBeforeLightingAndReturnToFinish()
    {
        var marks = new HashSet<int>();
        int Next(long map, int count = 120) => IvoryColumns.Stage(map, marks, _ => count);
        Assert.Equal(0, Next(IvoryColumns.Portal));
        marks.Add(Next(IvoryColumns.Dragons));
        Assert.Equal(0, Next(IvoryColumns.Places[0].Map));
        marks.Add(Next(IvoryColumns.Portal));
        for (int i = 0; i < 4; i++)
        {
            long map = IvoryColumns.Places[i].Map;
            Assert.Equal(IvoryColumns.Seen(i), Next(map));
            marks.Add(Next(map));
            Assert.Equal(0, Next(map));
        }
        marks.Add(IvoryColumns.Plan);
        for (int i = 0; i < 4; i++)
        {
            long map = IvoryColumns.Places[i].Map;
            Assert.Equal(0, Next(IvoryColumns.Portal));
            Assert.Equal(0, Next(map, 119));
            Assert.Equal(IvoryColumns.Lit(i), Next(map));
            marks.Add(Next(map));
            Assert.Equal(0, Next(map));
        }
        Assert.Equal(IvoryColumns.Light, Next(IvoryColumns.Portal));
        marks.Add(Next(IvoryColumns.Portal));
        Assert.Equal(0, Next(IvoryColumns.Portal));
    }
}
