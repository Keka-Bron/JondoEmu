using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class RoundEncounterTests
{
    internal static SpellEffect Listen(int eventId, int moment = 5) =>
        Does(EffectAction.Group, EffectTargets.Caster) with
        {
            Id = 51, Turns = new PerLevel(-1, 0), Listens = TriggerListener.Anybody,
            CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.Holder,
            Triggers = [.. Enumerable.Range(0, 7).Select(i => i == moment ? new[] { eventId } : [])],
        };

    internal static FightSpell Watch(SpellEffect wait, SpellEffect child) =>
        Spell(wait) with { Inside = e => e == wait ? [child] : [] };

    private static readonly SpellEffect Hit = Does(EffectKind.FireDamage, EffectTargets.Caster, 7);

    [Theory]
    [InlineData(true, 93)]
    [InlineData(false, 100)]
    public void A_zero_turn_marker_can_gate_a_sibling_until_the_end_of_the_turn(bool untilEnd, int hp)
    {
        var (fight, me, _, _) = Party();
        var marker = Does(EffectAction.Nothing, EffectTargets.Caster) with { Id = 72, EndsWithTurn = untilEnd };
        var gated = Hit with { Criterion = "HasEffectWithSpecificId(\"caster\", 72)" };
        new SpellRun(fight, Spell(marker, gated)).Go(me, me.Cell);
        Assert.Equal(hp, me.Health);
        fight.Age(me, starting: false);
        new SpellRun(fight, Spell(gated)).Go(me, me.Cell);
        Assert.Equal(hp, me.Health);
        Assert.DoesNotContain(me.Lasting, item => item.Effect == marker);
    }

    [Theory]
    [InlineData(true, 93)]
    [InlineData(false, 100)]
    public void A_zero_turn_listener_can_react_until_the_current_turn_ends(bool untilEnd, int hp)
    {
        var (fight, me, _, _) = Party();
        var listen = Listen(FightEvent.TurnEnd) with { Turns = new(0, 0), EndsWithTurn = untilEnd };
        new SpellRun(fight, Watch(listen, Hit)).Stand(me);
        fight.Raise(FightEvent.TurnEnd, me);
        Assert.Equal(hp, me.Health);
        fight.Age(me, starting: false);
        fight.Raise(FightEvent.TurnEnd, me);
        Assert.Equal(hp, me.Health);
    }

    [Fact]
    public void A_health_floor_and_property_expire_at_the_holders_turn_end()
    {
        var (fight, me, ally, _) = Party();
        var floor = Does(EffectAction.LeastHealth, EffectTargets.InArea, 1) with { EndsWithTurn = true };
        var fixedFeet = Does(EffectAction.Property, EffectTargets.InArea, FightProperty.DoesNotMove) with { EndsWithTurn = true };
        new SpellRun(fight, Spell(floor, fixedFeet)).Go(me, ally.Cell);
        fight.Age(me, starting: false);
        ally.Hurt(100);
        Assert.Equal(1, ally.Health);
        Assert.True(ally.Has(FightProperty.DoesNotMove));
        fight.Age(ally, starting: false);
        Assert.False(ally.Has(FightProperty.DoesNotMove));
        ally.Hurt(1);
        Assert.False(ally.Alive);
    }

    [Fact]
    public void A_threshold_can_be_crossed_after_the_listener_is_installed()
    {
        var (fight, me, _, _) = Party();
        var low = Listen(FightEvent.TurnStart) with { Criterion = "GetCharacInPct(\"HP\", \"caster\") < 50", Times = new(1, 0) };
        new SpellRun(fight, Watch(low, Hit)).Stand(me);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Single(me.Lasting);
        me.Hurt(51);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Equal(42, me.Health);
        Assert.Empty(me.Lasting);
    }

    [Fact]
    public void Chance_is_checked_on_the_event_and_does_not_discard_the_listener()
    {
        var (fight, me, _, _) = Party();
        var never = Listen(FightEvent.TurnStart) with { Chance = new(0, 0), Times = new(1, 0) };
        new SpellRun(fight, Watch(never, Hit)).Stand(me);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Equal(100, me.Health);
        Assert.Equal(1, Assert.Single(me.Lasting).Times);
    }

    [Fact]
    public void A_departed_holder_cannot_react_to_another_combatant()
    {
        var (fight, me, _, enemy) = Party();
        var listen = Listen(FightEvent.TurnStart) with { HitsWhenSetOff = TriggerRole.OutsideTarget };
        new SpellRun(fight, Watch(listen, Hit with { Targets = EffectTargets.Anybody })).Stand(me);
        me.Gone = true;
        fight.Raise(FightEvent.TurnStart, enemy);
        Assert.Equal(100, enemy.Health);
    }

    [Theory]
    [InlineData(FightEvent.RoundStart)]
    [InlineData(FightEvent.RoundEnd)]
    public async Task A_round_belongs_to_the_arena_once_regardless_of_party_size(int moment)
    {
        var clock = new HandClock();
        var done = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var once = Listen(moment) with { Criterion = "GetFightCurrentTableTurn() == 1" };
        var place = new Place(1, 0, 0, 0);
        var boss = new Challenger(-1, ActorKind.Monster, 1, 1, place) { Health = 100, Passives = [Watch(once, Hit)] };
        var rival = boss with { Id = 1, Kind = ActorKind.Player, Passives = [] };
        var fight = new Fight(1, new Arena(place, null), [rival, rival with { Id = 2 }], [boss], clock,
            result => { done.TrySetResult(result); return Task.CompletedTask; })
        {
            Against = new MonsterGroup(-100, new MonsterArea(1, 0, 0, 1, 1, [1]), []) { Ordeal = new Ordeal(0, 2, 0) },
        };
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(93, fight.Fighters[2].Health);
    }
}
