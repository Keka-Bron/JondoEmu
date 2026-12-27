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
    [InlineData(Enter, 93)]
    [InlineData(Leave, 93)]
    [InlineData(Stop, 100)]
    public void Forced_movement_distinguishes_entering_leaving_and_stopping(int moment, int hp)
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = First;
        Put(fight, me, Second, Trap(moment), Hit);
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
        Put(fight, me, Here, Trap(Enter) with { Shape = AreaShape.Cross, Size = [1] }, Hit, me);
        Assert.True(fight.Walk(me, [Here, First, Second]));
        Assert.Equal(93, enemy.Health);
        Assert.Empty(fight.Zones);
    }

    [Fact]
    public void A_second_push_from_a_trap_replaces_the_original_destination()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = First;
        Put(fight, me, Second, Trap(Enter), Does(EffectAction.Push, Enemy, 1));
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
