using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// Rooms a door leads into with no way back out. See content/interactives/floor_passages.json.
    /// </summary>
    [Collection("MapManager")]
    public class StuckRoomsTests
    {
        [Theory]
        [InlineData(54658069, 423, 54176556, 260)]   // Frigost village, Fifi de Lificha's room
        [InlineData(54658069, 437, 54176556, 260)]
        [InlineData(207625216, 414, 206307332, 259)] // Pandala village, Fifi de Lificha's room
        [InlineData(207625216, 401, 206307332, 259)]
        [InlineData(207627264, 386, 206307332, 164)] // Pandala village, the room next door
        [InlineData(207627264, 373, 206307332, 164)]
        [InlineData(91752961, 430, 95422466, 218)]   // Sufokia, Ripata's tavern
        [InlineData(91752961, 443, 95422466, 218)]
        public void The_room_leads_back_out_to_the_street(long room, int doorway, long street, int landing)
        {
            var passages = FloorPassages.Load(Jondo.Unity.Launcher.Paths.ContentFile(FloorPassages.AuthoredFile));
            var way = Assert.Single(passages, p => p.SourceMapId == room && p.SourceCell == doorway);
            Assert.Equal((street, landing), (way.DestinationMapId, way.DestinationCell));

            if (!MapManager.WalkableCells.ContainsKey(street)) MapManager.Initialize();
            if (!MapManager.WalkableCells.ContainsKey(street)) return;   // no world data
            Assert.Contains(doorway, MapManager.WalkableCells[room]);
            Assert.Contains(landing, MapManager.WalkableCells[street]);
        }
    }
}
