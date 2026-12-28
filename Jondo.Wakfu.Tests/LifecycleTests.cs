using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class LifecycleTests
{
    private static readonly SpellEffect Hit = Does(EffectKind.FireDamage, Enemy, 5);

    [Fact]
    public void A_chain_of_spells_that_cast_one_another_comes_to_an_end()
    {
        int lookups = 0;
        var invoke = Does(EffectAction.CastSpell, Enemy, 7, 0, 0);
        FightSpell Next() => Spell(invoke) with
        {
            SpellOf = (_, _) => ++lookups < 40 ? Next() : null,
        };
        var (fight, me, _, enemy) = Party();
        new SpellRun(fight, Next()).Go(me, enemy.Cell);
        Assert.Equal(5, lookups);                         // four of them, and the one that is not cast
        Assert.Equal(6, me.ActionPoints);
    }

    [Fact]
    public void A_replaceable_state_cannot_reenter_itself_while_applying_its_effects()
    {
        int visits = 0;
        var enter = Does(EffectAction.PutState, Enemy, 17, 1, -1);
        var state = new SpellState(17, 1) { Turns = new(-1, 0), Replaceable = true, Effects = [1, 2] };
        var spell = Spell(enter) with
        {
            StateOf = _ => state, EffectOf = id => id == 2 ? Hit : ++visits < 20 ? enter : null,
        };
        var (fight, me, _, enemy) = Party(spell);
        Assert.True(fight.Cast(me, spell, enemy.Cell));
        Assert.Equal((1, 95), (visits, enemy.Health));
        Assert.Equal(1, enemy.InState(17)!.Level);
        Assert.True(fight.Cast(me, spell, enemy.Cell));
        Assert.Equal((2, 90), (visits, enemy.Health));
    }

    [Fact]
    public void A_state_that_invokes_a_second_spell_cannot_replace_itself_through_that_spell()
    {
        int visits = 0;
        var enter = Does(EffectAction.PutState, Enemy, 17, 1, -1);
        var invoke = Does(EffectAction.CastSpell, Enemy, 7, 0, 0);
        var state = new SpellState(17, 1) { Turns = new(-1, 0), Replaceable = true, Effects = [1, 2] };
        FightSpell Next() => Spell(enter) with
        {
            StateOf = _ => state, EffectOf = id => id == 1 ? invoke : Hit,
            SpellOf = (_, _) => ++visits < 12 ? Next() : null,
        };
        var (fight, me, _, enemy) = Party();
        new SpellRun(fight, Next()).Go(me, enemy.Cell);
        Assert.Equal((1, 95), (visits, enemy.Health));
        new SpellRun(fight, Next()).Go(me, enemy.Cell);
        Assert.Equal((2, 90), (visits, enemy.Health));
    }

    [Fact]
    public void A_self_incrementing_state_has_a_finite_stack_even_with_a_high_level_cap()
    {
        var enter = Does(EffectAction.PutState, Enemy, 19, 1, -1);
        var state = new SpellState(19, 20) { Turns = new(-1, 0), Cumulative = true, Effects = [1] };
        var spell = Spell(enter) with { StateOf = _ => state, EffectOf = _ => enter };
        var (fight, me, _, enemy) = Party();
        new SpellRun(fight, spell).Go(me, enemy.Cell);
        Assert.Equal(8, enemy.InState(19)!.Level);
        new SpellRun(fight, spell).Go(me, enemy.Cell);
        Assert.Equal(16, enemy.InState(19)!.Level);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 20)]
    public void The_resurrection_rule_reported_on_death_survives_effect_cleanup(bool forbidden, int health)
    {
        var (fight, me, _, player) = Party();
        if (forbidden)
            fight.Stay(new Lasting(1, Does(EffectAction.Property, Enemy), me, player, 2) { Value = FightProperty.CannotBeRaised });
        fight.Kill(me, player, Hit);
        Assert.Empty(player.Lasting);
        Assert.Equal(health, fight.Rise(me, player, Does(EffectAction.Raise, Enemy), 20));
        Assert.Equal(health, player.Health);
    }

    /// <summary>Three rounds, as the client counts and shows; some states give more, or all there are.</summary>
    [Theory]
    [InlineData(0, 0, 3)]
    [InlineData(EffectAction.MoreRoundsDown, 2, 5)]
    [InlineData(EffectAction.FewestRoundsDown, 1, 0)]
    public void Who_lies_knocked_out_for_too_long_cannot_come_back(int action, int value, int rounds)
    {
        var (fight, me, _, player) = Party();
        if (action != 0)
            new SpellRun(fight, Spell(Does(action, Enemy, value) with { Turns = new(-1, 0) })).Go(me, player.Cell);
        fight.Kill(me, player, Hit);
        for (int round = 1; round < Math.Max(rounds, 9); round++)
        {
            fight.NewRound();
            Assert.Equal(rounds > 0 && round >= rounds, fight.IsOutOfPlay(player));
        }

        Assert.Equal(rounds > 0 ? 0 : 20, fight.Rise(me, player, Does(EffectAction.Raise, Enemy), 20));
    }

    [Fact]
    public void Who_is_killed_at_once_does_not_come_back()
    {
        var (fight, me, _, player) = Party();
        fight.Kill(me, player, Does(EffectAction.Kill, Enemy));
        Assert.True(fight.IsOutOfPlay(player));
    }

    [Theory]
    [InlineData(FightEvent.Death)]
    [InlineData(FightEvent.KnockedOut)]
    public void An_immediate_revival_does_not_duplicate_passives_or_restore_its_own_charge(int moment)
    {
        var (fight, me, _, player) = Party();
        var revive = RoundEncounterTests.Listen(moment) with
        {
            Action = EffectAction.Raise, Listens = TriggerListener.Target, Times = new(1, 0),
        };
        var listen = RoundEncounterTests.Listen(FightEvent.TurnStart) with { Id = 72 };
        var shield = Does(EffectAction.ArmorGain, EffectTargets.Caster, 5);
        player.Who = player.Who with { Passives = [Spell(revive), RoundEncounterTests.Watch(listen, shield)] };
        foreach (var passive in player.Who.Passives)
            new SpellRun(fight, passive).Stand(player);
        fight.Kill(me, player, Hit);
        Assert.True(player.Alive);
        fight.Raise(FightEvent.TurnStart, player);
        Assert.Equal(5, player.Armor);
        Assert.DoesNotContain(player.Lasting, item => item.Effect == revive);
        fight.Kill(me, player, Hit);
        Assert.False(player.Alive);
        Assert.Empty(player.Lasting);
        Assert.Equal(20, fight.Rise(me, player, revive, 20));
        Assert.Single(player.Lasting, item => item.Effect == listen);
        Assert.Single(player.Lasting, item => item.Effect == revive);
    }

    [Fact]
    public void A_successful_revival_spends_its_charge_even_if_a_passive_kills_the_fighter_again()
    {
        var (fight, me, _, player) = Party();
        var revive = RoundEncounterTests.Listen(FightEvent.TurnStart) with
        {
            Action = EffectAction.Raise, Times = new(1, 0), HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        new SpellRun(fight, Spell(revive)).Stand(me);
        fight.Kill(me, player, Hit);
        player.Who = player.Who with { Passives = [Spell(Does(EffectAction.Kill, EffectTargets.Caster))] };
        fight.Raise(FightEvent.TurnStart, me, player);
        Assert.False(player.Alive);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == revive);
    }

    [Fact]
    public void A_blocked_resurrection_keeps_its_charge_until_the_cell_is_free()
    {
        var (fight, me, blocker, player) = Party();
        var revive = RoundEncounterTests.Listen(FightEvent.TurnStart) with
        {
            Action = EffectAction.Raise, Times = new(1, 0), HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        new SpellRun(fight, Spell(revive)).Stand(me);
        fight.Kill(me, player, Hit);
        var before = blocker.Cell;
        blocker.Cell = player.Cell;
        fight.Raise(FightEvent.TurnStart, me, player);
        Assert.False(player.Alive);
        Assert.Contains(me.Lasting, item => item.Effect == revive);
        blocker.Cell = before;
        fight.Raise(FightEvent.TurnStart, me, player);
        Assert.True(player.Alive);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == revive);
    }

    [Fact]
    public void A_dead_owner_cannot_leave_an_unexpiring_timed_trap()
    {
        var (fight, me, _, enemy) = Party();
        var glyph = new GroundArea(12, "TRAP") { Shape = AreaShape.Point };
        var spell = Spell(Hit);
        fight.Leave(new SpellRun(fight, spell), Hit, glyph, me, new Cell(1, 0, 0), 1, 2, null, null);
        fight.Leave(new SpellRun(fight, spell), Hit, glyph, enemy, new Cell(2, 0, 0), 1, 2, null, null);
        fight.Kill(enemy, me, Hit);
        Assert.Same(enemy, Assert.Single(fight.Zones).Caster);
    }

    [Fact]
    public void Armour_follows_the_health_cap_and_negative_damage_cannot_add_armour()
    {
        var (fight, me, _, player) = Party();
        Assert.Equal(50, fight.Arm(me, player, Does(EffectAction.ArmorGain, Enemy, 80), 80));
        Assert.Equal(0, player.Hurt(-5));
        Assert.Equal(50, player.Armor);
        player.SetHealth(40, true);
        Assert.Equal((40, 20, 0), (player.Health, player.Armor, player.RoomForArmor));
    }

    [Fact]
    public void A_departed_player_does_not_count_or_take_damage_in_an_area()
    {
        var (fight, me, _, player) = Party();
        player.Gone = true;
        var nova = Spell(Hit with { Area = AreaShape.Circle, AreaSize = [5] });
        var questions = new FightQuestions(fight, me, player, player.Cell, nova, 1);
        Assert.False(Criterion.Holds("IsInPlay(\"target\")", questions.Answer));
        Assert.True(Criterion.Holds("GetEnnemyCountInRange(5, \"caster\") = 0", questions.Answer));
        new SpellRun(fight, nova).Go(me, me.Cell);
        Assert.Equal(100, player.Health);
    }
}
