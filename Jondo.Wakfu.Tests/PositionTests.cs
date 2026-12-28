using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class PositionTests
{
    private static readonly SpellEffect Hit = Does(EffectKind.FireDamage, Enemy, 5);
    private static void Give(Fighter who, int property) =>
        who.Lasting.Add(new Lasting(1, Does(EffectAction.Property, Enemy), who, who, -1) { Value = property });

    [Fact]
    public void Neither_bad_altitude_nor_missing_ground_is_a_landing_cell()
    {
        var (fight, me, _, _) = Party();
        var jump = Spell(Does(EffectAction.TeleportCaster, EffectTargets.InArea)) with { MaxRange = 20 };
        foreach (var cell in new[] { new Cell(12, 0, 0), new Cell(1, 0, 1) })
        {
            Assert.False(fight.IsFree(cell));
            Assert.False(fight.Cast(me, jump, cell));
            fight.Teleport(me, me, cell, Hit);
        }
        Assert.Equal((new Cell(0, 0, 0), 6), (me.Cell, me.ActionPoints));
    }

    [Fact]
    public void Action_restrictions_apply_to_direct_orders_and_are_lifted_when_they_expire()
    {
        var (fight, me, _, enemy) = Party();
        Give(me, FightProperty.CannotCast);
        Give(me, FightProperty.DoesNotMove);
        Assert.False(fight.Cast(me, Spell(Hit), enemy.Cell));
        Assert.False(fight.Walk(me, [me.Cell, new Cell(1, 0, 0)]));
        Assert.Equal((6, 3), (me.ActionPoints, me.MovementPoints));
        me.Lasting.Clear();
        Assert.True(fight.Walk(me, [me.Cell, new Cell(1, 0, 0)]));
        Assert.True(fight.Cast(me, Spell(Hit), enemy.Cell));
    }

    [Theory]
    [InlineData(FightProperty.Lame, 1, 1)]              // 3 points are only enough for one step
    [InlineData(FightProperty.GreatStrides, 6, 0)]
    public void Walking_costs_the_lame_twice_and_great_strides_half(int property, int steps, int left)
    {
        var (fight, me, ally, enemy) = Party();
        enemy.Cell = new Cell(11, 0, 0);
        ally.Cell = new Cell(10, 0, 0);
        Give(me, property);
        Assert.True(fight.Walk(me, [me.Cell, .. Enumerable.Range(0, 6).Select(x => new Cell(x, 1, 0))]));
        Assert.Equal((steps, left), (me.Cell.X + me.Cell.Y, me.MovementPoints));
    }

    /// <summary>What the client calls a character is anybody who fights, monsters too: many spells ask for one.</summary>
    [Theory]
    [InlineData(ActorKind.Monster)]
    [InlineData(ActorKind.Player)]
    public void A_pandawa_takes_up_a_monster_as_it_does_a_player(int kind)
    {
        if (MapTests.Client is not { } folder)
            return;
        const int karcham = 6847;
        var (fight, me, _, enemy) = Party();
        (enemy.Who, enemy.Cell) = (enemy.Who with { Kind = kind }, new Cell(1, 0, 0));
        FightSpell[] spells = [.. new FightSpells(new SpellBook(folder), Monster.All(folder)).Of([karcham], 100)];
        Assert.True(fight.Cast(me, spells.Single(each => each.Id == karcham), enemy.Cell));
        Assert.Equal(enemy, me.Carries);
        Assert.Equal(me.Cell, enemy.Cell);
    }

    [Fact]
    public void A_revealed_opponent_locks_again_and_a_departed_one_does_not_block_sight()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = new Cell(1, 0, 0);
        enemy.Direction = 5;
        Give(enemy, FightProperty.Invisible);
        Assert.Equal((0, 0), fight.LossAt(me, me.Cell));
        Give(enemy, FightProperty.Revealed);
        Assert.NotEqual((0, 0), fight.LossAt(me, me.Cell));
        Assert.False(fight.Sees(me.Cell, new Cell(2, 0, 0)));
        enemy.Gone = true;
        Assert.Equal((0, 0), fight.LossAt(me, me.Cell));
        Assert.True(fight.Sees(me.Cell, new Cell(2, 0, 0)));
        Assert.True(fight.IsFree(enemy.Cell));
    }

    [Theory]
    [InlineData(FightProperty.Rooted)]
    [InlineData(FightProperty.Stabilized)]
    [InlineData(FightProperty.CannotBeMoved)]
    public void Forced_moves_respect_the_same_immunities(int property)
    {
        var (fight, me, _, enemy) = Party();
        Give(enemy, property);
        var original = enemy.Cell;
        fight.Swap(me, enemy, Hit);
        fight.Shove(me, enemy, 1, Hit);
        fight.Carry(me, enemy, Hit);
        fight.Teleport(me, enemy, new Cell(2, 0, 0), Hit);
        Assert.Null(enemy.CarriedBy);
        Assert.Equal(original, enemy.Cell);
        Assert.Equal(new Cell(0, 0, 0), me.Cell);
    }

    [Fact]
    public void A_gate_condition_uses_the_actual_route_and_blocked_exits_do_not_count()
    {
        var (fight, me, ally, foe) = Party();
        var shot = Spell(Hit) with { MaxRange = 2, Criterion = "UseGateEffect()" };
        foe.Cell = new Cell(7, 0, 0);
        var exit = new Cell(6, 0, 0);
        foreach (var cell in new[] { new Cell(1, 0, 0), exit })
            fight.Leave(new SpellRun(fight, shot), Hit, new GroundArea(1, "GATE") { Shape = AreaShape.Point }, me, cell, 1, 0, null, null);
        Assert.False(fight.CanCast(me, shot, me.Cell, new Cell(1, 0, 0)));
        Give(me, FightProperty.CannotUseGates);
        Assert.False(fight.CanCast(me, shot, me.Cell, foe.Cell));
        me.Lasting.Clear();
        ally.Cell = exit;
        Assert.False(fight.CanCast(me, shot, me.Cell, foe.Cell));
        ally.Cell = new Cell(0, 2, 0);
        Assert.True(fight.Cast(me, shot, foe.Cell));
        Assert.Equal(95, foe.Health);
        Assert.Null(fight.CastFrom);
    }

    [Theory]
    [InlineData(10001, 7, 93, 2, 1)]
    [InlineData(10008, 7, 100, 2, 1)]
    [InlineData(10001, 200, 0, 1, 2)]
    public void Walking_across_a_trap_resolves_entry_before_the_next_step(int trigger, int damage, int hp, int x, int mp)
    {
        var (fight, me, _, enemy) = Party();
        enemy.Cell = new Cell(7, 0, 0);
        var trap = new GroundArea(1, "TRAP") { Shape = AreaShape.Point, Times = 1, SetOffBy = [trigger], Effects = [1] };
        var strike = Does(EffectKind.FireDamage, Enemy, damage);
        var spell = Spell(Hit) with { EffectOf = _ => strike };
        fight.Leave(new SpellRun(fight, spell), Hit, trap, enemy, new Cell(1, 0, 0), 1, 0, null, null);
        me.Direction = 1;
        Assert.True(fight.Walk(me, [me.Cell, new Cell(1, 0, 0), new Cell(2, 0, 0)]));
        Assert.Equal((hp, x, mp), (me.Health, me.Cell.X, me.MovementPoints));
    }
}
