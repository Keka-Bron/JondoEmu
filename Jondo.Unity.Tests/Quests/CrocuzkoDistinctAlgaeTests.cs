using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class CrocuzkoDistinctAlgaeTests
{
    private const long Character = 8_900_208_716;

    [Fact]
    public async Task Five_distinct_algae_survive_relog_without_duplicate_collection()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        MapManager.Initialize();
        try
        {
            var binding = QuestEngine.Bindings.Of(15116)!;
            var elements = binding.Elements.ToArray();
            Assert.Equal(5, elements.Length);
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, elements[0].MapId);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var step = QuestEngine.Book!.Objective(15116)!.StepId;
            var objectives = QuestEngine.Book.Step(step)!.Objectives;
            var done = string.Join(",", objectives.TakeWhile(o => o.Id != 15116).Select(o => o.Id));
            QuestEngine.Log!.Restore(2087, step, done, false);
            async Task<bool> Click((long MapId, int ElementId) element)
            {
                pipe.Session.State.MapId = element.MapId;
                return await QuestEngine.OnInteractiveUsedAsync(pipe.Session, element.MapId, element.ElementId);
            }
            Assert.True(await Click(elements[0]));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 21258));
            Assert.False(QuestEngine.Log!.ObjectiveDone(15116));
            QuestEngine.LoadFrom(Character);
            Assert.False(await Click(elements[0]));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 21258));
            foreach (var element in elements.Skip(1))
                Assert.True(await Click(element));
            Assert.Equal(5, Equipment.HowMany(pipe.Session, 21258));
            Assert.True(QuestEngine.Log!.ObjectiveDone(15116));
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.ObjectiveDone(15116));
            Assert.False(await Click(elements[0]));
            Assert.Equal(5, Equipment.HowMany(pipe.Session, 21258));
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character);
        cmd.ExecuteNonQuery();
    }
}
