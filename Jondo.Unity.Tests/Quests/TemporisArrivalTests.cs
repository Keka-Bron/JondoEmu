using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TemporisArrivalTests
{
    [Theory]
    [InlineData(2490, 18996, 153880835, 154010883)]
    [InlineData(2493, 19028, 206308353, 206307841)]
    [InlineData(2494, 19016, 218106884, 218103808)]
    [InlineData(2496, 19042, 212598786, 212599298)]
    [InlineData(2497, 19085, 170133510, 90708481)]
    public async Task Arrival_only_advances_the_current_stop_once(int quest, int objective, long target, long other)
    {
        if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
        const long character = 8_906_247_100;
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        var step = Assert.Single(QuestEngine.Book!.Of(quest)!.Steps);
        var prior = step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id).ToArray();
        Assert.True(prior.Length < step.Objectives.Count);

        void ClearFixture()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $id";
            command.Parameters.AddWithValue("$id", character);
            command.ExecuteNonQuery();
        }

        ClearFixture();
        await using var pipe = await ClientPipe.OpenAsync(character, character, other);
        using var scope = SessionContext.Push(pipe.Session);
        pipe.Session.State.CharacterLevel = 200;
        async Task Arrive(long map)
        {
            pipe.Session.State.MapId = map;
            await QuestEngine.OnMapEnteredAsync(pipe.Session, map, 0);
        }
        try
        {
            // The classic world has the quest steps but no event bindings. Supply
            // the missing row in memory only. A staged world uses its real row.
            if (QuestEngine.Bindings.Of(objective) == null)
                QuestEngine.Bindings.Add(new QuestBinding
                {
                    QuestId = quest, ObjectiveId = objective, Kind = QuestBindingKind.Enter,
                    MapId = target,
                    AfterObjectives = objective switch
                    {
                        18996 => new[] { 18995 },
                        19016 => new[] { 19015 },
                        _ => Array.Empty<int>()
                    }
                });
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            if (prior.Length > 0)
            {
                log.Restore(quest, step.Id, string.Join(",", prior.SkipLast(1)), false);
                await Arrive(target);
                Assert.False(log.ObjectiveDone(objective));
            }
            log.Restore(quest, step.Id, string.Join(",", prior), false);
            await Arrive(other);
            Assert.False(log.ObjectiveDone(objective));
            await Arrive(target);
            Assert.True(log.ObjectiveDone(objective));
            await Arrive(other);
            await Arrive(target);
            QuestEngine.LoadFrom(character);
            var saved = QuestEngine.Log!.Run(quest)!;
            Assert.False(saved.Finished);
            Assert.Equal(prior.Append(objective).Order(), saved.Done.Order());
        }
        finally
        {
            QuestEngine.ReloadContent();
            ClearFixture();
        }
    }
}
