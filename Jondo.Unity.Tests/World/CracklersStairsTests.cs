using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Cracklers' Mountain [-4,-6]: the stairs down the cliff from [-4,-7] end on the meadow,
    /// and the doorway at their foot leads back up. Without it the meadow's only way out was its
    /// left border, onto a ledge whose only way out is back. See content/interactives/teleports.json.
    /// </summary>
    [Collection("MapManager")]
    public class CracklersStairsTests
    {
        private const long Meadow = 185861123, Above = 185861122;
        private const int Doorway = 511464, DoorwayCell = 262, Landing = 53;

        private static bool WorldLoaded()
        {
            if (!MapManager.WalkableCells.ContainsKey(Meadow)) MapManager.Initialize();
            if (MapManager.GetMapInfo(Meadow) == null || MapManager.GetMapInfo(Above) == null) return false;
            Interactives.Initialize();
            TeleportManager.Initialize();
            return true;
        }

        [Fact]
        public void The_doorway_at_the_foot_of_the_stairs_leads_up()
        {
            if (!WorldLoaded()) return;   // no world data

            Assert.True(TeleportManager.TryGet(Meadow, Doorway, out var up));
            Assert.Equal((DoorwayCell, Meadow, Landing), (up.SourceCellId, up.DestinationMapId, up.DestinationCellId));
            Assert.Equal((-1, 114), (up.InteractiveType, up.SkillId));
            Assert.Contains(DoorwayCell, MapManager.WalkableCells[Meadow]);
            Assert.Contains(Landing, MapManager.WalkableCells[Meadow]);
        }

        [Fact]
        public void The_doorway_is_declared_to_the_client()
        {
            if (!WorldLoaded()) return;
            InteractiveRegistry.Initialize();

            var doorway = Assert.Single(InteractiveRegistry.OnMap(Meadow), i => i.Element.Id == Doorway);
            var climb = Assert.Single(doorway.Actions);
            Assert.Equal((InteractiveActionKind.Teleport, 114), (climb.Kind, climb.SkillId));
        }
    }
}
