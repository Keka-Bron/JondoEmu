using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

public sealed class OhwymiTests
{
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
