using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

/// <summary>Shared offer, real door, fight and follower delivery gates for the2466 continuation.</summary>
public sealed class Valonia2468ContentTests
{
    private static JsonDocument Content(string path) => JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(path)));
    private static int Int(JsonElement row, string key) => row.TryGetProperty(key, out var value) ? value.GetInt32() : 0;
    private static IEnumerable<JsonElement> Choices(JsonElement root) => root.GetProperty("dialogues").EnumerateArray()
        .SelectMany(t => t.GetProperty("lines").EnumerateArray()).SelectMany(l => l.GetProperty("choices").EnumerateArray());

    [Fact]
    public void The_ten_native_objectives_keep_their_order_and_true_inside_arrival()
    {
        using var native=JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));
        var quest=native.RootElement.GetProperty("quests").GetProperty("2468");
        Assert.Equal("PL>39&Qf=2466",quest.GetProperty("criterion").GetString());
        int[] expected=[18663,18664,18665,18666,18667,18668,18670,18671,18672,18673];
        Assert.Equal(expected,native.RootElement.GetProperty("steps").GetProperty("3125").GetProperty("objectives").EnumerateArray().Select(x=>x.GetInt32()));
        var bindings=QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json"));
        for(int i=0;i<expected.Length;i++)
        {
            var row=Assert.IsType<QuestBinding>(bindings.Of(expected[i]));
            Assert.Equal(2468,row.QuestId);
            Assert.Equal(i==0?Array.Empty<int>():new[]{expected[i-1]},row.AfterObjectives);
        }
        Assert.Equal(QuestBindingKind.Enter,bindings.Of(18667)!.Kind);
        Assert.Equal(224921600L,bindings.Of(18667)!.MapId);
        using var authored=Content("quests/objectives.json");
        var entry=Assert.Single(authored.RootElement.GetProperty("bindings").EnumerateArray().Where(b=>Int(b,"objective")==18667));
        Assert.True(entry.GetProperty("overridesMap").GetBoolean());
        Assert.Equal(223346956L,native.RootElement.GetProperty("objectives").GetProperty("18667").GetProperty("map").GetInt64());
    }

    [Fact]
    public void The_shared_Rakoopeur_line_preserves_the_native_next_quest_offer_and_previous_reward()
    {
        using var data=Content("npcs/dialogues.json");
        var tree=Assert.Single(data.RootElement.GetProperty("dialogues").EnumerateArray().Where(t=>Int(t,"npc")==6807&&t.GetProperty("map").GetInt64()==224137218));
        Assert.Contains(tree.GetProperty("openings").EnumerateArray(),o=>Int(o,"canStart")==2468&&Int(o,"message")==51408);
        foreach(var edge in new[]{(51408,68972,51409),(51409,68971,51412)})
        {
            var line=Assert.Single(tree.GetProperty("lines").EnumerateArray().Where(l=>Int(l,"message")==edge.Item1));
            Assert.Contains(line.GetProperty("choices").EnumerateArray(),c=>Int(c,"reply")==edge.Item2&&Int(c,"next")==edge.Item3&&Int(c,"beforeQuest")==2468&&c.GetProperty("criterion").GetString()=="PL>39&Qf=2466");
        }
        var final=Assert.Single(tree.GetProperty("lines").EnumerateArray().Where(l=>Int(l,"message")==51412));
        Assert.Contains(final.GetProperty("choices").EnumerateArray(),c=>Int(c,"reply")==68976&&Int(c,"quest")==2466&&Int(c,"completes")==18662);
        Assert.Contains(final.GetProperty("choices").EnumerateArray(),c=>Int(c,"reply")==68976&&Int(c,"startsQuest")==2468&&Int(c,"beforeQuest")==2468);
        Assert.Contains(final.GetProperty("choices").EnumerateArray(),c=>Int(c,"reply")==69096);
        Assert.Contains(final.GetProperty("choices").EnumerateArray(),c=>Int(c,"reply")==69097);
    }

    [Fact]
    public void The_clue_and_hiding_place_require_distinct_actions_and_only_two_walk_patches()
    {
        var bindings=QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json"));
        var clue=bindings.Of(18664)!;var hide=bindings.Of(18665)!;
        Assert.Equal(QuestBindingKind.Click,clue.Kind);
        Assert.Equal(new[]{(223346956L,529105)},clue.Elements);
        Assert.True(clue.StayOnMap);
        Assert.Equal(QuestBindingKind.Walk,hide.Kind);
        Assert.Equal(new[]{362},hide.Cells);
        Assert.Equal(new[]{18664},hide.AfterObjectives);
        using var cells=Content("maps/cells.json");
        var selected = cells.RootElement.GetProperty("cells").EnumerateArray().Where(r=>r.GetProperty("map").GetInt64() == 223346956).ToArray();
        Assert.Equal(new[]{362,376},selected.SelectMany(r=>r.GetProperty("cells").EnumerateArray().Select(c=>c.GetInt32())).Order());
        foreach(var row in selected)
        {
            Assert.True(row.GetProperty("walk").GetBoolean());
            Assert.False(row.TryGetProperty("fight",out _));
            Assert.False(row.TryGetProperty("sight",out _));
        }
    }

    [Fact]
    public void The_three_POMS_and_Bentlaitue_use_a_real_win_mark_that_no_dialogue_can_grant()
    {
        using var fights=Content("fights/npc_fights.json");
        var fight=Assert.Single(fights.RootElement.GetProperty("fights").EnumerateArray().Where(f=>Int(f,"marks")==-2468001));
        Assert.Equal(6814,Int(fight,"npc"));Assert.Equal(68978,Int(fight,"reply"));
        Assert.Equal(224921600L,fight.GetProperty("map").GetInt64());
        Assert.Equal(new[]{7257,7258,7259},fight.GetProperty("monsters").EnumerateArray().Select(r=>Int(r,"monster")));
        Assert.Equal(new[]{7262},fight.GetProperty("allies").EnumerateArray().Select(r=>Int(r,"monster")));
        Assert.All(fight.GetProperty("monsters").EnumerateArray().Concat(fight.GetProperty("allies").EnumerateArray()),m=>Assert.Equal(5,Int(m,"grade")));
        Assert.Equal("Qa=2468&Qo>18668&Qo<18670&PO=27698",fight.GetProperty("criterion").GetString());
        using var dialogues=Content("npcs/dialogues.json");
        Assert.DoesNotContain(Choices(dialogues.RootElement),c=>Int(c,"marks")==-2468001);
        using var objectives=Content("quests/objectives.json");
        foreach(int id in new[]{18670,18671,18672})
        {
            var row=Assert.Single(objectives.RootElement.GetProperty("bindings").EnumerateArray().Where(b=>Int(b,"objective")==id));
            Assert.Equal(-2468001,Int(row,"afterElement"));
        }
    }

    [Fact]
    public void Captive_pickup_replaces_the_old_follower_only_when_held_and_cannot_duplicate_it()
    {
        using var data=Content("npcs/dialogues.json");
        var choices=Choices(data.RootElement).Where(c=>Int(c,"gives")==27691).ToArray();
        Assert.Equal(6,choices.Length);
        foreach(var group in choices.GroupBy(c=>(Int(c,"reply"),Int(c,"afterObjective"),Int(c,"afterElement"))))
        {
            Assert.Equal(2,group.Count());
            Assert.Contains(group,c=>c.GetProperty("criterion").GetString()=="PO!27691&PO=27698"&&Int(c,"takes")==27698);
            Assert.Contains(group,c=>c.GetProperty("criterion").GetString()=="PO!27691&PO!27698"&&Int(c,"takes")==0);
        }
        Assert.All(choices,c=>Assert.Equal(2468,Int(c,"quest")));
    }

    [Fact]
    public void Final_delivery_waits_for_all_six_speaking_turns_consumes_one_follower_and_uses_native_reward()
    {
        using var data=Content("npcs/dialogues.json");
        var owned=Choices(data.RootElement).Where(c=>Int(c,"quest")==2468).ToArray();
        int[] marks=[-2468010,-2468011,-2468012,-2468013,-2468014,-2468015];
        Assert.Equal(marks.Order(),owned.Select(c=>Int(c,"marks")).Where(m=>marks.Contains(m)).Order());
        for(int i=1;i<marks.Length;i++)
            Assert.Equal(marks[i-1],Int(Assert.Single(owned.Where(c=>Int(c,"marks")==marks[i])),"afterElement"));
        var end=Assert.Single(owned.Where(c=>Int(c,"reply")==69501));
        Assert.Equal(-2468015,Int(end,"afterElement"));
        Assert.Equal("PO=27691",end.GetProperty("criterion").GetString());
        Assert.Equal(0,Int(end,"takes"));
        var binding=QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json")).Of(18673)!;
        Assert.Equal(new[]{(27691,1)},binding.Requires);Assert.True(binding.SpendsRequired);
        Assert.DoesNotContain(owned,c=>Int(c,"gives")==27366);
        using var native=JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));
        var reward=native.RootElement.GetProperty("rewards").GetProperty("6995");
        Assert.Equal(3125,Int(reward,"step"));
        var item=Assert.Single(reward.GetProperty("items").EnumerateArray());
        Assert.Equal(new[]{27366,4},item.EnumerateArray().Select(x=>x.GetInt32()));
    }
}
