using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Gobgobs;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;
using static Jondo.Wakfu.Tests.RoundEncounterTests;

namespace Jondo.Wakfu.Tests;

public sealed class ReinforcementTests
{
    private static readonly SpellEffect Call = Does(EffectAction.Summon, EffectTargets.InArea, 18);
    private static readonly SpellEffect Blow = Does(EffectKind.FireDamage, Enemy, 7);
    private static Challenger Who(long id, int x, params int[] properties) =>
        new(id, ActorKind.Monster, 18, 10, new Place(1, x, 0, 0)) { Health = 10, Properties = properties };

    [Theory]
    [InlineData(EffectAction.Summon)]
    [InlineData(EffectAction.SummonCaptive)]
    public void A_pending_call_waits_until_the_creature_can_enter(int action)
    {
        var (fight, me, _, enemy) = Party();
        using var store = new CharacterStore();
        var gobgob = store.Storage.Gobgobs.Of(1);
        gobgob.Add(18);
        me.Who = me.Who with { Gobgob = gobgob };
        var call = Does(action, EffectTargets.Caster, 18) with
        {
            Turns = new(-1, 0), Times = new(1, 0), Triggers = Listen(FightEvent.AfterCast).Triggers,
            Listens = TriggerListener.Caster, CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        new SpellRun(fight, Spell(call) with { SummonOf = (_, _) => Who(0, 0) }).Stand(me);
        Assert.True(fight.Cast(me, Spell(), enemy.Cell));
        Assert.Contains(me.Lasting, item => item.Effect == call);
        Assert.DoesNotContain(fight.Fighters, fighter => fighter.Summoner == me);
        var free = new Cell(1, 0, 0);
        Assert.True(fight.Cast(me, Spell(), free));
        Assert.Equal(free, Assert.Single(fight.Fighters, fighter => fighter.Summoner == me).Cell);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == call);
    }

    [Fact]
    public void A_call_from_a_state_reports_the_state_to_arrival_listeners()
    {
        var (fight, me, _, _) = Party();
        var listener = Listen(2130, 3) with
        {
            Listens = TriggerListener.Caster, Criterion = "GetTriggeringContainerType() == 3 && GetTriggeringContainerStateId() == 42",
        };
        new SpellRun(fight, Watch(listener, Does(EffectAction.ArmorGain, EffectTargets.Caster, 7))).Stand(me);
        var run = new SpellRun(fight, Spell(Call) with { SummonOf = (_, _) => Who(0, 0) });
        run.Go(me, new Cell(1, 0, 0));
        Assert.Equal(0, me.Armor);
        var source = new Lasting(1, Call, me, me, -1) { State = new SpellState(42, 1) };
        var pending = new Lasting(2, Call, me, me, -1) { Source = source };
        var cause = new Happening(new HashSet<int> { FightEvent.AfterCast }, me, me) { Aimed = (new Cell(2, 0, 0), null) };
        Assert.True(run.SetOff(pending, me, null, cause));
        Assert.Equal(7, me.Armor);
    }

    [Fact]
    public void Leaving_clears_the_occupied_slot_without_bypassing_its_recharge()
    {
        var (fight, me, _, _) = Party();
        var creature = new Captive(2, 18, "");
        var pet = fight.Summon(me, Call, Who(0, 1), new Cell(1, 0, 0), me.Team, null, captive: (2, 1, 1))!;
        Assert.False(fight.IsReady(me, creature));
        pet.Gone = true;
        Assert.True(fight.IsReady(me, creature));
        me.CameBack[2] = fight.Round;
        Assert.False(fight.IsReady(me, creature));
    }

    [Fact]
    public void A_departed_creature_is_not_killed_again_with_its_master()
    {
        var (fight, me, _, enemy) = Party();
        var pet = fight.Summon(me, Call, Who(0, 1), new Cell(1, 0, 0), me.Team, null, captive: (2, 1, 1))!;
        pet.Gone = true;
        fight.Kill(enemy, me, Blow);
        Assert.True(pet.Alive);
        Assert.Empty(me.CameBack);
    }

    [Fact]
    public void A_summoned_creature_receives_its_own_passives_once()
    {
        var (fight, me, _, _) = Party();
        var ward = Spell(Does(EffectAction.ArmorGain, EffectTargets.Caster, 9));
        var pet = Who(0, 0) with { Passives = [ward] };
        var summoned = fight.Summon(me, Call, pet, new Cell(1, 0, 0), me.Team, null);
        Assert.NotNull(summoned);
        Assert.Equal((9, 0), (summoned.Armor, me.Armor));
        Assert.Same(me, summoned.Summoner);
        Assert.Contains(summoned, fight.Order);
    }

