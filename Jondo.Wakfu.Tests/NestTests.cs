using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

public sealed class NestTests
{
    [Fact]
    public void The_nanny_has_to_be_tender_and_armed_before_pushing_her_onto_a_trap()
    {
        if (MapTests.Client is not { } folder)
            return;
        var monsters = Monster.All(folder);
        var spells = new FightSpells(new SpellBook(folder), monsters);
        var me = new Challenger(1, ActorKind.Player, 1, 10, new Place(728, 0, -7, 0)) { Health = 100, ActionPoints = 6 };
        var boss = spells.Of(monsters[2819], 5, -2, new Place(728, 0, -8, 0));
        var fight = new Fight(1, new Arena(me.Place, null), [me], [boss], new HandClock(), _ => Task.CompletedTask);
        Fighter pupil = fight.Fighters[0], nanny = fight.Fighters[1];
        (pupil.Cell, nanny.Cell) = (new Cell(0, -7, 0), new Cell(0, -8, 0));
        Assert.Equal(0, boss.Initiative);
        Assert.Same(nanny, TurnOrder.Of(fight, fight.Fighters)[0]);
        fight.OpenNest(spells.Being(3134, 1), nanny);
        var barrel = Assert.Single(fight.Zones, z => z.Row.Id == 789);
        Assert.Contains(fight.Zones, z => z.Row.Id == 790 && z.Cell == new Cell(0, -10, 0));
        Assert.Equal(fight.Zones.Where(z => z.Row.Id == 790).Select(z => z.Cell),
            fight.Zones.Where(z => z.Row.Id == 1102).Select(z => z.Cell));
        bool Use(int id, Cell target) => fight.Cast(pupil, pupil.Castable.Single(s => s.Id == id), target);
        Assert.False(Use(4624, nanny.Cell));
        Assert.False(Use(4623, nanny.Cell));
        Assert.True(Use(4622, barrel.Cell));
        Assert.NotNull(pupil.InState(3135));
        pupil.SetPoints(); // Next turn: 3 AP to tenderise, 2 to arm and 1 to push.
        Assert.True(Use(4535, nanny.Cell));
        Assert.NotNull(nanny.InState(3045));
        Assert.True(Use(4623, nanny.Cell));
        Assert.NotNull(nanny.InState(3135));
        Assert.True(Use(4624, nanny.Cell));
        Assert.False(nanny.Alive);
    }
}
