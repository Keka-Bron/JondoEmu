using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The cells from which each side starts, on the ground of the client's own worlds.</summary>
public sealed class StartCellsTests
{
    private const int Cells = 16, Needed = 6;

    /// <summary>Open ground of Incarnam and Astrub, and rooms of dungeons.</summary>
    [Theory]
    [InlineData(527, -91, -86, 0)]
    [InlineData(527, -7, 74, 0)]
    [InlineData(1388, 0, -13, 0)]
    [InlineData(1137, 62, -237, 0)]
    public void The_sides_start_apart_reach_and_see_each_other_and_not_always_from_the_same_cells(long world, int x, int y, short altitude)
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        if (maps.Nearest(world, x, y) is not { } floor)
            throw new InvalidOperationException($"no ground at {x},{y}");
        var middle = new Place(world, x, y, floor.Altitude);
        HashSet<string> drawn = [];
        for (int seed = 0; seed < 12; seed++)
        {
            var arena = new Arena(middle, maps);
            Cell first = arena.Nearest(new Cell(x, y, floor.Altitude)).First(), second = arena.Nearest(first).ElementAt(2);
            Assert.NotNull(arena.Share(first, second, Cells, Needed, new Random(seed)));
            Cell[][] sides = [.. Enumerable.Range(0, 2).Select(side => arena.All.Where(cell => arena.SideOf(cell) == side).ToArray())];
            Assert.All(sides, side => Assert.InRange(side.Length, Needed, Cells));
            int apart = sides[0].Min(one => sides[1].Min(other => Arena.Distance(one, other)));
            Assert.True(apart >= 4, $"seed {seed}: {apart} cells between the sides");
            Assert.NotNull(arena.Way(sides[0][0], sides[1][0], _ => false));
            // Here and there: many of them touch no other one.
            Assert.All(sides, side => Assert.True(side.Count(cell => side.All(other => other == cell || Arena.Distance(cell, other) > 1)) >= 2));
            drawn.Add(string.Join(" ", sides[0].Concat(sides[1])));
        }

        Assert.True(drawn.Count > 6);
    }

    [Fact]
    public void Everybody_has_a_cell_of_its_side_and_a_big_one_has_room_for_its_body()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        short floor = maps.Nearest(527, -91, -86)!.Value.Altitude;
        Challenger Who(long id, int kind, int radius) => new(id, kind, 1, 50, new Place(527, -91 + (int)id, -86, floor)) { Health = 10, Radius = radius };
        for (int time = 0; time < 20; time++)
        {
            var fight = new Fight(1, new Arena(new Place(527, -91, -86, floor), maps), [.. Enumerable.Range(1, 6).Select(id => Who(id, ActorKind.Player, 0))],
                [Who(-1, ActorKind.Monster, 1), .. Enumerable.Range(2, 5).Select(id => Who(-id, ActorKind.Monster, 0))], new HandClock(), _ => Task.CompletedTask);
            Assert.All(fight.Fighters, each => Assert.Equal(each.Team, fight.Arena.SideOf(each.Cell)));
            Fighter big = fight.Fighters[6];
            Assert.True(fight.HasRoom(big, big.Cell));
            Assert.Equal(fight.Fighters.Count - 1 + 9, fight.Fighters.SelectMany(each => each.Body(each.Cell)).Distinct().Count());
        }
    }
}
