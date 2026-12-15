using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

/// <summary>2466 restores an ordered native dungeon quest without shortening its item or boss gates.</summary>
public sealed class Valonia2466ContentTests
{
    private static QuestBindingBook Bindings() => QuestBindingContent.Load(Paths.ContentFile("quests/objectives.json"));
    private static JsonDocument Content(string path) => JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(path)));
    private static JsonDocument Catalogue() => JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));

    [Fact]
    public void Native_start_and_seventeen_objectives_are_preserved_in_order()
    {
        using var native = Catalogue();
        var q = native.RootElement.GetProperty("quests").GetProperty("2466");
        Assert.Equal("PL>39&Qf=2465", q.GetProperty("criterion").GetString());
        Assert.Equal(new[] {3124}, q.GetProperty("steps").EnumerateArray().Select(x=>x.GetInt32()));
        var ids = native.RootElement.GetProperty("steps").GetProperty("3124").GetProperty("objectives").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        Assert.Equal(Enumerable.Range(18646,17), ids);
        var book = Bindings();
        for(int i=0;i<ids.Length;i++)
        {
            var binding = Assert.IsType<QuestBinding>(book.Of(ids[i]));
            Assert.Equal(2466,binding.QuestId);
            Assert.Equal(i==0 ? Array.Empty<int>() : new[]{ids[i-1]}, binding.AfterObjectives);
        }
    }

    [Fact]
    public void Inspecting_the_beam_cannot_spend_glue_or_replace_the_later_repair()
    {
        var book=Bindings();
        var inspection=book.Of(18651)!;
        var repair=book.Of(18654)!;
        Assert.Equal(QuestBindingKind.Click,inspection.Kind);
        Assert.Equal(QuestBindingKind.Click,repair.Kind);
        Assert.Equal(new[]{(223479562L,529104)},inspection.Elements);
        Assert.Equal(inspection.Elements,repair.Elements);
        Assert.True(inspection.StayOnMap);
        Assert.True(repair.StayOnMap);
        Assert.Empty(inspection.Requires);
        Assert.False(inspection.SpendsRequired);
        Assert.Equal(new[]{(27506,1)},repair.Requires);
        Assert.True(repair.SpendsRequired);
        Assert.Equal(new[]{18653},repair.AfterObjectives);
    }

    [Fact]
    public void Boss_credit_still_names_the_native_boss_room_after_the_mission_report()
    {
        using var native=Catalogue();
        var boss=native.RootElement.GetProperty("objectives").GetProperty("18657");
        Assert.Equal(6,boss.GetProperty("type").GetInt32());
        Assert.Equal(224137216L,boss.GetProperty("map").GetInt64());
        Assert.Contains(7197,boss.GetProperty("params").EnumerateArray().Select(x=>x.GetInt32()));
        var binding=Bindings().Of(18657)!;
        Assert.Equal(QuestBindingKind.Order,binding.Kind);
        Assert.Equal(224137216L,binding.MapId);
        Assert.Equal(new[]{18656},binding.AfterObjectives);
    }

    [Fact]
    public void The_ordinary_dungeon_keeps_its_key_five_rooms_boss_and_exit()
    {
        using var file=Content("world/dungeons.json");
        var d=file.RootElement.GetProperty("142");
        Assert.Equal(223350028L,d.GetProperty("entrance").GetInt64());
        Assert.Equal(new long[]{224133120,224134144,224135168,224136192,224137216},d.GetProperty("rooms").EnumerateArray().Select(x=>x.GetInt64()));
        Assert.Equal(new[]{7197},d.GetProperty("bosses").EnumerateArray().Select(x=>x.GetInt32()));
        var key=Assert.Single(d.GetProperty("required").EnumerateArray());
        Assert.Equal(new[]{27374,1},key.EnumerateArray().Select(x=>x.GetInt32()));
        Assert.Equal(1,d.GetProperty("keyring").GetInt32());
        using var exits=Content("world/dungeon_exits.json");
        var exit=Assert.Single(exits.RootElement.GetProperty("exits").EnumerateArray().Where(x=>x.GetProperty("dungeon").GetInt32()==142));
        Assert.Equal(224137216L,exit.GetProperty("bossRoom").GetInt64());
        Assert.Equal(224137218L,exit.GetProperty("room").GetInt64());
        Assert.Contains(69096,exit.GetProperty("replies").EnumerateArray().Select(x=>x.GetInt32()));
    }

    [Fact]
    public void Healing_consumes_one_ointment_only_after_the_post_boss_agreement()
    {
        var healing=Bindings().Of(18659)!;
        Assert.Equal(new[]{18658},healing.AfterObjectives);
        Assert.Equal(new[]{(27505,1)},healing.Requires);
        Assert.True(healing.SpendsRequired);
        Assert.Equal(224137218L,healing.MapId);
    }

    [Fact]
    public void Native_reward_is_five_items_and_no_authored_action_grants_it_directly()
    {
        using var native=Catalogue();
        var reward=native.RootElement.GetProperty("rewards").GetProperty("6994");
        Assert.Equal(3124,reward.GetProperty("step").GetInt32());
        Assert.Equal(1,reward.GetProperty("experienceRatio").GetDouble());
        Assert.Equal(1,reward.GetProperty("kamasRatio").GetDouble());
        var item=Assert.Single(reward.GetProperty("items").EnumerateArray());
        Assert.Equal(new[]{27367,5},item.EnumerateArray().Select(x=>x.GetInt32()));
        var store=NpcDialogueContent.Load(Paths.ContentFile("npcs/dialogues.json"));
        var owned=store.Values.SelectMany(t=>t.Lines).SelectMany(l=>l.Choices).Where(c=>c.Quest==2466||c.StartsQuest==2466).ToArray();
        Assert.NotEmpty(owned);
        Assert.DoesNotContain(owned,c=>c.Gives==27367);
        Assert.DoesNotContain(Enumerable.Range(18646,17).Select(o=>Bindings().Of(o)!),b=>b.Gives.Any(g=>g.Item==27367));
        Assert.DoesNotContain(owned,c=>c.Completes==18657);
    }

    [Fact]
    public void Native_quest_offer_and_follower_follow_their_actual_dialogue_actions()
    {
        var store=NpcDialogueContent.Load(Paths.ContentFile("npcs/dialogues.json"));
        var hub=NpcDialogueContent.For(store,6802,223346946)!;
        var start=Assert.Single(hub.Lines.SelectMany(l=>l.Choices).Where(c=>c.StartsQuest==2466));
        Assert.Equal(68933,start.Reply);
        Assert.Equal("PL>39&Qf=2465",start.Criterion);
        var healed=NpcDialogueContent.For(store,6899,224137218)!;
        Assert.Contains(healed.Lines.SelectMany(l=>l.Choices),c=>c.Reply==69387&&c.Gives==27698&&c.GivesCount==1&&c.Criterion=="PO!27698");
        var exit=NpcDialogueContent.For(store,6807,224137218)!;
        Assert.Contains(exit.Lines.SelectMany(l=>l.Choices),c=>c.Reply==69096);
        Assert.Contains(exit.Lines.SelectMany(l=>l.Choices),c=>c.Reply==68976&&c.Completes==18662);
    }
}
