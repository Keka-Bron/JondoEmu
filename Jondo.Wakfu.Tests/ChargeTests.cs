using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The Iop's Charge: what it costs, how far it goes and how hard it hits are all by the distance to the target.</summary>
public sealed class ChargeTests
{
    private const int Charge = 4783, Iop = 8, Concentration = 3442;

    private static (Fight Fight, Fighter Me, Fighter Foe, FightSpell Spell) Met(string folder, int distance, bool across = false, int points = 6)
    {
        var spells = new FightSpells(new SpellBook(folder));
        FightSpell spell = spells.OfBreed(Iop, 20).Single(each => each.Id == Charge);
        var here = new Place(1, 0, 0, 0);
        Challenger Who(int id) => new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, Iop, 20, here) { Health = 1000, ActionPoints = points, MovementPoints = 3, WakfuPoints = 6, Spells = id > 0 ? [spell] : [] };
        var fight = new Fight(7, new Arena(here, null), [Who(1)], [Who(-1)], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        (Fighter me, Fighter foe) = (fight.Fighters[0], fight.Fighters[1]);
        (me.Cell, foe.Cell) = (new(0, 0, 0), across ? new(0, distance, 0) : new(distance, 0, 0));
        return (fight, me, foe, spell);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void It_costs_a_point_for_each_cell_and_comes_beside_the_target(int distance, bool across)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, foe, spell) = Met(folder, distance, across);
        Assert.True(fight.Cast(me, spell, foe.Cell));
        Assert.Equal((6 - distance, 1), (me.ActionPoints, Arena.Distance(me.Cell, foe.Cell)));
        Assert.True(foe.Health < 1000);
        Assert.Equal(5 * distance, me.InState(Concentration)?.Level);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void Without_the_points_for_the_way_it_is_refused(int distance)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, foe, spell) = Met(folder, distance, points: distance - 1);
        Assert.False(fight.Cast(me, spell, foe.Cell));
        Assert.Equal((new Cell(0, 0, 0), 1000, distance - 1), (me.Cell, foe.Health, me.ActionPoints));
    }

    private const int Transparent = 4163;

    private static SpellEffect Row(int action, params int[] values) => new(-1, action, 0)
    {
        Area = AreaShape.Point, Targets = EffectTargets.InArea, Chance = new PerLevel(100, 0), MaxLevel = 999, Values = [.. values.Select(value => new PerLevel(value, 0))],
    };

    private static Fight Meeting(FightSpells spells, int breed, IReadOnlyList<FightSpell> own, Cell target, Cell? between, bool friend = false, int wide = 0, Action<IToClient>? told = null, int[]? properties = null)
    {
        Challenger Who(int id) => new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, breed, 200, new Place(1, id, 0, 0))
            { Health = 20_000, ActionPoints = 6, MovementPoints = 6, WakfuPoints = 6, Spells = own, Radius = id == -3 ? wide : 0, Properties = id == 1 && properties is not null ? properties : [] };
        int third = friend ? 2 : -4;
        Challenger[] mine = between is not null && friend ? [Who(1), Who(third)] : [Who(1)], theirs = between is not null && !friend ? [Who(-3), Who(third)] : [Who(-3)];
        var fight = new Fight(7, new Arena(new Place(1, 0, 0, 0), null), mine, theirs, new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1), Overheard = told };
        foreach (Fighter each in fight.Fighters)
            each.Cell = each.Id == 1 ? new Cell(0, 0, 0) : each.Id == -3 ? target : between!.Value;
        return fight;
    }

    /// <summary>
    /// Somebody that one sees through does not hide the target, so the Charge goes off, and it stops before the first one in the way (feO of the client).
    /// The script of the spell walks the Iop beside the target all the same: where it is has to be told also when it has not moved.
    /// </summary>
    [Theory]
    [InlineData(2, 1, 0)]
    [InlineData(3, 2, 1)]
    [InlineData(4, 3, 2)]
    [InlineData(4, 1, 0)]
    public void It_stops_before_who_is_in_the_way_and_the_client_is_told_where(int distance, int between, int stops)
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        var spells = new FightSpells(book);
        FightSpell charge = spells.OfBreed(Iop, 200).Single(each => each.Id == Charge);
        foreach (bool friend in new[] { false, true })
        {
            List<IToClient> all = [];
            Fight fight = Meeting(spells, Iop, [charge], new Cell(distance, 0, 0), new Cell(between, 0, 0), friend, told: what => all.Add(what));
            Fighter me = fight.Fighters.Single(each => each.Id == 1), foe = fight.Fighters.Single(each => each.Id == -3), third = fight.Fighters.Single(each => each != me && each != foe);
            Assert.False(fight.Cast(me, charge, foe.Cell));          // it hides the target
            new SpellRun(fight, new FightSpell(1, 1, 1, 0, 0, 9, [Row(EffectAction.PutState, Transparent, 1, -1)]) { EffectOf = book.Effect, StateOf = book.State, Inside = book.Within, AreaOf = book.Area }).Go(me, third.Cell);
            Assert.True(fight.Cast(me, charge, foe.Cell));
            Assert.Equal((new Cell(stops, 0, 0), new Cell(between, 0, 0), new Cell(distance, 0, 0)), (me.Cell, third.Cell, foe.Cell));
            Assert.True(foe.Health < 20_000);
            Assert.Equal(me.Cell, Assert.Single(all.OfType<EffectExecution>(), each => each.Kind == EffectAction.Approach).Path[^1]);
        }
    }

    [Theory]
    [InlineData(FightProperty.Rooted, false)]
    [InlineData(FightProperty.Stabilized, false)]
    [InlineData(FightProperty.Stabilized, true)]
    [InlineData(FightProperty.CannotComeNearer, false)]
    public void Who_is_held_on_its_place_does_not_come_nearer(int property, bool anybody)
    {
        Fight fight = Meeting(new FightSpells(null!), Iop, [], new Cell(4, 0, 0), null, properties: [property]);
        Fighter me = fight.Fighters[0];
        Assert.Equal(anybody, fight.Approach(me, new Cell(4, 0, 0), 2, Row(EffectAction.Approach, 2) with { Marks = anybody ? [(int)EffectMark.MovesAnybody] : [] }));
        Assert.Equal(new Cell(anybody ? 2 : 0, 0, 0), me.Cell);
    }

    /// <summary>
    /// Every spell of the client, of players and of monsters, with somebody where it goes: nobody ends on the cell of another. Two of them may, as the client
    /// says of their rows that the cell is not looked at: the one of Steel Beak, who comes down on its target, and the one that puts the Race Gobballs on the track.
    /// </summary>
    [Fact]
    public void No_spell_leaves_two_on_one_cell()
    {
        if (MapTests.Client is not { } folder)
            return;
        int[] landsOnSomebody = [4900, 5675];
        var book = new SpellBook(folder);
        var spells = new FightSpells(book, Monster.All(folder));
        Cell At(int x, int y) => new(x, y, 0);
        (Cell Target, Cell Between, bool Friend, int Wide, bool AtIt)[] scenes =
        [
            (At(1, 0), At(2, 0), false, 0, false), (At(2, 0), At(1, 0), false, 0, false), (At(0, 2), At(0, 1), true, 0, false), (At(3, 0), At(2, 0), false, 0, false), (At(0, -4), At(0, -3), true, 0, false),
            (At(3, 0), At(4, 0), false, 0, false), (At(2, 2), At(1, 1), false, 0, false), (At(3, 0), At(-1, 0), true, 0, true), (At(4, 0), At(2, 0), false, 1, false), (At(-4, 0), At(-1, 0), false, 1, true),
        ];
        int moved = 0;
        System.Collections.Concurrent.ConcurrentBag<string> shared = [];
        Parallel.ForEach(GameTable.Open(folder, TableId.Spell).Rows(Spell.Read).Where(each => !each.IsPassive), new ParallelOptions { MaxDegreeOfParallelism = 4 }, kind =>
        {
            FightSpell spell = spells.Of(kind, 200) with { Cost = 0, MovementCost = 0, WakfuCost = 0, StasisCost = 0, Breeze = 0 };
            foreach (var (target, between, friend, wide, atIt) in scenes)
            {
                Fight fight = Meeting(spells, kind.Breed is >= 1 and <= 19 ? kind.Breed : Iop, [], target, between, friend, wide);
                new SpellRun(fight, spell).Go(fight.Fighters.Single(each => each.Id == 1), atIt ? between : target);
                if (fight.Fighters.Any(each => each.Cell != (each.Id == 1 ? At(0, 0) : each.Id == -3 ? target : between)))
                    Interlocked.Increment(ref moved);
                Fighter[] on = [.. fight.Fighters.Where(each => each.Alive && !each.Gone && each.CarriedBy is null)];
                if (!landsOnSomebody.Contains(kind.Id) && on.SelectMany(each => each.Body(each.Cell)).GroupBy(cell => (cell.X, cell.Y)).Any(cell => cell.Count() > 1))
                    shared.Add($"{kind.Id} at {target} by {between}: {string.Join(' ', on.Select(each => $"{each.Id}@{each.Cell}"))}");
            }
        });
        Assert.Empty(shared);
        Assert.True(moved > 2000, $"{moved}");
    }
}
