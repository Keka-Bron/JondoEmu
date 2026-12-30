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
        var (fight, me, ally, _) = TacticsTests.Party(spell);
        Assert.True(fight.Arena.ShapeOutdoor(new Place(1, 0, 0, 0), new Place(1, 3, 0, 0), 1));
        var run = new SpellRun(fight, spell);
        var mud = new Zone(123, book.Area(46)!, me.Cell, me, 1, 0, run, [ally.Cell]);
        Assert.False(mud.Touches(me));
        Assert.True(mud.Touches(ally));
        ally.MovementPoints = 6;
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
        var arena = Arena.Between(street, other, maps);
        Assert.True(arena.ShapeOutdoor(street, other, 2, rooms));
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
        var arena = Arena.Between(street, other, maps);
        Assert.True(arena.ShapeOutdoor(street, other, 3));
        Assert.NotNull(arena.At(x, y));
        Assert.NotNull(arena.At(tx, ty));
        Assert.All(arena.All, cell =>
            Assert.DoesNotContain(maps.At(527, cell.X, cell.Y), g =>
                g.Walkable && g.Altitude == cell.Altitude && (g.Properties & 1) != 0));
    }

    [Fact]
    public void KeepsTheBridgeAndNeverPlacesOnItsEdges()
    {
        Arena arena = new(Left, null, shut: (x, y) => x == 0 && y != 0);
        Assert.True(arena.ShapeOutdoor(Left, Right, 3));
        Assert.InRange(arena.Count, 50, 200);
        Assert.NotNull(arena.At(0, 0));
        Assert.Null(arena.At(0, 1));
        arena.Share(new Cell(-2, 0, 0), new Cell(2, 0, 0), 6, 6, new Random(7));
        foreach (int side in new[] { 0, 1 })
        {
            var cells = arena.All.Where(c => arena.SideOf(c) == side).ToArray();
            Assert.Equal(6, cells.Length);
            Assert.All(cells, cell => Assert.Equal(4, arena.Around(cell).Count()));
        }
    }

    [Fact]
    public void RejectsDisconnectedOrCrampedGround()
    {
        Assert.False(new Arena(Left, null, shut: (x, _) => x == 0).ShapeOutdoor(Left, Right, 1));
        Assert.False(new Arena(Left, null, shut: (_, y) => y != 0).ShapeOutdoor(Left, Right, 1));
    }
}
