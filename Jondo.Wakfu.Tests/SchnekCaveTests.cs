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
    public void UlluAnswersAtTheRocksBeforeCrossing()
    {
        var npcs = NpcContent.Load(new WakfuSettings().ContentFolder);
        var rock = Assert.Single(npcs.Touches, t => t.Element == 27674);
        Assert.Contains("IsAchievementRunning(3231)", rock.When);
        Assert.Equal(6760, Assert.Single(rock.Deed.Goals));
        Assert.Equal(new[] { 2243, 18387 }, rock.Deed.Scene);
        Assert.Equal(53000, rock.Deed.SceneDurationMs);
        Assert.Equal(6761, Assert.Single(rock.Deed.Then!.Goals));
        var crossing = Assert.Single(npcs.Snares, t => t.World == 1120 && t.Zone == 27675);
        Assert.Contains("IsAchievementComplete(1848)", crossing.When);
        Assert.Equal(6763, Assert.Single(crossing.Deed.Goals));
    }

    [Fact]
    public void TearsAreHandedOverPerHeroAndTheSceneFinishesTheAntidote()
    {
        var folder = new WakfuSettings().ContentFolder;
        var quests = QuestContent.Load(folder);
        var npcs = NpcContent.Load(folder);
        var delivery = quests.Goals[6937];
        Assert.Empty(delivery.Talk);
        Assert.True(delivery.IndividualHandIn);
        Assert.Equal(4, delivery.Items[21602]);
        Assert.Equal(3850, npcs.Replies[9729]);
        Assert.False(quests.Ends.ContainsKey(9729));
        Assert.Equal(6937, quests.Ends[9731]);
        var drink = npcs.Deeds[9731];
        Assert.Contains("IsAchievementObjectiveComplete(6937)", drink.When);
        Assert.Equal(new[] { 2243, 18385 }, drink.Scene);
        Assert.Equal(4273, Assert.Single(drink.Cast));
        Assert.Equal(84000, drink.SceneDurationMs);
        Assert.Equal(6938, Assert.Single(drink.Then!.Goals));
        if (MapTests.Client is not { } client) return;
        var devices = Activable.All(client);
        for (int i = 0; i < 3; i++)
        {
            var step = Assert.Single(devices[1164 + i].Actions.SelectMany(a => a.Groups).SelectMany(g => g.Steps));
            Assert.Equal(2820 + i, step.Id);
            Assert.Equal(new[] { "21602", "1" }, step.Parameters);
            Assert.Equal(6933 + i, Assert.Single(step.Goals));
        }
    }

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
