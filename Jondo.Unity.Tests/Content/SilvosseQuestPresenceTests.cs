using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class SilvosseQuestPresenceTests
{
    private sealed class Facts(int active, int finished, int objective) : IQuestFacts
    {
        public int Level => 200;
        public long MapId => 147850754;
        public bool Active(int id) => id == active;
        public bool Finished(int id) => id == finished;
        public bool ObjectiveDone(int id) => id == objective;
    }

    [Theory]
    [InlineData(2444, 0, 18484, true)]
    [InlineData(2444, 0, 0, false)]
    [InlineData(0, 2444, 0, true)]
    [InlineData(1620, 0, 9570, true)]
    [InlineData(0, 1620, 0, true)]
    [InlineData(0, 0, 0, false)]
    public void Merged_spawn_preserves_both_quest_paths(int active, int finished, int objective, bool expected)
    {
        var store = NpcSpawnContent.Load(null, Paths.ContentFile(NpcSpawnContent.AuthoredFile),
            null, null, Paths.ContentFile(NpcSpawnContent.OfficialFile));
        Assert.True(store.TryGet(new NpcSpawnKey(147850754, 2854, 285), out var spawn));
        Assert.Equal(expected, QuestCriterion.Judge(spawn.Value.Criterion, new Facts(active, finished, objective)).Met);
    }
}
