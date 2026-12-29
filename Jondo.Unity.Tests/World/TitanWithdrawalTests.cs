using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Tests.World;

public class TitanWithdrawalTests
{
    [Fact]
    public void Everyone_must_answer_once()
    {
        var vote = new FightHandler.WithdrawalVote([10, 20], 100);
        Assert.False(vote.Answer(30, 0, 100));
        Assert.False(vote.Answer(10, 0, 100));
        Assert.False(vote.Answer(10, 0, 101));
        Assert.False(vote.Answer(20, 2, 102));
        Assert.True(vote.Answer(20, 0, 60099));
        Assert.False(vote.Answer(20, 0, 60099));
        Assert.True(vote.Accepted);
    }

    [Fact]
    public void A_refusal_or_timeout_preserves_the_fight()
    {
        var vote = new FightHandler.WithdrawalVote([10, 20], 0);
        Assert.False(vote.Answer(10, 1, 0));
        Assert.False(vote.Answer(20, 0, 1000));
        Assert.False(vote.Accepted);
        var expired = new FightHandler.WithdrawalVote([10], 0);
        Assert.False(expired.Answer(10, 0, 60000));
        expired.Expire();
        Assert.False(expired.Open);
        Assert.False(expired.Accepted);
        Assert.False(vote.Open);
    }
}
