using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// Reply 7846 is the goodbye of many Frigost NPCs, and 677 «Un remède à tous les maux» binds two of
/// its talks to it: 4298 with NPC 1240 and 4302 with NPC 1279. Said to one, it closes only that one.
/// </summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class SharedReplyTests
{
    private const long Character = 8_906_181_677;
    private const long Map = 54169387;
    private const int Quest = 677, Step = 1280, Circe = 1240, MacGivre = 1279, Goodbye = 7846;

    [Fact]
    public async Task A_goodbye_closes_only_the_talk_with_the_npc_that_hears_it()
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "SharedReply");
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            // Everything of the step but the two talks, so that no order between them hides the fault.
            var others = QuestEngine.Book!.Step(Step)!.Objectives.Select(o => o.Id).Where(id => id is not (4298 or 4302));
            log.Restore(Quest, Step, string.Join(",", others), finished: false);

            Assert.Equal(new[] { 4298 }, await QuestEngine.OnReplyChosenAsync(pipe.Session, Goodbye, npcId: Circe));
            Assert.False(log.ObjectiveDone(4302));
            Assert.Empty(await QuestEngine.OnReplyChosenAsync(pipe.Session, Goodbye, npcId: 1241));
            Assert.Equal(new[] { 4302 }, await QuestEngine.OnReplyChosenAsync(pipe.Session, Goodbye, npcId: MacGivre));
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        foreach (int quest in FollowedQuests.Of(Character)) FollowedQuests.Unfollow(Character, quest);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; " +
            "DELETE FROM CharacterItems WHERE CharacterId=$c; " +
            "DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; " +
            "DELETE FROM CharacterElements WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", Character);
        command.ExecuteNonQuery();
    }
}
