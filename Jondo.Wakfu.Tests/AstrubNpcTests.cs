using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class AstrubNpcTests
{
    [Fact]
    public void Astrub_platforms_have_their_clan_members_and_Jenry_stays_in_the_temple()
    {
        var residents = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs;
        Assert.Single(residents, n => n.Kind == 2805 && n.World == 436);
        Assert.DoesNotContain(residents, n => n.Kind == 2805 && n.World == 527);
        foreach (var (kind, x, y, height, dialog) in new[]
                 { (4056, -97, -56, 4, 3629), (4058, 5, -109, 24, 3633), (4059, -71, 57, 4, 3625) })
        {
            var npc = Assert.Single(residents, n => n.World == 527 && n.X == x && n.Y == y);
            Assert.Equal((kind, height, dialog), (npc.Kind, (int)npc.Altitude, npc.Dialog));
        }
    }
}
