using System.Reflection;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotCombatControlTests
{
    private const long Owner = 8_300_000_001;

    private static SimulatedPlayer Bot()
    {
        var bot = new SimulatedPlayer(1, Owner + 100) { IsPlayerbotManaged = true };
        typeof(SimulatedPlayer).GetField("_characterId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(bot, Owner);
        return bot;
    }

    private static FightInstance Fight(Fighter actor, bool start = true)
    {
        var fight = new FightInstance(8_300_000_100, 154010371);
        fight.AddPlayer(actor);
        if (start) fight.StartFight();
        Assert.Same(actor, fight.CurrentFighter);
        return fight;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Turn_claim_waits_for_control_buff_mutation_and_uses_the_final_owner(bool controlledAfter)
    {
        var bot = Bot();
        var summon = new Fighter
        {
            Id = -8_300_000_001, Invocador = Owner, Autonomous = true,
            CurrentHP = 100, MaxHP = 100, MaxMP = 3,
        };
        var fight = Fight(summon);
        var control = new Buff { EffectId = EffectSupport.TakesControl };
        if (!controlledAfter) summon.Buffs.Poner(control, () => 1);
        Assert.Equal(!controlledAfter, summon.ControlledBy(Owner));

        await fight.Turno.WaitAsync();
        Task<bool>? claim = null;
        try
        {
            // A start-of-turn handler owns the fight while it expires or applies control.
            // The bot's real turn admission must not enumerate the changing buff collection.
            claim = bot.TryClaimFightTurnAsync(fight, summon.Id);
            Assert.False(claim.IsCompleted);
            if (controlledAfter) summon.Buffs.Poner(control, () => 1);
            else Assert.True(summon.Buffs.QuitarFila(control));
            Assert.False(claim.IsCompleted);
        }
        finally { fight.Turno.Release(); }

        Assert.Equal(controlledAfter, await claim!.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, fight.Turno.CurrentCount);
    }

    [Fact]
    public async Task Concurrent_announcements_claim_one_turn_only()
    {
        var bot = Bot();
        var fight = Fight(new Fighter { Id = Owner, CurrentHP = 100, MaxHP = 100 });
        await fight.Turno.WaitAsync();
        Task<bool>[] requests;
        try
        {
            requests = Enumerable.Range(0, 20)
                .Select(_ => bot.TryClaimFightTurnAsync(fight, Owner)).ToArray();
            Assert.All(requests, request => Assert.False(request.IsCompleted));
        }
        finally { fight.Turno.Release(); }
        var claims = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(claims, claimed => claimed);
        Assert.Equal(1, fight.Turno.CurrentCount);
    }

    [Theory]
    [InlineData("placement")]
    [InlineData("ended")]
    [InlineData("foreign")]
    [InlineData("stale")]
    [InlineData("dead")]
    public async Task Ineligible_notification_does_not_consume_the_next_valid_claim(string reason)
    {
        var bot = Bot();
        var actor = new Fighter { Id = Owner, CurrentHP = 100, MaxHP = 100 };
        var fight = Fight(actor, start: reason != "placement");
        long announced = Owner;
        switch (reason)
        {
            case "ended": fight.CheckFightEnd(); break;
            case "foreign": actor.Id = Owner + 1; announced = actor.Id; break;
            case "stale": announced = Owner + 1; break;
            case "dead": actor.CurrentHP = 0; break;
        }
        Assert.False(await bot.TryClaimFightTurnAsync(fight, announced));
        var nextFight = Fight(new Fighter { Id = Owner, CurrentHP = 100, MaxHP = 100 });
        Assert.True(await bot.TryClaimFightTurnAsync(nextFight, Owner));
    }
}
