using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

using static Jondo.Wakfu.Tests.RoundEncounterTests;

namespace Jondo.Wakfu.Tests;

public sealed class ReactionEncounterTests
{
    [Theory]
    [InlineData(0, 100)]
    [InlineData(1, 95)]
    public void The_dojo_counts_all_targets_before_reducing_the_damage_of_an_area(int radius, int expected)
    {
        var attack = Spell(Hit with { Area = AreaShape.Circle, AreaSize = [radius] });
        var (fight, me, first, second) = Met(attack, (2, 0), (3, 0));
        var mark = Listen(FightEvent.Damage, (int)Moment.BeforeWorkingOut) with { Listens = TriggerListener.Target };
        var check = Listen(FightEvent.Damage, (int)Moment.BeforeDoing) with { Listens = TriggerListener.Target };
        var apply = Does(EffectAction.PutState, EffectTargets.Caster, 8006, 1, -1);
        var prevent = Does(EffectAction.ChangeValue, EffectTargets.Caster, 1, 0, 1) with
        {
            Criterion = "GetStateCountInRange(-1, \"target\", 8006) < GetAlliesCount(\"target\")",
        };
        foreach (var dummy in new[] { first, second })
        {
            new SpellRun(fight, Watch(mark, apply) with { StateOf = id => new SpellState(id, 1) { Turns = new(-1, 0) } }).Stand(dummy);
            new SpellRun(fight, Watch(check, prevent)).Stand(dummy);
        }
        Assert.True(fight.Cast(me, attack, first.Cell));
        Assert.Equal(expected, first.Health);
        Assert.Equal(expected, second.Health);
    }

    private static readonly SpellEffect Hit = Does(EffectKind.FireDamage, Enemy, 5);
    private static readonly SpellEffect Self = Does(EffectKind.AirDamage, EffectTargets.Caster, 3);

