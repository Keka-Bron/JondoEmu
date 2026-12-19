using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Source of client 3.8 (content/interactives/ways.json and teleports.json): the terraces'
    /// teleporter, the Forgelance's statue, the gods' statue's way to their temple and the world
    /// graph's passages with no way back. One content tree serves every client: on a world without the
    /// Source's maps (3.6) each of these rows is left out by its loader, and on one with them (3.8) they
    /// lead where the client's world graph and map references say.
    /// </summary>
    [Collection("MapManager")]
    public sealed class SourceRoutesTests
    {
        private const long GodsTerritory = 188219392, Temple = 245104640, BeliadeTemple = 245237253,
                           Portal = 88213273, Source = 243140612;
        private const int GodsStatue = 511946, Terraces = 542682, ForgelanceStatue = 543082, PortalElement = 542136;

        private readonly ITestOutputHelper _out;
        public SourceRoutesTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void The_source_rows_lead_where_its_maps_are_and_are_left_out_where_they_are_not()
        {
            if (MapManager.GetMapInfo(GodsTerritory) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(GodsTerritory) == null) { _out.WriteLine("no world data"); return; }
            Interactives.Initialize();
            InteractiveWays.Forget();
            TeleportManager.Initialize();
            bool source = MapManager.GetMapInfo(Source) != null;
            _out.WriteLine(source ? "a world with the Source" : "a world without the Source");

            var terraces = InteractiveWays.Of(Temple, Terraces);
            var statue = InteractiveWays.Of(BeliadeTemple, ForgelanceStatue);
            var gods = InteractiveWays.Of(GodsTerritory, GodsStatue);
            bool portal = TeleportManager.TryGet(Portal, PortalElement, out var route);
            if (!source)
            {
                Assert.Null(terraces);
                Assert.Null(statue);
                Assert.Null(gods);
                Assert.False(portal);
                return;
            }

            // One skill per terrace, «Teletransportación 1-6», each landing on its map reference's cell.
            Assert.Equal(new[] { 459, 460, 461, 462, 463, 464 }, terraces!.Ways.Select(w => w.Skill));
            Assert.All(terraces.Ways, w => Assert.Equal(213, w.ToCell));
            Assert.Equal(new[] { 47, 48 }, statue!.Ways.Select(w => w.Name));
            var temple = Assert.Single(gods!.Ways);
            Assert.Equal((BeliadeTemple, 386), (temple.ToMap, temple.ToCell));
            Assert.True(portal);
            Assert.Equal((Source, 286), (route.DestinationMapId, route.DestinationCellId));

            // A landing no source gives is written where the server lands on its own for the map's
            // centre (TeleportHandler.MapCentre snapped by MapManager.GetNearestWalkableCell), as each of
            // those rows' «why» says: the row and an unknown arrival agree.
            using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(TeleportContent.AuthoredFile)));
            int centred = 0;
            foreach (var row in file.RootElement.GetProperty("passages").EnumerateArray())
            {
                if (!row.TryGetProperty("why", out var why) || why.GetString()?.Contains("TeleportHandler.MapCentre") != true) continue;
                long map = row.GetProperty("map").GetInt64(), to = row.GetProperty("toMap").GetInt64();
                int element = row.GetProperty("element").GetInt32();
                Assert.True(TeleportManager.TryGet(map, element, out var centre), $"{map}/{element}");
                Assert.Equal((to, MapManager.GetNearestWalkableCell(to, TeleportHandler.MapCentre)),
                             (centre.DestinationMapId, centre.DestinationCellId));
                centred++;
            }
            Assert.NotEqual(0, centred);
        }
    }
}
