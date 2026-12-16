using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class BountyInvasionTests
{
    [Fact]
    public void Only_the_real_roaming_group_starts_the_retreat_and_it_cannot_extend_it()
    {
        var wave = MobSpawnManager.VillageInvasion();
        Assert.False(wave.Cleared(603, 11, [2888]));
        Assert.False(wave.Defeated(603, [2970], 0, _ => true));
        Assert.False(wave.Defeated(622, [2891], 0, _ => true));
        Assert.False(wave.Defeated(622, [2970], 0, _ => false));
        Assert.False(wave.Withholding(603));
        Assert.True(wave.Defeated(622, [2890, 2970], 100, id => id == 2970));
        Assert.False(wave.Defeated(622, [2970], 500, _ => true));
        Assert.True(wave.Withholding(603));
        Assert.False(wave.Withholding(622));
        Assert.False(wave.Withdrawing(3600099));
        Assert.True(wave.Withdrawing(3600100));
    }

    [Fact]
    public void A_returning_bounty_repopulates_each_cleared_map_once_and_spares_unrelated_groups()
    {
        var wave = MobSpawnManager.VillageInvasion();
        Assert.True(wave.Defeated(622, [2970], 0, _ => true));
        Assert.False(wave.Cleared(622, 40, [2889]));
        Assert.False(wave.Cleared(603, 42, [2892]));
        Assert.True(wave.Cleared(603, 10, [2888, 2892]));
        Assert.True(wave.Cleared(603, 10, [2891]));
        Assert.True(wave.Cleared(603, 20, [2889, 2890]));
        Assert.Empty(wave.Returned(2892));
        Assert.True(wave.Withholding(603));
        Assert.Equal(new long[] { 10, 20 }, wave.Returned(2970).Order());
        Assert.False(wave.Withholding(603));
        Assert.False(wave.Withdrawing(long.MaxValue));
        Assert.Empty(wave.Returned(2970));
    }

    [Fact]
    public void Albert_checks_the_cave_and_every_invading_species_before_accepting_the_convoy()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/dialogues.json")));
        var offer = doc.RootElement.GetProperty("dialogues").EnumerateArray()
            .Where(d => d.GetProperty("npc").GetInt32() == 1373)
            .SelectMany(d => d.GetProperty("lines").EnumerateArray())
            .SelectMany(l => l.GetProperty("choices").EnumerateArray())
            .Single(c => c.GetProperty("reply").GetInt32() == 8246);
        Assert.Equal(4102, offer.GetProperty("completes").GetInt32());
        string criterion = offer.GetProperty("criterion").GetString()!;
        Assert.Contains("Qo>4101&Ss!", criterion);
        string gate = criterion[criterion.IndexOf("Ss!", StringComparison.Ordinal)..];
        bool CanDeliver(Func<int, int, bool?> present)
        {
            var facts = new PlayerCriteria.Facts(null, null, null, 0, _ => 0, LiveMonsterInSubarea: present);
            return Criterion.Met(gate, condition => PlayerCriteria.Resolve(condition, facts));
        }
        Assert.False(CanDeliver((_, _) => null));
        Assert.False(CanDeliver((m, area) => m == 2970 && area == 622));
        foreach (int id in new[] { 2888, 2889, 2890, 2891 })
            Assert.False(CanDeliver((m, area) => m == id && area == 603));
        Assert.True(CanDeliver((m, area) => m == 2892 || (m == 2888 && area == 622)));
    }
}
