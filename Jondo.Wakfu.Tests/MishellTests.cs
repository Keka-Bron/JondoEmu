using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class MishellTests
{
    [Theory]
    [InlineData(9721, 3844, 9720)]
    [InlineData(9723, 3846, 9724)]
    public void CampRepliesContinueTheSameQuest(int choice, int page, int confirmation)
    {
        var npcs = NpcContent.Load(new WakfuSettings().ContentFolder);
        if (MapTests.Client is not { } client) return;
        var dialogs = Dialog.All(client);
        // between the egg and handing it over she speaks of the queen and of the oasis: the talk has to come to that page, at once or not
        HashSet<int> seen = [];
        for (int at = npcs.Replies[choice]; at != page; at = npcs.Replies[Assert.Single(dialogs[at].Replies, r => npcs.Replies.GetValueOrDefault(r.Id) != 0).Id])
            Assert.True(seen.Add(at), $"reply {choice} never comes to page {page}");
        var first = Assert.Single(dialogs[3845].Replies, r => r.Id == choice);
        var last = Assert.Single(dialogs[page].Replies, r => r.Id == confirmation);
        Assert.Equal(first.Criterion, last.Criterion);
    }

    [Fact]
    public void EachHeroHandsOverOneEggOnConfirmation()
    {
        var content = QuestContent.Load(new WakfuSettings().ContentFolder);
        var delivery = content.Goals[6923];
        Assert.Empty(delivery.Talk);
        Assert.True(delivery.IndividualHandIn);
        Assert.Equal(1, delivery.Items[21699]);
        Assert.Equal(6923, content.Ends[9720]);
        Assert.False(content.Ends.ContainsKey(9721));
    }
}
