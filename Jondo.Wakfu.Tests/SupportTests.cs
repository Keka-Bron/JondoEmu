using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class SupportTests
{
    private const EffectTargets Friend = EffectTargets.InArea | EffectTargets.Allies;

    [Fact]
    public void A_healer_stabilises_the_most_injured_ally_first()
    {
        var (fight, me, ally, foe) = Party(Spell(Does(EffectAction.FireHeal, Friend, 20)) with { PerTurn = 1 });
        me.Hurt(20);
        ally.Hurt(60);
        foe.Hurt(90);
        MonsterMind.Play(fight, me);
        Assert.Equal((80, 60, 10), (me.Health, ally.Health, foe.Health));
    }

    [Fact]
    public void Healing_respects_the_mask_and_does_not_spend_points_after_recovery()
    {
        var heal = Does(EffectAction.NeutralHeal, Friend | EffectTargets.NotCaster, 20);
        var (fight, me, ally, _) = Party(Spell(heal));
        me.Hurt(80);
        ally.Hurt(5);
        MonsterMind.Play(fight, me);
        Assert.Equal((20, 100, 4), (me.Health, ally.Health, me.ActionPoints));
    }

    [Fact]
    public void A_protector_does_not_stack_shields_on_the_same_ally()
    {
        var (fight, me, ally, _) = Party(Spell(Does(EffectAction.ArmorGain, Friend | EffectTargets.NotCaster, 14)));
        MonsterMind.Play(fight, me);
        Assert.Equal((0, 14, 4), (me.Armor, ally.Armor, me.ActionPoints));
    }

    [Fact]
    public void A_wakfu_gift_stops_once_the_target_is_full()
    {
        var (fight, me, ally, _) = Party(Spell(Does(EffectAction.WakfuPointsGain, Friend, 3)));
        ally.WakfuPoints = 5;
        MonsterMind.Play(fight, me);
        Assert.Equal((6, 4), (ally.WakfuPoints, me.ActionPoints));
    }

    [Theory]
    [InlineData(EffectAction.ActionPointsLoss)]
    [InlineData(EffectAction.MovementPointsLoss)]
    [InlineData(EffectAction.WakfuPointsLoss)]
    public void A_drain_stops_when_its_resource_runs_out(int action)
    {
        var (fight, me, _, enemy) = Party(Spell(Does(action, Enemy, 4)));
        enemy.ActionPoints = enemy.MovementPoints = enemy.WakfuPoints = 1;
        MonsterMind.Play(fight, me);
        Assert.Equal(2, enemy.ActionPoints + enemy.MovementPoints + enemy.WakfuPoints);
        Assert.Equal(4, me.ActionPoints);
    }

    [Theory]
    [InlineData(true, 4, 4)]
    [InlineData(false, 3, 6)]
    public void A_summoner_only_calls_a_known_creature_once(bool available, int total, int ap)
    {
        var call = Spell(Does(EffectAction.Summon, EffectTargets.InArea, 15, -2)) with
        {
            OnFreeCellOnly = true, PerTurn = 2, MaxRange = 2,
            SummonOf = (id, level) => available ? new Challenger(0, ActorKind.Monster, id, level, default) { Health = 10 } : null,
        };
        var (fight, me, _, _) = Party(call);
        MonsterMind.Play(fight, me);
        Assert.Equal((total, ap), (fight.Fighters.Count, me.ActionPoints));
        if (available)
        {
            Assert.Same(me, fight.Fighters[^1].Summoner);
            Assert.Equal(new Cell(2, 0, 0), fight.Fighters[^1].Cell);
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void A_departed_creature_no_longer_blocks_a_replacement(bool gone, int replacements)
    {
        var effect = Does(EffectAction.Summon, EffectTargets.InArea, 15, -2);
        var pet = new Challenger(0, ActorKind.Monster, 15, 10, default) { Health = 10 };
        var call = Spell(effect) with { OnFreeCellOnly = true, PerTurn = 2, MaxRange = 2, SummonOf = (_, _) => pet };
        var (fight, me, _, _) = Party(call);
        var first = fight.Summon(me, effect, pet, new Cell(1, 0, 0), me.Team, null)!;
        first.Gone = gone;
        MonsterMind.Play(fight, me);
        Assert.Equal(4 + replacements, fight.Fighters.Count);
        Assert.Single(fight.Fighters, f => f.Summoner == me && f.Present);
        Assert.Equal(6 - 2 * replacements, me.ActionPoints);
    }

    [Fact]
    public void Healing_never_ignores_a_state_requirement()
    {
        var heal = Does(EffectAction.FireHeal, Friend, 20) with { Criterion = "HasState(72, \"target\")" };
        var (fight, me, ally, _) = Party(Spell(heal));
        ally.Hurt(60);
        MonsterMind.Play(fight, me);
        Assert.Equal((40, 6), (ally.Health, me.ActionPoints));
    }
}
