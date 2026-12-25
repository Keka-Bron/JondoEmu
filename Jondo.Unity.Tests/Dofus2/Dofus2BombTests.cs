using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The Rogue's bombs, with the 2.07 client's own spells.</summary>
public sealed class Dofus2BombTests
{
    private const int Explobomba = 2808, Detonator = 2778, Powder = 2805, Fuse = 2811, Kick = 2795, Kabum = 2815;

    private static Dofus2Fighter Fighter(int id, int team, int cell) => new()
    {
        Id = id, Team = team, Look = new EntityLook(), Level = 100, Cell = cell, Life = 5000, MaxLife = 5000, Ap = 6,
    };

    private static long _map;
    private static int _middle;

    /// <summary>A fight map with free cells wherever these tests put somebody.</summary>
    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        foreach (long map in new[] { Dofus2Maps.Start.MapId }.Concat(Enumerable.Range(0, 2000).Select(i => 80216064L + i)).Where(Dofus2Maps.Exists))
            for (int cell = 0; cell < 560; cell++)
            {
                var (x, y) = Dofus2Maps.Point(cell);
                bool free = Enumerable.Range(-1, 7).All(dx => Enumerable.Range(-1, 5).All(dy =>
                    Dofus2Maps.CellAt(x + dx, y + dy) is >= 0 and < 560 and var c && Dofus2Maps.IsWalkableInFight(map, c)));
                if (!free) continue;
                (_map, _middle) = (map, cell);
                return true;
            }
        Assert.Fail("no clear square on any map looked at");
        return false;
    }

    private static int Cell(int dx, int dy)
    {
        var (x, y) = Dofus2Maps.Point(_middle);
        return Dofus2Maps.CellAt(x + dx, y + dy);
    }

    private static long Map() => _map;

    private static Dofus2Fighter BombAt(Dofus2Fight fight, int cell) => fight.Bombs.Single(b => b.Cell == cell);

    private static Task Cast(Dofus2Fight fight, Dofus2Fighter by, int spell, int cell) =>
        fight.CastAsync(by, Dofus2Spells.Level(spell, 6)! with { CriticalFailure = 0, CriticalHit = 0 }, cell);

    [Fact]
    public async Task ABombStandsOutOfTheTurnOrderAndTheDetonatorBlowsIt()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(5, 3));
        var near = Fighter(2, 1, Cell(1, 0));
        var far = Fighter(3, 1, Cell(4, 0));
        var fight = Dofus2Fight.Of(Map(), rogue, near, far);
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        var bomb = BombAt(fight, Cell(0, 0));
        Assert.True(bomb.Still);
        Assert.False(bomb.TakesSlot);
        await Cast(fight, rogue, Detonator, bomb.Cell);
        Assert.False(bomb.Alive);
        Assert.InRange(5000 - near.Life, 16, 18);
        Assert.Equal(5000, far.Life);
    }

    [Fact]
    public void ABombGoesOnlyWhereSomebodyCouldStandWithinRangeAndInTheRoguesTurns()
    {
        if (!Ready()) return;
        var bomb = Dofus2Spells.Level(Explobomba, 6)!;
        var rogue = Fighter(1, 0, Cell(0, 0));
        var fight = Dofus2Fight.Of(Map(), rogue, Fighter(2, 1, Cell(5, 2)));
        rogue.StartTurn();
        Assert.True(fight.CanCast(rogue, bomb, Cell(2, 0)));
        rogue.Ap = 2;
        Assert.False(fight.CanCast(rogue, bomb, Cell(2, 0)));
        rogue.Ap = 6;
        var blocked = Enumerable.Range(0, 560).Where(c => !Dofus2Maps.IsWalkableInFight(Map(), c)).ToList();
        Assert.NotEmpty(blocked);
        Assert.DoesNotContain(blocked, c => fight.CanCast(rogue, bomb, c));
        var far = Enumerable.Range(0, 560).Where(c => Dofus2Maps.Distance(rogue.Cell, c) > bomb.Range);
        Assert.DoesNotContain(far, c => fight.CanCast(rogue, bomb, c));
    }

    [Fact]
    public async Task ABlastTakesTheRogueToo()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(0, 1));
        var fight = Dofus2Fight.Of(Map(), rogue, Fighter(2, 1, Cell(5, 2)));
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        await Cast(fight, rogue, Detonator, Cell(0, 0));
        Assert.InRange(5000 - rogue.Life, 16, 18);
    }

    [Fact]
    public async Task TheComboGrowsAndAChainAddsItUp()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(5, 3));
        var near = Fighter(2, 1, Cell(1, 0));
        var fight = Dofus2Fight.Of(Map(), rogue, near);
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        var bomb = BombAt(fight, Cell(0, 0));
        int[] combos = [40, 100, 180, 180];
        foreach (int combo in combos)
        {
            bomb.BombAge++;
            Assert.Equal(combo, bomb.Combo);
        }
        await Cast(fight, rogue, Detonator, bomb.Cell);
        Assert.InRange(5000 - near.Life, 16 * 280 / 100, 18 * 280 / 100);
    }

    [Fact]
    public async Task OnSomebodyItGoesOffWeakerAndLeavesNoBomb()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(5, 3));
        var target = Fighter(2, 1, Cell(0, 0));
        var fight = Dofus2Fight.Of(Map(), rogue, target);
        await Cast(fight, rogue, Explobomba, target.Cell);
        Assert.Empty(fight.Bombs);
        Assert.InRange(5000 - target.Life, 10, 11);
    }

    [Fact]
    public async Task TwoBombsInLineRaiseAWallThatStopsAndBurnsWhoeverComes()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(5, 3));
        var target = Fighter(2, 1, Cell(2, 0));
        var fight = Dofus2Fight.Of(Map(), rogue, target);
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        await Cast(fight, rogue, Explobomba, Cell(4, 0));
        var wall = Assert.Single(fight.Marks);
        Assert.True(wall.IsWall);
        Assert.True(wall.Cells.SetEquals([Cell(1, 0), Cell(2, 0), Cell(3, 0)]));
        Assert.InRange(5000 - target.Life, 17, 19);
        // Blowing one takes the other, joined by the wall though out of its blast; the wall goes with them.
        await Cast(fight, rogue, Detonator, Cell(0, 0));
        Assert.Empty(fight.Bombs);
        Assert.Empty(fight.Marks);
    }

    [Fact]
    public async Task UnderPowderItDoesNotMoveAndOnlyItsDeathBlowsIt()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(-1, 0));
        var near = Fighter(2, 1, Cell(1, 0));
        var beside = Fighter(3, 1, Cell(1, 1));
        var fight = Dofus2Fight.Of(Map(), rogue, near, beside);
        await Cast(fight, rogue, Explobomba, Cell(0, 1));
        var bomb = BombAt(fight, Cell(0, 1));
        await Cast(fight, rogue, Powder, bomb.Cell);
        int cell = bomb.Cell;
        await Cast(fight, rogue, Kick, Cell(0, 0));
        Assert.Equal(cell, bomb.Cell);
        Assert.True(bomb.Alive);
        Assert.True(near.Life == 5000);
        // A foe's bomb on it finishes it: it goes off, and takes whoever is by it.
        bomb.Life = 1;
        await Cast(fight, near, Explobomba, bomb.Cell);
        Assert.False(bomb.Alive);
        Assert.Empty(fight.Bombs);
        // What the foe's bomb does, and the blast with the 70 that Pólvora adds and the kick's 17.
        Assert.Equal(17, rogue.Bonus("damage"));
        Assert.Equal(0, near.Bonus("damage"));
        Assert.InRange(5000 - beside.Life, 10 + 16 * 170 / 100 + 17, 11 + 18 * 170 / 100 + 17);
    }

    [Fact]
    public async Task KickedFromNextToItABombGoesThreeCellsAndAnyoneElseOne()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(0, 0));
        var target = Fighter(2, 1, Cell(0, 1));
        var fight = Dofus2Fight.Of(Map(), rogue, target);
        await Cast(fight, rogue, Explobomba, Cell(1, 0));
        var bomb = BombAt(fight, Cell(1, 0));
        await Cast(fight, rogue, Kick, rogue.Cell);
        Assert.Equal(Cell(4, 0), bomb.Cell);
        Assert.Equal(Cell(0, 2), target.Cell);
        Assert.Equal(5000, target.Life);
    }

    [Fact]
    public async Task KabumTurnsTheBlastIntoABonus()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(0, 1));
        var fight = Dofus2Fight.Of(Map(), rogue, Fighter(2, 1, Cell(5, 2)));
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        await Cast(fight, rogue, Kabum, rogue.Cell);
        await Cast(fight, rogue, Detonator, Cell(0, 0));
        Assert.Equal(5000, rogue.Life);
        Assert.Equal(140, rogue.Bonus("power"));
    }

    [Fact]
    public async Task ThreeBombsAtMost()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(5, 3));
        var fight = Dofus2Fight.Of(Map(), rogue, Fighter(2, 1, Cell(5, 2)));
        foreach (int cell in new[] { Cell(0, 0), Cell(1, 2), Cell(2, 1), Cell(3, 0) }) await Cast(fight, rogue, Explobomba, cell);
        Assert.Equal(3, fight.Bombs.Count());
    }

    [Fact]
    public async Task TheFuseGoesOffAtTheEndOfTheNextTurn()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(5, 3));
        var near = Fighter(2, 1, Cell(1, 0));
        var fight = Dofus2Fight.Of(Map(), rogue, near);
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        var bomb = BombAt(fight, Cell(0, 0));
        await Cast(fight, rogue, Fuse, bomb.Cell);
        await fight.FusesAsync(rogue);
        Assert.True(bomb.Alive);
        rogue.StartTurn();
        await fight.FusesAsync(rogue);
        Assert.False(bomb.Alive);
        Assert.InRange(5000 - near.Life, 16 * 150 / 100, 18 * 150 / 100);
    }
}
