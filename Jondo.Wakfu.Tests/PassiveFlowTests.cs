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
        (me.ActionPoints, me.MovementPoints) = (2, 0);
        new SpellRun(fight, Watch(wait, Does(action, EffectTargets.Caster, 2))).Stand(me);
        fight.Raise(FightEvent.TurnStart, me);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Empty(me.Lasting);
        Assert.Equal(action == EffectAction.ActionPointsGain ? (4, 0) : (2, 2), (me.ActionPoints, me.MovementPoints));
        me.Rest();
        Assert.Equal((6, 3), (me.ActionPoints, me.MovementPoints));
    }

    [Fact]
    public void Losing_action_capacity_keeps_an_independent_movement_gain()
    {
        var (fight, me, _, _) = Party();
        me.MovementPoints = 1;
        new SpellRun(fight, Spell(Does(EffectAction.ActionPointsBoost, EffectTargets.Caster, 3, 1, 0),
            Does(EffectAction.MovementPointsGain, EffectTargets.Caster, 2))).Stand(me);
        Assert.Equal((9, 3), (me.ActionPoints, me.MovementPoints));
        fight.TakeAway(Assert.Single(me.Lasting));
        Assert.Equal((6, 3), (me.ActionPoints, me.MovementPoints));
    }

    /// <summary>
    /// The gauge of each breed is set anew with each spell, by a loss of all there is and a gain. The client changes it at once (fbf and fbg);
    /// kept as things that last, they pile up, and whoever comes back to a long fight is not told of all that it has on.
    /// </summary>
    [Fact]
    public void The_gauge_of_a_breed_changes_at_once_and_leaves_nothing_behind()
    {
        const int archers = (int)FighterStat.FecaResource + 2;
        var (fight, me, _, _) = Party();
        foreach (int now in new[] { 20, 50, 80 })
        {
            new SpellRun(fight, Spell(Does(EffectAction.AnyLoss, EffectTargets.Caster, me.Stat((FighterStat)archers), 0, archers),
                Does(EffectAction.AnyGain, EffectTargets.Caster, now, 0, archers))).Go(me, me.Cell);
            Assert.Equal(now, me.Stat((FighterStat)archers));
        }

        Assert.Empty(me.Lasting);
    }

    /// <summary>The client fills its gauge up to the most and no further: with more here, it would refuse steps that the server lets it take.</summary>
    [Theory]
    [InlineData(EffectAction.ActionPointsGain, 4, 6)]
    [InlineData(EffectAction.ActionPointsGain, 6, 6)]
    [InlineData(EffectAction.MovementPointsGain, 2, 3)]
    [InlineData(EffectAction.MovementPointsGain, 3, 3)]
    public void What_is_given_back_does_not_go_above_the_most_there_is(int action, int before, int after)
    {
        var (fight, me, _, _) = Party();
        bool ofAction = action == EffectAction.ActionPointsGain;
        me.ActionPoints = ofAction ? before : me.ActionPoints;
        me.MovementPoints = ofAction ? me.MovementPoints : before;
        new SpellRun(fight, Spell(Does(action, EffectTargets.Caster, 5))).Go(me, me.Cell);
        Assert.Equal(after, ofAction ? me.ActionPoints : me.MovementPoints);
    }
}
