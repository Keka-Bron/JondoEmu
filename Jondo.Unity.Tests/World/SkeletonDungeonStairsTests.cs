using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// In the Amakna cemetery [10,15] a plate by a tomb slides the slab over the stairs that go down to the hall of the
    /// Skeleton Dungeon, where its keeper stands; the stairs of the hall go back up. No table had either way, and without
    /// a state for the slab the client drew the stairs open, with nothing to click on them.
    /// </summary>
    [Collection("MapManager")]
    public class SkeletonDungeonStairsTests
    {
        private const long Cemetery = 82314497, Hall = 87032320;
        private const int Slab = 463826, Plate = 99;

        private static bool WorldLoaded()
        {
            if (!MapManager.WalkableCells.ContainsKey(Cemetery)) MapManager.Initialize();
            if (MapManager.GetMapInfo(Cemetery) == null || MapManager.GetMapInfo(Hall) == null) return false;
            Interactives.Initialize();
            TeleportManager.Initialize();
            return true;
        }

        [Fact]
        public void The_plate_by_the_tomb_opens_the_slab_over_the_steps()
        {
            if (!WorldLoaded()) return;   // no world data

            var gate = PlateGates.On(Cemetery);
            Assert.NotNull(gate);
            Assert.Equal((Slab, Plate), (Assert.Single(gate!.Elements), Assert.Single(gate.Plates)));
            Assert.True(gate.DrawsState);
            Assert.NotEmpty(gate.Obstacles);
            Assert.All(gate.Obstacles, step =>
            {
                Assert.DoesNotContain(step, MapManager.WalkableCells[Cemetery]);
                Assert.True(TeleportManager.TryGetCellTrigger(Cemetery, step, out var down), $"{step}");
                Assert.Equal(Hall, down.DestinationMapId);
                Assert.Contains(down.DestinationCellId, MapManager.WalkableCells[Hall]);
            });
            Assert.Contains(gate.Obstacles, step => MapManager.WalkableCells[Cemetery].Any(cell => MapGeometry.Distance(cell, step) == 1));
        }

        [Fact]
        public void The_slab_is_announced_with_its_state_and_lets_nobody_through_while_shut()
        {
            if (!WorldLoaded()) return;
            Resources.Initialize();
            InteractiveRegistry.Initialize();

            Assert.True(TeleportManager.TryGet(Cemetery, Slab, out var down));
            Assert.Equal((259, Hall), (down.SourceCellId, down.DestinationMapId));
            Assert.False(PlateGates.MayPass(Cemetery, Slab));
            Assert.Contains(Jondo.Unity.Server.Network.MapInteractiveMessages.Snapshot(Cemetery, 0).States, state => state.ElementId == Slab);
        }

        [Theory]
        [InlineData(468285)]
        [InlineData(468286)]
        public void Both_steps_of_the_hall_go_back_up_beside_the_stairs(int step)
        {
            if (!WorldLoaded()) return;

            Assert.True(TeleportManager.TryGet(Hall, step, out var up));
            Assert.Equal(Cemetery, up.DestinationMapId);
            Assert.Contains(up.DestinationCellId, MapManager.WalkableCells[Cemetery]);
            Assert.Equal(1, MapGeometry.Distance(up.DestinationCellId, 259));
        }

        /// <summary>The 2.07 client has the same stairs; its way in hung on a flower beside a tomb.</summary>
        [Fact]
        public void The_2_07_world_goes_in_by_the_same_stairs()
        {
            var ways = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/teleporters.json"))).RootElement.GetProperty("warps").EnumerateArray()
                .Where(way => way.GetProperty("toMap").GetInt64() == Hall).ToList();
            var way = Assert.Single(ways);
            Assert.Equal((Cemetery, Slab), (way.GetProperty("map").GetInt64(), way.GetProperty("element").GetInt32()));
        }
    }
}
