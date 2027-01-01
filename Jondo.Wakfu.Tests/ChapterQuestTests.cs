using System.Net;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The quests that run from the beginning and end with a whole chapter: "Complete the main quest ...".</summary>
public sealed class ChapterQuestTests
{
    private const int FirstChapter = 5491, LastChapter = 5505, TheFinalConfrontation = 3873, JourneysEnd = 4996, LostProphecy = 4997, Jar = 32524;
    private static readonly string Ours = new WakfuSettings().ContentFolder;

    /// <summary>The client does not say which quest ends a chapter, but the first one of the next asks for it.</summary>
    [Fact]
    public void Each_ends_with_the_quest_that_the_next_chapter_asks_for()
    {
        if (MapTests.Client is not { } folder)
            return;
        var quests = Quest.All(folder);
        QuestContent content = QuestContent.Load(Ours);
        foreach (Quest chapter in Enumerable.Range(FirstChapter, LastChapter - FirstChapter + 1).Select(id => quests[id]))
            foreach (QuestGoal goal in chapter.Goals)
            {
                GoalContent how = content.Goals[goal.Id];
                int[] ends = how.Quest != 0 ? [how.Quest] : [.. how.AllQuests];
                Assert.NotEmpty(ends);
                Assert.All(ends, end => Assert.Equal((Quest.Main, chapter.Category), (quests[end].Kind, quests[end].Category)));
                if (ends is [var last] && last != TheFinalConfrontation && chapter.Id != FirstChapter)   // no chapter comes after that one
                    Assert.Contains(quests.Values, next => next.Kind == Quest.Main && next.Category != chapter.Category && next.When.Contains($"IsAchievementComplete({last})", StringComparison.Ordinal));
            }
    }

    /// <summary>Those who had ended a chapter when we did not know it yet get it as they come in; of the last one both ends are wanted.</summary>
    [Theory]
    [InlineData(5496, new[] { 3014 }, true)]
    [InlineData(5496, new[] { 3013 }, false)]
    [InlineData(LastChapter, new[] { JourneysEnd }, false)]
    [InlineData(LastChapter, new[] { JourneysEnd, LostProphecy }, true)]
    public async Task What_was_ended_before_counts(int chapter, int[] before, bool ends)
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        const string login = "chapters", name = "Liorane";
        long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(220) })!.Id;
        var log = new QuestLog();
        foreach (int quest in before)
            (log.Started[quest], log.Finished[quest]) = (1, 1);
        store.Storage.Quests.Save(id, log);
        await using var server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
        server.UseClient(folder);
        server.Start();
        (FakeClient wire, _) = await FakeClient.ArriveAsync(server.Port, login);
        using (wire)
        {
            await wire.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
            await wire.WaitForAsync("EnterWorld");
            await wire.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
            await wire.WaitForAsync("ActorSpawnPhase");
            await wire.SayAsync("ServerPingRequest", 3, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
            await wire.WaitForAsync("PingResult");
        }

        Assert.Equal(ends, store.Storage.Quests.Of(id).Finished.ContainsKey(chapter));
        if (chapter == 5496)
            Assert.Equal(ends ? 1 : 0, store.Storage.Items.Of(id).Where(item => item.Kind == Jar).Sum(item => item.Quantity));
    }
}
