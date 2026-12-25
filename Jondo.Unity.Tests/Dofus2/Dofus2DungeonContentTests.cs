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
/// is a 2.07 map, every monster and key exists, grades are ones the monster has, a room is of one dungeon only and has
/// someone to fight, and a guardian stands at its entrance and has the reply that lets one in.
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
        Assert.True(dungeons.GetArrayLength() >= 59);
        // Dungeons may share a hall, whose branches the first of them lists.
        var places = Places();
        var owner = new Dictionary<long, int>();
        foreach (var d in dungeons.EnumerateArray())
        {
            int id = d.GetProperty("id").GetInt32();
            Assert.True(store.Contains((uint)d.GetProperty("entrance").GetInt64()), $"dungeon {id}: entrance");
            Assert.True(store.Contains((uint)d.GetProperty("exit").GetInt64()), $"dungeon {id}: exit");
            foreach (var key in d.GetProperty("keys").EnumerateArray()) Assert.Contains(key.GetInt32(), items);
            var rooms = d.GetProperty("rooms").EnumerateArray().ToList();
            Assert.NotEmpty(rooms);
            // A hall may have no branches: a room to walk out of. Branches always hang from a hall.
            bool opens = d.TryGetProperty("branches", out var branches);
            if (d.TryGetProperty("then", out var hall)) Assert.True(store.Contains((uint)hall.GetInt64()), $"dungeon {id}: hall");
            else Assert.False(opens, $"dungeon {id}: branches without a hall");
            if (opens) rooms.AddRange(branches.EnumerateArray());
            foreach (var room in rooms)
            {
                long map = room.GetProperty("map").GetInt64();
                Assert.True(owner.TryAdd(map, id), $"room {map} is of dungeons {owner[map]} and {id}");
                Assert.NotEqual(0, room.GetProperty("monsters").GetArrayLength());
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
            int reply = guardian.GetProperty("reply").GetInt32();
            Assert.Contains(reply, replies);
            Assert.True(places.Contains((npc, d.GetProperty("entrance").GetInt64())), $"dungeon {id}: guardian {npc} is not at the entrance");
            var tree = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile($"dofus2/dialogs/{npc}.json"))).RootElement;
            Assert.True(tree.GetProperty("messages").EnumerateObject().SelectMany(m => m.Value.EnumerateArray())
                .Any(r => r.GetProperty("reply").GetInt32() == reply && r.TryGetProperty("do", out var actions)
                    && actions.EnumerateArray().Any(a => a.GetString() == $"dungeon.enter:{id}")), $"dungeon {id}: its reply does not enter");
        }
    }

    /// <summary>Some rooms are split in parts that do not touch: one comes in where the group can be walked to.</summary>
    [Fact]
    public void One_comes_into_every_room_where_its_group_can_be_reached()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Maps.Open(client);
        var dungeons = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/dungeons.json"))).RootElement.GetProperty("dungeons");
        foreach (var d in dungeons.EnumerateArray())
        {
            var rooms = d.GetProperty("rooms").EnumerateArray().ToList();
            if (d.TryGetProperty("branches", out var branches)) rooms.AddRange(branches.EnumerateArray());
            foreach (var room in rooms.Where(r => r.TryGetProperty("cell", out _)))
            {
                long map = room.GetProperty("map").GetInt64();
                int group = room.GetProperty("cell").GetInt32();
                int arrival = Dofus2Dungeons.ArrivalCell(new Dofus2Dungeons.Room(map, group, []));
                Assert.True(arrival != group && Dofus2Maps.Reachable(map, group).Contains(arrival), $"room {map}: {arrival} to {group}");
            }
        }
    }

    /// <summary>Where each NPC stands: the 2.07 places and the later world's.</summary>
    private static HashSet<(int Npc, long Map)> Places()
    {
        static JsonElement Root(string file) => JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(file))).RootElement;
        static (int, long) Place(JsonElement s) => (s.GetProperty("npc").GetInt32(), s.GetProperty("map").GetInt64());
        var places = Root("dofus2/npcs.json").GetProperty("spawns").EnumerateArray().Select(Place).ToHashSet();
        foreach (var map in Root("npcs/official.json").GetProperty("maps").EnumerateArray())
            foreach (var spawn in map.GetProperty("spawns").EnumerateArray())
                places.Add((spawn.GetProperty("npc").GetInt32(), map.GetProperty("map").GetInt64()));
        // Those that stand on other maps of the client's own data, shared with the 3.6 world.
        places.UnionWith(Root("npcs/spawns.json").GetProperty("spawns").EnumerateArray().Select(Place));
        return places;
    }

    [Fact]
    public void Own_passages_join_2_07_maps_at_cells_one_can_stand_on()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        using var store = new MapStore(client);
        var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/teleporters.json"))).RootElement;
        foreach (var p in root.GetProperty("warps").EnumerateArray().Concat(root.GetProperty("floor").EnumerateArray()))
        {
            string where = $"{p.GetProperty("map")} to {p.GetProperty("toMap")}";
            Assert.True(store.Contains((uint)p.GetProperty("map").GetInt64()), where);
            Assert.True(store.GetMap((uint)p.GetProperty("toMap").GetInt64())!.Cells[p.GetProperty("toCell").GetInt32()].Mov, where);
            Assert.False(string.IsNullOrWhiteSpace(p.GetProperty("why").GetString()), where);
        }
        // One never lands on a passage of the floor: it would lead straight back.
        var floor = root.GetProperty("floor").EnumerateArray().Select(p => (p.GetProperty("map").GetInt64(), p.GetProperty("cell").GetInt32())).ToHashSet();
        foreach (var p in root.GetProperty("warps").EnumerateArray())
            Assert.DoesNotContain((p.GetProperty("toMap").GetInt64(), p.GetProperty("toCell").GetInt32()), floor);
    }

    [Theory]
    [InlineData(1, 8, 4)]
    [InlineData(4, 8, 4)]
    [InlineData(6, 8, 6)]
    [InlineData(8, 8, 8)]
    [InlineData(8, 3, 3)]
    public void A_room_fights_with_as_many_monsters_as_the_party_calls_for(int players, int members, int expected) =>
        Assert.Equal(expected, Dofus2Dungeons.GroupSize(players, members));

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
