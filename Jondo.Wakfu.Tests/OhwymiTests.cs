using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

public sealed class OhwymiTests
{
    [Fact]
    public void HabarTradesTheThornAndSapForTheFoldedDisguise()
    {
        var story = NpcContent.Load(new WakfuSettings().ContentFolder);
        var trade = story.Deeds[6193];
        Assert.Equal("IsAchievementRunning(1751)", trade.When);
        Assert.Equal(1, trade.Takes[18246]);
        Assert.Equal(10, trade.Takes[18247]);
        Assert.Equal(1, trade.Gives[18192]);
        Assert.Equal(3802, Assert.Single(trade.Goals));
        if (MapTests.Client is not { } client) return;
        Assert.True(new ItemBook(client).Items[18192].IsForQuests);
        var goal = Assert.Single(Quest.All(client)[1750].Goals, g => g.Id == 3801);
        Assert.Equal(trade.Takes[18247], goal.Wanted);
        Assert.Contains("nbSaharachColleRecolted", goal.Names);
    }

    [Fact]
    public void JuicyCactiAreChestsThatRequireReusableGloves()
    {
        var folder = new WakfuSettings().ContentFolder;
        var story = NpcContent.Load(folder);
        var gloves = story.Deeds[6177];
        Assert.True(gloves.OnlyMissing);
        Assert.Equal(1, gloves.Gives[18304]);
        var count = QuestContent.Load(folder).Counters["nbSaharachColleRecolted"];
        Assert.Empty(count.Collect);
        Assert.Equal(318, Assert.Single(count.Chest));
        if (MapTests.Client is not { } client) return;
        Assert.Contains(Dialog.All(client)[2562].Replies, option => option.Id == 6177);
        var cactus = LootChest.All(client)[318];
        Assert.Equal(gloves.When, cactus.When);
        Assert.Equal(18304, cactus.Item);
        Assert.False(cactus.TakesIt);
        Assert.True(new WorldElements(client).Of(814).Values.Count(e =>
            e.Kind == ElementKind.LootChest && e.Parameter == "318") >= 10);
    }

    [Fact]
    public void TheSpringIsBeyondThePassageAndTheSentryReturnsTheCameraBeforeCombat()
    {
        var folder = new WakfuSettings().ContentFolder;
        var story = NpcContent.Load(folder);
        Assert.True(story.Deeds[6191].OnlyMissing);
        Assert.Equal(1, story.Deeds[6191].Gives[18193]);
        Assert.Equal(813, QuestContent.Load(folder).Goals[3848].World);
        Assert.DoesNotContain(story.Snares, s => s.World == 792 && s.Deed.Fight == 3027);
        var approach = Assert.Single(story.Snares, s => s.World == 813 && s.Zone == 21914);
        Assert.True(approach.AlongPath);
        Assert.Equal(new[] { 1674, 13454 }, approach.Deed.Scene);
        Assert.Equal(3027, Assert.Single(approach.Deed.Cast));
        var battle = Assert.IsType<Deed>(approach.Deed.Then);
        Assert.Equal(new[] { 1674, 13455 }, battle.Scene);
        Assert.Equal(3027, battle.Fight);
        Assert.Equal(3844, Assert.Single(battle.Won!.Goals));
        Assert.Equal(1, battle.Won.Gives[18246]);
        if (MapTests.Client is not { } client) return;
        var elements = new WorldElements(client);
        var doors = Teleporter.All(client);
        var entry = Assert.Single(doors[int.Parse(elements.Of(792)[21917].Parameter)].Exits);
        Assert.Equal(18193, entry.Item);
        Assert.False(entry.TakesItem);
        Assert.Equal(815, entry.World);
        var exit = Assert.Single(doors[int.Parse(elements.Of(815)[21920].Parameter)].Exits);
        Assert.Equal(813, exit.World);
        Assert.NotEmpty(elements.Of(813)[21914].Cells);
    }

    [Fact]
    public void LittleFeetCallsForHelpAndVictoryUnlocksTheSecondConversation()
    {
        var story = NpcContent.Load(new WakfuSettings().ContentFolder);
        var npc = Assert.Single(story.Npcs, n => n.Kind == 2993 && n.World == 799);
        Assert.Equal(0, npc.Dialog);
        Assert.Contains(2543, npc.Dialogs);
        var call = Assert.IsType<Deed>(npc.OnTalk);
        Assert.Contains("IsAchievementRunning(1747)", call.When);
        Assert.Equal(new[] { 1665, 13376 }, call.Scene);
        Assert.Equal(2993, Assert.Single(call.Cast));
        Assert.Equal(3432, Assert.Single(call.Goals));
        var raid = Assert.IsType<Deed>(call.Then);
        Assert.Equal(6, raid.With.Count + 1);
        Assert.All(raid.With.Append(raid.Fight), kind => Assert.InRange(kind, 2994, 2996));
        Assert.Empty(raid.Goals);
        Assert.Equal(3433, Assert.Single(raid.Won!.Goals));
        Assert.Equal(3467, Assert.Single(story.Deeds[6131].Goals));
    }

    [Fact]
    public void OnlyTheCampLeaderDiscussesTheWaterSupply()
    {
        var story = NpcContent.Load(new WakfuSettings().ContentFolder);
        Assert.False(story.Deeds.ContainsKey(6178));
        if (MapTests.Client is not { } client) return;
        var dialogs = Dialog.All(client);
        var id = 2544;
        foreach (var reply in new[] { 6133, 6178, 6200, 6191 })
        {
            Assert.Contains(dialogs[id].Replies, option => option.Id == reply);
            id = story.Replies[reply];
        }
        Assert.Equal(0, id);
        Assert.Equal(3800, QuestContent.Load(new WakfuSettings().ContentFolder).Ends[6133]);
    }
}
