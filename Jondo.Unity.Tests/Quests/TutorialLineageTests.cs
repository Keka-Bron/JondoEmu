using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// The end of the tutorial (2502) in client 3.8: two more steps, «Elegir tu linaje» and «Empezar la
/// aventura», that only a Beliade has something to do in. Everyone else ends it in the Dofusarium.
/// Client 3.6's catalogue ends the quest there and has nothing to check.
/// </summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TutorialLineageTests
{
    private const long Character = 8_906_182_502;
    private const long Dofusarium = 241443329, BeliNajesRoom = 241441801;
    private const int Quest = 2502, LastStepOf36 = 3192, LineageStep = 3251, AdventureStep = 3252;
    private const int SeeGanymed = 19259, ChooseLineage = 19608, StartAdventure = 19609;
    private const int Iop = 8, Beliade = 21;

    [Fact]
    public Task A_class_without_lineages_ends_the_tutorial_in_the_Dofusarium() => Play(Iop, Dofusarium, async (session, log) =>
    {
        await QuestEngine.OnMapEnteredAsync(session, Dofusarium, 0);
        Assert.True(log.Run(Quest)!.Finished);
    });

    [Fact]
    public Task A_Beliade_chooses_a_lineage_and_then_leaves_from_Beli_Naje() => Play(Beliade, BeliNajesRoom, async (session, log) =>
    {
        Assert.True(await QuestEngine.CompleteByReplyAsync(session, 0, SeeGanymed));
        Assert.Equal(LineageStep, log.Run(Quest)!.StepId);

        // She has a lineage from the start: only picking one counts.
        await QuestEngine.OnMapEnteredAsync(session, BeliNajesRoom, 0);
        Assert.Equal(LineageStep, log.Run(Quest)!.StepId);

        await QuestEngine.OnLineageChosenAsync(session);
        Assert.Equal(AdventureStep, log.Run(Quest)!.StepId);
        await QuestEngine.OnMapEnteredAsync(session, BeliNajesRoom, 0);
        Assert.False(log.Run(Quest)!.Finished);

        Assert.True(await QuestEngine.CompleteByReplyAsync(session, Quest, StartAdventure));
        Assert.True(log.Run(Quest)!.Finished);
    });

    [Fact]
    public Task Telling_Beli_Naje_the_lineage_is_chosen_counts_too() => Play(Beliade, BeliNajesRoom, async (session, log) =>
    {
        await QuestEngine.CompleteByReplyAsync(session, 0, SeeGanymed);
        Assert.True(await QuestEngine.CompleteByReplyAsync(session, 0, ChooseLineage));
        Assert.Equal(AdventureStep, log.Run(Quest)!.StepId);
    });

    private static async Task Play(int breed, long map, Func<GameSession, Jondo.Unity.World.Quests.QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        if (QuestEngine.Book?.Step(LineageStep) == null) return;
        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, map, "TutorialLineage");
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 5;
            pipe.Session.State.Breed = breed;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            var others = QuestEngine.Book.Step(LastStepOf36)!.Objectives.Select(o => o.Id).Where(id => id != SeeGanymed);
            log.Restore(Quest, LastStepOf36, string.Join(",", others), finished: false);
            await play(pipe.Session, log);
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
