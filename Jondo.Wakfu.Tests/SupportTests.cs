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

    [Theory]
    [InlineData(true, 60, 6)]
    [InlineData(false, 80, 0)]
    public void A_healer_rechecks_the_resolved_cost_after_approaching(bool expires, int health, int ap)
    {
        var cheap = Spell(Does(EffectAction.WaterHeal, Friend, 20)) with { Cost = 6, MaxRange = 1 };
        var rule = expires ? "GetCharac(\"MP\", \"caster\") >= 3" : "not IsSummonedFromSymbiot(\"caster\")";
        var known = cheap with { Cost = 7, Others = [(rule, cheap)] };
        var (fight, me, ally, _) = Party(known);
        ally.Hurt(40);
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(0, 1, 0), me.Cell);
        Assert.Equal((health, ap), (ally.Health, me.ActionPoints));
    }

    [Fact]
    public void An_area_healer_resolves_the_variant_at_the_selected_centre()
    {
        var heal = Does(EffectAction.FireHeal, Friend, 20) with { Area = AreaShape.Circle, AreaSize = [1] };
        var cheap = Spell(heal) with { Cost = 4, MinRange = 1, MaxRange = 1 };
        var known = cheap with { Cost = 7, MinRange = 0, MaxRange = 0, Others = [("IsTargetCellFree()", cheap)] };
        var (fight, me, ally, _) = Party(known);
        ally.Hurt(40);
        me.Hurt(40);
        MonsterMind.Play(fight, me);
        Assert.Equal((80, 80, 2), (me.Health, ally.Health, me.ActionPoints));
    }

    [Theory]
    [InlineData(EffectAction.WaterHeal, 80, 0, 6)]
    [InlineData(EffectAction.ArmorGift, 60, 20, 6)]
    [InlineData(EffectAction.WakfuPointsGain, 60, 0, 6)]
    public void A_support_monster_steps_into_range_and_reserves_the_cost_of_the_cast(int action, int health, int armor, int wakfu)
    {
        var support = Spell(Does(action, Friend | EffectTargets.NotCaster, 20)) with { Cost = 6, MaxRange = 1, MovementCost = 2 };
        var (fight, me, ally, _) = Party(support);
        ally.Hurt(40);
        if (action == EffectAction.WakfuPointsGain)
            ally.WakfuPoints = 2;
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(0, 1, 0), me.Cell);
        Assert.Equal((0, 0), (me.ActionPoints, me.MovementPoints));
        Assert.Equal((health, armor, wakfu), (ally.Health, ally.Armor, ally.WakfuPoints));
    }

    [Theory]
    [InlineData(40, 1, 80)]
    [InlineData(10, 0, 90)]
    public void A_conditional_healer_plans_only_for_an_eligible_ally(int injury, int y, int health)
    {
        var heal = Does(EffectAction.WaterHeal, Friend, 20) with { Criterion = "not IsCarried(\"target\")" };
        var spell = Spell(heal) with { Cost = 6, MaxRange = 1, Criterion = "GetCharacInPct(\"hp\", \"target\") < 80" };
        var (fight, me, ally, _) = Party(spell);
        ally.Hurt(injury);
        MonsterMind.Play(fight, me);
        Assert.Equal((y, health), (me.Cell.Y, ally.Health));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_healer_stays_put_if_lock_or_the_cast_would_exhaust_its_budget(bool locked)
    {
        var heal = Spell(Does(EffectAction.FireHeal, Friend, 20)) with { Cost = 6, MaxRange = 1, MovementCost = locked ? 0 : 3 };
        var (fight, me, ally, enemy) = Party(heal);
        enemy.Cell = new Cell(1, 0, 0);
        if (locked)
            enemy.SetStat(FighterStat.Lock, 100);
        ally.Hurt(40);
        var start = me.Cell;
        MonsterMind.Play(fight, me);
        Assert.Equal((start, 6, 3, 60), (me.Cell, me.ActionPoints, me.MovementPoints, ally.Health));
    }

    [Fact]
    public void A_reachable_attack_keeps_priority_over_a_shorter_walk_to_heal()
    {
        var heal = Spell(Does(EffectAction.FireHeal, Friend, 20)) with { Cost = 6, MaxRange = 1 };
        var hit = Spell(Does(EffectKind.FireDamage, Enemy, 5)) with { Id = 2, Uid = 2, Cost = 6, Power = 5, MaxRange = 1 };
        var (fight, me, ally, enemy) = Party(heal, hit);
        ally.Hurt(40);
        MonsterMind.Play(fight, me);
        Assert.Equal((60, 95), (ally.Health, enemy.Health));
    }

    [Theory]
    [InlineData(EffectAction.ActionPointsLoss)]
    [InlineData(EffectAction.MovementPointsLoss)]
    public void Planning_a_fractional_drain_leaves_the_willpower_roll_for_execution(int action)
    {
        var drain = Does(action, Enemy, 1);
        var (fight, me, _, enemy) = Party();
        Assert.True(new SpellRun(fight, Spell(drain)).NeedsSupport(me, enemy, drain));
        Assert.Equal(Party().Fight.Next(int.MaxValue), fight.Next(int.MaxValue));
    }

    [Theory]
    [InlineData(EffectAction.ActionPointsLoss, false)]
    [InlineData(EffectAction.MovementPointsLoss, false)]
    [InlineData(EffectAction.ActionPointsLoss, true)]
    [InlineData(EffectAction.MovementPointsLoss, true)]
    public void A_drain_respects_willpower_unless_the_effect_ignores_it(int action, bool ignores)
    {
        var drain = Does(action, Enemy, 4) with { Marks = ignores ? [(int)EffectMark.IgnoresWillpower] : [] };
        var (fight, me, _, enemy) = Party(Spell(drain) with { Cost = 6 });
        enemy.SetStat(FighterStat.Willpower, 100);
        MonsterMind.Play(fight, me);
        Assert.Equal(ignores ? 0 : 6, me.ActionPoints);
        Assert.Equal(ignores ? 7 : 9, enemy.ActionPoints + enemy.MovementPoints);
    }

    [Theory]
    [InlineData(EffectAction.WakfuPointsGain)]
    [InlineData(EffectAction.WakfuPointsLoss)]
    [InlineData(EffectAction.ArmorGain)]
    public void A_percentage_too_small_to_change_the_gauge_costs_the_monster_nothing(int action)
    {
        var mask = action == EffectAction.WakfuPointsLoss ? Enemy : Friend;
        var (fight, me, ally, enemy) = Party(Spell(Does(action, mask, 25, 1)));
        ally.WakfuPoints = enemy.WakfuPoints = 3;
        MonsterMind.Play(fight, me);
        Assert.Equal((6, 3, 3), (me.ActionPoints, ally.WakfuPoints, enemy.WakfuPoints));
    }

    [Theory]
    [InlineData(-100, 0, 6)]
    [InlineData(-50, 5, 0)]
    public void An_area_gift_checks_the_armour_the_recipient_would_receive(int modifier, int armor, int ap)
    {
        var gift = Does(EffectAction.ArmorGift, EffectTargets.InArea | EffectTargets.OtherAllies, 10)
            with { Area = AreaShape.Circle, AreaSize = [2] };
        var (fight, me, ally, _) = Party(Spell(gift) with { Cost = 6, MaxRange = 0 });
        ally.SetStat(FighterStat.ArmorReceived, modifier);
        MonsterMind.Play(fight, me);
        Assert.Equal((armor, ap), (ally.Armor, me.ActionPoints));
    }

    [Theory]
    [InlineData(-1, 90, 2)]
    [InlineData(1, 70, 6)]
    public void A_full_healer_counts_only_injured_friends_inside_the_actual_target_limit(int limit, int health, int ap)
    {
        var heal = Does(EffectAction.WaterHeal, Friend, 20) with { Area = AreaShape.Circle, AreaSize = [2], MostTargets = limit };
        var (fight, me, ally, _) = Party(Spell(heal) with { MaxRange = 0, Cost = 4 });
        me.MovementPoints = 0;
        ally.Hurt(30);
        MonsterMind.Play(fight, me);
        Assert.Equal((health, ap), (ally.Health, me.ActionPoints));
    }

    [Fact]
    public void A_ranged_heal_can_cover_two_allies_from_an_empty_centre()
    {
        var heal = Does(EffectAction.WaterHeal, Friend, 20) with { Area = AreaShape.Circle, AreaSize = [1] };
        var (fight, me, ally, _) = Party(Spell(heal) with { MinRange = 1, MaxRange = 2, Cost = 6 });
        me.Hurt(40);
        ally.Hurt(50);
        MonsterMind.Play(fight, me);
        Assert.Equal((80, 70), (me.Health, ally.Health));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 20)]
    public void An_unrestricted_area_heal_does_not_help_the_opposing_team(bool overlap, int gain)
    {
        var heal = Does(EffectAction.WaterHeal, EffectTargets.InArea, 20) with { Area = AreaShape.Circle, AreaSize = [2] };
        var (fight, me, ally, enemy) = Party(Spell(heal) with { MaxRange = 0, Cost = 6 });
        me.MovementPoints = 0;
        if (overlap)
            enemy.Cell = new Cell(1, 0, 0);
        ally.Hurt(40);
        enemy.Hurt(50);
        MonsterMind.Play(fight, me);
        Assert.Equal((100, 60 + gain, 50), (me.Health, ally.Health, enemy.Health));
        Assert.Equal(overlap ? 6 : 0, me.ActionPoints);
    }

    [Theory]
    [InlineData(EffectTargets.InArea | EffectTargets.Enemies, 2)]
    [InlineData(EffectTargets.InArea, 3)]
    public void A_ring_drain_checks_the_fighters_around_its_caster(EffectTargets mask, int remaining)
    {
        var drain = Does(EffectAction.MovementPointsLoss, mask, 2) with { Area = AreaShape.Ring, AreaSize = [1, 2] };
        var (fight, me, ally, enemy) = Party(Spell(drain) with { MaxRange = 0, Cost = 6 });
        me.MovementPoints = 0;
        enemy.Cell = new Cell(1, 0, 0);
        MonsterMind.Play(fight, me);
        Assert.Equal((3, remaining), (ally.MovementPoints, enemy.MovementPoints));
    }

    [Fact]
    public void An_area_shield_can_exclude_its_caster_and_stops_after_covering_the_ally()
    {
        var shield = Does(EffectAction.ArmorGift, EffectTargets.InArea | EffectTargets.OtherAllies, 12)
            with { Area = AreaShape.Circle, AreaSize = [3] };
        var (fight, me, ally, enemy) = Party(Spell(shield) with { MaxRange = 0 });
        MonsterMind.Play(fight, me);
        Assert.Equal((0, 12, 0, 4), (me.Armor, ally.Armor, enemy.Armor, me.ActionPoints));
    }

    [Fact]
    public void A_self_heal_needs_no_area_when_it_explicitly_targets_its_caster()
    {
        var heal = Does(EffectAction.AirHeal, EffectTargets.Caster, 20) with { Area = AreaShape.Nothing };
        var (fight, me, _, _) = Party(Spell(heal) with { MaxRange = 0 });
        me.Hurt(10);
        MonsterMind.Play(fight, me);
        Assert.Equal((100, 4), (me.Health, me.ActionPoints));
    }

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
