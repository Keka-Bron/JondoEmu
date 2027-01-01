using Jondo.Wakfu.Server;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Jondo.Wakfu.Server.Data;
using Xunit;

namespace Jondo.Wakfu.Tests;

public sealed class OutdoorTests
{
    private static readonly Place Left = new(527, -2, 0, 0), Right = new(527, 2, 0, 0);

    [Fact]
    public void RecruitsPreferAFinisherAndUsableRemainingPoints()
    {
        var (_, _, _, enemy) = TacticsTests.Party();
        var spell = SpellRunTests.Spell() with { Power = 25 };
        double healthy = MonsterMind.TacticalValue(10, spell, enemy, false);
        enemy.Rise(20);
        double wounded = MonsterMind.TacticalValue(10, spell, enemy, false);
        Assert.True(wounded > healthy);
        Assert.True(MonsterMind.TacticalValue(10, spell, enemy, true) < wounded);
    }

    [Fact]
    public void ClientMudOnlyRemovesPointsOnceOnTheEdge()
    {
        if (Environment.GetEnvironmentVariable("JONDO_WAKFU_CLIENT") is not { } folder) return;
        var book = new SpellBook(folder);
        var spell = SpellRunTests.Spell() with { Inside = book.Within, AreaOf = book.Area, EffectOf = book.Effect };
        var (fight, me, ally, _) = TacticsTests.Party(Arena.InTheOpen(new Place(1, 0, 0, 0), new Place(1, 3, 0, 0), 1, null), spell);
        var run = new SpellRun(fight, spell);
        var mud = new Zone(123, book.Area(46)!, me.Cell, me, 1, 0, run, [ally.Cell]);
        Assert.False(mud.Touches(me));
        Assert.True(mud.Touches(ally));
        ally.MovementPoints = 6;
        ally.SetStat(FighterStat.Willpower, -100);                        // it goes by the will: without any, all of it
        run.Act(mud, ally);
        Assert.Equal(4, ally.MovementPoints);
        run.Act(mud, ally);
        Assert.Equal(4, ally.MovementPoints);
    }

    [Fact]
    public void Walking_in_Astrub_keeps_the_street_visible()
    {
        if (MapTests.Client is not { } folder) return;
        var rooms = new WorldRooms(folder);
        var maps = new WorldMaps(folder);
        var street = new Place(527, -5, 9, 0);
        var other = new Place(527, -4, 8, 0);
        var arena = Arena.InTheOpen(street, other, 2, maps, rooms)!;
        Assert.Null(arena.At(-4, 1));
        Assert.All(arena.All, a => Assert.All(arena.All, b => Assert.True(rooms.IsSeen(527, a, b))));
    }

    [Theory]
    [InlineData(-5, 9, -4, 9)]
    [InlineData(68, -22, 65, -22)]
    public void Astrub_street_fights_stop_at_building_thresholds(int x, int y, int tx, int ty)
    {
        if (MapTests.Client is not { } folder) return;
        var maps = new WorldMaps(folder);
        var street = new Place(527, x, y, 0);
        var other = new Place(527, tx, ty, 0);
        var arena = Arena.InTheOpen(street, other, 3, maps)!;
        Assert.NotNull(arena.At(x, y));
        Assert.NotNull(arena.At(tx, ty));
        Assert.All(arena.All, cell =>
            Assert.DoesNotContain(maps.At(527, cell.X, cell.Y), g =>
                g.Walkable && g.Altitude == cell.Altitude && (g.Properties & 1) != 0));
    }

    /// <summary>As many cells as a player counted in the game, whoever the enemies are, and those of the edge besides.</summary>
    [Theory]
    [InlineData(1, 79)]
    [InlineData(2, 114)]
    [InlineData(3, 154)]
    [InlineData(4, 202)]
    [InlineData(8, 202)]
    public void It_is_as_large_as_there_are_enemies(int enemies, int cells)
    {
        Arena arena = Arena.InTheOpen(Left, Right, enemies, null)!;
        Assert.Equal(cells, arena.All.Count(cell => !arena.IsEdge(cell)));
        Assert.Equal(arena.Count - cells, arena.EdgeCells.Count());
        // All that is beside the inside of it is of it, and all of its edge is beside the inside.
        Assert.All(arena.All.Where(cell => !arena.IsEdge(cell)), cell => Assert.Equal(4, arena.Around(cell).Count()));
        Assert.All(arena.EdgeCells, cell => Assert.Contains(arena.Around(cell), next => !arena.IsEdge(next)));
    }

