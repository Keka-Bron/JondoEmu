using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class AmaknaProtectorDraftTests
{
    private static JsonElement[] Rows(string file, string list)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(file)));
        return doc.RootElement.GetProperty(list).EnumerateArray().Select(r => r.Clone()).ToArray();
    }

    private static JsonElement Tree(int npc, long map)
        => Assert.Single(Rows("npcs/dialogues.json","dialogues"),
            x => x.GetProperty("npc").GetInt32()==npc && x.GetProperty("map").GetInt64()==map);

    private static JsonElement Reply(JsonElement tree,int message,int reply)
        => Assert.Single(Assert.Single(tree.GetProperty("lines").EnumerateArray(),
            l => l.GetProperty("message").GetInt32()==message).GetProperty("choices").EnumerateArray(),
            c => c.GetProperty("reply").GetInt32()==reply);

    [Theory]
    [InlineData(54259,72754,29000,50,54269,72752)]
    [InlineData(54259,72757,29001,25,54271,72755)]
    [InlineData(54259,72760,29002,100,54273,72758)]
    public void Jiva_uses_the_native_pledge_and_exact_quantity(int greeting,int delivery,int marker,int count,int reward,int claim)
    {
        var tree=Tree(4110,213910274);
        var handover=Reply(tree,greeting,delivery);
        Assert.Equal(29003,handover.GetProperty("takes").GetInt32());
        Assert.Equal(count,handover.GetProperty("takesCount").GetInt32());
        Assert.Contains($"PO={marker}",handover.GetProperty("criterion").GetString()!);
        var final=Reply(tree,reward,claim);
        Assert.Equal(marker,final.GetProperty("takes").GetInt32());
        Assert.Equal(28689,final.GetProperty("gives").GetInt32());
        Assert.Equal(18956,final.GetProperty("completes").GetInt32());
    }

    [Theory]
    [InlineData(147590151,"SH<4",72798)]
    [InlineData(128059917,"SH>3&SH<8",72801)]
    [InlineData(142088713,"SH>7&SH<12",72803)]
    [InlineData(139464197,"SH>11&SH<16",72805)]
    [InlineData(156238855,"SH>15&SH<20",72807)]
    [InlineData(165154311,"SH>19",72809)]
    public void Silouate_and_his_pet_share_the_rotation_and_actual_items(long map,string clock,int hint)
    {
        var spawn=Assert.Single(Rows("npcs/spawns.json","spawns"),s =>
            s.GetProperty("map").GetInt64()==map && s.GetProperty("npc").GetInt32()==3449);
        Assert.Contains(clock,spawn.GetProperty("criterion").GetString()!);
        Assert.Equal(clock,Reply(Tree(7329,164103168),54309,hint).GetProperty("criterion").GetString());
        var reward=Reply(Tree(3449,map),54307,72794);
        Assert.Equal(18959,reward.GetProperty("completes").GetInt32());
        Assert.Equal(29015,reward.GetProperty("gives").GetInt32());
        Assert.Equal(3,reward.GetProperty("givesCount").GetInt32());
        Assert.Contains(reward.GetProperty("alsoGives").EnumerateArray(),x => x.GetInt32()==28692);
    }

    [Fact]
    public void Pouchecot_shortcut_spends_a_key_once_and_does_not_award_the_sigil_on_entry()
    {
        var shortcut=Reply(Tree(797,149422080),54354,72865);
        Assert.Equal(8436,shortcut.GetProperty("takes").GetInt32());
        Assert.Equal(149428224,shortcut.GetProperty("teleport").GetInt32());
        Assert.False(shortcut.TryGetProperty("completes",out _));
        var reward=Reply(Tree(6664,149428224),54373,72889);
        Assert.Equal(28696,reward.GetProperty("gives").GetInt32());
        Assert.Equal(18963,reward.GetProperty("completes").GetInt32());
    }

    [Fact]
    public void Sumens_grants_his_sigil_only_after_the_actual_dungeon_victory()
    {
        var reward=Reply(Tree(6663,129500160),54338,72834);
        Assert.Equal(28694,reward.GetProperty("gives").GetInt32());
        Assert.Equal(18961,reward.GetProperty("completes").GetInt32());
        Assert.Contains("Ue=-2488097",reward.GetProperty("criterion").GetString()!);
        var spawn=Assert.Single(Rows("npcs/spawns.json","spawns"),r=>r.GetProperty("npc").GetInt32()==6663);
        Assert.Equal(129500160,spawn.GetProperty("map").GetInt64());
        Assert.Contains("Ue=-2488097",spawn.GetProperty("criterion").GetString()!);
        var binding=Assert.Single(Rows("quests/objectives.json","bindings"),r=>r.GetProperty("objective").GetInt32()==18961);
        Assert.Equal("beat",binding.GetProperty("kind").GetString());
        Assert.Equal(3648,binding.GetProperty("monster").GetInt32());
        Assert.Equal(129500160,Assert.Single(binding.GetProperty("fightMaps").EnumerateArray()).GetInt64());
        Assert.Equal(-2488097,binding.GetProperty("marks").GetInt32());
        Assert.True(binding.GetProperty("anyOrder").GetBoolean());

    }
}
