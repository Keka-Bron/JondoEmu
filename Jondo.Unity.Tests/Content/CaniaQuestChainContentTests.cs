using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class CaniaQuestChainContentTests
{
    private sealed class Facts(int active, int finished, params int[] done) : IQuestFacts
    {
        public int Level => 200;
        public long MapId => 126616576;
        public bool Active(int id) => id == active;
        public bool Finished(int id) => id == finished || (finished == 1481 && id == 1480);
        public bool ObjectiveDone(int id) => done.Contains(id);
    }

    [Theory]
    [InlineData(1478, 0, 0, true)]
    [InlineData(1479, 0, 0, true)]
    [InlineData(1480, 0, 8311, true)]
    [InlineData(1480, 0, 8312, false)]
    [InlineData(1481, 1480, 0, false)]
    [InlineData(0, 1481, 0, true)]
    public void Ripley_is_clear_of_the_props_and_preserves_quest_visibility(int active, int finished, int objective, bool expected)
    {
        var store = NpcSpawnContent.Load(null, Paths.ContentFile(NpcSpawnContent.AuthoredFile), null, null, Paths.ContentFile(NpcSpawnContent.OfficialFile));
        Assert.True(store.TryGet(new NpcSpawnKey(126616576, 2316, 426), out var spawn));
        Assert.False(store.TryGet(new NpcSpawnKey(126616576, 2316, 399), out _));
        Assert.Equal(expected, QuestCriterion.Judge(spawn.Value.Criterion, new Facts(active, finished, objective)).Met);
        Jondo.Unity.Server.Managers.Interactives.Initialize();
        Assert.Equal(371, Jondo.Unity.Server.Managers.Interactives.ByElementId(126616576, 484885).Cell);
        Assert.Equal(387, Jondo.Unity.Server.Managers.Interactives.ByElementId(126616576, 484912).Cell);
    }

    [Fact]
    public void Belxenobuth_uses_the_ritual_grade_of_Gralahad_and_keeps_the_ally_protection_rule()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("fights/npc_fights.json")));
        var fight = Assert.Single(doc.RootElement.GetProperty("fights").EnumerateArray().Where(x => x.TryGetProperty("npc", out var n) && n.GetInt32() == 1904 && x.GetProperty("map").GetInt32() == 126878209 && x.GetProperty("reply").GetInt32() == 20862));
        var ally = Assert.Single(fight.GetProperty("allies").EnumerateArray());
        Assert.Equal(3356, ally.GetProperty("monster").GetInt32());
        Assert.Equal(1, ally.GetProperty("grade").GetInt32()); // Zero-based: grade 2 has spells 4438, 4439 and initial invulnerability.
        Assert.Equal(3644, Assert.Single(fight.GetProperty("monsters").EnumerateArray()).GetProperty("monster").GetInt32());
        Assert.True(fight.GetProperty("alliesMustLive").GetBoolean());
        Assert.True(fight.GetProperty("alliesPlayed").GetBoolean());
        Assert.Equal("Qa=1481&Qo>8333&Qo<8334", fight.GetProperty("criterion").GetString());
    }
}