    [Fact]
    public void An_immobile_object_can_supply_a_passive_without_entering_the_timeline()
    {
        var (fight, me, ally, _) = Party();
        var ward = Spell(Does(EffectAction.ArmorGain, EffectTargets.InArea | EffectTargets.Allies, 9)
            with { Area = AreaShape.Cross, AreaSize = [1] });
        var pet = Who(0, 0, FightProperty.HasNoTurns) with { Passives = [ward] };
        var summon = fight.Summon(me, Call, pet, new Cell(0, 1, 0), me.Team, null);
        Assert.NotNull(summon);
        Assert.DoesNotContain(summon, fight.Order);
        Assert.Equal((9, 9), (me.Armor, ally.Armor));
    }

    [Fact]
    public void A_fallen_summoner_releases_its_dependants_and_what_counts_its_turns_goes_on()
    {
        var (fight, me, ally, enemy) = Party();
        var child = fight.Summon(me, Call, Who(0, 1), new Cell(1, 0, 0), me.Team, null)!;
        var grandchild = fight.Summon(child, Call, Who(0, 2), new Cell(2, 0, 0), me.Team, null)!;
        var source = fight.Stay(new Lasting(1, Call, me, me, -1) { State = new SpellState(1, 1) });
        fight.Stay(new Lasting(2, Blow, me, ally, -1) { Source = source });
        var timed = fight.Stay(new Lasting(3, Blow, me, enemy, 2) { Clock = me });
        var independent = fight.Stay(new Lasting(4, Blow, me, enemy, 2));
        fight.Kill(enemy, me, Blow);
        Assert.False(child.Alive || grandchild.Alive);
        Assert.Empty(ally.Lasting);
        Assert.Equal([timed, independent], enemy.Lasting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_original_team_returns_whichever_control_effect_expires_first(bool oldestFirst)
    {
        var (fight, me, _, enemy) = Party();
        var control = Does(EffectAction.ChangeSide, Enemy);
        fight.ChangeSide(me, enemy, control, 0, 1, null);
        fight.ChangeSide(me, enemy, control, 0, 2, null);
        fight.TakeAway(enemy.Lasting[oldestFirst ? 0 : 1]);
        Assert.Equal(0, enemy.Team);
        fight.TakeAway(Assert.Single(enemy.Lasting));
        Assert.Equal(1, enemy.Team);
    }

    [Fact]
    public void Death_under_overlapping_control_preserves_the_original_side()
    {
        var (fight, me, _, enemy) = Party();
        var control = Does(EffectAction.ChangeSide, Enemy);
        fight.ChangeSide(me, enemy, control, 0, 1, null);
        fight.ChangeSide(me, enemy, control, 0, 2, null);
        fight.Kill(me, enemy, Blow);
        Assert.Equal(1, enemy.Team);
    }

    [Fact]
    public async Task Two_sides_of_turnless_objects_do_not_award_a_victory()
    {
        var clock = new HandClock();
        var done = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null),
            [Who(-1, 0, FightProperty.HasNoTurns)], [Who(-2, 2, FightProperty.HasNoTurns)], clock,
            result => { done.TrySetResult(result); return Task.CompletedTask; });
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        var result = await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(result.Winners);
        Assert.Equal(2, result.Losers.Count);
    }

    [Fact]
    public async Task An_opening_kill_can_start_a_wave_before_anyone_plays()
    {
        var clock = new HandClock();
        var done = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var opening = Spell(Blow with { Area = AreaShape.Circle, AreaSize = [9] });
        var one = Who(-1, 0) with { Passives = [opening], Spells = [Spell(Blow) with { Cost = 1, Power = 7 }], ActionPoints = 2 };
        var fight = new Fight(1, new Arena(one.Place, null), [one], [Who(-2, 2) with { Health = 1 }], clock,
            result => { done.TrySetResult(result); return Task.CompletedTask; })
        {
            NextWave = wave => wave == 2 ? [Who(-3, 0, FightProperty.HasNoTurns)] : [],
            Lots = new Random(2),
        };
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        var result = await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, fight.Wave);
        Assert.Equal(1, result.Rounds);
        Assert.DoesNotContain(fight.Order, fighter => fighter.Id == -3);
        Assert.True(fight.Fighters[^1].Who.FromWave);
        Assert.InRange(Arena.Distance(fight.Fighters[0].Cell, fight.Fighters[^1].Cell), 3, 8);
    }
}
