using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// The level brackets of a quest's rewards end at 200; a character past it is paid the last one,
    /// as the Almanax offerings' tokens are.
    /// </summary>
    public class QuestRewardBracketTests
    {
        [Fact]
        public void A_character_past_200_is_paid_the_last_bracket()
        {
            var last = new QuestReward { LevelMin = 190, LevelMax = 200 };
            var lower = new QuestReward { LevelMin = 170, LevelMax = 189 };

            Assert.True(last.For(200));
            Assert.True(last.For(209));
            Assert.False(lower.For(209));
            Assert.False(last.For(189));
        }
    }
}
