using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.RoundEncounterTests;

namespace Jondo.Wakfu.Tests;

public sealed class FighterPhaseTests
{
    private static Challenger Who(int id, params FightSpell[] passives) =>
        new(id, ActorKind.Monster, 1, 1, new Place(1, -id, 0, 0)) { Health = 10, Passives = passives };

    private static readonly SpellEffect Fall = Does(EffectKind.FireDamage, EffectTargets.Caster, 20);
    private static readonly SpellEffect Shield = Does(EffectAction.ArmorGain, EffectTargets.Caster, 4);

    [Fact]
    public async Task The_next_fighter_skips_an_opponent_who_fell_after_ordering()
    {
        var check = Listen(FightEvent.TurnStart) with
        {
            Listens = TriggerListener.Target, Criterion = "IsNextFighterWithBreedInTimeline(9)",
        };
        var first = Who(-1, Watch(check, Shield)) with { Initiative = 30 };
        var fallen = Who(-2, Spell(Fall)) with { Breed = 8, Initiative = 20 };
        var last = Who(-3, Watch(Listen(FightEvent.RoundEnd), Fall)) with { Breed = 9 };
        var clock = new HandClock();
        var end = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fight = new Fight(1, new Arena(first.Place, null), [first], [fallen, last], clock,
            result => { end.TrySetResult(result); return Task.CompletedTask; });
        Assert.Null(fight.NextInTimeline());
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        var result = await end.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(4, Assert.Single(result.Winners).Armor);
        Assert.Null(fight.NextInTimeline());
    }


    [Theory]
    [InlineData(7, 4)]
    [InlineData(8, 4)]
    [InlineData(9, 0)]
    public async Task Timeline_checks_wrap_at_the_end_of_the_round(int breed, int armor)
    {
        var check = Listen(FightEvent.TurnStart) with { Criterion = $"IsNextFighterWithBreedInTimeline({breed})" };
        var first = Who(-1, Watch(check, Shield)) with { Breed = 7 };
        var second = Who(-2, Watch(Listen(FightEvent.RoundEnd), Fall)) with { Breed = 8 };
        var result = await Run(first, second);
        Assert.Equal(armor, Assert.Single(result.Winners).Armor);
    }


    [Theory]
    [InlineData(FighterStat.StasisPoints)]
    [InlineData(FighterStat.OuginakResource)]
    public async Task A_deferred_gain_is_visible_at_turn_end_and_expires_once(FighterStat resource)
    {
        var once = Listen(FightEvent.TurnEnding) with
        {
            Listens = TriggerListener.Target, Turns = new(1, 0), EndsWithTurn = true,
        };
        var gain = Does(EffectAction.AnyGain, EffectTargets.Caster, 2, 0, (int)resource);
        string name = resource == FighterStat.StasisPoints ? "sp" : "ouginak_resource";
        var check = Listen(FightEvent.TurnEnd) with
        {
            Listens = TriggerListener.Target, Criterion = $"GetCharac(\"{name}\", \"caster\") == 2",
        };
        var last = Listen(FightEvent.RoundEnd) with { Criterion = "GetFightCurrentTableTurn() == 2" };
        var result = await Run(Who(-1, Watch(once, gain), Watch(check, Shield)), Who(-2, Watch(last, Fall)));
        var winner = Assert.Single(result.Winners);
        Assert.Equal(2, winner.Stat(resource));
        Assert.Equal(8, winner.Armor);
        Assert.DoesNotContain(winner.Lasting, item => item.Effect == once);
    }


    private static async Task<FightResult> Run(Challenger first, Challenger second, Challenger? wave = null, bool left = false)
    {
        var clock = new HandClock();
        var done = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fight = new Fight(1, new Arena(first.Place, null), [first], [second], clock,
            result => { done.TrySetResult(result); return Task.CompletedTask; })
        {
            NextWave = wave is null ? null : number => number == 2 ? [wave] : [],
            Against = new MonsterGroup(-100, new MonsterArea(1, 0, 0, 1, 1, [1]), []) { Ordeal = new Ordeal(0, 2, 0) },
        };
        fight.Fighters[0].Gone = left;
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_fight_ending_during_the_opening_has_no_round_start()
    {
        var result = await Run(Who(-1, Spell(Fall)), Who(-2, Watch(Listen(FightEvent.RoundStart), Shield)));
        Assert.Equal(0, result.Rounds);
        Assert.Equal(0, Assert.Single(result.Winners).Armor);
    }

    [Theory]
    [InlineData(FightEvent.AnyTurnStart, FightEvent.TurnStart)]
    [InlineData(FightEvent.TurnEnding, FightEvent.TurnEnd)]
    public async Task A_fatal_trigger_stops_the_next_turn_event(int fatal, int after)
    {
        var result = await Run(Who(-1, Watch(Listen(fatal), Fall)) with { Initiative = 1 }, Who(-2, Watch(Listen(after), Shield)));
        Assert.Equal(1, result.Rounds);
        Assert.Equal(0, Assert.Single(result.Winners).Armor);
    }

    [Fact]
    public async Task A_fighter_who_left_cannot_take_a_turn_or_hold_a_side_open()
    {
        var result = await Run(Who(-1), Who(-2), left: true);
        Assert.Equal(0, result.Rounds);
        Assert.Equal(-2, Assert.Single(result.Winners).Id);
        Assert.DoesNotContain(result.Fight.Order, fighter => fighter.Gone);
    }

    [Fact]
    public async Task Fatal_reinforcements_do_not_start_a_round_without_players()
    {
        var blast = Does(EffectKind.FireDamage, Enemy, 20) with { Area = AreaShape.Circle, AreaSize = [10] };
        var result = await Run(Who(-1), Who(-2, Spell(Fall)), Who(-3, Spell(blast)));
        Assert.False(result.Fight.Fighters[0].Alive);
        Assert.Equal(2, result.Fight.Wave);
        Assert.Equal(0, result.Rounds);
        Assert.DoesNotContain(result.Winners, fighter => fighter.Team == 0);
    }

    [Theory]
    [InlineData(39, 2, 0)]
    [InlineData(40, 1, 0)]
    [InlineData(40, 1, 1)]
    public async Task The_rift_resolves_final_deaths_before_calling_another_wave(int round, int waves, int winningSide)
    {
        var last = Listen(FightEvent.RoundEnd) with { Criterion = $"GetFightCurrentTableTurn() == {round}" };
        var dying = Who(-2, Watch(last, Fall));
        var safe = Who(-1);
        var clock = new HandClock();
        var end = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0;
        var fight = new Fight(1, new Arena(safe.Place, null), [winningSide == 0 ? safe : dying], [winningSide == 0 ? dying : safe],
            clock, result => { end.TrySetResult(result); return Task.CompletedTask; })
        {
            NextWave = n => { requests++; return [Who(-n - 1)]; }
        };
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        var result = await end.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(Fight.RiftRounds, result.Rounds);
        Assert.Equal(waves, fight.Wave);
        Assert.Equal(waves - 1, requests);
        Assert.Equal(winningSide, Assert.Single(result.Winners).Team);
    }

    [Fact]
    public async Task A_wave_called_before_the_first_round_can_listen_to_that_round()
    {
        var first = Listen(FightEvent.RoundStart) with { Criterion = "GetFightCurrentTableTurn() == 1" };
        var wave = Who(-3, Watch(first, Shield));
        var result = await Run(Who(-1), Who(-2, Spell(Fall)), wave);
        Assert.Equal(2, result.Fight.Wave);
        Assert.Equal(4, result.Fight.Fighters[^1].Armor);
    }
}
