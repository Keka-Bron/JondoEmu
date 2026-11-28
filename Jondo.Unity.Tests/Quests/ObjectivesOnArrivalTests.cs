using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// «Aprende el idioma de los kabombz» (19300, quest 2516) closes with objective 19335 of the
    /// sub-quest 2521. When 2521 was finished before 2516 reached that step, no tick is left to close
    /// it: the next arrival on a map looks again.
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class ObjectivesOnArrivalTests
    {
        private const long Character = 8_900_102_516;
        private const int Main = 2516, Sub = 2521, Waiting = 19300;

        [Fact]
        public async Task An_objective_waiting_on_a_finished_quest_closes_on_the_next_arrival()
        {
            if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            DatabaseManager.EnsureProgressionTables();
            Assert.True(QuestEngine.Bindings?.Of(Waiting)?.AfterObjectives.Count > 0, "binding");
            var step = QuestEngine.Book?.Of(Main)?.Steps.FirstOrDefault(s => s.Objectives.Any(o => o.Id == Waiting));
            Assert.NotNull(step);
            Clean();

            await using var pipe = await ClientPipe.OpenAsync(Character, Character, 54_791_183);
            try
            {
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 200;
                    QuestEngine.LoadFrom(Character);
                    QuestEngine.Log!.Restore(Sub, 0, packed: null, finished: true);
                    QuestEngine.Log!.Restore(Main, step!.Id, packed: null, finished: false);
                    Assert.DoesNotContain(Waiting, QuestEngine.Log!.Run(Main)!.Done);

                    await QuestEngine.OnMapEnteredAsync(pipe.Session, pipe.Session.State.MapId, 0);

                    var run = QuestEngine.Log!.Run(Main)!;
                    Assert.True(run.Done.Contains(Waiting) || run.StepId != step.Id);
                }
            }
            finally
            {
                Clean();
            }
        }

        private static void Clean()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $character";
            command.Parameters.AddWithValue("$character", Character);
            command.ExecuteNonQuery();
        }
    }
}
