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
}
