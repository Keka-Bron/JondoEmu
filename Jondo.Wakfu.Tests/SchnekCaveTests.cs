using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

public sealed class SchnekCaveTests
{
    [Fact]
    public void ClearingTheFirstRoomDoesNotCountAsDefeatingTheQueen()
    {
        var goals = QuestContent.Load(new WakfuSettings().ContentFolder).Goals;
        Assert.Contains(27550L, goals[6919].Use);
        Assert.Contains(4248, goals[6920].Kill);
        Assert.Contains(4246, goals[6921].Kill);
        Assert.Contains(4251, goals[6922].Kill);
        Assert.Empty(goals[6922].Kill.Intersect(goals[6920].Kill.Concat(goals[6921].Kill)));
        Assert.DoesNotContain(4251, goals[6923].Kill);
    }

    [Theory]
    [InlineData(true, false, 0, true)]
    [InlineData(false, false, 0, false)]
    [InlineData(true, true, 0, false)]
    [InlineData(true, false, 1, false)]
    public void EggDropRequiresAnActiveQuestAndAnOutstandingDelivery(bool running, bool delivered, int eggs, bool expected)
    {
        var content = QuestContent.Load(new WakfuSettings().ContentFolder);
        Assert.Equal(expected, Criterion.Holds(content.Drops[21699], (name, args) => name switch
        {
            "isachievementrunning" when args[0].Number == 3093 => running ? 1 : 0,
            "isachievementobjectivecomplete" when args[0].Number == 6923 => delivered ? 1 : 0,
            "getitemquantity" when args[0].Number == 21699 => eggs,
            _ => throw new InvalidOperationException(name)
        }));
    }
}
