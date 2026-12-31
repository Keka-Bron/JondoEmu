using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.World;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Tests;

public sealed class SchnekCaveTests
{
    [Fact]
    public void SwimmingUsesTheFarShoreInsteadOfTheEarlierWaterInspection()
    {
        var folder = new WakfuSettings().ContentFolder;
        Assert.Empty(QuestContent.Load(folder).Goals[6929].Use);
        var snares = NpcContent.Load(folder).Snares;
        var shore = Assert.Single(snares, s => s.World == 1119 && s.Zone == 27581);
        Assert.True(shore.AlongPath);
        Assert.Contains(6929, shore.Deed.Goals);
        Assert.Contains("GetItemQuantity(21599) > 0", shore.When);
        var door = Assert.Single(snares, s => s.World == 1119 && s.Door == 27583);
        Assert.Equal((-106, -3, 0), (door.X, door.Y, door.Reach));
        if (MapTests.Client is not { } client) return;
        var elements = new WorldElements(client).Of(1119);
        Assert.Contains(elements[27581].Cells, c => c.Item1 == -96 && c.Item2 == -1);
        var exit = Assert.Single(Teleporter.All(client)[int.Parse(elements[27583].Parameter)].Exits);
        Assert.Equal(new[] { exit.World, exit.X, exit.Y, exit.Altitude }, door.Deed.Travel);
    }

    [Fact]
    public void SwimmingUpdateCarriesOneWorldProperty()
    {
        var writer = new WireWriter();
        new SwimmingAbility(1, true).Write(writer);
        Assert.Equal(new byte[] { 0,0,0,0,0,0,0,1, 0,6, 27,1, 0,1, 118,1 }, writer.ToArray());
    }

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
