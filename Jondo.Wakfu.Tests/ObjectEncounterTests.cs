using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

using static Jondo.Wakfu.Tests.RoundEncounterTests;

namespace Jondo.Wakfu.Tests;

public sealed class ObjectEncounterTests
{
    private static Zone PlaceObject(Fight fight, Fighter caster, Cell at, int turns = -1)
    {
        var draw = Does(EffectAction.GroupOnCells, EffectTargets.InArea, 1, 0, 1);
        var place = Does(EffectAction.LeaveThing, EffectTargets.InArea, 12) with { Id = 14 };
        var put = Does(EffectAction.PutState, EffectTargets.InArea, 22, 1, -1) with { Id = 15 };
        var listen = Listen(FightEvent.RoundStart) with { Targets = EffectTargets.InArea, CastsWhenSetOff = TriggerRole.Same };
        var mark = Does(EffectKind.FireDamage, Enemy, 7) with { Id = 72 };
        var spell = Spell(draw) with
        {
            Inside = e => e == draw ? [place, put] : e == listen ? [mark] : [],
            StateOf = id => new SpellState(id, 1) { Effects = [51], CountsCasterTurns = true, Turns = new(turns, 0) },
            EffectOf = _ => listen,
            AreaOf = id => new GroundArea(id, "SIMPLE") { Shape = AreaShape.Point },
        };
        new SpellRun(fight, spell).Go(caster, at);
        return fight.Zones.Last();
    }

    [Fact]
    public void The_created_object_receives_its_state_without_giving_it_to_the_occupant()
    {
        var (fight, me, _, enemy) = Party();
        Zone zone = PlaceObject(fight, me, enemy.Cell);
        Assert.NotNull(zone.Body.InState(22));
        Assert.Empty(enemy.Lasting);
        Assert.DoesNotContain(zone.Body, fight.Fighters);
        fight.Broadcast(FightEvent.RoundStart);
        Assert.Equal(93, enemy.Health);
    }

    [Fact]
    public void A_ground_listener_can_be_placed_before_anyone_enters_and_cleared_independently()
    {
        var (fight, me, _, enemy) = Party();
        var at = new Cell(1, 0, 0);
        Zone first = PlaceObject(fight, me, at), second = PlaceObject(fight, me, at);
        fight.Clear(first);
        Assert.Empty(first.Body.Lasting);
        Assert.NotNull(second.Body.InState(22));
        enemy.Cell = at;
        fight.Broadcast(FightEvent.RoundStart);
        Assert.Equal(93, enemy.Health);
        fight.Clear(second);
        fight.Broadcast(FightEvent.RoundStart);
        Assert.Equal(93, enemy.Health);
    }

    [Fact]
    public void A_timed_object_state_keeps_its_owners_clock()
    {
        var (fight, me, _, enemy) = Party();
        Zone zone = PlaceObject(fight, me, enemy.Cell, turns: 1);
        fight.NewRound();
        fight.NewRound();
        fight.Age(enemy, starting: true);
        Assert.NotNull(zone.Body.InState(22));
        fight.Age(me, starting: true);
        Assert.Empty(zone.Body.Lasting);
        int health = enemy.Health;
        fight.Broadcast(FightEvent.RoundStart);
        Assert.Equal(health, enemy.Health);
    }
}
