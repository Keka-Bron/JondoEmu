using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Some effects only happen with some cells empty: the one behind who is hit, for whoever goes there, or those that a wall is to be on.</summary>
public sealed class EmptyCellsTests
{
    private const int Wily = 4595, WallOfEnergy = 5576, DancingShadows = 5572, FireRune = 4064, WaterRune = 4065, Swirl = 4126;

    /// <summary>Two friends against two monsters on flat ground, with me at the origin and the first monster two cells ahead.</summary>
    private static (Fight Fight, Fighter Me, Fighter Friend, Fighter Foe, Fighter Other) Going()
    {
        Challenger Who(long id, int x) => new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, 10, 200, new Place(1, x, 0, 0))
        {
            Health = 10_000, ActionPoints = 12, MovementPoints = 6, WakfuPoints = 6,
        };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, 0), Who(2, 1)], [Who(-3, 5), Who(-4, 6)], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        (Fighter me, Fighter friend, Fighter foe, Fighter other) = (fight.Fighters[0], fight.Fighters[1], fight.Fighters[2], fight.Fighters[3]);
        (me.Cell, friend.Cell, foe.Cell, other.Cell) = (new Cell(0, 0, 0), new Cell(-3, 3, 0), new Cell(2, 0, 0), new Cell(-3, -3, 0));
        (me.Direction, foe.Direction) = (1, 5);
        return (fight, me, friend, foe, other);
    }

    private static FightSpell Of(string folder, int spell) => Table(folder) is var (book, spells) ? spells.Of(book.Spell(spell)!, 200) with { Cost = 0, WakfuCost = 0, MovementCost = 0, Breeze = 0, StasisCost = 0, Criterion = "" } : null!;

    private static (SpellBook, FightSpells)? _table;
    private static (SpellBook Book, FightSpells Spells) Table(string folder)
    {
        if (_table is { } known)
            return known;
        var book = new SpellBook(folder);
        _table = (book, new FightSpells(book));
        return _table.Value;
    }

    private static void Lay(Fight fight, Fighter who, string kind, Cell cell, params float[] values) => fight.Leave(new SpellRun(fight, SpellRunTests.Spell()),
        SpellRunTests.Does(EffectAction.LeaveOnGround, EffectTargets.InArea), new GroundArea(1, kind) { Shape = AreaShape.Point, Values = values }, who, cell, 1, 0, null, null);

    /// <summary>Wily takes the Sram behind who it hits. With that cell taken the client does not let it be cast, and nothing of it would be done.</summary>
    [Theory]
    [InlineData("nobody", true)]
    [InlineData("friend", false)]
    [InlineData("foe", false)]
    [InlineData("the end of the ground", false)]
    [InlineData("BARREL", false)]
    [InlineData("BEACON", false)]
    [InlineData("a wall", false)]
    [InlineData("a wall that only hides", false)]
    [InlineData("BOMB", true)]
    [InlineData("GLYPH", true)]
    [InlineData("TRAP", true)]
    [InlineData("GATE", true)]
    public void Who_goes_behind_somebody_needs_the_cell_to_be_empty(string there, bool may)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, friend, foe, other) = Going();
        var behind = new Cell(3, 0, 0);
        switch (there)
        {
            case "nobody": break;
            case "friend": friend.Cell = behind; break;
            case "foe": other.Cell = behind; break;
            case "the end of the ground":
                foe.Cell = fight.Arena.All.Where(cell => cell.Y == 0).MaxBy(cell => cell.X);
                me.Cell = foe.Cell with { X = foe.Cell.X - 1 };
                break;
            case "a wall": Lay(fight, me, "WALL", behind, 1, 0, 1, 1); break;
            case "a wall that only hides": Lay(fight, me, "WALL", behind, 1, 0, 0, 1); break;
            default: Lay(fight, me, there, behind); break;
        }

        FightSpell wily = Of(folder, Wily) with { MinRange = 0, MaxRange = 5 };
        Assert.Equal(may, fight.CanCast(me, wily, me.Cell, foe.Cell));
        int health = foe.Health;
        new SpellRun(fight, wily).Go(me, foe.Cell);
        Assert.Equal(may, foe.Health < health);
        Assert.Equal(may, me.Cell == behind);
    }

    /// <summary>Whoever has been knocked out is on no cell for the map of the fight, but is there for what looks for people.</summary>
    [Fact]
    public void Somebody_knocked_out_takes_the_cell_too()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, friend, foe, _) = Going();
        friend.Cell = new Cell(3, 0, 0);
        fight.Kill(foe, friend, new SpellEffect(-1, EffectAction.KnockOut, 0));
        Assert.False(friend.Alive);
        Assert.True(fight.IsEmpty(3, 0));
        int health = foe.Health;
        new SpellRun(fight, Of(folder, Wily)).Go(me, foe.Cell);
        Assert.Equal((health, new Cell(0, 0, 0)), (foe.Health, me.Cell));
    }

    /// <summary>The wall of a Huppermage is three cells, and all of them have to be free.</summary>
    [Theory]
    [InlineData(0, 4, true)]
    [InlineData(3, 0, false)]
    [InlineData(3, 1, false)]
    [InlineData(3, -1, false)]
    public void A_wall_needs_all_of_its_cells(int x, int y, bool may)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, friend, foe, _) = Going();
        foe.Cell = new Cell(-4, 0, 0);
        friend.Cell = new Cell(x, y, 0);
        FightSpell wall = Of(folder, WallOfEnergy) with { MinRange = 0, MaxRange = 5 };
        SpellEffect asks = Assert.Single(wall.Effects, effect => effect.WantsEmpty);
        List<(int, int)> cells = [.. EffectArea.Cells(asks.EmptyArea, asks.EmptySize, new Cell(3, 0, 0), 1)];
        Assert.Equal(3, cells.Count);
        if (!may)
            friend.Cell = new Cell(cells[y + 1].Item1, cells[y + 1].Item2, 0);
        Assert.Equal(may, fight.CanCast(me, wall, me.Cell, new Cell(3, 0, 0)));
        new SpellRun(fight, wall).Go(me, new Cell(3, 0, 0));
        Assert.Equal(may, fight.Zones.Any(zone => zone.Row.Id is 1035 or 1052));       // one across each way
    }

    /// <summary>With two runes Dancing Shadows leaves its target four cells further on and takes the runes. With somebody there it only hurts, and the runes are kept.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dancing_Shadows_keeps_the_runes_when_nobody_can_be_moved(bool taken)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, _, foe, other) = Going();
        foreach (int rune in new[] { FireRune, WaterRune })
            new SpellRun(fight, Table(folder).Spells.Being(rune, 1)).Go(me, me.Cell);
        if (taken)
            other.Cell = new Cell(6, 0, 0);
        (int health, int swirl) = (foe.Health, me.InState(Swirl)?.Level ?? 0);      // each rune has brought some of its own
        new SpellRun(fight, Of(folder, DancingShadows)).Go(me, foe.Cell);
        Assert.True(foe.Health < health);
        Assert.Equal(taken ? 2 : 6, foe.Cell.X);
        Assert.Equal((taken, taken), (me.InState(FireRune) is not null, me.InState(WaterRune) is not null));
        Assert.Equal(taken ? 0 : 20, me.InState(Swirl)!.Level - swirl);
    }

    [Fact]
    public void All_the_rows_that_ask_for_it_are_read()
    {
        if (MapTests.Client is not { } folder)
            return;
        List<SpellEffect> all = [.. GameTable.Open(folder, TableId.StaticEffect).Rows(SpellEffect.Read).Where(effect => effect.WantsEmpty)];
        Assert.Equal(695, all.Count);
        Assert.Contains(all, effect => effect is { Id: 120607, EmptyArea: AreaShape.FreeCells, EmptySize: [1, 0] });
    }

    /// <summary>A row of a state that names a side and no cells is for who is in the state, and not for all of that side.</summary>
    [Theory]
    [InlineData(7316, 30)]                                   // the full moon of the Moowolf
    [InlineData(7319, 10)]
    [InlineData(7315, 50)]
    [InlineData(4195, 15)]                                   // Hard Herd, of fifteen levels
    public void The_strength_of_a_state_is_of_who_is_in_it(int state, int strength)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, _, _, foe, other) = Going();
        foreach (Fighter each in new[] { foe, other })
            new SpellRun(fight, Table(folder).Spells.Being(state, 15)).Go(each, each.Cell);
        Assert.NotNull(foe.InState(state));
        Assert.Equal((strength, strength), (foe.Stat(FighterStat.DamageInflicted), other.Stat(FighterStat.DamageInflicted)));
    }

    /// <summary>The client does not even look at the side: Satisfaction, of the exchange of a Castuc, says allies and is the end of the one that a player has put it on.</summary>
    [Fact]
    public void The_side_that_a_row_of_a_state_names_is_not_looked_at()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, friend, foe, other) = Going();
        FightSpell satisfied = Table(folder).Spells.With(new FightSpell(1, 1, 100, 0, 0, 5,
            [SpellRunTests.Does(EffectAction.PutState, SpellRunTests.Enemy, 2613, 5)]));
        new SpellRun(fight, satisfied).Go(me, foe.Cell);
        Assert.Equal((true, true, false, true), (me.Alive, friend.Alive, foe.Alive, other.Alive));
    }
}
