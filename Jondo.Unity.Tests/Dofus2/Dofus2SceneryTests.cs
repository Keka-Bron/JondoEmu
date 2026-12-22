using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// The edges of the Incarnam temple: the client links them to loose pieces of scenery that nobody can walk on, and
/// crossing one leads to the street map behind it. Needs the 2.07 client's map files; without them there is nothing
/// to check.
/// </summary>
public class Dofus2SceneryTests
{
    [Fact]
    public void Both_sides_of_the_temple_lead_past_the_scenery_to_a_real_map()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Maps.Open(client);
        long temple = Dofus2Maps.Start.MapId;
        var (_, _, left, right) = Dofus2Maps.Neighbours(temple);

        foreach (var (scenery, dx) in new[] { (left, -1), (right, 1) })
        {
            Assert.True(Dofus2Maps.IsScenery(temple, scenery));
            long? real = Dofus2Maps.BeyondScenery(scenery, dx, 0);
            Assert.NotNull(real);
            Assert.True(Dofus2Maps.PlaceOf(real.Value) is { Outdoor: true, World: >= 0 });
            Assert.False(Dofus2Maps.IsScenery(temple, real.Value));
        }
    }
}
