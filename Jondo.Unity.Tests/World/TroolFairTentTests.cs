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
/// The tents of the Trool fair: the official server offers skill 184 on their flaps, and here they were scenery.
/// Each leads inside, to the map the client places at the same coordinates, and out of it again beside the flap.
/// </summary>
[Collection("MapManager")]
public class TroolFairTentTests
{
    [Theory]
    // The way out is the edge of the inside's map, crossed from a cell of it, or a flap of its own.
    [InlineData(139723779, 485619, 139993611, 517, 0)]      // the Tunnel of Love, by its right edge
    [InlineData(139723779, 485619, 139993611, 544, 0)]      // and by the bottom one
    [InlineData(139723779, 508892, 139993605, 543, 0)]      // gift wrapping
    [InlineData(139723778, 485621, 139992585, 433, 0)]      // the Wheel of Gobbtune's map
    [InlineData(139724801, 485638, 139993607, 531, 0)]      // Tofu Smasher
    [InlineData(139725314, 485635, 139992583, 534, 0)]      // the seer
    [InlineData(139725314, 485635, 139992583, 546, 0)]      // and by the corner, which is of the left edge too
    [InlineData(139724805, 485620, 139993609, 435, 509168)] // the monsters
    public async Task A_tent_is_entered_by_its_flap_and_left_beside_it(int street, int flap, int inside, int exit, int exitFlap)
    {
        MapManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        BorderPassages.Forget();
        long id = 8_812_301_200 + flap % 1000 + exit;
        await using var visitor = await ClientPipe.OpenAsync(id, id, street, "Fair-Goer");
        using var scope = SessionContext.Push(visitor.Session);

        var offered = Assert.Single(MapInteractiveMessages.Snapshot(street, id).Elements, e => e.ElementId == flap);
        Assert.Equal((-1, 184), (offered.ElementTypeId, Assert.Single(offered.EnabledSkills).SkillId));
        await TeleportHandler.UseAsync(visitor.Session, flap, 184);
        Assert.Equal(inside, visitor.Session.MapId);
        Assert.Contains(visitor.Session.State.CellId, MapManager.WalkableCells[inside]);
        Assert.Equal((MapManager.GetMapInfo(street).PosX, MapManager.GetMapInfo(street).PosY),
            (MapManager.GetMapInfo(inside).PosX, MapManager.GetMapInfo(inside).PosY));

        visitor.Session.State.CellId = exit;
        // The client asks for the map its own data has past the edge; the server knows which one it is.
        if (exitFlap == 0) await WorldMoveHandler.ChangeMapAsync(visitor.Session, new MapChangeRequest(exit is 517 or 433 or 531 ? inside + 512 : inside + 1, false));
        else await TeleportHandler.UseAsync(visitor.Session, exitFlap, 184);
        Assert.Equal(street, visitor.Session.MapId);
        Assert.Contains(visitor.Session.State.CellId, MapManager.WalkableCells[street]);
        int door = Interactives.ByElementId(street, flap).Cell;
        Assert.InRange(Jondo.Unity.World.Maps.MapGeometry.Distance(door, visitor.Session.State.CellId), 1, 2);
    }
}
