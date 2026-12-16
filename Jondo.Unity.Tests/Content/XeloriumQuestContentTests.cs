using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class XeloriumQuestContentTests
{
    private sealed class Facts(int active, params int[] done) : IQuestFacts
    {
        public int Level => 200;
        public long MapId => 130023939;
        public bool Active(int id) => id == active;
        public bool Finished(int id) => false;
        public bool ObjectiveDone(int id) => done.Contains(id);
    }

    [Theory]
    [InlineData(1592, 9145, 0, true)]
    [InlineData(1592, 0, 0, false)]
    [InlineData(1592, 9145, 9146, false)]
    [InlineData(2063, 14870, 0, true)]
    [InlineData(2063, 14870, 14877, false)]
    [InlineData(2063, 0, 0, false)]
    [InlineData(0, 9145, 0, false)]
    public void Major_Qiu_is_available_during_both_original_and_Xelorium_quests(int active, int a, int b, bool expected)
    {
        var store = NpcSpawnContent.Load(null, Paths.ContentFile(NpcSpawnContent.AuthoredFile),
            null, null, Paths.ContentFile(NpcSpawnContent.OfficialFile));
        Assert.True(store.TryGet(new NpcSpawnKey(130023939, 2339, 270), out var spawn));
        Assert.Equal(expected, QuestCriterion.Judge(spawn.Value.Criterion, new Facts(active, a, b)).Met);
    }

    [Theory]
    [InlineData(1590, 22951, 9145, 15871)]
    [InlineData(2339, 22952, 9146, 15872)]
    public void Prerequisite_dialogue_awards_its_item_through_one_reply(int npc, int reply, int objective, int item)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/dialogues.json")));
        var choices = doc.RootElement.GetProperty("dialogues").EnumerateArray()
            .Where(x => x.GetProperty("npc").GetInt32() == npc)
            .SelectMany(x => x.GetProperty("lines").EnumerateArray())
            .SelectMany(x => x.TryGetProperty("choices", out var c) ? c.EnumerateArray().ToArray() : Array.Empty<JsonElement>())
            .Where(x => x.TryGetProperty("reply", out var r) && r.GetInt32() == reply).ToArray();
        var choice = Assert.Single(choices);
        Assert.Equal(1592, choice.GetProperty("quest").GetInt32());
        Assert.Equal(objective, choice.GetProperty("completes").GetInt32());
        Assert.Equal(item, choice.GetProperty("gives").GetInt32());
    }

    /// <summary>Alone against Elvis, and once more (23174) for whoever lost: 9224 is done by then.</summary>
    [Theory]
    [InlineData(23170)]
    [InlineData(23174)]
    public void Sands_of_time_Elvis_fight_is_solo(int reply)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("fights/npc_fights.json")));
        var fight = Assert.Single(doc.RootElement.GetProperty("fights").EnumerateArray().Where(x =>
            x.TryGetProperty("npc", out var n) && n.GetInt32() == 2687 &&
            x.GetProperty("map").GetInt32() == 143397377 && x.GetProperty("reply").GetInt32() == reply));
        Assert.True(fight.GetProperty("solo").GetBoolean());
        Assert.Equal(3877, Assert.Single(fight.GetProperty("monsters").EnumerateArray()).GetProperty("monster").GetInt32());
    }

    [Fact]
    public void Rita_spawn_is_separate_and_actor_passage_matches_her_cell()
    {
        using var spawns = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/spawns.json")));
        var rows = spawns.RootElement.GetProperty("spawns").EnumerateArray()
            .Where(x => x.GetProperty("map").GetInt64() == 145229323).ToArray();
        var rita = Assert.Single(rows, x => x.GetProperty("npc").GetInt32() == 2688);
        var cell = rita.GetProperty("cell").GetInt32();
        Assert.Equal(400, cell);
        Assert.DoesNotContain(rows, x => x.GetProperty("npc").GetInt32() != 2688 && x.GetProperty("cell").GetInt32() == cell);
        using var passages = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("interactives/teleports.json")));
        var route = Assert.Single(passages.RootElement.GetProperty("passages").EnumerateArray(), x =>
            x.GetProperty("map").GetInt64() == 145229323 && x.TryGetProperty("element", out var id) && id.GetInt32() == 15950003);
        Assert.Equal(2688, route.GetProperty("npc").GetInt32());
        Assert.Equal(cell, route.GetProperty("cell").GetInt32());
        Assert.Equal(145228295, route.GetProperty("toMap").GetInt32());
    }

    [Fact]
    public void Prisoners_of_time_uses_the_device_on_the_native_temple_map()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("quests/objectives.json")));
        var binding = Assert.Single(doc.RootElement.GetProperty("bindings").EnumerateArray(), x =>
            x.GetProperty("objective").GetInt32() == 9152);
        var element = Assert.Single(binding.GetProperty("elements").EnumerateArray());
        Assert.Equal(145489920, element.GetProperty("map").GetInt32());
        Assert.Equal(486714, element.GetProperty("element").GetInt32());
        Jondo.Unity.Server.Managers.Interactives.Initialize();
        var native = Jondo.Unity.Server.Managers.Interactives.ByElementId(145489920, 486714);
        Assert.Equal(486714, native.Id);
        Assert.Equal(329, native.Cell);
    }

    [Theory]
    [InlineData(1579, true)]
    [InlineData(1580, true)]
    [InlineData(1581, false)]
    [InlineData(0, false)]
    public void Doctor_Lebb_is_present_for_both_lab_quests(int active, bool expected)
    {
        var store = NpcSpawnContent.Load(null, Paths.ContentFile(NpcSpawnContent.AuthoredFile),
            null, null, Paths.ContentFile(NpcSpawnContent.OfficialFile));
        Assert.True(store.TryGet(new NpcSpawnKey(145752577, 2664, 356), out var spawn));
        Assert.Equal(expected, QuestCriterion.Judge(spawn.Value.Criterion, new Facts(active)).Met);
    }
}
