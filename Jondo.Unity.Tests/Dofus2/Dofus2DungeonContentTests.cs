using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// content/dofus2/dungeons.json and monster_spawns.json against the 2.07 client's data: every room, entrance and exit
/// is a 2.07 map, every monster and key exists, grades are ones the monster has, and a guardian's reply is its own.
/// Needs the 2.07 client; without it it checks nothing.
/// </summary>
public sealed class Dofus2DungeonContentTests
{
    [Fact]
    public void Dungeons_use_the_2_07_maps_monsters_keys_and_guardian_replies()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        string common = Path.Combine(client, "data", "common");
        using var store = new MapStore(client);
        var monsters = D2oFile.Open(Path.Combine(common, "Monsters.d2o")).ReadAll()
            .ToDictionary(m => Convert.ToInt32(m["id"]), m => ((IList)m["grades"]!).Count);
        var items = D2oFile.Open(Path.Combine(common, "Items.d2o")).ReadAll().Select(i => Convert.ToInt32(i["id"])).ToHashSet();
        var npcs = D2oFile.Open(Path.Combine(common, "Npcs.d2o")).ReadAll().ToDictionary(n => Convert.ToInt32(n["id"]));
        var dungeons = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/dungeons.json"))).RootElement.GetProperty("dungeons");
        Assert.NotEqual(0, dungeons.GetArrayLength());
        foreach (var d in dungeons.EnumerateArray())
        {
            int id = d.GetProperty("id").GetInt32();
            Assert.True(store.Contains((uint)d.GetProperty("entrance").GetInt64()), $"dungeon {id}: entrance");
            Assert.True(store.Contains((uint)d.GetProperty("exit").GetInt64()), $"dungeon {id}: exit");
            foreach (var key in d.GetProperty("keys").EnumerateArray()) Assert.Contains(key.GetInt32(), items);
            var rooms = d.GetProperty("rooms").EnumerateArray().ToList();
            Assert.NotEmpty(rooms);
            Assert.Equal(rooms.Count, rooms.Select(r => r.GetProperty("map").GetInt64()).Distinct().Count());
            foreach (var room in rooms)
            {
                long map = room.GetProperty("map").GetInt64();
                Assert.True(store.Contains((uint)map), $"dungeon {id}: room {map}");
                if (room.TryGetProperty("cell", out var cell)) Assert.True(store.GetMap((uint)map).Cells[cell.GetInt32()].Mov, $"room {map}: cell");
                foreach (var m in room.GetProperty("monsters").EnumerateArray())
                {
                    Assert.True(monsters.TryGetValue(m[0].GetInt32(), out int grades), $"room {map}: monster {m[0]}");
                    Assert.InRange(m[1].GetInt32(), 1, grades);
                }
            }
            if (!d.TryGetProperty("guardian", out var guardian)) continue;
            int npc = guardian.GetProperty("npc").GetInt32();
            var replies = ((IList)npcs[npc]["dialogReplies"]!).Cast<IList>().Select(r => Convert.ToInt32(r[0])).ToHashSet();
            Assert.Contains(guardian.GetProperty("reply").GetInt32(), replies);
        }
    }

    [Fact]
    public void Wild_monsters_are_2_07_monsters_of_2_07_subareas()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        string common = Path.Combine(client, "data", "common");
        var monsters = D2oFile.Open(Path.Combine(common, "Monsters.d2o")).ReadAll().Select(m => Convert.ToInt32(m["id"])).ToHashSet();
        var subAreas = D2oFile.Open(Path.Combine(common, "SubAreas.d2o")).ReadAll().Select(s => Convert.ToInt32(s["id"])).ToHashSet();
        var spawns = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/monster_spawns.json"))).RootElement.GetProperty("subareas");
        Assert.True(spawns.EnumerateObject().Count() > 200);
        foreach (var subArea in spawns.EnumerateObject())
        {
            Assert.Contains(int.Parse(subArea.Name), subAreas);
            foreach (var m in subArea.Value.EnumerateArray())
            {
                Assert.Contains(m.GetProperty("monster").GetInt32(), monsters);
                Assert.InRange(m.GetProperty("frequency").GetDouble(), 0.01, 1);
            }
        }
    }
}
