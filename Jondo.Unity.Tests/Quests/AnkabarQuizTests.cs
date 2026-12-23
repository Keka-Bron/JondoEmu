using System.Collections.Generic;
using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class AnkabarQuizTests
{
    [Fact]
    public void Ten_distinct_questions_before_the_deadline()
    {
        var quiz = new AnkabarQuiz.Round(1_000);
        var seen = new HashSet<int>();
        for (int i = 1; i <= 10; i++)
        {
            int question = quiz.Current;
            Assert.True(seen.Add(question));
            int next = quiz.Answer(question, true, 120_999);
            if (i == 10) Assert.Equal(36912, next);
            else Assert.Equal(quiz.Current, next);
        }
    }

    [Fact]
    public void Wrong_stale_or_late_replies_do_not_award_beer()
    {
        var quiz = new AnkabarQuiz.Round(1_000);
        int start = quiz.Current;
        Assert.Equal(36418, quiz.Answer(start, false, 1_001));
        quiz.Answer(start, true, 1_002);
        Assert.Equal(36418, quiz.Answer(start, true, 1_003));
        Assert.Equal(36422, quiz.Answer(quiz.Current, true, 121_000));
    }
}
