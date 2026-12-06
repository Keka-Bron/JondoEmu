using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// «Edge of Tomorrow» (1595) asks to look at the arms crates, which are the time explosives'
    /// workshop: while that click is pending the workshop lets it through to the quest instead of
    /// refusing every craft skill no explosive is wanted for.
    /// </summary>
    [Collection("MapManager")]
    public sealed class WorkshopQuestClickTests
    {
        private const long Character = 8_900_100_159;
        private const int Quest = 1595, Crates = 9158;
        private const long Map = 145228295;
        private const int Workshop = 486770;

        private static void Clean()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            try { command.ExecuteNonQuery(); } catch (SqliteException) { }
        }

        [Fact]
        public async Task The_workshop_lets_a_pending_quest_click_through()
        {
            if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            if (QuestEngine.Bindings.Of(Crates) == null) return;
            Assert.True(TimeExplosives.IsWorkshop(Map, Workshop));
            var objective = QuestEngine.Book!.Objective(Crates)!;
            DatabaseManager.EnsureProgressionTables();
            Clean();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "Crates");
                using (SessionContext.Push(pipe.Session))
                {
                    QuestEngine.LoadFrom(Character);
                    var log = QuestEngine.Log!;
                    Assert.False(QuestEngine.ClickWaits(Map, Workshop));

                    log.Restore(Quest, objective.StepId, null, finished: false);
                    Assert.True(QuestEngine.ClickWaits(Map, Workshop));

                    // Once the quest is done, the workshop is the workshop again.
                    log.Restore(Quest, objective.StepId, null, finished: true);
                    Assert.False(QuestEngine.ClickWaits(Map, Workshop));
                }
            }
            finally { Clean(); }
        }
    }
}
