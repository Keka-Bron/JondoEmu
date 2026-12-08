using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class FallansterQuestPresenceTests
{
    private sealed class Facts(int active) : IQuestFacts
    {
        public int Level => 200;
        public long MapId => 192414726;
        public bool Finished(int questId) => false;
        public bool Active(int questId) => questId == active;
        public bool ObjectiveDone(int objectiveId) => false;
        public bool ObjectivePending(int objectiveId) => false;
    }

    [Theory]
    [InlineData(1960, true)]
    [InlineData(1962, true)]
    [InlineData(2192, true)]
    [InlineData(0, false)]
    [InlineData(1959, false)]
    public void Council_npc_is_available_during_the_quests_that_require_him(int active, bool expected)
    {
        var store = NpcSpawnContent.Load(null, Paths.ContentFile(NpcSpawnContent.AuthoredFile),
            null, null, Paths.ContentFile(NpcSpawnContent.OfficialFile));
        Assert.True(store.TryGet(new NpcSpawnKey(192414726, 4325, 356), out var spawn));
        var verdict = QuestCriterion.Judge(spawn.Value.Criterion, new Facts(active));
        Assert.Equal(expected, verdict.Met);
    }
}
