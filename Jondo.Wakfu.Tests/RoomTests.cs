using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The rooms of the dungeons are the same in every run: who waits in each, the cells of both sides, and that of the boss. What players tell of one goes before what is drawn.</summary>
public sealed class RoomTests
{
    private static Dungeons Load(string? content = null) => new(MapTests.Client!, new WorldMaps(MapTests.Client!), Monster.All(MapTests.Client!), content ?? new WakfuSettings().ContentFolder);

    /// <summary>Two servers draw the same for each room, all the kinds of a dungeon are in some of its rooms, and the boss is in his.</summary>
    [Fact]
    public void Every_room_has_the_same_group_each_time()
    {
        if (MapTests.Client is null)
            return;
        Dungeons one = Load(), other = Load();
        List<string> wrong = [];
        foreach (Dungeon dungeon in one.All)
        {
            var areas = one.AreasOf(dungeon.World);
            foreach (var (area, again) in areas.Zip(other.AreasOf(dungeon.World)))
            {
                if (!area.Together)
                    wrong.Add($"{area.Name}: drawn each time");
                if (area.Lot == 0 || area.Lot != again.Lot || !area.Monsters.SequenceEqual(again.Monsters) || area.Placement?.Monsters[0] != again.Placement?.Monsters[0])
                    wrong.Add($"{area.Name}: not the same");
                if (area.Boss != 0 && area.Together && area.Monsters.Count(kind => kind == area.Boss) != 1)
                    wrong.Add($"{area.Name}: {area.Monsters.Count(kind => kind == area.Boss)} bosses");
                if (area.Boss != 0 && area.Placement is { Roams: false } told && told.Leader != area.Boss)
                    wrong.Add($"{area.Name}: the boss anywhere");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.Equal(325, one.All.Sum(dungeon => one.AreasOf(dungeon.World).Count));
        // All the kinds of a dungeon are somewhere in it: there are quests that ask for each.
        HashSet<long> known = [.. JsonDocument.Parse(File.ReadAllText(Path.Combine(new WakfuSettings().ContentFolder!, "dungeons.json")), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
            .RootElement.GetProperty("groups").EnumerateArray().Select(each => each.GetProperty("world").GetInt64()), .. ToldRoom.Load(new WakfuSettings().ContentFolder).Keys.Select(each => each.World)];
        Dungeon[] without = [.. one.All.Where(dungeon => !known.Contains(dungeon.World) && one.AreasOf(dungeon.World).Count > 0 && dungeon.Monsters
            .Where(kind => Monster.All(MapTests.Client!)[kind].Rank is MonsterRank.Common or MonsterRank.Dominant).Except(one.AreasOf(dungeon.World).SelectMany(area => area.Monsters)).Any())];
        Assert.True(without.Length == 0, string.Join(" ", without.Select(dungeon => dungeon.World)));
    }

    /// <summary>The gallery of the blast hole: its groups wait at the mouth of a chamber and are fought in all of it, and not in what there is around them.</summary>
    [Theory]
    [InlineData("Gallery guards", 3, 16, 220)]
    [InlineData("Drill key", 3, 46, 226)]
    [InlineData("Baxtock Sterman", 7, 46, 226)]
    public void Whoever_waits_at_the_mouth_of_a_chamber_is_fought_in_the_whole_of_it(string name, int size, int west, int cells)
    {
        if (MapTests.Client is null)
            return;
        Dungeons dungeons = Load();
        MonsterArea area = dungeons.InChambers(MonsterArea.Load(new WakfuSettings().ContentFolder)).Single(each => each.World == 987 && each.Name == name);
        Assert.Equal(size, area.Monsters.Count);
        HashSet<string> sides = [];
        for (int run = 0; run < 4; run++)
        {
            Arena arena = dungeons.FieldOf(area)!;
            Assert.Equal((cells, west), (arena.Count, arena.All.Min(cell => cell.X)));
            Challenger[] monsters = [.. area.Monsters.Select((kind, at) => new Challenger(-1 - at, ActorKind.Monster, kind, 15, new Place(987, area.X, area.Y, 0)) { Health = 100 })];
            var fight = new Fight(1, arena, [.. Enumerable.Range(1, 6).Select(id => new Challenger(id, ActorKind.Player, 8, 15, new Place(987, area.X - 1, area.Y, 0)) { Health = 100 })], monsters, new HandClock(), _ => Task.CompletedTask,
                drawnOnce: new RoomDraw(area.Lot, area.Field!.Value.Start, 0));
            Assert.Equal(6 + size, fight.Fighters.Select(each => each.Cell).Distinct().Count());
            sides.Add(string.Join(" ", arena.All.Where(cell => arena.SideOf(cell) is not null).OrderBy(cell => cell.X).ThenBy(cell => cell.Y).Select(cell => $"{cell.X},{cell.Y}:{arena.SideOf(cell)}")));
        }

        Assert.Single(sides);
    }

    /// <summary>What is told of a room is of the client and fits it: kinds that it has, no more than a side holds, and the boss of the dungeon in the last room alone.</summary>
    [Fact]
    public void What_is_told_of_the_rooms_is_coherent()
    {
        if (MapTests.Client is null)
            return;
        Dungeons dungeons = Load();
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(MapTests.Client);
        foreach (var ((world, room), told) in ToldRoom.Load(new WakfuSettings().ContentFolder).Where(each => each.Value.Monsters.Count > 0))
        {
            IReadOnlyList<MonsterArea> areas = dungeons.AreasOf(world);
            MonsterArea area = areas[room - 1];
            Assert.All(told.Monsters, kind => Assert.True(kinds.ContainsKey(kind), $"world {world}, room {room}: {kind}"));
            Assert.InRange(told.Monsters.Count, 1, 8);
            Assert.Equal(told.Monsters.Order(), area.Monsters.Order());
            Assert.Equal(room == areas.Count ? 1 : 0, told.Monsters.Count(kind => kind == areas[^1].Boss));
            Assert.True(area.Boss == 0 || told.Monsters[0] == area.Boss, $"world {world}, room {room}: the boss is not the first");
        }
    }

    /// <summary>A room whose cells nobody has told: the same ones for each side in every fight, and the boss always in the same one, whoever is attacked and wherever from.</summary>
    [Fact]
    public void The_cells_drawn_for_a_room_are_always_the_same()
    {
        if (MapTests.Client is null)
            return;
        Dungeons dungeons = Load();
        foreach (MonsterArea area in dungeons.All.SelectMany(dungeon => dungeons.AreasOf(dungeon.World)).Where(area => area is { Placement: null, Boss: not 0 }).Where((_, at) => at % 9 == 0))
        {
            HashSet<Cell> his = [];
            HashSet<string> sides = [];
            HashSet<(int, int)> others = [];
            for (int run = 0; run < 6; run++)
            {
                Arena arena = dungeons.FieldOf(area)!;
                Challenger[] monsters = [.. area.Monsters.Select((kind, at) => new Challenger(-1 - at, ActorKind.Monster, kind, 50, new Place(area.World, area.X, area.Y, 0)) { Health = 100 })];
                monsters = [.. monsters.Skip(run % monsters.Length), .. monsters.Take(run % monsters.Length)];
                Cell from = arena.All.ElementAt(run * 7 % arena.Count);
                var fight = new Fight(1, arena, [new Challenger(1, ActorKind.Player, 8, 50, new Place(area.World, from.X, from.Y, from.Altitude)) { Health = 100 }], monsters, new HandClock(), _ => Task.CompletedTask,
                    drawnOnce: new RoomDraw(area.Lot, area.Field!.Value.Start, area.Boss));
                Assert.Equal(monsters.Select(each => each.Id), fight.Fighters.Skip(1).Select(each => each.Id));
                his.Add(fight.Fighters.Single(each => each.Who.Breed == area.Boss).Cell);
                sides.Add(string.Join(" ", arena.All.Where(cell => arena.SideOf(cell) is not null).OrderBy(cell => cell.X).ThenBy(cell => cell.Y).Select(cell => $"{cell.X},{cell.Y}:{arena.SideOf(cell)}")));
                others.UnionWith(fight.Fighters.Skip(1).Where(each => each.Who.Breed != area.Boss).Select(each => (each.Cell.X, each.Cell.Y)));
            }

            Assert.Single(his);
            Assert.Single(sides);
            Assert.True(area.Monsters.Count < 3 || others.Count > area.Monsters.Count, area.Name);      // the others begin in any of theirs
        }

        // And so where they are known, whether somebody has told which is his or not; but for the one that has been seen on more than one.
        foreach (MonsterArea area in dungeons.All.SelectMany(dungeon => dungeons.AreasOf(dungeon.World)).Where(area => area is { Placement.Roams: false, Boss: not 0 }))
        {
            HashSet<Cell> his = [];
            for (int run = 0; run < 4; run++)
            {
                Challenger[] monsters = [.. area.Monsters.Select((kind, at) => new Challenger(-1 - at, ActorKind.Monster, kind, 50, new Place(area.World, area.X, area.Y, 0))
                    { Health = 100, Radius = Monster.All(MapTests.Client!)[kind].Radius })];
                monsters = [.. monsters.Skip(run % monsters.Length), .. monsters.Take(run % monsters.Length)];
                var fight = new Fight(1, dungeons.FieldOf(area)!, [new Challenger(1, ActorKind.Player, 8, 50, area.Placement!.Start) { Health = 100 }], monsters, new HandClock(), _ => Task.CompletedTask, placement: area.Placement);
                his.Add(fight.Fighters.Single(each => each.Who.Breed == area.Boss).Cell);
            }

            Assert.True(his.Count == 1, $"{area.Name}: {string.Join(" ", his)}");
        }
    }

    /// <summary>What is written of a room in rooms.json is what there is: who waits there, the ground, and the cell of the boss.</summary>
    [Fact]
    public void A_room_told_by_a_player_goes_before_what_is_drawn()
    {
        if (MapTests.Client is null)
            return;
        string from = new WakfuSettings().ContentFolder!, folder = Directory.CreateTempSubdirectory("rooms").FullName;
        try
        {
            foreach (string file in new[] { "dungeons.json", "placements.json", "gates.json" }.Where(file => File.Exists(Path.Combine(from, file))))
                File.Copy(Path.Combine(from, file), Path.Combine(folder, file));
            MonsterArea[] before = [.. Load(folder).AreasOf(902)];
            Assert.Equal(4, before.Length);
            string[] ground = [.. Enumerable.Repeat("-----------", 4), "--P--P--P--", "-----------", "---M-B-M---", "----I-M----", "-----------"];
            (int x, int y) = (before[^1].X - 5, before[^1].Y - 6);
            File.WriteAllText(Path.Combine(folder, "rooms.json"), JsonSerializer.Serialize(new { rooms = new object[]
            {
                new { world = 902, room = 2, monsters = new[] { new[] { before[0].Monsters[0], 5 } } },
                new { world = 902, room = 4, monsters = new[] { new[] { before[^1].Boss, 1 }, new[] { before[0].Monsters[0], 2 } }, corner = new[] { x, y }, ground },
            } }));
            MonsterArea[] after = [.. Load(folder).AreasOf(902)];
            Assert.Equal(Enumerable.Repeat(before[0].Monsters[0], 5), after[1].Monsters);
            Assert.Equal(before[1].Placement!.Players, after[1].Placement!.Players);                    // of its cells nothing was told
            Assert.Equal(before[0].Monsters, after[0].Monsters);
            Assert.Equal((true, 3), (after[^1].Together, after[^1].Monsters.Count));
            Placement told = after[^1].Placement!;
            Assert.Equal((after[^1].Boss, (x + 5, y + 6), (x + 4, y + 7)), (told.FirstMonster, told.Monsters[0], told.Meddler));
            Assert.Equal((3, 4, 99), (told.Players.Count, told.Monsters.Count, told.Ground!.Count));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
