using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The games the client plays as fights.</summary>
public sealed class PuzzleTests
{
    private const int Costume = 4573, Diving = 4525, Air = 4086, Laden = 4530, Orichalcum = 1151, PickUp = 5857;

    [Fact]
    public void A_diver_goes_slower_with_what_it_picks_up()
    {
        if (MapTests.Client is not { } client)
            return;
        var spells = new FightSpells(new SpellBook(client), Monster.All(client));
        FightSpell[] states = [spells.Being(Costume, 1), spells.Being(Diving, 1), spells.Being(Air, 4)];
        Challenger Who(long id, int kind, int x) => new(id, kind, 1, 10, new Place(1, x, 0, 0)) { Health = 100, ActionPoints = 6, MovementPoints = 3 };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, ActorKind.Player, 0)], [Who(-1, ActorKind.Monster, 6)],
            new HandClock(), _ => Task.CompletedTask);
        Fighter me = fight.Fighters[0];
        (me.Cell, fight.Fighters[1].Cell) = (new Cell(0, 0, 0), new Cell(6, 0, 0));
        foreach (FightSpell state in states)
            new SpellRun(fight, state).Stand(me);
        fight.Leave(new SpellRun(fight, states[^1]), Puzzle.Marking, states[^1].AreaOf(Orichalcum)!, me, new Cell(4, 0, 0), 1, 0, null, null);
        Assert.Equal((1, 4, 4), (me.ActionPoints, me.MovementPoints, me.InState(Air)?.Level));

        Assert.True(fight.Walk(me, [new Cell(0, 0, 0), new Cell(1, 0, 0), new Cell(2, 0, 0), new Cell(3, 0, 0)]));
        Assert.True(fight.Cast(me, me.Castable.Single(spell => spell.Id == PickUp), new Cell(4, 0, 0)));
        Assert.NotNull(me.InState(Laden));
        Assert.DoesNotContain(fight.Zones, zone => zone.Row.Id == Orichalcum);
        Assert.Equal(3, me.MostMovementPoints);
    }
}
