using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class DungeonExitReplyTests
    {
        private const long Character = 8_900_100_211;

        [Fact]
        public async Task A_reply_that_leaves_the_dungeon_also_hands_over_its_item_once()
        {
            // The Despedazadora's «leave» (80539) at her altar closes 19401 of «Un hôte de marque»
            // and gives the scarlet tablet with her mark before the door takes the character out.
            const int quest = 2532, objective = 19401, tablet = 31849, npc = 7702, line = 58859, leave = 80539;
            const long altar = 236716546;
            QuestEngine.Load();
            DatabaseManager.EnsureProgressionTables();
            DungeonManager.Initialize();
            // The way out is checked against the world data, which another test may or may not have read yet.
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            ClearCharacter();

            await using var pipe = await ClientPipe.OpenAsync(Character, Character, altar);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                var step = QuestEngine.Book!.Of(quest)!.Steps.First(s => s.Objectives.Any(o => o.Id == objective));
                var run = log.Restore(quest, step.Id, null, false);
                run.Done.UnionWith(step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id));
                Assert.Equal(0, Equipment.HowMany(tablet));

                pipe.Session.State.MapId = altar;
                pipe.Session.State.OpenDialogueNpcId = npc;
                pipe.Session.State.OpenDialogueMapId = altar;
                pipe.Session.State.OpenDialogueMessage = line;
                await NpcHandler.ReplyAsync(pipe.Session, new(leave));

                Assert.True(log.ObjectiveDone(objective));
                Assert.Equal(1, Equipment.HowMany(tablet));
                Assert.NotEqual(altar, pipe.Session.State.MapId);

                // Back at the altar and leaving again: the objective is done, so no second tablet.
                pipe.Session.State.MapId = altar;
                pipe.Session.State.OpenDialogueNpcId = npc;
                pipe.Session.State.OpenDialogueMapId = altar;
                pipe.Session.State.OpenDialogueMessage = line;
                await NpcHandler.ReplyAsync(pipe.Session, new(leave));
                Assert.Equal(1, Equipment.HowMany(tablet));
            }
            finally
            {
                ClearCharacter();
            }
        }

        private static void ClearCharacter()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $id; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", Character);
            command.ExecuteNonQuery();
        }
    }
}
