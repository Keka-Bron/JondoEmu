using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The tutorial's maps against the 2.07 client's: every step has one and it can be reached. Without the client it checks nothing.</summary>
public sealed class Dofus2TutorialTests
{
    [Theory]
    [InlineData(1042)]
    [InlineData(1043)]
    [InlineData(1044)]
    [InlineData(1045)]
    [InlineData(1046)]
    [InlineData(1047)]
    [InlineData(1051)]
    [InlineData(1052)]
    [InlineData(1060)]
    [InlineData(1053)]
    [InlineData(1061)]
    [InlineData(1059)]
    public void Every_step_goes_on_in_one_of_its_maps_on_a_cell_one_can_stand_on(int step)
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Maps.Open(client);
        long map = Dofus2Tutorial.MapOf(step);
        Assert.True(Dofus2Tutorial.Is(map));
        Assert.True(Dofus2Maps.IsWalkable(map, Dofus2Tutorial.Arrival[map]));
    }
}
