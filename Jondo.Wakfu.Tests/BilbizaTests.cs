using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class BilbizaTests
{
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
