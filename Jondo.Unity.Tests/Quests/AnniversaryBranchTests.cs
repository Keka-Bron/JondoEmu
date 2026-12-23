using System.Linq;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class AnniversaryBranchTests
{
    [Theory]
    [InlineData(2103, 15528, 15535, 19106)]
    [InlineData(2104, 19099, 15388, 15361)]
    [InlineData(2105, 15712, 15505, 15478)]
    public void Contract_survives_reload_with_the_same_boss_and_exchange_time(int quest, int target, int report, int other)
    {
        var run = new QuestRun(quest, 1) { Seed = target, AttemptStartedAt = 1700000000 };
        var restored = new QuestRun(quest, 1);
        QuestLog.Unpack(QuestLog.Pack(run), restored);
        Assert.True(restored.IncludesObjective(target));
        Assert.False(restored.IncludesObjective(other));
        Assert.True(restored.IncludesObjective(report));
        Assert.Equal(run.AttemptStartedAt, restored.AttemptStartedAt);
        restored.Seed = int.MaxValue;
        Assert.True(restored.IncludesObjective(target));
        Assert.True(restored.IncludesObjective(other));
    }

    [Fact]
    public void Only_the_five_steps_of_the_selected_sculptor_are_visible()
    {
        for (int seed = 4; seed < 8; seed++)
        {
            var run = new QuestRun(2108, 2763) { Seed = seed };
            Assert.True(run.IncludesObjective(15643));
            Assert.Equal(Enumerable.Range(15644 + (seed - 4) * 5, 5),
                Enumerable.Range(15644, 20).Where(run.IncludesObjective));
            Assert.True(run.IncludesObjective(15664));
        }
    }
}
