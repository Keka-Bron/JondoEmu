using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// An objective that asks for another quest, when that quest was finished before the objective came
/// up: a quest done only once will not finish again to close it.
/// </summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class LinkedQuestDoneBeforeTests
{
    const long Character = 8_900_195_411, Somewhere = 188219392;

    [Fact]
    public async Task The_four_wills_count_the_riders_quests_already_finished()
    {
        await using var pipe = await OpenAsync();
        try
        {
            using var scope = SessionContext.Push(pipe.Session);
            var log = Init(pipe.Session);
            log.Restore(2116, 0, null, true);
            log.Restore(2114, 0, null, true);
            log.Restore(2122, 2777, null, false);

            await QuestEngine.AfterObjectivesAsync(pipe.Session);
            Assert.False(log.ObjectiveDone(15975)); // the step's first errand still comes before

            await QuestEngine.TickAsync(pipe.Session, 2122, 15974);

            Assert.True(log.ObjectiveDone(15975));
            Assert.True(log.ObjectiveDone(15978));
            Assert.False(log.ObjectiveDone(15976));
            Assert.False(log.ObjectiveDone(15977));
            Assert.True(log.Active(2122));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Yesterdays_daily_does_not_close_todays_round()
    {
        await using var pipe = await OpenAsync();
        try
        {
            using var scope = SessionContext.Push(pipe.Session);
            var log = Init(pipe.Session);
            log.Restore(530, 0, null, true);
            log.Restore(1268, QuestEngine.Book!.Of(1268)!.Steps[0].Id, null, false);

            await QuestEngine.AfterObjectivesAsync(pipe.Session);

            Assert.False(log.ObjectiveDone(7044));
            Assert.True(log.Active(1268));
        }
        finally { Clean(); }
    }

    private static async Task<ClientPipe> OpenAsync()
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize();
        return await ClientPipe.OpenAsync(Character, Character, Somewhere);
    }

    private static QuestLog Init(GameSession session)
    {
        session.State.CharacterLevel = 200;
        var log = new QuestLog(QuestEngine.Book!, () => session.State.CharacterLevel, () => session.MapId);
        session.State.Quests = log;
        return log;
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", Character);
        command.ExecuteNonQuery();
    }
}
