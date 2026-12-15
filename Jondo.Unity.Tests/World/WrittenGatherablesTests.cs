using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Pandala's ink and paper realms had no gatherable at all: no packet capture entered them, so
    /// quest 2201's Ink Snapper, Paper Tulip and the two crystals could not be gathered. They are
    /// placed by hand in content/interactives/gatherables.json, by element, with the client's
    /// interactive type and skill; the job, item and level are the skill's.
    /// </summary>
    [Collection("MapManager")]
    public sealed class WrittenGatherablesTests
    {
        private static void Load()
        {
            if (MapManager.GetMapInfo(189792259) == null) MapManager.Initialize();
            Interactives.Initialize();
            TeleportManager.Initialize();
            Resources.Initialize();
        }

        [Theory]
        [InlineData(210633731, 520836, 365, 389, 36, 23825)]   // Ink Snapper, drawing 6176
        [InlineData(210633218, 520825, 362, 392, 24, 23902)]   // Liquid Crystal, drawing 6174
        [InlineData(210764034, 520802, 364, 393, 26, 23824)]   // Paper Tulip, drawing 6173
        [InlineData(210764035, 520801, 363, 391, 24, 23903)]   // Bendable Crystal, drawing 6175
        public void The_realm_resources_are_gatherable(long map, int element, int type, int skill, int job, int item)
        {
            Load();
            Assert.True(Resources.TryGet(map, element, out var r));
            Assert.Equal((type, skill, job, item, 200), (r.Type, r.SkillId, r.JobId, r.ItemId, r.LevelMin));
        }

        /// <summary>
        /// The strands of quest 2039 are counted one by one: eight stand to be reaped for the seven it asks, and a
        /// profession's level has no say in what needs no profession.
        /// </summary>
        [Theory]
        [InlineData(88085264, 516760, 1)]
        [InlineData(88086289, 516764, 1)]
        [InlineData(210633731, 520836, 0)]
        public void A_row_can_say_how_many_its_plant_gives(long map, int element, int yield)
        {
            Load();
            Assert.True(Resources.TryGet(map, element, out var r));
            Assert.Equal(yield, r.Yield);
        }

        /// <summary>An element on the off-board cell 559 is not one.</summary>
        [Fact]
        public void An_off_board_element_is_not_gatherable()
        {
            Load();
            Assert.False(Resources.TryGet(210765057, 520815, out _));
        }
    }
}
