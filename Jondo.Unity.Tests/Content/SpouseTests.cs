using Xunit;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Tests.Content;

public class SpouseTests
{
    [Theory]
    [InlineData(8, 4, 1, 1, 1, 1, true, true)]
    [InlineData(8, 4, 1, 1, 17, 2, true, true)]
    [InlineData(8, 4, 1, 1, 18, 2, true, false)]
    [InlineData(8, 4, 1, 1, -18, -2, true, false)]
    [InlineData(4, 4, 1, 1, 1, 1, true, false)]
    [InlineData(8, 8, 1, 1, 1, 1, true, false)]
    [InlineData(8, 4, 1, 2, 1, 1, true, false)]
    [InlineData(8, 4, -1, -1, 1, 1, true, false)]
    [InlineData(8, 4, 1, 1, 1, 1, false, false)]
    public void JoiningNeedsBothTravelPermissionsAndANearbyOutdoorMap(int departure, int arrival,
        int originWorld, int destinationWorld, int x, int y, bool outdoor, bool expected)
    {
        var from = new MapInfo { MapId = 1, Outdoor = true, WorldMap = originWorld, Flags = departure };
        var to = new MapInfo { MapId = 2, PosX = x, PosY = y, Outdoor = outdoor, WorldMap = destinationWorld, Flags = arrival };
        Assert.Equal(expected, SpouseMessages.WithinReach(from, to));
        to.MapId = from.MapId;
        Assert.False(SpouseMessages.WithinReach(from, to));
    }
}
