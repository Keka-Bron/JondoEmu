using System.Collections.Generic;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class IvoryColumnTests
{
    [Theory]
    [InlineData(75, 40)]
    [InlineData(130, 60)]
    [InlineData(200, 120)]
    public void Awakening_requires_an_active_column_and_plan(int level, int lights)
    {
        foreach (var column in IvoryColumns.Places)
        {
            Assert.True(IvoryTrial.Offered(column.Map, level, true, true));
            Assert.False(IvoryTrial.Offered(column.Map, level, false, true));
            Assert.False(IvoryTrial.Offered(column.Map, level, true, false));
            Assert.False(IvoryTrial.Offered(column.Map, 201, true, true));
        }
        Assert.False(IvoryTrial.Offered(IvoryColumns.Portal, level, true, true));
        Assert.Equal(lights, new IvoryTrial(0, level).Lights);
    }

    [Theory]
    [InlineData(4, 528, 0)]
    [InlineData(103, 528, 0)]
    [InlineData(166, 700, 1)]
    [InlineData(164, 537, 2)]
    [InlineData(453, 460, 3)]
    [InlineData(538, 494, -1)]
    public void MapEachDungeonToItsColumn(int exterior, int dungeon, int index)
    {
        Assert.Equal(index, IvoryColumns.Area(exterior));
        Assert.Equal(index, IvoryColumns.Area(dungeon));
    }

    [Theory]
    [InlineData(252, 118)]
    [InlineData(2960, 211)]
    [InlineData(180, 64)]
    [InlineData(1027, 1022)]
    public void OneBonusPerVictoryAndNoneForBossAlone(int boss, int monster)
    {
        var defeated = new Dictionary<int, int> { [boss] = 1, [0] = 3, [-1] = 2 };
        int rolls = 0;
        double Roll() { rolls++; return 0.005; }
        int Count(double chance) => IvoryColumns.Lights(defeated, id => id == boss, chance, Roll);
        Assert.Equal(0, Count(100));
        defeated[monster] = 3;
        Assert.Equal(3, Count(0));
        Assert.Equal(3, Count(101));
        Assert.Equal(0, rolls);
        Assert.Equal(13, Count(1));
        Assert.Equal(1, rolls);
        Assert.Equal(3, Count(0.5));
        Assert.Equal(2, rolls);
    }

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
