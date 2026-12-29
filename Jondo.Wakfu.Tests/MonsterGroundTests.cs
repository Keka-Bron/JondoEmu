using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Monsters and resources only stand where the maps of the client let them, and where players get to.</summary>
public sealed class MonsterGroundTests : IAsyncLifetime
{
    private const long Astrub = 527, Krala = 1478, Amakna = 1134;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;
    private WorldMaps _maps = null!;
    private MonsterGroups _monsters = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } folder)
        {
            _server.UseClient(folder);
            _monsters = _server.Parts.Population.Monsters!;
            _maps = new WorldMaps(folder) { Arrivals = _server.Travels.ArrivalsIn };
        }

        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private void IsRight(Place place, string who)
    {
        Assert.False(_maps.IsWater(place), $"{who} is in the water at {place}");
        Assert.True(_maps.IsForMonsters(place), $"{who} is where no monster goes, at {place}");
        Assert.True(_maps.IsReached(place), $"nobody gets to {who} at {place}");
    }

    [Fact]
    public void The_maps_keep_monsters_out_of_all_their_water()
    {
        if (MapTests.Client is not { } folder)
            return;
        int water = 0;
        Parallel.ForEach(Directory.EnumerateFiles(Path.Combine(folder, "contents", "maps", "tplg"), "*.jar"), file =>
        {
            foreach (MapBlock block in new WorldMaps(folder).BlocksOf(long.Parse(Path.GetFileNameWithoutExtension(file))).Values)
                for (int cell = 0; cell < MapBlock.Side * MapBlock.Side; cell++)
                    foreach (Ground ground in block.At(block.X + cell % MapBlock.Side, block.Y + cell / MapBlock.Side).Where(ground => ground.Walkable && ground.IsWater))
                    {
                        Assert.False(ground.IsForMonsters);
                        Interlocked.Increment(ref water);
                    }
        });
        Assert.True(water > 200_000, $"{water}");
    }

    [Theory]
    [InlineData(Astrub)]
    [InlineData(Krala)]
    [InlineData(Amakna)]
    public void Those_of_a_territory_are_all_there_and_where_they_can_be_met(long world)
    {
        if (MapTests.Client is null)
            return;
        ILookup<string, MonsterGroup> groups = _monsters.In(world).ToLookup(group => group.Area.Name);
        IReadOnlyList<MonsterArea> areas = _monsters.Territories!.AreasOf(world);
        Assert.NotEmpty(areas);
        Assert.All(areas, area =>
        {
            Assert.Equal(area.Groups, groups[area.Name].Count());
            Assert.All(groups[area.Name].SelectMany(group => group.Monsters), monster => IsRight(monster.Place, area.Name));
        });
    }

    [Fact]
    public async Task A_horde_and_its_walks_stay_out_of_the_water()
    {
        if (MapTests.Client is null)
            return;
        foreach (var (protector, ground) in _monsters.Territories!.Of(Astrub).Where(each => each.Ground.Any(_maps.IsWater)))
            foreach (MonsterGroup group in await _monsters.BringAsync(new MonsterArea(Astrub, protector.X, protector.Y, 0, 60, [4090, 4091]) { Ground = ground, Passing = true, Name = "a horde" }))
            {
                for (int walk = 0; walk < 60; walk++)
                    lock (_monsters)
                        _monsters.Stray(group, []);
                Assert.All(group.Monsters, monster => IsRight(monster.Place, "one of a horde"));
            }
    }

    [Fact]
    public void An_area_of_ours_is_somewhere_players_get_to()
    {
        if (MapTests.Client is null)
            return;
        Assert.All(MonsterArea.Load(new WakfuSettings().ContentFolder).Where(area => area.Name.EndsWith("among its own") || area.Name.StartsWith("Celestial ")), area =>
            Assert.All(_monsters.In(area.World).Where(group => group.Area.Name == area.Name).SelectMany(group => group.Monsters), monster => IsRight(monster.Place, area.Name)));
    }

    /// <summary>By the Celestial Sanctuary there are corners with room for one and no more: whoever comes with it is not put off the ground for that.</summary>
    [Fact]
    public async Task A_group_in_a_corner_is_smaller_and_not_out_of_place()
    {
        if (MapTests.Client is null)
            return;
        MonsterArea area = MonsterArea.Load(new WakfuSettings().ContentFolder).First(each => each.Name == "Celestial Cwabs, by the Celestial Sanctuary") with { Passing = true, Groups = 25 };
        for (int time = 0; time < 12; time++)
        {
            IReadOnlyList<MonsterGroup> groups = [.. await _monsters.BringAsync(area)];
            Assert.NotEmpty(groups);
            Assert.All(groups.SelectMany(group => group.Monsters), monster => IsRight(monster.Place, area.Name));
        }
    }

    [Fact]
    public async Task Nothing_grows_where_the_maps_say_nor_out_of_reach()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using var fields = new ResourceFields(folder, _maps, new WorldElements(folder), _monsters.Territories!, new Population());
        IReadOnlyCollection<GrowingResource> all = fields.In(Astrub);
        Assert.True(all.Count > 1000, $"{all.Count}");
        Assert.All(all.Where(each => each.Always == 0 && each.Kind.Kind != ResourceKind.Fish), each =>
            Assert.True(_maps.IsForResources(each.Place) && _maps.IsReached(each.Place), $"{each.Kind.Id} at {each.Place}"));
    }
}
