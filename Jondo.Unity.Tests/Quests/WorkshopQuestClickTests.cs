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
    /// Edge of Tomorrow (1595) inspects a separate arms crate, not the soap/explosives bench.
    /// The workshop must not consume or expose a quest click intended for that crate.
    /// </summary>
    [Collection("MapManager")]
    public sealed class WorkshopQuestClickTests
    {
        private const long Character = 8_900_100_159;
        private const int Quest = 1595, Crates = 9158;
        private const long Map = 145228295;
        private const int Workshop = 486770, CrateElement = 486662;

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
        public async Task The_pending_inspection_belongs_only_to_the_crate()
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
                    Assert.True(QuestEngine.ClickWaits(Map, CrateElement));
                    Assert.False(QuestEngine.ClickWaits(Map, Workshop));

                    // Neither element advances a finished quest.
                    log.Restore(Quest, objective.StepId, null, finished: true);
                    Assert.False(QuestEngine.ClickWaits(Map, CrateElement));
                    Assert.False(QuestEngine.ClickWaits(Map, Workshop));
                }
            }
            finally { Clean(); }
        }
    }
}