    [Theory]
    [InlineData(EffectAction.GroupByDistance)]
    [InlineData(EffectAction.GroupByLot)]
    [InlineData(EffectAction.GroupTimes)]
    [InlineData(EffectAction.GroupOnCells)]
    [InlineData(EffectAction.GroupSomeByLot)]
    [InlineData(EffectAction.Group)]
    public void A_pending_cell_group_waits_for_a_child_that_can_act(int action)
    {
        var (fight, me, _, enemy) = Party();
        var group = Does(action, EffectTargets.Caster, 1, 0, 0) with
        {
            Turns = new(-1, 0), Times = new(1, 0), Triggers = Listen(FightEvent.AfterCast).Triggers,
            Listens = TriggerListener.Caster, CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        Assert.True(EffectAction.IsOnCells(group));
        new SpellRun(fight, Spell(group) with { Inside = _ => [Hit] }).Stand(me);
        Assert.True(fight.Cast(me, Spell(), new Cell(1, 0, 0)));
        Assert.Equal(100, enemy.Health);
        Assert.Contains(me.Lasting, item => item.Effect == group && item.Times == 1);
        Assert.True(fight.Cast(me, Spell(), enemy.Cell));
        Assert.Equal(95, enemy.Health);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == group);
        Assert.True(fight.Cast(me, Spell(), enemy.Cell));
        Assert.Equal(95, enemy.Health);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void A_pending_cast_keeps_its_charge_until_the_spell_can_start(int onCell, bool missing)
    {
        var (fight, me, _, enemy) = Party();
        var call = Does(EffectAction.CastSpell, EffectTargets.Caster, 4, onCell, 1) with
        {
            Turns = new(-1, 0), Times = new(1, 0), Triggers = Listen(FightEvent.AfterCast).Triggers,
            Listens = TriggerListener.Caster, CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        var child = Spell(Hit) with { Id = 4 };
        var watch = Spell(call) with { SpellOf = (_, _) => missing ? null : child };
        new SpellRun(fight, watch).Stand(me);
        me.ActionPoints = missing ? 4 : 3;
        Assert.True(fight.Cast(me, Spell(), enemy.Cell));
        Assert.Equal((missing ? 2 : 1, 100), (me.ActionPoints, enemy.Health));
        Assert.Contains(me.Lasting, item => item.Effect == call && item.Times == 1);

        missing = false;
        me.ActionPoints = 6;
        Assert.True(fight.Cast(me, Spell(), enemy.Cell));
        Assert.Equal((2, 95), (me.ActionPoints, enemy.Health));
        Assert.DoesNotContain(me.Lasting, item => item.Effect == call);
        Assert.True(fight.Cast(me, Spell(), enemy.Cell));
        Assert.Equal(95, enemy.Health);
    }

    [Fact]
    public void A_pending_cost_group_waits_until_the_payment_selects_an_effect()
    {
        var (fight, me, _, enemy) = Party();
        var group = Does(EffectAction.GroupByCost, EffectTargets.Caster, 0, 0, 0, 0, 1, 0, 1, 0, 0) with
        {
            Turns = new(-1, 0), Times = new(1, 0), Triggers = Listen(2234, (int)Moment.AfterDoing).Triggers,
            Listens = TriggerListener.Caster, CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.Holder,
        };
        var gated = Self with { MinLevel = 2, MaxLevel = 2 };
        new SpellRun(fight, Spell(group) with { Inside = _ => [gated] }).Stand(me);
        Assert.True(fight.Cast(me, Spell() with { Cost = 1 }, enemy.Cell));
        Assert.Equal(100, me.Health);
        Assert.Contains(me.Lasting, item => item.Effect == group && item.Times == 1);
        Assert.True(fight.Cast(me, Spell() with { Cost = 2 }, enemy.Cell));
        Assert.Equal(97, me.Health);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == group);
    }

    [Fact]
    public void Paying_for_a_spell_does_not_inherit_its_element()
    {
        var (fight, me, _, _) = Party();
        var payment = new Happening(new HashSet<int> { 74 }, me, me) { Spell = Spell(Hit) with { Element = Element.Fire } };
        Assert.Null(payment.TriggeringElement);
    }

    [Theory]
    [InlineData(FightEvent.BeforeCast, Element.Water, 97)]
    [InlineData(FightEvent.AfterCast, Element.Water, 97)]
    [InlineData(FightEvent.AfterCast, Element.Fire, 100)]
    public void Cast_listeners_see_the_element_of_the_spell(int when, Element element, int hp)
    {
        var cast = Spell(Hit) with { Element = element };
        var (fight, me, _, rival) = Party(cast);
        var watch = Listen(when) with { Criterion = "IsActivatedByElement(2)" };
        new SpellRun(fight, Watch(watch, Self)).Stand(me);
        Assert.True(fight.Cast(me, cast, rival.Cell));
        Assert.Equal(hp, me.Health);
    }

    [Theory]
    [InlineData(EffectKind.FireDamage, FightEvent.Damage, 1, 97)]
    [InlineData(EffectKind.FireDamage, FightEvent.Damage, 2, 100)]
    [InlineData(EffectAction.AirHeal, FightEvent.Heal, 4, 97)]
    [InlineData(EffectAction.AirHeal, FightEvent.Heal, 2, 100)]
    public void Reactions_to_a_blow_or_heal_use_its_own_element(int action, int signal, int element, int hp)
    {
        var (fight, me, _, rival) = Party();
        rival.Hurt(20);
        var watch = Listen(signal, (int)Moment.AfterDoing) with { Criterion = $"IsActivatedByElement({element})", Times = new(1, 0) };
        new SpellRun(fight, Watch(watch, Self)).Stand(me);
        var spell = Spell(Does(action, Enemy, 5)) with { Element = Element.Water };
        new SpellRun(fight, spell).Go(me, rival.Cell);
        Assert.Equal(hp, me.Health);
    }

    [Theory]
    [InlineData(EffectAction.AnyLoss, 2253, FighterStat.OuginakResource)]
    [InlineData(EffectAction.AnyLoss, 2273, FighterStat.StasisPoints)]
    [InlineData(EffectAction.ArmorLoss, 2236, FighterStat.Armor)]
    [InlineData(EffectAction.WakfuPointsLoss, 68, FighterStat.WakfuPoints)]
    public void Repeating_the_loss_id_in_the_trigger_table_does_not_make_an_empty_loss_count(
        int action, int eventId, FighterStat stat)
    {
        var (fight, me, ally, rival) = Party();
        rival.WakfuPoints = 0;
        const int signal = 9001;
        var drain = Does(action, Enemy, 4, 0, (int)stat) with
        {
            Triggers = [.. Enumerable.Range(0, 7).Select(i => i == 6 ? new[] { signal, eventId } : Array.Empty<int>())],
        };
        new SpellRun(fight, Watch(Listen(signal, (int)Moment.AfterDoing), Self)).Stand(ally);
        new SpellRun(fight, Watch(Listen(eventId, (int)Moment.AfterAll), Self)).Stand(me);
        new SpellRun(fight, Spell(drain)).Go(me, rival.Cell);
        Assert.Equal((100, 97), (me.Health, ally.Health));
        if (stat == FighterStat.Armor)
            rival.Armor = 2;
        else if (stat == FighterStat.WakfuPoints)
            rival.WakfuPoints = 2;
        else
            rival.SetStat(stat, 2);
        new SpellRun(fight, Spell(drain)).Go(me, rival.Cell);
        Assert.Equal((97, 94), (me.Health, ally.Health));
    }


    [Fact]
    public void An_empty_transfer_still_signals_its_scripted_event()
    {
        var (fight, me, _, rival) = Party();
        const int signal = 9001;
        var drain = Does(EffectAction.ArmorLoss, Enemy, 4) with
        {
            Triggers = [.. Enumerable.Range(0, 7).Select(i => i == 6 ? new[] { signal } : Array.Empty<int>())],
        };
        new SpellRun(fight, Watch(Listen(signal, (int)Moment.AfterAll), Self)).Stand(me);
        new SpellRun(fight, Watch(Listen(2236, (int)Moment.AfterAll), Self)).Stand(me);
        new SpellRun(fight, Spell(drain)).Go(me, rival.Cell);
        Assert.Equal(97, me.Health);
    }

    [Fact]
    public void A_full_wakfu_gauge_still_signals_a_recovery_attempt()
    {
        var (fight, me, _, rival) = Party();
        new SpellRun(fight, Watch(Listen(67, (int)Moment.AfterDoing), Self)).Stand(me);
        new SpellRun(fight, Spell(Does(EffectAction.WakfuPointsGain, Enemy, 1))).Go(me, rival.Cell);
        Assert.Equal(97, me.Health);
        Assert.Equal(rival.MostWakfuPoints, rival.WakfuPoints);
    }


    [Fact]
    public void After_all_counts_only_recipients_who_lost_points()
    {
        var (fight, me, first, second) = Met(Spell(), (1, 0), (2, 0));
        first.WakfuPoints = 0;
        second.WakfuPoints = 2;
        var drain = Does(EffectAction.WakfuPointsLoss, Enemy, 3) with { Area = AreaShape.Circle, AreaSize = [3] };
        new SpellRun(fight, Watch(Listen(68, (int)Moment.AfterAll), Self)).Stand(me);
        new SpellRun(fight, Spell(drain)).Go(me, first.Cell);
        Assert.Equal((0, 0, 97), (first.WakfuPoints, second.WakfuPoints, me.Health));
    }

    [Fact]
    public void Redirecting_to_an_empty_guard_preserves_the_next_loss_reaction()
    {
        var (fight, me, first, guard) = Met(Spell(), (1, 0), (2, 0));
        first.Armor = 20;
        var redirect = Does(EffectAction.Redirect, EffectTargets.InArea, 100) with
        {
            Triggers = [.. Enumerable.Range(0, 7).Select(i => i == (int)Moment.BeforeDoing ? new[] { 2236 } : Array.Empty<int>())],
            Turns = new(3, 0),
        };
        new SpellRun(fight, Spell(redirect)).Go(guard, first.Cell);
        var follow = Listen(2236, (int)Moment.AfterDoing) with { Times = new(1, 0) };
        new SpellRun(fight, Watch(follow, Self)).Stand(me);
        void Apply() => new SpellRun(fight, Spell(Does(EffectAction.ArmorLoss, Enemy, 5))).Go(me, first.Cell);
        Apply();
        Assert.Equal((20, 0, 100), (first.Armor, guard.Armor, me.Health));
        guard.Armor = 2;
        Apply();
        Assert.Equal((20, 0, 97), (first.Armor, guard.Armor, me.Health));
    }


    [Theory]
    [InlineData(EffectAction.AnyLoss, 2253, FighterStat.OuginakResource, Moment.AfterDoing)]
    [InlineData(EffectAction.AnyLoss, 2273, FighterStat.StasisPoints, Moment.AfterAll)]
    [InlineData(EffectAction.ActionPointsLoss, 77, FighterStat.ActionPoints, Moment.AfterDoing)]
    [InlineData(EffectAction.MovementPointsLoss, 79, FighterStat.MovementPoints, Moment.AfterAll)]
    [InlineData(EffectAction.WakfuPointsLoss, 68, FighterStat.WakfuPoints, Moment.AfterDoing)]
    [InlineData(EffectAction.ArmorLoss, 2236, FighterStat.Armor, Moment.AfterDoing)]
    [InlineData(EffectAction.ArmorGain, 2235, FighterStat.Armor, Moment.AfterAll)]
    public void An_unchanged_gauge_preserves_the_next_reaction(int action, int eventId, FighterStat stat, Moment moment)
    {
        var (fight, me, _, rival) = Party();
        rival.Armor = action == EffectAction.ArmorGain ? 50 : 0;
        rival.ActionPoints = rival.MovementPoints = 0;
        rival.WakfuPoints = 0;
        var listener = Listen(eventId, (int)moment) with { Times = new(1, 0) };
        new SpellRun(fight, Watch(listener, Self)).Stand(me);
        var change = action == EffectAction.AnyLoss ? Does(action, Enemy, 4, 0, (int)stat) : Does(action, Enemy, 4);
        void Apply() => new SpellRun(fight, Spell(change)).Go(me, rival.Cell);
        Apply();
        Assert.Equal(100, me.Health);
        Assert.Single(me.Lasting);
        rival.ActionPoints = rival.MovementPoints = rival.WakfuPoints = rival.Armor = 2;
        if (action == EffectAction.AnyLoss)
            rival.SetStat(stat, 2);
        Apply();
        Assert.Equal(97, me.Health);
        Assert.Empty(me.Lasting);
    }


    [Theory]
    [InlineData(EffectAction.ActionPointsLoss, 77, FighterStat.ActionPoints, 4)]
    [InlineData(EffectAction.MovementPointsLoss, 79, FighterStat.MovementPoints, 4)]
    [InlineData(EffectAction.WakfuPointsLoss, 68, FighterStat.WakfuPoints, 2)]
    [InlineData(EffectAction.ArmorLoss, 2236, FighterStat.Armor, 2)]
    [InlineData(EffectAction.WakfuPointsGain, 67, FighterStat.WakfuPoints, 2)]
    public void A_reaction_can_change_the_amount_left_for_the_original_effect(int action, int eventId, FighterStat stat, int amount)
    {
        var (fight, me, _, rival) = Party();
        rival.Armor = rival.ActionPoints = rival.MovementPoints = rival.WakfuPoints = 3;
        var listener = Listen(eventId, (int)Moment.BeforeDoing) with { Listens = TriggerListener.Target, Times = new(1, 0) };
        var reaction = Does(action, EffectTargets.Caster, amount);
        new SpellRun(fight, Watch(listener, reaction)).Stand(rival);
        new SpellRun(fight, Spell(Does(action, Enemy, amount))).Go(me, rival.Cell);
        Assert.Equal(action == EffectAction.WakfuPointsGain ? 6 : 0, rival.Gauge(stat).Now);
    }

    [Theory]
    [InlineData(Moment.BeforeWorkingOut, EffectAction.SetHealth)]
    [InlineData(Moment.BeforeDoing, EffectAction.SetHealth)]
    [InlineData(Moment.BeforeWorkingOut, EffectAction.ArmorGain)]
    [InlineData(Moment.BeforeDoing, EffectAction.ArmorGain)]
    public void A_lethal_reaction_cancels_the_pending_effect_and_its_success_events(Moment moment, int action)
    {
        var (fight, me, _, rival) = Party();
        const int signal = 9001;
        var incoming = Does(action, Enemy, 15) with
        {
            Triggers = [.. Enumerable.Range(0, 7).Select(i => i == 6 ? new[] { signal } : Array.Empty<int>())],
        };
        var interrupt = Listen(signal, (int)moment) with { Listens = TriggerListener.Target };
        new SpellRun(fight, Watch(interrupt, Does(EffectAction.KnockOut, EffectTargets.Caster))).Stand(rival);
        var follow = Listen(signal, (int)Moment.AfterDoing) with { Times = new(1, 0) };
        new SpellRun(fight, Watch(follow, Self)).Stand(me);
        new SpellRun(fight, Spell(incoming)).Go(me, rival.Cell);
        Assert.Equal((0, 0, 100), (rival.Health, rival.Armor, me.Health));
        Assert.Single(me.Lasting);
        Assert.Equal(20, fight.Rise(me, rival, Does(EffectAction.Raise, Enemy), 20));
        new SpellRun(fight, Spell(incoming)).Go(me, rival.Cell);
        Assert.Equal(97, me.Health);
    }

    [Theory]
    [InlineData(Moment.BeforeWorkingOut, 50)]
    [InlineData(Moment.BeforeDoing, 90)]
    public void Redirecting_before_calculation_uses_the_new_recipients_armour(Moment moment, int left)
    {
        var (fight, me, first, guard) = Met(Spell(), (1, 0), (2, 0));
        first.Armor = 20;
        guard.Armor = 100;
        var redirect = Does(EffectAction.Redirect, EffectTargets.InArea, 100) with
        {
            Triggers = [.. Enumerable.Range(0, 7).Select(i => i == (int)moment ? new[] { 2236 } : Array.Empty<int>())],
            Turns = new(3, 0),
        };
        new SpellRun(fight, Spell(redirect)).Go(guard, first.Cell);
        new SpellRun(fight, Spell(Does(EffectAction.ArmorLoss, Enemy, 50, 1))).Go(me, first.Cell);
        Assert.Equal((20, left), (first.Armor, guard.Armor));
    }

    [Fact]
    public void The_last_moment_sees_all_targets_after_an_area_strike()
    {
        var (fight, me, left, right) = Met(Spell(), (1, 0), (2, 0));
        var end = Listen(FightEvent.Damage, 4) with
        {
            Listens = TriggerListener.Caster, Times = new(1, 0), HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        var strike = Hit with { Area = AreaShape.Circle, AreaSize = [3] };
        var remove = Does(EffectAction.KnockOut, EffectTargets.Caster);
        new SpellRun(fight, Watch(end, remove)).Stand(me);
        new SpellRun(fight, Spell(strike)).Go(me, left.Cell);
        Assert.Equal((95, 95), (left.Health, right.Health));
        Assert.False(me.Alive);
    }

    [Fact]
    public void An_applied_state_and_the_state_that_granted_it_have_distinct_ids()
    {
        var (fight, me, _, _) = Party();
        var wait = Listen(2226, 3) with { Criterion = "GetTriggeringApplyStateStateId() == 31 and GetTriggeringContainerStateId() == 30" };
        new SpellRun(fight, Watch(wait, Self)).Stand(me);
        SpellEffect Put(int id) => Does(EffectAction.PutState, EffectTargets.Caster, id, 1, -1);
        var apply = Spell(Put(30)) with
        {
            StateOf = id => new SpellState(id, 1) { Turns = new(-1, 0), Effects = id == 30 ? [4] : [] },
            EffectOf = _ => Put(31),
        };
        new SpellRun(fight, apply).Go(me, me.Cell);
        Assert.NotNull(me.InState(31));
        Assert.Equal(97, me.Health);
    }

    [Fact]
    public void A_successful_call_notifies_the_summoner_once_and_an_occupied_cell_does_not()
    {
        var (fight, me, _, rival) = Party();
        var arrived = Listen(2130, 3) with { Listens = TriggerListener.Caster, Criterion = "GetTriggeringEffectTargetBreedId() == 12" };
        new SpellRun(fight, Watch(arrived, Self)).Stand(me);
        var call = Does(EffectAction.Summon, EffectTargets.InArea, 12);
        var pet = new Challenger(-8, ActorKind.Monster, 12, 1, default) { Health = 10 };
        Assert.Null(fight.Summon(me, call, pet, rival.Cell, me.Team, null));
        Assert.Equal(100, me.Health);
        Assert.NotNull(fight.Summon(me, call, pet, new Cell(1, 0, 0), me.Team, null));
        Assert.Equal(97, me.Health);
    }

    [Theory]
    [InlineData(0, 100, 6)]
    [InlineData(1, 97, 4)]
    public void Only_paid_nested_casts_notify_cost_listeners(int pays, int hp, int ap)
    {
        var (fight, me, _, rival) = Party();
        var paid = Listen(2234, 3) with { Listens = TriggerListener.Caster };
        new SpellRun(fight, Watch(paid, Self)).Stand(me);
        var call = Spell(Does(EffectAction.CastSpell, Enemy, 4, 0, pays)) with { SpellOf = (_, _) => Spell(Hit) };
        new SpellRun(fight, call).Go(me, rival.Cell);
        Assert.Equal((hp, ap, 95), (me.Health, me.ActionPoints, rival.Health));
    }

    [Fact]
    public void A_caster_killed_before_execution_cannot_complete_its_attack()
    {
        var (fight, me, _, rival) = Party();
        new SpellRun(fight, Watch(Listen(FightEvent.BeforeCast), Does(EffectAction.Kill, EffectTargets.Caster))).Stand(me);
        Assert.True(fight.Cast(me, Spell(Hit), rival.Cell));
        Assert.False(me.Alive);
        Assert.Equal(100, rival.Health);
        Assert.Null(fight.Casting);
    }

    [Fact]
    public void A_reaction_at_death_cannot_overwrite_the_block_on_the_original_hit()
    {
        var (fight, me, left, _) = Met(Spell(), (1, 0), (2, 0), stat => stat == FighterStat.Block ? 100 : 0);
        var rebound = Listen(FightEvent.Death) with { Listens = TriggerListener.Target, HitsWhenSetOff = TriggerRole.OutsideCaster };
        new SpellRun(fight, Watch(rebound, Hit with { Marks = [(int)EffectMark.CannotBeBlocked] })).Stand(left);
        var blocked = Listen(FightEvent.Damage, 3) with { Listens = TriggerListener.Caster, Criterion = "IsTriggeringEffectBlocked()" };
        new SpellRun(fight, Watch(blocked, Self)).Stand(me);
        left.Hurt(99);
        new SpellRun(fight, Spell(Hit)).Go(me, left.Cell);
        Assert.False(left.Alive);
        Assert.Equal(92, me.Health);
    }
}
