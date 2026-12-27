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
        var result = await Run(Who(-1, Watch(Listen(fatal), Fall)), Who(-2, Watch(Listen(after), Shield)));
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
    public async Task A_wave_called_before_the_first_round_can_listen_to_that_round()
    {
        var first = Listen(FightEvent.RoundStart) with { Criterion = "GetFightCurrentTableTurn() == 1" };
        var wave = Who(-3, Watch(first, Shield));
        var result = await Run(Who(-1), Who(-2, Spell(Fall)), wave);
        Assert.Equal(2, result.Fight.Wave);
        Assert.Equal(4, result.Fight.Fighters[^1].Armor);
    }
}
