using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;
using static Jondo.Wakfu.Tests.RoundEncounterTests;

namespace Jondo.Wakfu.Tests;

public sealed class PassiveFlowTests
{
    [Theory]
    [InlineData(1, 100)]
    [InlineData(2, 95)]
    public void A_chain_can_spend_only_as_many_charges_as_are_left(int times, int health)
    {
        var (fight, me, ally, enemy) = Party();
        ally.Direction = Fight.Towards(ally.Cell, me.Cell);
        enemy.Direction = Fight.Towards(enemy.Cell, ally.Cell);
        var reflect = Listen(FightEvent.Damage, 3) with { Times = new(times, 0), HitsWhenSetOff = TriggerRole.OutsideCaster };
        var strike = Does(EffectKind.FireDamage, EffectTargets.Anybody, 5) with { Id = 52 };
        new SpellRun(fight, Watch(reflect, strike)).Stand(me);
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, Enemy, 4))).Go(ally, enemy.Cell);
        Assert.Equal((health, 95, 96), (me.Health, ally.Health, enemy.Health));
        Assert.Empty(me.Lasting);
    }

    [Theory]
    [InlineData(EffectAction.ActionPointsGain)]
    [InlineData(EffectAction.MovementPointsGain)]
    public void An_instant_gain_outlives_the_listener_that_granted_it(int action)
    {
        var (fight, me, _, _) = Party();
        var wait = Listen(FightEvent.TurnStart) with { Times = new(1, 0) };
        new SpellRun(fight, Watch(wait, Does(action, EffectTargets.Caster, 2))).Stand(me);
        fight.Raise(FightEvent.TurnStart, me);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Empty(me.Lasting);
        Assert.Equal(action == EffectAction.ActionPointsGain ? (8, 3) : (6, 5), (me.ActionPoints, me.MovementPoints));
        me.Rest();
        Assert.Equal((6, 3), (me.ActionPoints, me.MovementPoints));
    }

    [Fact]
    public void Losing_action_capacity_keeps_an_independent_movement_gain()
    {
        var (fight, me, _, _) = Party();
        new SpellRun(fight, Spell(Does(EffectAction.ActionPointsBoost, EffectTargets.Caster, 3, 1, 0),
            Does(EffectAction.MovementPointsGain, EffectTargets.Caster, 2))).Stand(me);
        Assert.Equal((9, 5), (me.ActionPoints, me.MovementPoints));
        fight.TakeAway(Assert.Single(me.Lasting));
        Assert.Equal((6, 5), (me.ActionPoints, me.MovementPoints));
    }
}
