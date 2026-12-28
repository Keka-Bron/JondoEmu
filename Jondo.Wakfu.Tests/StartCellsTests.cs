using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The cells from which each side starts, on the ground of the client's own worlds.</summary>
public sealed class StartCellsTests
{
    private const int Cells = 12, Needed = 6;

    /// <summary>Open ground of Incarnam and Astrub, and rooms of dungeons: as in the pictures of the game, twelve for each side, mixed over all the ground.</summary>
    [Theory]
    [InlineData(527, -91, -86)]
    [InlineData(527, -7, 74)]
    [InlineData(1388, 0, -13)]
    [InlineData(1137, 62, -237)]
    public void The_cells_of_both_sides_are_mixed_reach_each_other_and_are_never_the_same(long world, int x, int y)
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        if (maps.Nearest(world, x, y) is not { } floor)
            throw new InvalidOperationException($"no ground at {x},{y}");
        HashSet<string> drawn = [];
        int far = 0, close = 0;
        for (int seed = 0; seed < 12; seed++)
        {
            var arena = new Arena(floor, maps) { Rooms = new WorldRooms(folder) };
            Cell first = arena.Nearest(new Cell(x, y, floor.Altitude)).First(), second = arena.Nearest(first).ElementAt(2);
            Assert.True(arena.Share(first, second, Cells, Needed, new Random(seed)));
            Cell[][] sides = [.. Enumerable.Range(0, 2).Select(side => arena.All.Where(cell => arena.SideOf(cell) == side).ToArray())];
            Assert.All(sides, side => Assert.Equal(Cells, side.Length));
            Assert.NotNull(arena.Way(sides[0][0], sides[1][0], _ => false));
            far = Math.Max(far, sides[0].Max(one => sides[0].Max(other => Arena.Distance(one, other))));
            close += sides[0].Count(one => sides[1].Any(other => Arena.Distance(one, other) <= 2));
            Assert.True(drawn.Add(string.Join(" ", sides[0].Concat(sides[1]))));
        }

        Assert.True(far > 12, $"those of a side are {far} apart at the most");
        Assert.True(close > 6, $"only {close} are near those of the others");
    }

    /// <summary>
    /// A house of Astrub with a cat before its door: the ground of the fight went on into its room of seven floors, where there was
    /// nothing to be seen but them. From either side it is in the street, and all of it is seen from all of it.
    /// </summary>
    [Fact]
    public void A_fight_before_a_house_does_not_go_on_inside()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (maps, rooms) = (new WorldMaps(folder), new WorldRooms(folder));
        Place inside = new(527, -53, 34, 8), street = new(527, -49, 33, 8);
        static bool IsIndoors(Cell cell) => cell is { X: >= -54 and <= -53, Y: >= 33 and <= 35 };
        foreach (var (from, to) in new[] { (inside, street), (street, inside), (street, street with { X = -46 }) })
        {
            Arena whole = Arena.Between(from, to, maps);
            whole.Rooms = rooms;
            Assert.Contains(whole.All, IsIndoors);
            Arena arena = whole.OnOneSide(from, to, maps, 14);
            Assert.DoesNotContain(arena.All, IsIndoors);
            Assert.True(arena.Count > 100, $"{arena.Count} of {whole.Count}");
            Assert.True(arena.Share(new Cell(street.X, street.Y, 8), new Cell(street.X + 1, street.Y, 8), Cells, Needed, new Random(1)));
        }

        // Where both are inside, and the room is too little to fight in, there is nothing else than what there was.
        var tavern = Arena.Between(new Place(527, -4, 1, 0), new Place(527, -3, -1, 0), maps);
        tavern.Rooms = rooms;
        Arena within = tavern.OnOneSide(new Place(527, -4, 1, 0), new Place(527, -3, -1, 0), maps, 14);
        Assert.DoesNotContain(within.All, cell => cell.Y >= 7);
        Assert.True(within.Count > 30);
    }

    /// <summary>
    /// The tavern of Astrub: its ground goes on through the door to the street, that the client hides from whoever is inside.
    /// Somebody began in the street, and saw the cells there vanish as soon as it chose one of those inside.
    /// </summary>
    [Fact]
    public void A_fight_in_a_tavern_begins_inside_of_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (maps, rooms) = (new WorldMaps(folder), new WorldRooms(folder));
        Cell inside = new(-4, 1, 0), street = new(-4, 8, 0), doorway = new(-4, 6, 0);
        Assert.False(rooms.IsSeen(527, inside, street));
        Assert.True(rooms.IsSeen(527, inside, new Cell(-7, 5, 0)));
        Assert.True(rooms.IsSeen(527, doorway, inside) && rooms.IsSeen(527, doorway, street));
        Assert.False(rooms.IsSeen(527, inside, doorway));
        var arena = Arena.Between(new Place(527, -4, 1, 0), new Place(527, -3, -1, 0), maps);
        arena.Rooms = rooms;
        Assert.NotNull(arena.At(street.X, street.Y));
        foreach (Cell from in new[] { inside, doorway })
            for (int seed = 0; seed < 20; seed++)
            {
                arena.Share(from, new Cell(-3, -1, 0), Cells, 3, new Random(seed));
                Assert.All(arena.All.Where(cell => arena.SideOf(cell) is not null), cell => Assert.True(cell.Y <= 5, $"{cell} is out of the tavern"));
            }
    }

    /// <summary>What blocks the way is no ground of the fight, not even under who sits on it; the client draws it shut.</summary>
    [Fact]
    public void Nobody_starts_on_what_blocks_the_way()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        HashSet<Cell> taken = [new(-4, 1, 0), new(-3, 0, 0), new(-2, 1, 0)];
        var arena = new Arena(new Place(527, -4, 1, 0), maps, taken: taken.Contains);
        Assert.All(taken, cell => Assert.Null(arena.At(cell.X, cell.Y)));
        Assert.True(arena.Holds(new Place(527, -4, 1, 0)) && arena.Holds(new Place(527, -3, 0, 0)));
        Assert.False(arena.Holds(new Place(527, 300, 300, 0)));
        Assert.True(arena.Count > 60);
        Assert.True(arena.Share(new Cell(-4, 1, 0), new Cell(-3, 0, 0), Cells, Needed, new Random(1)));
        Assert.All(taken, cell => Assert.Null(arena.SideOf(cell)));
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
