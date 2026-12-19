using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>A reply that leads to another map can name the cell he lands on («cell» beside «teleport»).</summary>
    [Collection("MapManager")]
    public sealed class DialogueLandingTests
    {
        private const long Character = 8_900_100_790;

        [Fact]
        public void Every_written_landing_is_a_cell_the_map_can_hold_him_on()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            MapManager.Initialize();
            using var document = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/dialogues.json")));
            var walls = (from tree in document.RootElement.GetProperty("dialogues").EnumerateArray()
                         from line in tree.GetProperty("lines").EnumerateArray()
                         where line.TryGetProperty("choices", out _)
                         from choice in line.GetProperty("choices").EnumerateArray()
                         where choice.TryGetProperty("teleport", out _) && choice.TryGetProperty("cell", out _)
                         let map = choice.GetProperty("teleport").GetInt64()
                         let cell = choice.GetProperty("cell").GetInt32()
                         where MapManager.GetStandable(map)?.Contains(cell) != true && !MapManager.IsCellWalkable(map, cell)
                         select $"reply {choice.GetProperty("reply")}: {map} cell {cell}").ToList();
            Assert.True(walls.Count == 0, string.Join("\n", walls));
        }

        /// <summary>NPC 5622's way out: the cell the reply names, not the one nearest to the map's centre.</summary>
        [Fact]
        public async Task A_reply_lands_him_on_the_cell_it_names()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            MapManager.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, 207623178);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.OpenDialogueNpcId = 5622;
            pipe.Session.State.OpenDialogueMapId = 207623178;
            pipe.Session.State.OpenDialogueMessage = 46305;

            await NpcHandler.ReplyAsync(pipe.Session, new Game.NpcDialogReplyRequest(61364));

            Assert.Equal(205521923, pipe.Session.State.MapId);
            Assert.Equal(398, pipe.Session.State.CellId);
        }
    }
}
