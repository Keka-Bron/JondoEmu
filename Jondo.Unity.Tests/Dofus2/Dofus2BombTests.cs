using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The Rogue's bombs, with the 2.07 client's own spells.</summary>
public sealed class Dofus2BombTests
{
    private const int Explobomba = 2808, Detonator = 2778, Powder = 2805, Fuse = 2811, Kick = 2795, Kabum = 2815, Dispel = 133, LastBreath = 2810, Remission = 2809, Bait = 2812;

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
        // Each of its Rogue's turns brings the client's next step of Encendimiento, its size too, and the fourth nothing.
        foreach (var (combo, size) in new[] { (40, 120), (100, 150), (180, 190) })
        {
            var told = fight.GrowBombs(rogue);
            Assert.Equal(combo, Dofus2Fight.ComboOf(bomb));
            Assert.Equal(size, Assert.Single(Assert.Single(told.OfType<GameActionFightChangeLookMessage>()).EntityLook.Scales));
            Assert.Equal(1027u, Assert.Single(told.OfType<GameActionFightDispellableEffectMessage>()).ActionId);
            Assert.IsType<SequenceStartMessage>(told[0]);
            Assert.IsType<SequenceEndMessage>(told[^1]);
        }
        Assert.Empty(fight.GrowBombs(rogue));
        Assert.Equal(180, Dofus2Fight.ComboOf(bomb));
        await Cast(fight, rogue, Detonator, bomb.Cell);
        Assert.InRange(5000 - near.Life, 16 * 280 / 100, 18 * 280 / 100);
    }

    [Fact]
    public async Task WhatABombHasGrownIsNotDispelledAndWhatTheFuseAddsComesOnTop()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(5, 3));
        var fight = Dofus2Fight.Of(Map(), rogue, Fighter(2, 1, Cell(4, 3)));
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        var bomb = BombAt(fight, Cell(0, 0));
        fight.GrowBombs(rogue);
        await Cast(fight, rogue, Dispel, bomb.Cell);
        Assert.Equal(40, Dofus2Fight.ComboOf(bomb));
        Assert.Equal(120, bomb.Size);
        // 3, 2, 1... makes it a tenth bigger for two turns, and its 50 are the bomb's until it goes off.
        await Cast(fight, rogue, Fuse, bomb.Cell);
        Assert.Equal(90, Dofus2Fight.ComboOf(bomb));
        Assert.Equal(130, bomb.Size);
        fight.CountDown(rogue);
        Assert.Equal(90, Dofus2Fight.ComboOf(bomb));
        var told = fight.CountDown(rogue);
        Assert.Equal(120, Assert.Single(Assert.Single(told.OfType<GameActionFightChangeLookMessage>()).EntityLook.Scales));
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
        // A mark for each cell: of a longer one, the client would take only the last drawing off the ground.
        Assert.Equal(3, wall.Parts.Select(p => p.Id).Distinct().Count());
        Assert.All(wall.Parts, p => Assert.Equal(p.Id, wall.PartAt(Assert.Single(p.Cells))));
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
    public async Task WhatStrengthensTheRoguesSideDoesNotStrengthenItsFoes()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(0, 1));
        var (ally, foe) = (Fighter(3, 0, Cell(1, 1)), Fighter(2, 1, Cell(0, 2)));
        var fight = Dofus2Fight.Of(Map(), rogue, ally, foe);
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        var bomb = BombAt(fight, Cell(0, 0));
        await Cast(fight, rogue, LastBreath, rogue.Cell);
        Assert.Equal((150, 150, 0), (rogue.Bonus("power"), ally.Bonus("power"), foe.Bonus("power")));
        // The combo and the size are the bomb's alone.
        Assert.Equal(50, Dofus2Fight.ComboOf(bomb));
        Assert.Equal((110, 100, 100), (bomb.Size, rogue.Size, foe.Size));
        await Cast(fight, rogue, Fuse, foe.Cell);
        Assert.Equal(0, foe.Bonus("damage"));
        // Kabúm shelters its side from the blast, and only its side.
        await Cast(fight, rogue, Kabum, rogue.Cell);
        var (life, allys) = (rogue.Life, ally.Life);
        await Cast(fight, rogue, Detonator, bomb.Cell);
        Assert.Equal((life, allys), (rogue.Life, ally.Life));
        Assert.InRange(foe.Life, 1, 4999);
        Assert.Equal(0, foe.Bonus("power"));
    }

    [Fact]
    public async Task RemissionOnABombLessensTheBlowsFromAfarAndOnAnybodyElseNone()
    {
        if (!Ready()) return;
        var rogue = Fighter(1, 0, Cell(5, 3));
        var fight = Dofus2Fight.Of(Map(), rogue, Fighter(2, 1, Cell(4, 0)));
        await Cast(fight, rogue, Explobomba, Cell(0, 0));
        await Cast(fight, rogue, Remission, Cell(0, 0));
        await Cast(fight, rogue, Remission, rogue.Cell);
        Assert.Equal(20, BombAt(fight, Cell(0, 0)).Bonus("reduction"));
        Assert.Equal(0, rogue.Bonus("reduction"));
    }

    [Fact]
    public async Task ABaitedBombShortensTheEffectsOfWhoeverItHitsMoreEachTurn()
    {
        if (!Ready()) return;
        foreach (int turns in new[] { 0, 1, 2, 3, 4 })
        {
            var rogue = Fighter(1, 0, Cell(0, 1));
            var near = Fighter(2, 1, Cell(1, 0));
            var fight = Dofus2Fight.Of(Map(), rogue, near);
            await Cast(fight, rogue, Explobomba, Cell(0, 0));
            await Cast(fight, rogue, Bait, rogue.Cell);
            near.Buffs.Add(new Dofus2Buff { Uid = 9000, EffectId = 112, SpellId = 1, Source = near, AliveSource = near.Id, Turns = 5, Row = new Dofus2EffectRow { EffectId = 112 } });
            for (int i = 0; i < turns; i++) rogue.StartTurn();
            await Cast(fight, rogue, Detonator, Cell(0, 0));
            Assert.Equal(5 - Math.Min(turns, 3), near.Buffs.Single(b => b.Uid == 9000).Turns);
        }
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
        // Lit again, it does not wait for another turn, and hits harder.
        await Cast(fight, rogue, Fuse, bomb.Cell);
        await fight.FusesAsync(rogue);
        Assert.False(bomb.Alive);
        Assert.InRange(5000 - near.Life, 16 * 200 / 100, 18 * 200 / 100);
    }
}
