using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// Where the monsters of the 2.07 world stand: each in its region, none inside a building, the great ones by themselves
/// and the training dummies in the Kanojedos; and the doors of those.
/// </summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2SpawnPlacesTests
{
    private const int Poutch = 494, YechTi = 2827;

    /// <summary>The Kanojedos and the dojos of Pandala: the street, its door and the room behind.</summary>
    public static TheoryData<long, int, long, bool> Dojos => new()
    {
        { 88212247, 472901, 91489538, true }, { 84411392, 466179, 86248450, true }, { 88082195, 472922, 39324672, true },
        { 9505, 437802, 36438016, false }, { 15652, 437996, 43253760, false }, { 13090, 446242, 44566528, false },
        { 11032, 437939, 36700160, false }, { 15154, 437911, 42991616, false },
    };

    /// <summary>
    /// Maps without a way out by their edges that the client says are out of doors, looked at one by one in the client: mines,
    /// caves and clearings. A new one fails here until somebody looks at it: most of their kind are houses.
    /// </summary>
    private static readonly HashSet<long> SeenWild =
    [
        95422464, 33824256, 50596357, 50596359, 50597379, 50597381, 50597383, 33822720, 44041216, 50856707, 50857984, 50861056, 50864128,
        50867200, 50870272, 37224448, 37224451, 37225984, 37225987, 37227520, 37227523, 37229056, 37229059, 63700992, 63702016, 63703040, 60556290,
    ];

    /// <summary>Regions that are caves, a sewer, a ship or open sea, each map by itself: the crypts, the underground, the prison,
    /// the pirate ship, Trankitronko's cave, the sea, the caverns of the gelifoxes and the hive under it.</summary>
    private static readonly HashSet<int> Caves = [7, 29, 34, 167, 223, 452, 622, 753];

    private static JsonElement Spawns() => JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/monster_spawns.json"))).RootElement;

    private static List<long> WildMaps() => [.. Dofus2Maps.AllMaps().Where(Dofus2Monsters.Wild)];

    [Fact]
    public void No_monster_stands_inside_a_building()
    {
        if (!EstateSeat.OpenData()) return;
        var wild = WildMaps();
        Assert.True(wild.Count > 5000, $"only {wild.Count} maps have monsters");
        Assert.Empty(wild.Where(m => Dofus2EstateData.RoomOn(m) is not null));
        Assert.Empty(Spawns().GetProperty("closed").EnumerateArray().Select(c => c.GetProperty("map").GetInt64()).Where(m => Dofus2Monsters.On(m).Count > 0));
        Assert.Empty(wild.Where(m => Dofus2Interactives.IsOutdoor(m) && Shut(m) && !SeenWild.Contains(m) && !Caves.Contains(Dofus2Maps.SubAreaOf(m))));
    }

    private static bool Shut(long map)
    {
        var (top, bottom, left, right) = Dofus2Maps.Neighbours(map);
        return !new[] { top, bottom, left, right }.Any(Dofus2Maps.Exists)
            && !Enumerable.Range(0, 560).Any(c => Dofus2Maps.IsMapChange(map, c) && Dofus2Maps.IsWalkable(map, c));
    }

    /// <summary>A group holds only what its region's list has, and never what no list may have.</summary>
    [Fact]
    public void Every_group_is_of_the_list_of_its_region()
    {
        if (!EstateSeat.OpenData()) return;
        var root = Spawns();
        var lists = root.GetProperty("subareas").EnumerateObject().ToDictionary(s => int.Parse(s.Name), s => s.Value.EnumerateArray().Select(m => m.GetProperty("monster").GetInt32()).ToHashSet());
        Assert.All(lists, l => Assert.NotEmpty(l.Value));
        foreach (var never in root.GetProperty("never").EnumerateArray())
        {
            Assert.False(string.IsNullOrWhiteSpace(never.GetProperty("why").GetString()));
            var regions = never.TryGetProperty("subareas", out var some) ? some.EnumerateArray().Select(s => s.GetInt32()).ToHashSet() : null;
            foreach (int monster in never.GetProperty("monsters").EnumerateArray().Select(m => m.GetInt32()))
                Assert.Empty(lists.Where(l => (regions is null || regions.Contains(l.Key)) && l.Value.Contains(monster)));
        }
        foreach (long map in WildMaps().Where(m => lists.ContainsKey(Dofus2Maps.SubAreaOf(m))).Where((_, i) => i % 5 == 0))
            foreach (var group in Dofus2Monsters.On(map).Where(g => !g.Called))
                Assert.All(group.Monsters, m => Assert.Contains(m.Kind.Id, lists[Dofus2Maps.SubAreaOf(map)]));
        Assert.Null(Dofus2Monsters.HauntOf(YechTi));
    }

    /// <summary>A boss without a room of its own is once in its region, by itself.</summary>
    [Fact]
    public void A_great_one_goes_alone_and_is_in_one_place_of_its_region()
    {
        if (!EstateSeat.OpenData()) return;
        const int darkVlad = 107, evilForest = 9;
        var alone = Spawns().GetProperty("alone").EnumerateArray().Select(a => a.GetProperty("monster").GetInt32()).ToHashSet();
        var groups = Dofus2Maps.InSubAreas([evilForest]).Where(Dofus2Monsters.Wild).SelectMany(Dofus2Monsters.On).ToList();
        var his = Assert.Single(groups, g => g.Monsters.Any(m => m.Kind.Id == darkVlad));
        Assert.Single(his.Monsters);
        Assert.Equal(his.MapId, Dofus2Monsters.HauntOf(darkVlad));
        Assert.DoesNotContain(groups, g => g.Monsters.Count > 1 && g.Monsters.Any(m => m.Kind.Boss || alone.Contains(m.Kind.Id)));
        // Every one that the lists have can be met somewhere.
        Assert.All(alone, m => Assert.NotNull(Dofus2Monsters.HauntOf(m)));
    }

    [Theory]
    [MemberData(nameof(Dojos))]
    public void A_dojo_opens_from_its_street_and_lets_out_again(long street, int door, long room, bool kanojedo)
    {
        if (!EstateSeat.OpenData()) return;
        var element = Assert.Single(Dofus2Interactives.On(street), e => e.Id == door);
        Assert.Contains(element.Skills, s => s.Enabled);
        var way = Assert.Single(Dofus2Interactives.Doors()[street], d => d.Element == door);
        Assert.Equal(room, way.ToMap);
        var reached = Dofus2Maps.Reachable(room, way.ToCell);
        var back = Dofus2Interactives.FloorWarps()[room].ToList();
        Assert.NotEmpty(back);
        Assert.All(back, b => Assert.Equal(street, b.ToMap));
        Assert.Contains(back, b => reached.Contains(b.Cell));
        Assert.DoesNotContain(back, b => b.Cell == way.ToCell);
        Assert.All(back, b => Assert.True(Dofus2Maps.IsWalkable(street, b.ToCell)));

        var dummies = Dofus2Monsters.On(room);
        if (!kanojedo)
        {
            Assert.Empty(dummies);
            return;
        }
        Assert.Equal([1, 25, 50, 75, 100], dummies.Select(g => Dofus2Monsters.GradeOf(Assert.Single(g.Monsters).Kind, g.Monsters[0].Grade).Level).Order());
        Assert.All(dummies, g => Assert.Equal(Poutch, g.Monsters[0].Kind.Id));
        Assert.All(dummies, g => Assert.Contains(g.CellId, reached));
        // It is a dummy: no blow of its own, and there for the next one while somebody tries his.
        Assert.All(dummies, g => Assert.Empty(g.Monsters[0].Kind.SpellsAt(g.Monsters[0].Grade)));
        Assert.True(Dofus2Monsters.Take(dummies[0]));
        Assert.Equal(5, Dofus2Monsters.On(room).Count);
        Assert.DoesNotContain(Dofus2Monsters.On(street), g => g.Monsters.Any(m => m.Kind.Id == Poutch));
    }

    /// <summary>Doors of Amakna and Astrub whose room the later world rebuilt under another number: the street, the door, the room.</summary>
    public static TheoryData<long, int, long> Houses => new()
    {
        { 88081176, 472899, 91489280 }, { 68421638, 459526, 2621446 }, { 84673030, 465438, 83891204 },
        { 88081169, 473031, 93061124 }, { 68421127, 459745, 2621447 }, { 84410881, 466173, 86246400 },
        { 84410882, 466185, 86248454 }, { 84411394, 466187, 86246408 }, { 84411394, 466186, 86245384 },
        { 84411906, 466188, 86245376 }, { 84411906, 466172, 86247432 }, { 84411393, 466180, 86245380 },
        { 84411393, 466184, 86246406 }, { 84411393, 466181, 86246404 }, { 84411393, 466182, 86247428 },
        { 84411393, 466183, 86248452 },
    };

    [Theory]
    [MemberData(nameof(Houses))]
    public void A_house_opens_from_its_street_and_lets_out_again(long street, int door, long room)
    {
        if (!EstateSeat.OpenData()) return;
        Assert.Contains(Assert.Single(Dofus2Interactives.On(street), e => e.Id == door).Skills, s => s.Enabled);
        var way = Assert.Single(Dofus2Interactives.Doors()[street], d => d.Element == door);
        Assert.Equal(room, way.ToMap);
        var back = Dofus2Interactives.FloorWarps()[room].ToList();
        Assert.Contains(back, b => b.ToMap == street && Dofus2Maps.Reachable(room, way.ToCell).Contains(b.Cell) && Dofus2Maps.IsWalkable(street, b.ToCell));
        Assert.DoesNotContain(back, b => b.Cell == way.ToCell);
        Assert.Empty(Dofus2Monsters.On(room));
    }

    /// <summary>Stairs and ladders: each end leads beside the other.</summary>
    public static TheoryData<long, int, long, int> Stairs => new()
    {
        { 91488256, 468260, 91489280, 468261 }, { 86248452, 466166, 86245382, 466167 }, { 86246406, 466168, 86247430, 466169 },
        { 86246400, 473077, 38797571, 438250 }, { 86248454, 473085, 38931203, 438254 }, { 86246408, 473086, 38930691, 438252 },
        { 86247432, 473087, 38930179, 438256 },
    };

    [Theory]
    [MemberData(nameof(Stairs))]
    public void Stairs_go_both_ways(long low, int down, long high, int up)
    {
        if (!EstateSeat.OpenData()) return;
        foreach (var (from, element, to) in new[] { (low, down, high), (high, up, low) })
        {
            var way = Assert.Single(Dofus2Interactives.Doors()[from], d => d.Element == element);
            Assert.Equal(to, way.ToMap);
            Assert.True(Dofus2Maps.IsWalkable(to, way.ToCell));
        }
    }

    // ----- the list of characters -----------------------------------------------------------------------------

    /// <summary>The selection screen dresses each character as the world does, pet and all.</summary>
    [Fact]
    public async System.Threading.Tasks.Task The_list_of_characters_shows_what_they_wear()
    {
        if (!EstateSeat.OpenData()) return;
        const int hat = 6802, cloak = 11050, pet = 1748, petBones = 243, hatSlot = 6, cloakSlot = 7, beside = 1;
        var (seat, _) = await EstateSeat.SitAsync(88212247, 343);
        using (seat)
        {
            var bare = Dofus2Game.BaseInformations(seat.Player.Character).EntityLook;
            Assert.Empty(bare.Subentities);
            foreach (var (gid, slot) in new[] { (hat, hatSlot), (cloak, cloakSlot), (pet, Dofus2Mounts.PetPosition) })
                await Dofus2Inventory.SetPositionAsync(seat.Player, seat.Give(gid).Uid, slot, 1);
            var shown = Dofus2Game.BaseInformations(seat.Player.Character).EntityLook;
            Assert.Equal(bare.Skins.Count + 2, shown.Skins.Count);
            Assert.Contains((uint)Dofus2Items.SkinOf(hat), shown.Skins);
            var drawn = Assert.Single(shown.Subentities);
            Assert.Equal((beside, petBones), ((int)drawn.BindingPointCategory, (int)drawn.SubEntityLook.BonesId));
            Assert.Equal(Dofus2World.LookOf(seat.Player).Skins, shown.Skins);
        }
    }
}
