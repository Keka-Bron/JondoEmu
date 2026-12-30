using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Where those who live in the worlds stand, and which way one looks to see somebody.</summary>
public sealed class ResidentPlaceTests
{
    [Fact]
    public async Task Nobody_stands_on_the_cell_of_somebody_else()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
        server.UseClient(folder);
        IReadOnlyList<Npc> all = server.Residents.Everybody;
        Assert.True(all.Count > 440, $"{all.Count}");       // those of ours and the keepers of the territories
        // Two of a story may take turns on a cell, each at a step of its own of the same count.
        var step = new System.Text.RegularExpressions.Regex("""GetAchievementVariable\("(\w+)"\) == (\d+)""");
        bool TakeTurns(IEnumerable<Npc> cell) => cell.Select(npc => step.Match(npc.When)).ToList() is var steps && steps.TrueForAll(each => each.Success)
            && steps.Select(each => each.Groups[1].Value).Distinct().Count() == 1 && steps.Select(each => each.Groups[2].Value).Distinct().Count() == steps.Count;
        string[] shared = [.. all.GroupBy(npc => (npc.World, npc.X, npc.Y)).Where(cell => cell.Count() > 1 && !TakeTurns(cell))
            .Select(cell => $"{cell.Key}: {string.Join(", ", cell.Select(npc => $"{npc.Kind} {npc.Name}"))}")];
        Assert.True(shared.Length == 0, string.Join("\n", shared));

        // Those who were moved from a shared cell are on ground that players get to, near where the client's quests look for them.
        var maps = new WorldMaps(folder);
        foreach (var (kind, world, x, y) in new[] { (4549, 792, -117, -123), (2417, 533, -5, 0), (5258, 1124, -2, -57) })
        {
            Npc moved = Assert.Single(all, npc => npc.Kind == kind && npc.World == world);
            Assert.True(maps.IsReached(new Place(world, moved.X, moved.Y, moved.Altitude)), moved.Name);
            Assert.InRange(Math.Max(Math.Abs(moved.X - x), Math.Abs(moved.Y - y)), 1, 3);
        }
    }

    [Theory]
    [InlineData(4, 0, 1)]
    [InlineData(0, 3, 3)]
    [InlineData(-2, 0, 5)]
    [InlineData(0, -1, 7)]
    [InlineData(5, 2, 1)]
    [InlineData(-1, 6, 3)]
    [InlineData(-7, -3, 5)]
    [InlineData(2, -9, 7)]
    public void One_looks_to_the_side_where_somebody_is(int x, int y, int way) => Assert.Equal(way, Step.Towards(x, y));

    [Fact]
    public void Nobody_turns_to_its_own_cell() => Assert.Null(Step.Towards(0, 0));
}
