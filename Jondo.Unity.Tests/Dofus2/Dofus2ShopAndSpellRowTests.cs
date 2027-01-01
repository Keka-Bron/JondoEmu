using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// The 2.07 shops (content/dofus2/shops.json), the staff's commands and the spell rows handed to the effect engine,
/// against the 2.07 client's data. Needs the 2.07 client; without it the data checks check nothing.
/// </summary>
public sealed class Dofus2ShopAndSpellRowTests
{
    /// <summary>".item 2469 max" rolled the dice all the same. The best is the most of what an item adds and the least of what it takes.</summary>
    [Fact]
    public void The_best_copy_of_an_item_has_the_top_of_every_roll()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Items.Open(client);
        int adds = 0, takes = 0;
        foreach (var template in Dofus2Items.All.Where(Dofus2ItemEffects.IsWorn))
        {
            var best = Dofus2ItemEffects.Fresh(template, best: true);
            foreach (var line in template.Lines.Where(l => l is { Num: > 0, Value: 0 } && l.Side > l.Num))
            {
                if (Dofus2Stats.StatOf(line.Id) is not { } stat || template.Lines.Count(l => l.Id == line.Id) > 1) continue;
                if (!best.Exists(e => e.EffectId == line.Id)) continue;
                Assert.Contains((line.Id, stat.Sign > 0 ? line.Side : line.Num), best);
                if (stat.Sign > 0) adds++; else takes++;
            }
        }
        Assert.True(adds > 1000 && takes > 50, $"{adds} that add, {takes} that take");
    }

    /// <summary>".shop", which was only in the 3.x worlds: to the map where every item is for sale.</summary>
    [Fact]
    public void The_shop_command_takes_to_the_map_with_most_sellers()
    {
        Dofus2Shops.Open();
        Assert.Equal((88212234L, 20), Dofus2Shops.Market);
    }

    [Fact]
    public void Every_item_of_the_client_is_sold_by_a_seller_who_can_sell()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        string common = Path.Combine(client, "data", "common");
        var npcs = D2oFile.Open(Path.Combine(common, "Npcs.d2o")).ReadAll().ToDictionary(n => Convert.ToInt32(n["id"]));
        var types = D2oFile.Open(Path.Combine(common, "Items.d2o")).ReadAll().Select(i => Convert.ToInt32(i["typeId"])).ToHashSet();
        var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/shops.json"))).RootElement;
        var spawns = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/npcs.json"))).RootElement.GetProperty("spawns")
            .EnumerateArray().Select(s => (s.GetProperty("map").GetInt64(), s.GetProperty("npc").GetInt32())).ToHashSet();
        // The 3.6 placements are read too.
        foreach (var map in JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/official.json"))).RootElement.GetProperty("maps").EnumerateArray())
            foreach (var spawn in map.GetProperty("spawns").EnumerateArray())
                spawns.Add((map.GetProperty("map").GetInt64(), spawn.GetProperty("npc").GetInt32()));
        // So are the quests' people, when they are there for everybody.
        foreach (var spawn in JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/quests/npcs.json"))).RootElement.GetProperty("spawns").EnumerateArray())
            if (!spawn.TryGetProperty("criterion", out var asked) || string.IsNullOrEmpty(asked.GetString()))
                spawns.Add((spawn.GetProperty("map").GetInt64(), spawn.GetProperty("npc").GetInt32()));

        var sold = new HashSet<int>();
        var parts = new Dictionary<string, List<int>>();
        foreach (var shop in root.GetProperty("shops").EnumerateArray())
        {
            int npc = shop.GetProperty("npc").GetInt32();
            var maps = shop.TryGetProperty("maps", out var several)
                ? several.EnumerateArray().Select(m => m.GetInt64()).ToList() : [shop.GetProperty("map").GetInt64()];
            Assert.True(npcs.TryGetValue(npc, out var template), $"shop NPC {npc} is not in the client");
            Assert.Contains(Dofus2Shops.BuySellAction, ((IList)template!["actions"]!).Cast<object>().Select(Convert.ToInt32));
            Assert.All(maps, map => Assert.Contains((map, npc), spawns));
            Assert.False(string.IsNullOrWhiteSpace(shop.GetProperty("why").GetString()));
            if (!shop.TryGetProperty("itemTypes", out _)) continue;
            var mine = shop.GetProperty("itemTypes").EnumerateArray().Select(t => t.GetInt32()).ToList();
            sold.UnionWith(mine);
            // A list split in parts has every part, each once.
            if (shop.TryGetProperty("parts", out var p))
            {
                string key = string.Join(",", mine);
                if (!parts.TryGetValue(key, out var seen)) parts[key] = seen = [];
                seen.Add(shop.GetProperty("part").GetInt32());
                if (seen.Count == p.GetInt32()) Assert.Equal(Enumerable.Range(1, p.GetInt32()), seen.Order());
            }
        }
        Assert.Empty(types.Except(sold));
    }

    [Fact]
    public void Every_staff_command_of_the_2x_world_has_its_usage_and_a_role()
    {
        foreach (var command in new[] { ".kamas", ".level", ".teleport", ".item", ".itemset", ".heal", ".who", ".whoami",
                                         ".where", ".mapinfo", ".goto", ".summon", ".kick", ".announce", ".win", ".save" })
        {
            Assert.True(CommandHandler.UsageKeys.ContainsKey(command), command);
            foreach (var language in new[] { "es", "en", "fr" })
                Assert.False(string.IsNullOrEmpty(CommandTexts.Get(language, "usage." + command[1..])));
        }
    }

    [Fact]
    public void Every_class_spell_row_reaches_the_engine_with_a_zone_it_draws()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        string common = Path.Combine(client, "data", "common");
        var levels = D2oFile.Open(Path.Combine(common, "SpellLevels.d2o"));
        var classSpells = D2oFile.Open(Path.Combine(common, "Breeds.d2o")).ReadAll()
            .SelectMany(b => ((IList)b["breedSpellsId"]!).Cast<object>().Select(Convert.ToInt32)).ToHashSet();
        var shapes = new HashSet<int> { 'P', 'C', 'X', 'L', 'T', 'Q', 'V', 'A', 'O', 'U', '-' };
        int rows = 0;
        foreach (var spell in D2oFile.Open(Path.Combine(common, "Spells.d2o")).ReadAll().Where(s => classSpells.Contains(Convert.ToInt32(s["id"]))))
        {
            foreach (int levelId in ((IList)spell["spellLevels"]!).Cast<object>().Select(Convert.ToInt32))
            {
                var level = levels.GetObject(levelId)!;
                foreach (var key in new[] { "effects", "criticalEffect" })
                {
                    var raw = ((IList)level[key]!).Cast<Dictionary<string, object?>>().ToList();
                    var written = JsonDocument.Parse(Dofus2SpellRows.Write(raw, 1)).RootElement.EnumerateArray().ToList();
                    Assert.Equal(raw.Count, written.Count);
                    foreach (var (row, json) in raw.Zip(written))
                    {
                        rows++;
                        var (shape, size, _) = Dofus2SpellRows.Zone(row.GetValueOrDefault("rawZone") as string);
                        Assert.Contains(shape, shapes);
                        Assert.Equal(shape, json.GetProperty("zoneDescr").GetProperty("shape").GetInt32());
                        Assert.Equal(size, json.GetProperty("zoneDescr").GetProperty("param1").GetInt32());
                        int target = Convert.ToInt32(row["targetId"]);
                        Assert.Equal(target == 0 ? "" : $"#{target}", json.GetProperty("targetMask").GetString());
                    }
                }
            }
        }
        Assert.True(rows > 5000, $"{rows} rows");
    }

    [Theory]
    [InlineData("P", 'P', 0, 0)]
    [InlineData("C3", 'C', 3, 0)]
    [InlineData("C2,0", 'C', 2, 0)]
    [InlineData("X3,1", 'X', 3, 1)]
    [InlineData("", 'P', 0, 0)]
    public void A_raw_zone_reads_as_the_client_reads_it(string raw, char shape, int size, int minSize)
        => Assert.Equal((shape, size, minSize), Dofus2SpellRows.Zone(raw));
}
