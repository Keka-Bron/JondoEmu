using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class BilbizaTests
{
    [Fact]
    public void TheVipDoorDoesNotWinTheDanceAndEachElementIsDrawnOnce()
    {
        var folder = new WakfuSettings().ContentFolder;
        Assert.Empty(QuestContent.Load(folder).Goals[2393].Use);
        var stage = Assert.Single(NpcContent.Load(folder).Snares, s => s.World == 557 && s.Deed.Puzzle?.IsDance == true);
        Assert.Contains("IsAchievementRunning(1264)", stage.When);
        Assert.Empty(stage.Deed.Goals);
        Assert.Equal(2393, Assert.Single(stage.Deed.Won!.Goals));
        var rng = new Random(1264);
        for (int i = 0; i < 64; i++)
        {
            var steps = Jondo.Wakfu.Server.Fights.Fight.DanceSequence(rng);
            Assert.All(steps, id => Assert.True(id is >= 1932 and <= 1935 or >= 1942 and <= 1945));
            Assert.Equal(new[] { 2, 3, 4, 5 }, steps.Select(id => id % 10).Order());
        }
    }

    [Fact]
    public void TrainingAndColourUseTheNativeRepliesAndTheTotemIsNotAVictory()
    {
        var folder = new WakfuSettings().ContentFolder;
        var content = QuestContent.Load(folder);
        var people = NpcContent.Load(folder);
        Assert.Empty(content.Goals[2396].Talk);
        Assert.Equal(2165, people.Replies[4894]);
        Assert.Equal(2396, content.Ends[5197]);
        Assert.False(content.Starts.ContainsKey(5197));
        Assert.Equal(2015, content.Starts[6492]);
        Assert.Equal(0, content.Starts.GetValueOrDefault(5217));
        Assert.Equal(1513, content.Starts[5345]);
        Assert.Equal(0, people.Replies[5215]);
        Assert.Empty(content.Goals[2397].Talk);
        Assert.Equal(2172, people.Replies[4898]);
        Assert.Equal(2397, content.Ends[4898]);
        Assert.Equal(0, content.Goals[2398].Reach);
        Assert.DoesNotContain(2398, content.Ends.Values);
    }

    [Fact]
    public void TheIslandStartsAtTheKioskAndEachTrialUnlocksOnlyTheNext()
    {
        var folder = new WakfuSettings().ContentFolder;
        var content = QuestContent.Load(folder);
        var people = NpcContent.Load(folder);
        var arrival = people.Welcomes.Where(w => w.World == 458).SelectMany(w => w.Deed.Quests).ToArray();
        Assert.Contains(1260, arrival);
        Assert.DoesNotContain(1272, arrival);
        Assert.Equal(0, content.Goals[2389].Reach);
        Assert.Equal(18974L, Assert.Single(content.Goals[2389].Use));
        Assert.Equal(560L, content.Goals[2390].World);
        Assert.Equal(0, content.Goals[2390].Reach);
        Assert.Equal(557L, content.Goals[2392].World);
        Assert.Empty(content.Goals[2391].Talk);
        Assert.Equal(2114, people.Replies[5043]);
        Assert.Equal(2115, people.Replies[5044]);
        Assert.Equal(2391, content.Ends[5045]);
        var groups = MonsterArea.Load(folder).Where(a => a.World == 560 && a.Together).ToArray();
        var counter = content.Counters["nbBilbyzaQuestBilbyboysKilled"];
        Assert.True(groups.Sum(a => a.Groups * a.Monsters.Count(counter.Kill.Contains)) >= 5);
        if (MapTests.Client is not { } client) return;
        var kiosk = new WorldElements(client).Of(458)[18974];
        Assert.Equal(ElementKind.Activable, kiosk.Kind);
        Assert.Equal("143", kiosk.Parameter);
        Assert.Equal(560, Assert.Single(Teleporter.All(client)[1106].Exits).World);
        var book = new QuestBook(Quest.All(client), new Dictionary<string, int>(), content);
        int[] steps = [1260, 1261, 1262, 1263, 1264, 1266, 1267, 1268, 1269, 1270, 1271, 1272];
        var journal = new QuestLog();
        for (int i = 0; i < steps.Length - 1; i++)
        {
            Assert.True(book.Unlocked(steps[i], journal));
            Assert.All(steps.Skip(i + 1), later => Assert.False(book.Unlocked(later, journal)));
            journal.Finished.Add(steps[i], 1);
            Assert.Contains(steps[i + 1], book.After[steps[i]]);
            Assert.True(book.Unlocked(steps[i + 1], journal));
        }
    }
}
