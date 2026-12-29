using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public class AiSharedCastsTests
{
    [Theory]
    [InlineData(32475, 1)]
    [InlineData(13144, 2)]
    [InlineData(32446, 4)]
    public void Players_and_bots_spend_the_same_round_budget(int spell, int total)
    {
        if (!Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", System.StringComparison.Ordinal)) return;
        var fight = new FightInstance(75002, 1);
        var bot = new Fighter { Id = 42, IsBot = true };
        fight.AddPlayer(bot);
        var ledger = SharedCasts.For(fight, spell)!;
        for (int i = 1; i < total; i++)
            ledger.Record(fight.RoundNumber, bot.TeamId, spell, 100 + i);
        Assert.True(FightHandler.TrySpendSharedCast36(fight, bot, spell, 81));
        Assert.False(ledger.Allowed(fight.RoundNumber, bot.TeamId, spell, 82));
        Assert.False(FightHandler.TrySpendSharedCast36(fight, bot, spell, 82));
        Assert.True(ledger.Allowed(fight.RoundNumber, 1 - bot.TeamId, spell, 81));
        Assert.True(ledger.Allowed(fight.RoundNumber + 1, bot.TeamId, spell, 81));
    }

    [Fact]
    public void A_blocked_target_does_not_spend_a_cast()
    {
        if (!Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", System.StringComparison.Ordinal)) return;
        var fight = new FightInstance(75003, 1);
        var bot = new Fighter { Id = 42, IsBot = true };
        fight.AddPlayer(bot);
        SharedCasts.For(fight, 12787)!.Record(fight.RoundNumber, bot.TeamId, 12787, 11);
        Assert.False(FightHandler.TrySpendSharedCast36(fight, bot, 12787, 11));
        for (int i = 12; i <= 16; i++)
            Assert.True(FightHandler.TrySpendSharedCast36(fight, bot, 12787, i));
        Assert.False(FightHandler.TrySpendSharedCast36(fight, bot, 12787, 17));
    }
}
