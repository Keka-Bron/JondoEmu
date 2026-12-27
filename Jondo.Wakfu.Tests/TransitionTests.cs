using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

using static Jondo.Wakfu.Tests.RoundEncounterTests;

namespace Jondo.Wakfu.Tests;

public sealed class TransitionTests
{
    private static readonly SpellEffect Mark = Does(EffectAction.PutState, Enemy, 7, 1, -1);
    private static readonly SpellEffect Hit = Does(EffectKind.FireDamage, EffectTargets.Caster, 5);
    private static readonly SpellState Stage = new(7, 3) { Turns = new(-1, 0), Cumulative = true };
    private static FightSpell Apply(int n) => Spell(Does(EffectAction.PutState, Enemy, 7, n, -1)) with { StateOf = _ => Stage };

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Refused_marks_do_not_spend_a_phase_transition(int moment)
    {
        var (fight, me, _, enemy) = Party();
        new SpellRun(fight, Watch(Listen(2226, moment) with { Times = new(1, 0) }, Hit)).Stand(me);
        var guard = new Lasting(1, Mark, enemy, enemy, -1) { State = new SpellState(2, 1) { Immunities = [7] } };
        enemy.Lasting.Add(guard);
        new SpellRun(fight, Apply(1)).Go(me, enemy.Cell);
        Assert.Equal(100, me.Health);
        Assert.Single(me.Lasting);
        fight.TakeAway(guard);
        new SpellRun(fight, Apply(1)).Go(me, enemy.Cell);
        Assert.Equal(95, me.Health);
        Assert.Empty(me.Lasting);
    }

    [Fact]
    public void Only_the_actual_capped_level_reaches_phase_listeners()
    {
        var (fight, me, _, enemy) = Party();
        new SpellRun(fight, Apply(2)).Go(me, enemy.Cell);
        var wait = Listen(2226, 3) with { Criterion = "GetTriggeringEffectValue() == 3" };
        new SpellRun(fight, Watch(wait, Hit)).Stand(me);
        new SpellRun(fight, Apply(2)).Go(me, enemy.Cell);
        Assert.Equal(3, enemy.InState(7)!.Level);
        Assert.Equal(95, me.Health);
        new SpellRun(fight, Apply(2)).Go(me, enemy.Cell);
        Assert.Equal(95, me.Health);
    }

    [Fact]
    public void Losing_a_level_is_distinct_from_removing_a_missing_state()
    {
        var (fight, me, _, enemy) = Party();
        var wait = Listen(2225, 3);
        new SpellRun(fight, Watch(wait, Hit)).Stand(me);
        var strip = new SpellRun(fight, Spell(Does(EffectAction.TakeState, Enemy, 7, 1)));
        strip.Go(me, enemy.Cell);
        Assert.Equal(100, me.Health);
        new SpellRun(fight, Apply(2)).Go(me, enemy.Cell);
        strip.Go(me, enemy.Cell);
        Assert.Equal(1, enemy.InState(7)!.Level);
        strip.Go(me, enemy.Cell);
        Assert.Null(enemy.InState(7));
        strip.Go(me, enemy.Cell);
        Assert.Equal(90, me.Health);
    }

    [Theory]
    [InlineData(2, 75)]
    [InlineData(3, 25)]
    public void High_health_phase_ratios_use_the_same_scale_as_ordinary_health(int mode, short expected)
    {
        var (fight, me, _, enemy) = Party();
        enemy.SetHealth(100_000_000, true);
        enemy.SetHealth(75_000_000, false);
        var byHealth = Does(EffectAction.GroupByHealth, Enemy, 0, 0, 1, 0, 0, 0, 1, 0, 0, 1, mode);
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { MinLevel = expected, MaxLevel = expected };
        var run = new SpellRun(fight, Spell(byHealth) with { Inside = _ => [hit] });
        Assert.True(run.CanAffect(me, enemy));
        run.Go(me, enemy.Cell);
        Assert.Equal(74_999_995, enemy.Health);
    }
}
