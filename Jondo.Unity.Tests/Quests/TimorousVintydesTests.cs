using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// «Les origines du mal» (1584): «Habla con el vintydés timorato» (9309) is a talk objective
    /// the guide turns into a solo fight. The hello must leave it open so his reply 23093 (the
    /// fight) is still offered; the won fight closes it (its beat row in objectives.json).
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class TimorousVintydesTests
    {
        private const long Character = 8_900_100_291;
        private const int Quest = 1584, Talk = 9309, Vintydes = 2726;
        private const long TearMap = 145228291;

        [Fact]
        public async Task The_hello_leaves_the_fight_bound_talk_open()
        {
            QuestEngine.Load();
            DatabaseManager.EnsureProgressionTables();
            if (QuestEngine.Book?.Of(Quest) == null) return;   // no quest data
            Assert.Equal(QuestBindingKind.Beat, QuestEngine.Bindings.Of(Talk)?.Kind);
            ClearCharacter();

            await using var pipe = await ClientPipe.OpenAsync(Character, Character, TearMap);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 190;
                QuestEngine.LoadFrom(Character);
                var log = QuestEngine.Log!;
                var step = QuestEngine.Book!.Of(Quest)!.Steps.First(s => s.Objectives.Any(o => o.Id == Talk));
                var run = log.Restore(Quest, step.Id, null, false);
                run.Done.UnionWith(step.Objectives.TakeWhile(o => o.Id != Talk).Select(o => o.Id));

                pipe.Session.State.MapId = TearMap;
                await QuestEngine.OnTalkingToAsync(pipe.Session, Vintydes);
                Assert.False(log.ObjectiveDone(Talk));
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
