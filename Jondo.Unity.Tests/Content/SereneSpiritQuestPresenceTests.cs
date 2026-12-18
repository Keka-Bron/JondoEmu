using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class SereneSpiritQuestPresenceTests
{
    private sealed class Facts(int active, int finished, int objective, int level) : IQuestFacts
    {
        public int Level => level;
        public long MapId => 205520896;
        public bool Active(int id) => id == active;
        public bool Finished(int id) => id == finished;
        public bool ObjectiveDone(int id) => id == objective;
    }

    [Theory]
    [InlineData(2445, 0, 18488, 110, true)]
    [InlineData(2445, 0, 0, 110, false)]
    [InlineData(0, 2445, 0, 110, true)]
    [InlineData(0, 2445, 0, 150, true)]
    [InlineData(2446, 2445, 0, 150, true)]
    [InlineData(0, 2446, 0, 150, true)]
    [InlineData(0, 0, 0, 200, false)]
    public void Merged_spawn_keeps_quest_phase_on_the_cell_of_the_guide(int active, int finished, int objective, int level, bool expected)
    {
        var store = NpcSpawnContent.Load(null, Paths.ContentFile(NpcSpawnContent.AuthoredFile),
            null, null, Paths.ContentFile(NpcSpawnContent.OfficialFile));
        Assert.Single(store.Rows.Where(r => r.Key.MapId == 205520896 && r.Key.NpcId == 6686));
        Assert.True(store.TryGet(new NpcSpawnKey(205520896, 6686, 453), out var spawn));
        Assert.Equal(expected, QuestCriterion.Judge(spawn.Value.Criterion, new Facts(active, finished, objective, level)).Met);
    }
}