    /// <summary>
    /// The fights in the fields of Astrub that a player measured in the game: the square that the client was told, how many cells were of the inside and how many of the edge,
    /// and the lowest and the highest. The first ones stood free of trees; in the last three there were some, and the ones here are among those known to grow there.
    /// </summary>
    [Theory]
    [InlineData(1, -206, -10, 13, 13, -212, -16, 79, 30, 0, 0)]
    [InlineData(1, -210, -9, 12, 14, -214, -16, 79, 20, 0, 0)]
    [InlineData(1, -209, -39, 13, 13, -215, -45, 79, 32, 0, 0)]
    [InlineData(1, -208, -40, 13, 13, -214, -46, 79, 32, 0, 0)]
    [InlineData(1, -208, -36, 13, 13, -214, -42, 79, 29, 0, 0)]
    [InlineData(4, -216, -33, 20, 21, -225, -43, 202, 40, 0, 3)]
    [InlineData(2, -213, -30, 16, 15, -221, -37, 114, 32, 0, 0, -210, -27, -210, -29, -207, -31)]
    [InlineData(8, -209, -39, 21, 20, -219, -49, 202, 44, 0, 0, -205, -44, -201, -36)]
    public void It_is_that_of_the_fights_measured_in_the_game(int enemies, int x, int y, int width, int height, int left, int top, int cells, int edge, int lowest, int highest, params int[] trees)
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        HashSet<(int, int)> standing = [.. trees.Chunk(2).Select(tree => (tree[0], tree[1]))];
        var middle = new Place(527, x, y, 0);
        Arena arena = Arena.InTheOpen(middle, middle, enemies, maps, new WorldRooms(folder), taken: cell => standing.Contains((cell.X, cell.Y)))!;
        FightGround told = arena.Describe([]);
        Assert.Equal((width, height, left, top), (told.Width, told.Height, told.X, told.Y));
        Assert.Equal((cells, edge), (arena.All.Count(cell => !arena.IsEdge(cell)), arena.All.Count(arena.IsEdge)));
        Assert.Equal((lowest, highest), (arena.All.Min(cell => cell.Altitude), arena.All.Max(cell => cell.Altitude)));
    }

    /// <summary>On the two banks of a chasm and the bridge over it, it goes on along them until it has them all, as it did in the game.</summary>
    [Fact]
    public void Over_a_bridge_it_has_as_many_cells_as_in_a_field()
    {
        if (MapTests.Client is not { } folder)
            return;
        var bank = new Place(527, -237, -42, 0);
        Arena arena = Arena.InTheOpen(bank, bank, 8, new WorldMaps(folder), new WorldRooms(folder))!;
        Assert.Equal(202, arena.All.Count(cell => !arena.IsEdge(cell)));
        Assert.InRange(arena.All.Count(arena.IsEdge), 22, 25);
        Assert.True(arena.Describe([]).Width > 2 * Arena.RadiusFor(8) + 3);
    }

    [Fact]
    public void Nobody_starts_from_the_edge_nor_across_a_wall()
    {
        Arena arena = Arena.InTheOpen(Left, Right, 3, null, shut: (x, y) => x == 0 && y != 0)!;
        Assert.InRange(arena.Count, 50, 200);
        Assert.NotNull(arena.At(0, 0));
        Assert.Null(arena.At(0, 1));
        arena.Share(new Cell(-2, 0, 0), new Cell(2, 0, 0), 6, 6, new Random(7));
        foreach (int side in new[] { 0, 1 })
        {
            var cells = arena.All.Where(c => arena.SideOf(c) == side).ToArray();
            Assert.Equal(6, cells.Length);
            Assert.DoesNotContain(cells, arena.IsEdge);
        }
    }

    /// <summary>The water ends the ground, and has no edge: only where one could go on is there something along it.</summary>
    [Fact]
    public void By_the_water_there_is_no_edge()
    {
        if (MapTests.Client is not { } folder) return;
        var maps = new WorldMaps(folder);
        var shore = new Place(527, -158, -103, maps.At(527, -158, -103).First(ground => ground.Walkable).Altitude);
        Arena arena = Arena.InTheOpen(shore, shore, 4, maps)!;
        Cell[] wet = [.. arena.All.Where(cell => new[] { (1, 0), (0, 1), (-1, 0), (0, -1) }.Any(way => maps.At(527, cell.X + way.Item1, cell.Y + way.Item2).Any(ground => ground.IsWater)))];
        Assert.True(wet.Length > 20);
        Assert.DoesNotContain(wet.Where(cell => Arena.Distance(cell, new Cell(shore.X, shore.Y, shore.Altitude)) < 9), arena.IsEdge);
        Assert.DoesNotContain(arena.All, cell => maps.At(527, cell.X, cell.Y).Any(ground => ground.IsWater));
        Assert.Contains(arena.All, arena.IsEdge);
    }

    /// <summary>A house is left out, and so is what is before its door.</summary>
    [Fact]
    public void Houses_and_their_doorsteps_are_left_out()
    {
        if (MapTests.Client is not { } folder) return;
        Place street = new(527, -5, 9, 0), other = new(527, -4, 8, 0);
        var maps = new WorldMaps(folder);
        Arena arena = Arena.InTheOpen(street, other, 2, maps, new WorldRooms(folder))!;
        Assert.Contains(maps.At(527, -5, 6), ground => ground is { Walkable: true, Altitude: 0, NoFights: true, IsInside: false });
        Assert.Null(arena.Aimed(-5, 6));
        Assert.Null(arena.Aimed(-5, 4));                                  // inside
        FightGround told = arena.Describe([]);
        bool IsTold(int x, int y) => x >= told.X && y >= told.Y && x < told.X + told.Width && y < told.Y + told.Height && told.Cells[arena.IndexOf(new Cell(x, y, 0))] != FightGround.Outside;
        Assert.True(IsTold(-5, 9));
        Assert.False(IsTold(-5, 6));
        Assert.False(IsTold(-5, 4));
        Assert.Null(Arena.InTheOpen(street, new Place(527, -4, 1, 0), 1, maps));
    }

    /// <summary>No fight of the game goes where the maps have that mark, whatever the client calls it.</summary>
    [Fact]
    public void No_known_ground_of_a_dungeon_has_the_mark_of_the_houses()
    {
        if (MapTests.Client is not { } folder) return;
        var maps = new WorldMaps(folder);
        var dungeons = new Dungeons(folder, maps, Monster.All(folder), new WakfuSettings().ContentFolder);
        Assert.Contains(maps.At(527, -7, 2), ground => ground is { NoFights: true, IsInside: true });
        Assert.All(new long[] { 1086, 1087, 902, 153, 493 }, world => Assert.All(dungeons.AreasOf(world).Select(area => dungeons.FieldOf(area)).OfType<Arena>(), room =>
            Assert.True(room.All.Count(cell => maps.At(world, cell.X, cell.Y).Any(ground => ground.Walkable && ground.Altitude == cell.Altitude && ground.NoFights)) * 2 < room.Count)));
    }

    /// <summary>A tree in the middle is no cell of the fight, and stays so when it falls; one at the edge leaves ground, and one that is sown is in the way.</summary>
    [Fact]
    public void Trees_are_in_the_way_and_can_be_cut_and_sown()
    {
        Cell inside = new(1, 1, 0), edge = new(0, 6, 0), sown = new(0, 2, 0);
        HashSet<(int X, int Y)> trees = [(1, 1), (0, 6)];
        Arena arena = Arena.InTheOpen(Left, Right, 1, null, taken: cell => trees.Contains((cell.X, cell.Y)))!;
        arena.KnowTrees(trees);
        ushort Told(Cell cell) => arena.Describe([]).Cells[arena.IndexOf(cell)];
        Assert.Equal(79 + 31, arena.Count);                               // all its cells in spite of the tree, and the edge but for the other one
        Assert.Equal((FightGround.Outside, FightGround.Edge), (Told(inside), Told(edge)));
        Assert.Contains(edge, arena.EdgeCells);
        Assert.Null(arena.At(1, 1));
        Assert.Null(arena.Aimed(1, 1));
        Assert.Equal(edge, arena.Aimed(0, 6));

        arena.Regrow(new HashSet<(int, int)> { (0, 2) }, _ => false);
        Assert.Null(arena.At(1, 1));
        Assert.Null(arena.At(0, 2));
        Assert.Equal(edge, arena.At(0, 6));
        Assert.True(arena.IsEdge(edge));
        arena.Regrow(new HashSet<(int, int)> { (0, 2), (0, 3) }, cell => cell == new Cell(0, 3, 0));
        Assert.NotNull(arena.At(0, 3));                                   // somebody stands there
        arena.Regrow(new HashSet<(int, int)>(), _ => false);
        Assert.Equal(sown, arena.At(0, 2));
    }

    /// <summary>The client draws as in the way every row and column it is told that has no cell of the fight, so there is none.</summary>
    [Theory]
    [InlineData(1, 13, 13)]
    [InlineData(4, 20, 19)]
    public void The_client_is_told_no_more_than_the_ground(int enemies, int width, int height)
    {
        Arena arena = Arena.InTheOpen(Left, Right, enemies, null)!;
        FightGround told = arena.Describe([new Cell(-2, 0, 0)]);
        Assert.Equal((width, height, width * height), (told.Width, told.Height, told.Cells.Count));
        Assert.Equal((told.X, told.Y), (arena.Corner.X, arena.Corner.Y));
        Assert.Equal(arena.Count, told.Cells.Count(cell => cell != FightGround.Outside));
        Assert.Equal((0, (0 - told.Y) * told.Width + -2 - told.X), Assert.Single(told.Standing));
        Assert.All(told.Cells.Chunk(width), row => Assert.Contains(row, cell => cell != FightGround.Outside));
        for (int column = 0; column < width; column++)
            Assert.Contains(told.Cells.Where((_, at) => at % width == column), cell => cell != FightGround.Outside);
    }

    /// <summary>A fight looks at what grows as each turn begins: somebody else can cut and sow beside it.</summary>
    [Fact]
    public async Task A_turn_begins_with_the_trees_as_they_are_by_then()
    {
        HashSet<(int X, int Y)> trees = [(0, 6)];
        Arena arena = Arena.InTheOpen(new Place(1, -2, 0, 0), new Place(1, 2, 0, 0), 1, null, taken: cell => trees.Contains((cell.X, cell.Y)))!;
        var one = new Challenger(1, ActorKind.Player, 8, 10, new Place(1, -2, 0, 0)) { Health = 100, ActionPoints = 6, MovementPoints = 3, Name = "Belnador" };
        var clock = new HandClock();
        // It falls when the round is over: with nobody to play and nobody to die, the turns would go on without end.
        var falls = RoundEncounterTests.Watch(RoundEncounterTests.Listen(FightEvent.RoundEnd), SpellRunTests.Does(EffectKind.FireDamage, EffectTargets.Caster, 200));
        var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fight = new Fight(1, arena, [one], [one with { Id = -1, Kind = ActorKind.Monster, Breed = 17, Passives = [falls] }], clock,
            _ => { end.TrySetResult(); return Task.CompletedTask; }) { Growing = () => trees };
        Cell free = arena.All.First(cell => !arena.IsEdge(cell) && fight.StandingAt(cell) is null);
        await fight.StartAsync();
        Assert.Null(arena.At(0, 6));
        trees = [(free.X, free.Y)];
        clock.Advance(Fight.PlacementTime);
        await end.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new Cell(0, 6, 0), arena.At(0, 6));
        Assert.Null(arena.At(free.X, free.Y));
        Assert.False(fight.IsFree(free));
    }

    /// <summary>Beside the board of the pacts of Astrub, which hangs over the floor: whoever has come there by other means than walking is told at its height.</summary>
    [Fact]
    public void Whoever_is_told_a_little_over_the_floor_has_the_ground_that_is_there()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        Place floor = new(527, -31, -43, 0), over = floor with { Altitude = 2 };
        Cell[] expected = [.. Arena.InTheOpen(floor, floor, 1, maps)!.All];
        Assert.True(expected.Length > 50);
        Assert.Equal(expected, Arena.InTheOpen(over, over, 1, maps)!.All);
    }

    /// <summary>
    /// On a doorstep (the first four) there is no ground for a fight, and nobody steps back onto a floor under a low arch (the others): whoever is there fights beside it, by
    /// themselves or with another one near, whichever of them attacks.
    /// </summary>
    [Theory]
    [InlineData(527, -3, 6, 0, true)]
    [InlineData(527, 21, 37, 0, true)]
    [InlineData(1135, 5, 17, -58, true)]
    [InlineData(527, 7, 1, 2, true)]
    [InlineData(1134, -1, -5, 0, false)]
    [InlineData(1134, -17, -13, 1, false)]
    [InlineData(1134, 3, 4, 0, false)]
    [InlineData(527, 1, 54, 0, false)]
    public void Where_one_cannot_fight_the_ground_begins_beside(long world, int x, int y, short altitude, bool doorstep)
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        var rooms = new WorldRooms(folder);
        Ground FloorOf(Cell cell) => maps.At(world, cell.X, cell.Y).First(floor => floor.Walkable && floor.Altitude == cell.Altitude);
        var here = new Place(world, x, y, altitude);
        Assert.Equal(doorstep, FloorOf(new Cell(x, y, altitude)).NoFights);
        void IsGood(Arena? arena, Place mine, Place its)
        {
            Assert.NotNull(arena);
            Assert.True(arena.Count >= 45 && arena.IsFor(mine) && arena.IsFor(its), $"{arena.Count} cells");
            Assert.InRange(arena.All.Min(cell => Arena.Distance(cell, new Cell(x, y, altitude))), 1, 2);
            Assert.All(arena.All, cell => Assert.True(FloorOf(cell) is { NoFights: false, IsInside: false }));
        }

        Arena alone = Arena.InTheOpen(here, here, 1, maps, rooms)!;
        IsGood(alone, here, here);
        Assert.False(alone.IsFor(here with { X = x + 100 }));
        Cell far = alone.All.Where(cell => Arena.Distance(cell, new Cell(x, y, altitude)) == 4).OrderBy(cell => cell.X).ThenBy(cell => cell.Y).First();
        var street = new Place(world, far.X, far.Y, far.Altitude);
        IsGood(Arena.InTheOpen(here, street, 1, maps, rooms), here, street);
        IsGood(Arena.InTheOpen(street, here, 1, maps, rooms), street, here);
        // With a door shut on every side of it, nobody is attacked there from the street.
        bool Shut(int cx, int cy) => Math.Abs(cx - x) + Math.Abs(cy - y) == 1;
        Assert.False(Arena.InTheOpen(street, here, 1, maps, rooms, shut: Shut)!.IsFor(here));
    }

    /// <summary>Nobody is taken out of a house, however small, nor fights with somebody in the street from it.</summary>
    [Fact]
    public void A_small_room_of_a_house_stays_as_it_is()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        Place room = new(527, -5, 30, 0), street = new(527, -3, 29, 0);
        Assert.Contains(maps.At(527, -5, 30), floor => floor is { Walkable: true, Altitude: 0, IsInside: true });
        Assert.Contains(maps.At(527, -3, 29), floor => floor is { Walkable: true, Altitude: 0, IsInside: false });
        Arena arena = Arena.InTheOpen(room, room, 1, maps, new WorldRooms(folder))!;
        Assert.InRange(arena.Count, 1, Arena.Least - 1);
        Assert.All(arena.All, cell => Assert.Contains(maps.At(527, cell.X, cell.Y), floor => floor.Altitude == cell.Altitude && floor.IsInside));
        Assert.Null(Arena.InTheOpen(room, street, 1, maps));
        Assert.Null(Arena.InTheOpen(street, room, 1, maps));
    }

    /// <summary>The top of a pillar of Astrub is another storey, and nobody walks off it: with somebody in the street it is fought there, and alone nowhere.</summary>
    [Fact]
    public void With_somebody_whom_nobody_reaches_it_is_fought_where_the_other_one_is()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        var rooms = new WorldRooms(folder);
        Place top = new(527, -219, -46, 5), street = new(527, -223, -46, 0);
        Assert.Equal(1, Arena.InTheOpen(top, top, 1, maps, rooms)!.Count);
        foreach (Arena? arena in new[] { Arena.InTheOpen(top, street, 1, maps, rooms), Arena.InTheOpen(street, top, 1, maps, rooms) })
            Assert.True(arena is { Count: >= 50 } && arena.At(-223, -46) is { Altitude: 0 } && arena.IsFor(street));
    }

    [Fact]
    public void Where_nothing_is_reached_there_is_too_little_ground()
    {
        Assert.Equal(1, Arena.InTheOpen(Left, Left, 1, null, shut: (x, y) => (x, y) != (-2, 0))!.Count);
        // With no way between them it is where the second one is.
        Arena apart = Arena.InTheOpen(Left, Right, 1, null, shut: (x, _) => x == 0)!;
        Assert.Null(apart.At(-2, 0));
        Assert.NotNull(apart.At(2, 0));
    }

    /// <summary>The edge is that of the family, wherever it is: the mud of the Gobballs, the mucus of the larvae, and nothing where we know nothing.</summary>
    [Fact]
    public void The_edge_is_of_the_family_of_the_monsters()
    {
        if (MapTests.Client is not { } folder) return;
        var kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder);
        var book = new SpellBook(folder);
        Monster Of(int family) => kinds.Values.First(kind => kind.Family == family);
        foreach (var (family, area) in new[] { (68, 46), (81, 194), (829, 46), (79, 46), (655, 1122), (147, 1117), (110, 1117), (99, 928), (219, 1339), (561, 596), (553, 585), (982, 46), (291, 423), (71, 0) })
            Assert.Equal((family, area), (family, dungeons.EdgeOf([Of(family)])));
        Assert.Equal(1117, dungeons.EdgeOf([Of(68), Of(147), Of(147)]));
        Assert.All(kinds.Values.DistinctBy(kind => kind.Family).Select(kind => dungeons.EdgeOf([kind])).Where(area => area != 0), area => Assert.Equal("BATTLEGROUND_BORDER", book.Area(area)?.Kind));
    }
}
