using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class AmaknaHarvestTests
{
    private static NpcHarvests.Site Site(long map = 1, int npc = 7153)
        => new(map,npc,73349,28437,7395,"Qa=2487",0,20,50);

    [Fact]
    public void Cooldown_is_character_and_site_specific_and_expires_at_twenty_minutes()
    {
        DateTime now = new(2026,1,1,0,0,0,DateTimeKind.Utc);
        var state = new NpcHarvests.HarvestState(() => now);
        var site = Site();
        Assert.True(state.TryReserve(1,site));
        Assert.False(state.TryReserve(1,site));
        Assert.True(state.Available(2,site));
        Assert.True(state.Available(1,Site(2)));
        state.Complete(1,site);
        now = now.AddMinutes(19).AddSeconds(59);
        Assert.False(state.Available(1,site));
        now = now.AddSeconds(1);
        Assert.True(state.TryReserve(1,site));
    }

    [Fact]
    public void Fight_outcome_is_single_use_and_a_loss_reopens_the_site()
    {
        var state = new NpcHarvests.HarvestState(() => DateTime.UtcNow);
        var site = Site();
        Assert.True(state.TryReserve(11,site));
        state.BindFight(11,5,site);
        Assert.Equal(site,state.ForFight(11,5));
        Assert.Null(state.ForFight(12,5));
        Assert.Null(state.TakeFight(12,5));
        Assert.Equal(site,state.TakeFight(11,5));
        Assert.Null(state.TakeFight(11,5));
        state.Release(11,site);
        Assert.True(state.TryReserve(11,site));
        state.BindFight(11,6,site);
        Assert.Equal(site,state.TakeFight(11,6));
        state.Complete(11,site);
        Assert.False(state.Available(11,site));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Protector_reward_replaces_the_native_drop_instead_of_stacking(int count)
    {
        var loot = new Dictionary<int,int> { [28437] = 1, [23891] = 2 };
        var own = new Dictionary<int,int> { [28437] = 1, [23891] = 2 };
        NpcHarvests.ApplyReward(Site(),loot,own,count);
        Assert.Equal(count,loot[28437]);
        Assert.Equal(count,own[28437]);
        Assert.Equal(2,loot[23891]);
        Assert.Equal(2,own[23891]);
        NpcHarvests.ApplyReward(Site(),loot,own,count);
        Assert.Equal(count,loot[28437]);
    }

    [Fact]
    public void Thirty_resource_sites_have_six_distinct_items_actual_reply_ids_and_ghost_requirement()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(NpcHarvests.AuthoredFile)));
        var rows = doc.RootElement.GetProperty("sites").EnumerateArray().ToArray();
        Assert.Equal(30,rows.Length);
        Assert.Equal(30,rows.Select(r => r.GetProperty("map").GetInt64()).Distinct().Count());
        foreach (var group in rows.GroupBy(r => r.GetProperty("npc").GetInt32()))
        {
            int npc = group.Key;
            Assert.InRange(npc,7153,7158);
            Assert.Equal(5,group.Count());
            foreach (var r in group)
            {
                var map = r.GetProperty("map").GetInt64();
                var site = Assert.IsType<NpcHarvests.Site>(NpcHarvests.At(map,npc));
                Assert.Equal(28437+npc-7153,site.Item);
                Assert.Equal(73349+npc-7153,site.Reply);
                Assert.Equal(7395,site.Monster);
                // The guardian's grade carries the region's element: no grade is shared by two regions.
                Assert.Equal(npc-7153,site.Grade);
                Assert.Equal(20,site.CooldownMinutes);
                Assert.Equal(npc==7158 ? 88 : 0,site.Alteration);
                Assert.Contains("Qa=2487",site.Criterion);
                Assert.Contains("Ue=-2487004",site.Criterion);
            }
        }
        Assert.Null(NpcHarvests.At(1,1));
        Assert.True(NpcHarvests.Visible(1,1,0));
    }

    [Fact]
    public void Each_pact_points_at_the_resource_of_its_region_and_the_road_of_the_dead_needs_the_elixir()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(NpcHarvests.AuthoredFile)));
        var pacts = doc.RootElement.GetProperty("pacts").EnumerateArray().ToArray();
        Assert.Equal(6,pacts.Length);
        foreach (var row in pacts)
        {
            var pact = Assert.IsType<NpcHarvests.Pact>(NpcHarvests.PactAt(row.GetProperty("map").GetInt64(),row.GetProperty("npc").GetInt32()));
            int region = pact.Npc == 5879 ? 5 : pact.Npc-7148;
            Assert.Equal(28437+region,pact.Item);
            Assert.Equal(72601+region,pact.Reply);
            Assert.Equal(1610+region,pact.Empty);
            Assert.Equal(region == 5 ? 88 : 0,pact.Alteration);
        }
        Assert.Equal(6,pacts.Select(r => r.GetProperty("item").GetInt32()).Distinct().Count());
        Assert.False(NpcHarvests.Visible(206832642,5879,0));
    }

    [Fact]
    public void A_pact_goes_on_to_the_next_resource_once_one_is_gathered()
    {
        DateTime now = new(2026,1,1,0,0,0,DateTimeKind.Utc);
        var state = new NpcHarvests.HarvestState(() => now);
        var sites = new[] { Site(1), Site(2) };
        Assert.Equal(1,NpcHarvests.Ready(state,sites,7,28437)?.Map);
        state.Complete(7,sites[0]);
        Assert.Equal(2,NpcHarvests.Ready(state,sites,7,28437)?.Map);
        state.Complete(7,sites[1]);
        Assert.Null(NpcHarvests.Ready(state,sites,7,28437));
        Assert.Equal(1,NpcHarvests.Ready(state,sites,8,28437)?.Map);
        Assert.Null(NpcHarvests.Ready(state,sites,8,28438));
        now = now.AddMinutes(20);
        Assert.Equal(1,NpcHarvests.Ready(state,sites,7,28437)?.Map);
    }
}
