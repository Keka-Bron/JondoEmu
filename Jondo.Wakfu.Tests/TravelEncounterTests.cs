using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;
using static Jondo.Wakfu.Tests.RoundEncounterTests;

namespace Jondo.Wakfu.Tests;

public sealed class TravelEncounterTests
{
    private const int Enter = 10001, Leave = 10002, Stop = 10008;
    private static readonly SpellEffect Hit = Does(EffectKind.FireDamage, Enemy, 7);
    private static readonly Cell Here = new(0, 0, 0), First = new(1, 0, 0), Second = new(2, 0, 0), Last = new(3, 0, 0);

    private static void Put(Fight fight, Fighter caster, Cell at, GroundArea area, SpellEffect child, Fighter? carrier = null)
    {
        var spell = Spell() with { EffectOf = _ => child };
        fight.Leave(new SpellRun(fight, spell), Does(EffectAction.LeaveOnGround, EffectTargets.InArea),
            area with { Effects = [3] }, caster, at, 1, 0, null, null, carrier);
    }

    private static GroundArea Trap(int moment) => new(4, "TRAP") { Shape = AreaShape.Point, SetOffBy = [moment], Times = 1 };

    [Theory]
    [InlineData(EffectAction.Push, 187)]
    [InlineData(EffectAction.Pull, 188)]
    [InlineData(EffectAction.Swap, 184)]
    [InlineData(EffectAction.TeleportTarget, 198)]
    [InlineData(EffectAction.Carry, 2224)]
    public void Forced_movement_spends_a_landing_reaction_only_after_the_target_moves(int action, int signal)
    {
        var (fight, me, ally, enemy) = Party();
        var root = Does(EffectAction.Property, Enemy, FightProperty.Rooted) with { Turns = new(1, 0) };
        new SpellRun(fight, Spell(root)).Go(me, enemy.Cell);
        const int extra = 9001;
        var move = Does(action, EffectTargets.Enemies, 1) with
        {
            Triggers = [[], [], [], [], [], [], [signal, extra]],
        };
        var run = new SpellRun(fight, Spell(move));
        var after = Listen(signal, (int)Moment.AfterDoing) with { Times = new(1, 0) };
        var shield = Does(EffectAction.ArmorGain, EffectTargets.Caster, 3);
        new SpellRun(fight, Watch(after, shield)).Stand(me);
        new SpellRun(fight, Watch(Listen(signal, (int)Moment.BeforeDoing), shield)).Stand(ally);
        new SpellRun(fight, Watch(Listen(extra, (int)Moment.AfterAll), shield)).Stand(enemy);

        run.Go(me, Second);
        Assert.Equal((Last, 0, 3, 3), (enemy.Cell, me.Armor, ally.Armor, enemy.Armor));
        Assert.Contains(me.Lasting, item => item.Effect == after);
        fight.NewRound();
        fight.NewRound();                                // until its next turn starts
        fight.Age(enemy, starting: true);
        run.Go(me, Second);
        Assert.NotEqual(Last, enemy.Cell);
        Assert.Equal((3, 6, 6), (me.Armor, ally.Armor, enemy.Armor));
        Assert.DoesNotContain(me.Lasting, item => item.Effect == after);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_a_marked_throw_signals_the_passenger_landing_on_a_fallback_cell(bool marked)
    {
        var (fight, me, ally, enemy) = Party();
        var landing = Listen(2158, (int)Moment.AfterDoing) with { Listens = TriggerListener.Target };
        var shield = Does(EffectAction.ArmorGain, EffectTargets.Caster, 3);
        foreach (var fighter in new[] { me, ally, enemy })
            new SpellRun(fight, Watch(landing, shield)).Stand(fighter);
        fight.Carry(me, ally, Does(EffectAction.Carry, EffectTargets.InArea));
        var toss = Does(EffectAction.Throw, EffectTargets.InArea) with
        {
            Triggers = [[], [], [], [], [], [], marked ? [2158] : []],
        };
        new SpellRun(fight, Spell(toss)).Go(me, enemy.Cell);
        Assert.Same(ally, me.Carries);
        Assert.Equal(0, ally.Armor);
        var around = toss with { Area = AreaShape.Cross, AreaSize = [1] };
        new SpellRun(fight, Spell(around)).Go(me, enemy.Cell);
        Assert.Null(ally.CarriedBy);
        Assert.Equal(1, Arena.Distance(ally.Cell, enemy.Cell));
        Assert.Equal((0, marked ? 3 : 0, 0), (me.Armor, ally.Armor, enemy.Armor));
    }

    [Fact]
    public void A_passenger_can_affect_itself_without_becoming_a_cell_occupant()
    {
        var (fight, me, ally, _) = Party();
        fight.Carry(me, ally, Does(EffectAction.Carry, EffectTargets.InArea));
        var point = Does(EffectAction.ArmorGain, EffectTargets.InArea, 2);
        var self = Does(EffectAction.ArmorGain, EffectTargets.Caster | EffectTargets.EvenHidden, 7);
        new SpellRun(fight, Spell(point, self)).Go(ally, me.Cell);
        Assert.Same(me, fight.StandingAt(me.Cell));
        Assert.Equal((2, 7), (me.Armor, ally.Armor));
    }

    [Fact]
    public void A_pending_throw_needs_both_a_passenger_and_a_free_destination()
    {
        var (fight, me, ally, enemy) = Party();
        var toss = Does(EffectAction.Throw, EffectTargets.Caster) with
        {
            Turns = new(-1, 0), Times = new(1, 0), Triggers = Listen(FightEvent.AfterCast).Triggers,
            Listens = TriggerListener.Caster, CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        new SpellRun(fight, Spell(toss)).Stand(me);
        Assert.True(fight.Cast(me, Spell(), First));
        Assert.Contains(me.Lasting, item => item.Effect == toss);
        fight.Carry(me, ally, Does(EffectAction.Carry, EffectTargets.InArea));
        Assert.True(fight.Cast(me, Spell(), enemy.Cell));
        Assert.Same(ally, me.Carries);
        Assert.Contains(me.Lasting, item => item.Effect == toss);
        Assert.True(fight.Cast(me, Spell(), Second));
        Assert.Equal(Second, ally.Cell);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == toss);
    }

    [Fact]
    public void A_pending_teleport_waits_for_a_free_destination()
    {
        var (fight, me, _, enemy) = Party();
        var wait = Listen(FightEvent.AfterCast);
        var move = Does(EffectAction.TeleportCaster, EffectTargets.Caster) with
        {
            Turns = new(-1, 0), Times = new(1, 0), Triggers = wait.Triggers, Listens = TriggerListener.Caster,
            CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        new SpellRun(fight, Spell(move)).Stand(me);
        Assert.True(fight.Cast(me, Spell(), enemy.Cell));
        Assert.Equal(Here, me.Cell);
        Assert.Contains(me.Lasting, item => item.Effect == move);
        Assert.True(fight.Cast(me, Spell(), Second));
        Assert.Equal(Second, me.Cell);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == move);
    }

    [Fact]
    public void An_obstacle_can_stop_a_push_before_or_after_the_first_step()
    {
        var (fight, me, ally, enemy) = Party();
        enemy.Cell = First;
        ally.Cell = Second;
        var push = new SpellRun(fight, Spell(Does(EffectAction.Push, Enemy, 3)));
        var shield = Does(EffectAction.ArmorGain, EffectTargets.Caster, 3);
        new SpellRun(fight, Watch(Listen(187, (int)Moment.AfterAll), shield)).Stand(me);
        push.Go(me, First);
        Assert.Equal((First, 0), (enemy.Cell, me.Armor));
        ally.Cell = Last;
        push.Go(me, First);
        Assert.Equal((Second, 3), (enemy.Cell, me.Armor));
    }

    [Theory]
    [InlineData(EffectAction.TeleportCaster, 197, 2)]
    [InlineData(EffectAction.Approach, 193, 1)]
    [InlineData(EffectAction.GoAway, 194, -1)]
    public void Cell_movement_signals_the_moving_caster_and_spell(int action, int signal, int x)
    {
        var (fight, me, ally, _) = Party();
        foreach (int moment in new[] { 1, 3, 4 })
        {
            var listen = Listen(signal, moment) with
            {
                Criterion = "IsActivatedBySpell(42) and GetTriggeringEffectCaster() == GetTriggeringEffectTarget()",
                HitsWhenSetOff = TriggerRole.OutsideTarget,
            };
            new SpellRun(fight, Watch(listen, Does(EffectAction.ArmorGain, EffectTargets.InArea, moment))).Stand(ally);
        }
        var move = Spell(Does(action, EffectTargets.InArea, 1)) with { Id = 42 };
        new SpellRun(fight, move).Go(me, Second);
        Assert.Equal((x, 8, 0), (me.Cell.X, me.Armor, ally.Armor));
    }

    [Theory]
    [InlineData(EffectAction.TeleportCaster, 197)]
    [InlineData(EffectAction.Approach, 193)]
    [InlineData(EffectAction.GoAway, 194)]
    public void A_blocked_move_does_not_consume_a_landing_reaction(int action, int signal)
    {
        var (fight, me, _, _) = Party();
        var listen = Listen(signal, 3) with { Times = new(1, 0) };
        new SpellRun(fight, Watch(listen, Does(EffectAction.ArmorGain, EffectTargets.Caster, 3))).Stand(me);
        var run = new SpellRun(fight, Spell(Does(action, EffectTargets.InArea, 1)));
        run.Go(me, Here);
        Assert.Equal((Here, 0), (me.Cell, me.Armor));
        run.Go(me, Second);
        Assert.Equal(3, me.Armor);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == listen);
    }

