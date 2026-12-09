using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class AmaknaProtectorForgeTests
{
    private static JsonElement[] Rows(string file, string list)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(file)));
        return doc.RootElement.GetProperty(list).EnumerateArray().Select(x=>x.Clone()).ToArray();
    }

    private static JsonElement Choice(int npc, long map, int message, int reply)
        => Assert.Single(Assert.Single(Assert.Single(Rows("npcs/dialogues.json","dialogues"),
            r=>r.GetProperty("npc").GetInt32()==npc && r.GetProperty("map").GetInt64()==map)
            .GetProperty("lines").EnumerateArray(),l=>l.GetProperty("message").GetInt32()==message)
            .GetProperty("choices").EnumerateArray(), c=>c.GetProperty("reply").GetInt32()==reply);

    [Fact]
    public void Clock_preserves_normal_message_and_gate_requires_all_sigils()
    {
        var clock=Assert.Single(Rows("interactives/messages.json","messages"),r=>r.GetProperty("map").GetInt64()==183763982 && r.GetProperty("element").GetInt32()==511638);
        Assert.Equal(120,clock.GetProperty("message").GetInt32());
        var entry=Assert.Single(clock.GetProperty("cases").EnumerateArray());
        Assert.Equal(204211202,entry.GetProperty("toMap").GetInt64());
        var exchange=Choice(6354,204211202,54245,72721);
        Assert.Equal(Enumerable.Range(28688,12),exchange.GetProperty("takesAll").EnumerateArray().Select(x=>x.GetInt32()));
        var gate=exchange.GetProperty("criterion").GetString()!;
        for(int i=28688;i<28700;i++) Assert.Contains($"PO={i}",gate);
        for(int i=18956;i<=18966;i++) Assert.Contains($"Qo>{i}",gate);
        Assert.Contains("Ue!-2488090",gate);
        Assert.Equal(-2488090,exchange.GetProperty("marks").GetInt32());
        Assert.Equal(183763984,exchange.GetProperty("teleport").GetInt64());
    }

    [Fact]
    public void Forge_uses_native_chest_and_workshop_not_free_shield()
    {
        var chest=Assert.Single(Rows("interactives/messages.json","messages"),r=>r.GetProperty("map").GetInt64()==183763984 && r.GetProperty("element").GetInt32()==534982);
        var gift=Assert.Single(chest.GetProperty("gives").EnumerateArray());
        Assert.Equal(29117,gift.GetProperty("item").GetInt32());
        Assert.Equal(12,gift.GetProperty("count").GetInt32());
        var gate=chest.GetProperty("criterion").GetString()!;
        Assert.Contains("Ue=-2488090",gate); Assert.Contains("Ue=-2488091",gate);
        Assert.Contains("PO!29117",gate); Assert.Contains("PO!29110",gate);
        foreach(var ingredient in new[]{"13367,1","19916,0","750,5","13988,3","29379,23","397,2","21217,0"})
            Assert.Contains("PO>"+ingredient,gate);
        var station=Assert.Single(Rows("interactives/workshops.json","stations"),r=>r.GetProperty("map").GetInt64()==183763984 && r.GetProperty("element").GetInt32()==534983);
        Assert.Equal(417,Assert.Single(station.GetProperty("skills").EnumerateArray()).GetInt32());
        var binding=Assert.Single(Rows("quests/objectives.json","bindings"),r=>r.GetProperty("objective").GetInt32()==18967);
        Assert.Equal("order",binding.GetProperty("kind").GetString());
        foreach(int reply in new[]{72711,72718})
        {
            var after=Choice(6354,183763984,54239,reply);
            Assert.Equal(18967,after.GetProperty("completes").GetInt32());
            Assert.Contains("PO=29110",after.GetProperty("criterion").GetString()!);
            Assert.Contains("Qo<18967",after.GetProperty("criterion").GetString()!);
            Assert.Contains("Ue=-2488091",after.GetProperty("criterion").GetString()!);
            Assert.Equal(-2488092,after.GetProperty("marks").GetInt32());
        }
        Assert.Equal(Enumerable.Range(18956,11),binding.GetProperty("afterObjectives").EnumerateArray().Select(x=>x.GetInt32()));
    }

    [Fact]
    public void Season_prayers_are_distinct_across_all_room_variants_and_gated()
    {
        long[] bases=[101450240,101451264,101452288,101453312];
        Assert.Equal(0,ProtectorBlessingHandler.SeasonMark(101450251));
        Assert.Contains("Qa=2488",ProtectorBlessingHandler.Criterion);
        Assert.Contains("Qo>18967",ProtectorBlessingHandler.Criterion);
        Assert.Contains("Qo<18968",ProtectorBlessingHandler.Criterion);
        Assert.Contains("PO=29110",ProtectorBlessingHandler.Criterion);
        Assert.Contains("Ue=-2488092",ProtectorBlessingHandler.Criterion);
        for(int i=0;i<bases.Length;i++)
        foreach(var offset in new[]{1,3,5,7})
        {
            long map=bases[i]+offset;
            Assert.Equal(-2488093-i,ProtectorBlessingHandler.SeasonMark(map));
            var choice=Choice(7326,map,54570,73180);
            Assert.Equal(29110,choice.GetProperty("takes").GetInt32());
            Assert.Equal(29133,choice.GetProperty("gives").GetInt32());
            Assert.Equal(18968,choice.GetProperty("completes").GetInt32());
            var gate=choice.GetProperty("criterion").GetString()!;
            for(int j=0;j<4;j++) Assert.Contains($"Ue={-2488093-j}",gate);
        }
    }
}
