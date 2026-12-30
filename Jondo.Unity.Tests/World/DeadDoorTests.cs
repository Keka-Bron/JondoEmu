using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// Doors, stairs and caves that were drawn and did nothing. The official server offers skill 184 on each in packet
/// captures; half of the landings are measured there too, and the rest lead where the 2.73 world graph says.
/// </summary>
[Collection("MapManager")]
public class DeadDoorTests
{
    [Theory]
    [InlineData(184288260, 511824, 184287236, 530, 517)]
    [InlineData(171706890, 510192, 73534722, 338, 350)]
    [InlineData(205520898, 519422, 209193217, 235, 265)]
    [InlineData(206045187, 518395, 206046721, 483, 539)]
    [InlineData(219415040, 523781, 216924673, 478, 490)]
    [InlineData(196083712, 516902, 196084736, 90, 20)]
    [InlineData(54174503, 538614, 54176548, 388, 0)]
    [InlineData(54176548, 538613, 54174503, 23, 0)]
    public async Task It_leads_where_the_game_does_and_the_border_leads_back(int from, int door, int to, int landing, int border)
    {
        MapManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        BorderPassages.Forget();
        long id = 8_812_301_900 + landing;
        await using var player = await ClientPipe.OpenAsync(id, id, from, "Door-Goer");
        using var scope = SessionContext.Push(player.Session);

        var offered = Assert.Single(MapInteractiveMessages.Snapshot(from, id).Elements, e => e.ElementId == door);
        Assert.Contains(offered.EnabledSkills, skill => skill.SkillId == 184);
        await TeleportHandler.UseAsync(player.Session, door, 184);
        Assert.Equal((to, landing), ((int)player.Session.MapId, player.Session.State.CellId));
        if (border == 0) return; // the other end is the way back

        player.Session.State.CellId = border;
        await WorldMoveHandler.ChangeMapAsync(player.Session, new MapChangeRequest(from, false));
        Assert.Equal(from, player.Session.MapId);
    }
}
