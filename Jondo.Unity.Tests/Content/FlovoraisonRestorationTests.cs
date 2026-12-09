using System.Linq;
using System.Text.Json;
using System.IO;
using Jondo.Unity.Launcher;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class FlovoraisonRestorationTests
{
    private static JsonElement[] Rows(string file, string list)
    {
        using var d = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(file)));
        return d.RootElement.GetProperty(list).EnumerateArray().Select(x => x.Clone()).ToArray();
    }
    private static JsonElement[] Choices(int npc, long map, int reply)
    {
        var tree = Assert.Single(Rows("npcs/dialogues.json", "dialogues"),
            r => r.GetProperty("npc").GetInt32() == npc && r.GetProperty("map").GetInt64() == map);
        return tree.GetProperty("lines").EnumerateArray().SelectMany(l => l.GetProperty("choices").EnumerateArray())
            .Where(c => c.GetProperty("reply").GetInt32() == reply).ToArray();
    }
    [Theory]
    [InlineData(223350028, -2489111)]
    [InlineData(223348487, -2489112)]
    [InlineData(225971971, -2489113)]
    [InlineData(226232835, -2489114)]
    public void Each_seed_is_granted_once_and_completion_needs_all_other_three(long map, int mark)
    {
        var replies = Choices(7202, map, 73243);
        Assert.Equal(2, replies.Length);
        foreach (var r in replies)
        {
            Assert.Equal(29165, r.GetProperty("gives").GetInt32());
            Assert.Equal(mark, r.GetProperty("marks").GetInt32());
            var criterion = r.GetProperty("criterion").GetString()!;
            Assert.Contains($"Ue!{mark}", criterion);
            Assert.Contains("POE27803,1", criterion);
            if (map == 226232835) Assert.Contains("Ue=-2489115", criterion);
        }
        var final = Assert.Single(replies, r => r.TryGetProperty("completes", out _));
        Assert.Equal(18979, final.GetProperty("completes").GetInt32());
        foreach (var other in new[] {-2489111,-2489112,-2489113,-2489114}.Where(x=>x!=mark))
            Assert.Contains($"Ue={other}", final.GetProperty("criterion").GetString()!);
    }
    [Fact]
    public void Mushroom_encounter_is_a_three_wave_battle_with_three_allies()
    {
        var fight = Assert.Single(Rows("fights/npc_fights.json","fights"),
            r => r.TryGetProperty("npc", out var n) && n.GetInt32()==7194 && r.GetProperty("reply").GetInt32()==73295);
        Assert.Equal(4, fight.GetProperty("monsters").GetArrayLength());
        Assert.Equal(3, fight.GetProperty("allies").GetArrayLength());
        Assert.Equal(2, fight.GetProperty("waves").GetArrayLength());
        Assert.Equal(-2489124, fight.GetProperty("marks").GetInt32());
        Assert.Contains("POE7754,1",fight.GetProperty("criterion").GetString()!);
    }
    [Fact]
    public void Belladone_witness_and_two_consumed_collars_are_required()
    {
        var binding=Assert.Single(Rows("quests/objectives.json","bindings"),r=>r.GetProperty("objective").GetInt32()==18981);
        Assert.Equal(7210,binding.GetProperty("monster").GetInt32());
        Assert.Equal(223875072,binding.GetProperty("map").GetInt64());
        Assert.Equal(-2489129,binding.GetProperty("marks").GetInt32());
        var award=Assert.Single(Choices(6946,223875074,73343));
        Assert.Equal(29188,award.GetProperty("gives").GetInt32());
        Assert.Equal(2,award.GetProperty("givesCount").GetInt32());
        Assert.Contains("Ue=-2489129",award.GetProperty("criterion").GetString()!);
        foreach(long map in new[]{224790021L,224923648L})
        {
            var choices=Choices(7196,map,73308);
            Assert.Equal(2,choices.Length);
            Assert.All(choices,r=>Assert.Equal(29188,r.GetProperty("takes").GetInt32()));
            Assert.Equal(18981,Assert.Single(choices,r=>r.TryGetProperty("completes",out _)).GetProperty("completes").GetInt32());
        }
    }
    [Fact]
    public void Ritual_consumes_the_real_seed_items_and_needs_two_worn_primordials()
    {
        var r=Assert.Single(Rows("quests/objectives.json","bindings"),x=>x.GetProperty("objective").GetInt32()==18982);
        Assert.Equal(new[]{18979,18980,18981},r.GetProperty("afterObjectives").EnumerateArray().Select(x=>x.GetInt32()));
        Assert.True(r.GetProperty("spends").GetBoolean());
        Assert.Contains(r.GetProperty("requires").EnumerateArray(),x=>x.GetProperty("item").GetInt32()==29165&&x.GetProperty("count").GetInt32()==4);
        Assert.Contains(r.GetProperty("requires").EnumerateArray(),x=>x.GetProperty("item").GetInt32()==27803);
        Assert.Equal(new[]{694,739},r.GetProperty("worn").EnumerateArray().Select(x=>x.GetProperty("item").GetInt32()));
    }
    [Fact]
    public void Final_rewards_are_gated_by_both_quest_paths_and_real_fight_witness()
    {
        var r=Assert.Single(Rows("quests/objectives.json","bindings"),x=>x.GetProperty("objective").GetInt32()==18984);
        Assert.Equal(new[]{18983,18975},r.GetProperty("afterObjectives").EnumerateArray().Select(x=>x.GetInt32()));
        var fight=Assert.Single(Rows("fights/npc_fights.json","fights"),x=>x.TryGetProperty("npc", out var n) && n.GetInt32()==7225&&x.GetProperty("reply").GetInt32()==72649);
        Assert.Equal(-2488140,fight.GetProperty("marks").GetInt32());
        Assert.Contains("POE29135,1",fight.GetProperty("criterion").GetString()!);
        Assert.Contains("POE29133,1",fight.GetProperty("criterion").GetString()!);
        var after=Assert.Single(Choices(7225,232260610,72644));
        Assert.Contains("Ue=-2488140",after.GetProperty("criterion").GetString()!);
        Assert.Equal(18973,after.GetProperty("completes").GetInt32());
        var give=Assert.Single(Choices(7179,232260610,72631));
        Assert.Equal(29135,give.GetProperty("takes").GetInt32());
        Assert.Equal(18975,give.GetProperty("completes").GetInt32());
        var lent=Rows("items/lent_spells.json","lent");
        Assert.Equal(4,lent.Count(x=>x.GetProperty("item").GetInt32()==29133));
        Assert.Equal(28357,Assert.Single(lent,x=>x.GetProperty("item").GetInt32()==29135).GetProperty("spell").GetInt32());
    }
}
