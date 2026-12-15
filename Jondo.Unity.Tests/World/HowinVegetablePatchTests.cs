using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Al Howin's Vegetable Patch (dungeon 66): the one Devhorror is room 4's, and Al Howin, whose
    /// every line mourns it, stands in that room only once its group is beaten. Before, the Devhorror
    /// came last in a modular group (grey for one player) and Al Howin offered his fight beside it.
    /// </summary>
    [Collection("MapManager")]
    public sealed class HowinVegetablePatchTests
    {
        private const int Patch = 66;
        private const long RoomFour = 101192704;
        private const int Devhorror = 3307;
        private const int AlHowin = 1769;

        [Fact]
        public void The_Devhorror_is_room_four_s_quarry()
        {
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            DungeonManager.Initialize();
            var patch = DungeonManager.Get(Patch);
            Assert.NotNull(patch);
            Assert.True(patch!.WrittenQuarry.TryGetValue(RoomFour, out var quarry));
            Assert.Contains(Devhorror, quarry!);
        }

        [Fact]
        public void Al_Howin_waits_for_the_room_to_be_won()
        {
            string path = Paths.ContentFile("npcs/spawns.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var row = doc.RootElement.GetProperty("spawns").EnumerateArray()
                .Single(e => e.GetProperty("map").GetInt64() == RoomFour && e.GetProperty("npc").GetInt32() == AlHowin);
            Assert.Equal(Npcs.RoomBeaten, row.GetProperty("criterion").GetString());
        }
    }
}
