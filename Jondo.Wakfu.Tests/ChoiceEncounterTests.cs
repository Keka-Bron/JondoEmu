using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class ChoiceEncounterTests
{
    private static readonly SpellEffect Hit = Does(EffectKind.FireDamage, Enemy, 5);

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void A_capped_group_only_predicts_the_recipients_selected_in_order(int cap, bool reachesSecond)
    {
        var (fight, me, first, second) = Party();
        first.Team = second.Team;
        first.Direction = second.Direction;
        first.Cell = new Cell(2, 0, 0);
        var group = Does(EffectAction.Group, Enemy) with { Area = AreaShape.Circle, AreaSize = [1], MostTargets = cap };
        var run = new SpellRun(fight, Spell(group) with { Inside = _ => [Hit] });
        Assert.True(run.CanAffect(me, first));
        Assert.Equal(reachesSecond, run.CanSelect(me, second, group));
        Assert.Equal(reachesSecond, run.CanAffect(me, second));
        run.Go(me, second.Cell);
        Assert.Equal((95, reachesSecond ? 95 : 100), (first.Health, second.Health));
    }

    [Fact]
    public void A_distance_draw_keeps_the_guaranteed_target_before_a_tie_at_the_limit()
    {
        var (fight, me, near, far) = Party();
        near.Team = far.Team;
        near.Cell = new Cell(1, 0, 0);
        var call = Does(EffectAction.Summon, EffectTargets.InArea, near.Who.Breed);
        var tied = fight.Summon(far, call, near.Who, new Cell(2, 1, 0), far.Team, null)!;
        var group = Does(EffectAction.GroupOnTargets, Enemy, 2, 1, 1, 1) with { Area = AreaShape.Circle, AreaSize = [4] };
        var run = new SpellRun(fight, Spell(group) with { Inside = _ => [Hit] });
        Assert.True(run.CanAffect(me, near));
        Assert.False(run.CanAffect(me, far));
        Assert.False(run.CanAffect(me, tied));
        run.Go(me, near.Cell);
        Assert.True(near.Health < 100);
        Assert.NotEqual(far.Health < 100, tied.Health < 100);
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, false)]
    [InlineData(0, 1, true)]
    [InlineData(0, 2, false)]
    public void A_distance_priority_is_applied_after_the_optional_shuffle(int shuffle, int order, bool nearest)
    {
        var (fight, me, first, second) = Party();
        first.Team = second.Team;
        first.Cell = new Cell(2, 0, 0);
        var group = Does(EffectAction.GroupOnTargets, Enemy, 1, 1, shuffle, order) with { Area = AreaShape.Circle, AreaSize = [2] };
        var run = new SpellRun(fight, Spell(group) with { Inside = _ => [Hit] });
        Assert.Equal(nearest, run.CanAffect(me, first));
        Assert.Equal(!nearest, run.CanAffect(me, second));
        Assert.Equal(Party().Fight.Next(int.MaxValue), fight.Next(int.MaxValue));
        run.Go(me, second.Cell);
        Assert.Equal(nearest, first.Health < 100);
        Assert.Equal(!nearest, second.Health < 100);
    }

    [Fact]
    public void A_random_subset_guarantees_no_specific_recipient_and_preview_preserves_the_draw()
    {
        var (fight, me, first, second) = Party();
        first.Team = second.Team;
        first.Direction = second.Direction;
        first.Cell = new Cell(2, 0, 0);
        var group = Does(EffectAction.GroupOnTargets, Enemy, 1) with { Area = AreaShape.Circle, AreaSize = [1] };
        var run = new SpellRun(fight, Spell(group) with { Inside = _ => [Hit] });
        Assert.False(run.CanAffect(me, first));
        Assert.False(run.CanAffect(me, second));
        Assert.Equal(Party().Fight.Next(int.MaxValue), fight.Next(int.MaxValue));
        run.Go(me, second.Cell);
        Assert.Equal(195, first.Health + second.Health);
        first.Cell = new Cell(0, 2, 0);
        Assert.True(run.CanAffect(me, second));
    }

    [Theory]
    [InlineData(false, -1, 4)]
    [InlineData(true, -1, 6)]
    [InlineData(false, 0, 6)]
    public void A_blocked_pull_is_useful_only_if_its_secondary_mark_can_land(bool immune, int turns, int remaining)
    {
        var group = Does(EffectAction.Group, Enemy);
        var pull = Does(EffectAction.Pull, EffectTargets.InArea, 2);
        var mark = Does(EffectAction.PutState, EffectTargets.InArea, 14, 1, -1);
        var spell = Spell(group) with
        {
            Inside = e => e == group ? [pull, mark] : [],
            StateOf = id => new SpellState(id, 1) { Turns = new(turns, 0), Replaceable = true },
        };
        var (fight, me, _, enemy) = Party(spell);
        enemy.Cell = new Cell(1, 0, 0);
        if (immune)
            enemy.Lasting.Add(new Lasting(1, mark, enemy, enemy, -1) { State = new SpellState(1, 1) { Immunities = [14] } });
        MonsterMind.Play(fight, me);
        Assert.Equal(remaining, me.ActionPoints);
        Assert.Equal(!immune && turns != 0, enemy.InState(14) != null);
        Assert.Equal(1, enemy.Cell.X);
    }

    [Theory]
    [InlineData(EffectAction.GroupByDistance, 3)]
    [InlineData(EffectAction.GroupByStat, 6)]
    [InlineData(EffectAction.GroupByHealth, 5)]
    [InlineData(EffectAction.GroupByLevel, 10)]
    public void Preview_and_execution_agree_on_the_eligible_branch(int action, int expected)
    {
        SpellEffect conditional = action switch
        {
            EffectAction.GroupByStat => Does(action, Enemy, 0, 0, 1, 0, 0, 0, (int)FighterStat.ActionPoints, 0, 1),
            EffectAction.GroupByHealth => Does(action, Enemy, 0, 0, 1, 0, 0, 0, 1, 0, 20),
            _ => Does(action, Enemy),
        };
        var (fight, me, _, enemy) = Party();
        foreach (int need in new[] { expected + 1, expected })
        {
            var hit = Hit with { MinLevel = (short)need, MaxLevel = (short)need };
            var spell = Spell(conditional) with { Inside = _ => [hit] };
            var run = new SpellRun(fight, spell);
            Assert.Equal(need == expected, run.CanAffect(me, enemy));
            run.Go(me, enemy.Cell);
        }
        Assert.Equal(95, enemy.Health);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(2, 90)]
    public void Zero_repeats_are_not_an_attack(int count, int hp)
    {
        var group = Does(EffectAction.GroupTimes, Enemy, count);
        var spell = Spell(group) with { Inside = _ => [Hit], PerTurn = 1 };
        var (fight, me, _, enemy) = Party(spell);
        MonsterMind.Play(fight, me);
        Assert.Equal((hp, count > 0 ? 4 : 6), (enemy.Health, me.ActionPoints));
    }

    [Theory]
    [InlineData(EffectAction.PutState, 3)]
    [InlineData(EffectAction.TakeState, 1)]
    public void Preview_tracks_cumulative_and_partial_state_changes_without_mutating_the_holder(int change, int need)
    {
        var update = Does(change, EffectTargets.Caster, 11, 1, -1);
        var check = Does(EffectAction.GroupByState, Enemy, 0, 0, 1, 0, 0, 0, 11, 1, 1, 0);
        var state = new SpellState(11, 3) { Turns = new(-1, 0), Cumulative = true };
        var spell = Spell(update, check) with
        {
            StateOf = _ => state, Inside = _ => [Hit with { MinLevel = (short)need, MaxLevel = (short)need }],
        };
        var (fight, me, _, enemy) = Party();
        me.Lasting.Add(new Lasting(1, update, me, me, -1) { State = state, Level = 2 });
        var run = new SpellRun(fight, spell);
        Assert.True(run.CanAffect(me, enemy));
        Assert.Equal(2, me.InState(11)!.Level);
        run.Go(me, enemy.Cell);
        Assert.Equal((need, 95), (me.InState(11)!.Level, enemy.Health));
    }

    [Fact]
    public void A_boss_can_step_to_a_control_range_instead_of_walking_into_its_dead_zone()
    {
        var spell = Spell(Does(EffectAction.ArmorLoss, Enemy, 10)) with { MinRange = 2, MaxRange = 2 };
        var (fight, me, _, enemy) = Party(spell);
        enemy.Armor = 10;
        MonsterMind.Play(fight, me);
        Assert.Equal((2, 0, 4), (Arena.Distance(me.Cell, enemy.Cell), enemy.Armor, me.ActionPoints));
    }
}