    [Theory]
    [InlineData(EffectAction.Approach, 193)]
    [InlineData(EffectAction.GoAway, 194)]
    public void Crossing_a_trap_in_two_segments_signals_one_move(int action, int signal)
    {
        var (fight, me, _, enemy) = Party();
        Put(fight, enemy, First, Trap(Enter), Hit);
        new SpellRun(fight, Watch(Listen(signal, 3), Does(EffectAction.ArmorGain, EffectTargets.Caster, 4))).Stand(me);
        bool approach = action == EffectAction.Approach;
        var spell = Spell(Does(action, EffectTargets.InArea, 2));
        new SpellRun(fight, spell).Go(me, approach ? Last : new Cell(-1, 0, 0));
        Assert.Equal((Second, 4), (me.Cell, me.Armor));
        Assert.True(me.Health < 100);
    }

    [Theory]
    [InlineData(Enter, 93)]
    [InlineData(Leave, 93)]
    [InlineData(Stop, 100)]
    public void Forced_movement_distinguishes_entering_leaving_and_stopping(int moment, int hp)
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = First;
        Put(fight, me, Second, Trap(moment) with { Kind = "GLYPH" }, Hit);  // a trap would act where it is, and not on who has left
        fight.Shove(me, enemy, 2, Does(EffectAction.Push, Enemy, 2));
        Assert.Equal((Last, hp, 3), (enemy.Cell, enemy.Health, enemy.MovementPoints));
    }

    [Theory]
    [InlineData(Enter)]
    [InlineData(Stop)]
    public void A_push_during_movement_payment_resolves_the_new_landing_once(int trigger)
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = new Cell(2, 3, 0);
        var landing = new Cell(2, -1, 0);
        Put(fight, enemy, landing, Trap(trigger) with { Times = 3 }, Hit);
        var payment = Listen(65, 3) with { HitsWhenSetOff = TriggerRole.OutsideTarget, Times = new(1, 0) };
        new SpellRun(fight, Watch(payment, Does(EffectAction.Push, Enemy, 1))).Stand(enemy);
        Assert.True(fight.Walk(me, [Here, First, Second]));
        Assert.Equal(landing, me.Cell);
        Assert.Equal(2, Assert.Single(fight.Zones).Times);
        Assert.Equal(1, me.MovementPoints);
    }

    [Theory]
    [InlineData(0, 2, 100)]
    [InlineData(8, 1, 93)]
    public void A_trap_that_exhausts_movement_turns_a_crossing_into_a_stop(int loss, int x, int hp)
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = new Cell(6, 0, 0);
        Put(fight, enemy, First, Trap(Enter), Does(EffectAction.MovementPointsLoss, Enemy, loss));
        Put(fight, enemy, First, Trap(Stop), Hit);
        Assert.True(fight.Walk(me, [Here, First, Second]));
        Assert.Equal((x, hp), (me.Cell.X, me.Health));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_interrupted_crossing_keeps_stop_cleanup_without_repeating_entry(bool ends)
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = new Cell(6, 0, 0);
        var area = Trap(Enter) with { Times = 3, SetOffBy = [Enter, Stop], EndedBy = ends ? [Stop] : [] };
        Put(fight, enemy, First, area, Does(EffectAction.MovementPointsLoss, Enemy, 8));
        Assert.True(fight.Walk(me, [Here, First, Second]));
        Assert.Equal(First, me.Cell);
        if (ends)
            Assert.Empty(fight.Zones);
        else
            Assert.Equal(2, Assert.Single(fight.Zones).Times);
    }

    [Theory]
    [InlineData(FightProperty.Stabilized)]
    [InlineData(FightProperty.Rooted)]
    [InlineData(FightProperty.CannotBeMoved)]
    public void An_interrupted_push_also_fires_the_stop_trap(int property)
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = First;
        var hold = Does(EffectAction.Property, Enemy, property) with { Turns = new(1, 0) };
        Put(fight, me, Second, Trap(Enter) with { Times = -1 }, hold);
        Put(fight, me, Second, Trap(Stop), Hit);
        fight.Shove(me, enemy, 3, Does(EffectAction.Push, Enemy, 3));
        Assert.True(enemy.Has(property));
        Assert.Equal(Second, enemy.Cell);
        Assert.True(enemy.Health < 100);
        Assert.Equal(-1, Assert.Single(fight.Zones).Times);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_carried_fighter_that_moves_itself_is_no_longer_attached(bool approach)
    {
        var (fight, me, ally, _) = Party();
        fight.Carry(me, ally, Does(EffectAction.Carry, EffectTargets.InArea));
        Assert.Same(me, ally.CarriedBy);
        if (approach)
            fight.Approach(ally, Second, 1, Does(EffectAction.Approach, EffectTargets.Caster, 1));
        else
            fight.GoAway(ally, new Cell(-1, 0, 0), 1, Does(EffectAction.GoAway, EffectTargets.Caster, 1));
        Assert.Equal(First, ally.Cell);
        Assert.Null(ally.CarriedBy);
        Assert.Null(me.Carries);
        Assert.Same(ally, fight.StandingAt(First));
    }

    [Fact]
    public void When_payment_kills_the_carrier_the_passenger_lands_on_the_paid_cell()
    {
        var (fight, me, ally, enemy) = Party();
        fight.Carry(me, ally, Does(EffectAction.Carry, EffectTargets.InArea));
        Put(fight, enemy, First, Trap(Stop) with { Times = 2 }, Hit);
        var paid = Listen(65, 3) with { Listens = TriggerListener.Caster };
        new SpellRun(fight, Watch(paid, Does(EffectAction.Kill, EffectTargets.Caster))).Stand(me);
        Assert.True(fight.Walk(me, [Here, First]));
        Assert.False(me.Alive);
        Assert.Null(ally.CarriedBy);
        Assert.Same(ally, fight.StandingAt(First));
        Assert.True(fight.IsFree(Here));
        Assert.True(ally.Health < 100);
        Assert.Equal(1, Assert.Single(fight.Zones).Times);
    }

    [Fact]
    public void A_blocked_approach_keeps_the_passenger_on_its_carrier()
    {
        var (fight, me, ally, enemy) = Party();
        enemy.Cell = First;
        fight.Carry(me, ally, Does(EffectAction.Carry, EffectTargets.InArea));
        fight.Approach(ally, Second, 1, Does(EffectAction.Approach, EffectTargets.Caster, 1));
        Assert.Equal(Here, ally.Cell);
        Assert.Same(me, ally.CarriedBy);
        Assert.Same(ally, me.Carries);
    }

    [Fact]
    public void A_lethal_trap_ends_a_push_at_the_crossing_cell()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = First;
        Put(fight, me, Second, Trap(Enter), Does(EffectKind.FireDamage, Enemy, 500));
        fight.Shove(me, enemy, 4, Does(EffectAction.Push, Enemy, 4));
        Assert.Equal((Second, 0), (enemy.Cell, enemy.Health));
        Assert.Empty(fight.Zones);
    }

    [Fact]
    public void An_exit_can_end_a_zone_even_without_an_exit_attack()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = First;
        Put(fight, me, Second, Trap(Enter) with { Times = -1, EndedBy = [Leave] }, Hit);
        Assert.True(fight.Walk(enemy, [First, Second, Last]));
        Assert.Empty(fight.Zones);
        Assert.Equal(91, enemy.Health);  // the walker faces away from the caster
    }

    [Fact]
    public void A_moving_aura_reaches_side_targets_between_the_ends_of_a_walk()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = new Cell(1, 1, 0);
        enemy.Direction = 7;
        Put(fight, me, Here, Trap(Enter) with { Kind = "AURA", Shape = AreaShape.Cross, Size = [1] }, Hit, me);
        Assert.True(fight.Walk(me, [Here, First, Second]));
        Assert.Equal(93, enemy.Health);
        Assert.Empty(fight.Zones);
    }

    [Fact]
    public void A_second_push_from_a_trap_replaces_the_original_destination()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = First;
        Put(fight, me, Second, Trap(Enter) with { Kind = "AURA" }, Does(EffectAction.Push, Enemy, 1)); // from whoever has put it
        fight.Shove(me, enemy, 6, Does(EffectAction.Push, Enemy, 6));
        Assert.Equal(Last, enemy.Cell);
        Assert.Empty(fight.Zones);
    }

    [Fact]
    public void A_departed_fighter_does_not_consume_a_trap_placed_beneath_it()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Gone = true;
        Put(fight, me, enemy.Cell, Trap(10006), Hit);
        Assert.Equal(1, Assert.Single(fight.Zones).Times);
        Assert.Equal(100, enemy.Health);
    }
}
