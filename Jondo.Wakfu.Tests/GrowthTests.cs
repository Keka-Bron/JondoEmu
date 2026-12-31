using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>How the resources of the worlds come back, and what of them is rare.</summary>
public sealed class GrowthTests
{
    private const int World = 527, Hazel = 15;

    private readonly HandClock _clock = new();

    private ResourceFields FieldsOf(string folder, Population population, IReadOnlyList<OreStands>? unmarked = null)
    {
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        return new ResourceFields(folder, maps, new WorldElements(folder), new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds)), population, _clock) { Unmarked = unmarked ?? [] };
    }

    /// <summary>The client draws a resource one below what it is told, and it stands on its floor: ore on the top of its rock.</summary>
    [Fact]
    public void A_resource_is_told_one_over_its_floor()
    {
        const int altitude = 4, floor = 3;
        var writer = new WireWriter();
        new ResourceAppears(new GroundResource(37, 8, 9, floor, 1)).Write(writer);
        Assert.Equal(floor + 1, new ProtoReader(writer.ToArray()).Number(altitude));
    }

    /// <summary>The client marks the cells of the ores and the shoals one by one: half of them had nothing, and the mines with no protector had none.</summary>
    [Fact]
    public async Task Every_spot_of_an_ore_or_a_shoal_has_one()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using ResourceFields fields = FieldsOf(folder, new Population());
        IReadOnlyDictionary<int, Resource> all = Resource.All(folder);
        IReadOnlyDictionary<int, Soil> soils = Soil.All(folder);
        var elements = new WorldElements(folder);
        const int webbedHill = 89501, galleries = 89701, astrubMines = 78401, pandaluciaMines = 88901, astrubMountains = 75601;
        IReadOnlyDictionary<int, Territory> lands = Territory.All(folder).DistinctBy(land => land.Id).ToDictionary(land => land.Id);
        foreach (int id in new[] { webbedHill, galleries, astrubMines, pandaluciaMines, astrubMountains })
        {
            Territory land = lands[id];
            Resource[] sorts = [.. land.Resources.Select(each => all[each]).Where(each => each.Kind is ResourceKind.Ore or ResourceKind.Fish)];
            int marked = land.Squares.Sum(square => Enumerable.Range(0, MapBlock.Side * MapBlock.Side).Count(at =>
                soils.GetValueOrDefault(elements.SoilAt(land.World, square.X * MapBlock.Side + at % MapBlock.Side, square.Y * MapBlock.Side + at / MapBlock.Side)) is { } soil && sorts.Any(sort => soil.For(sort) > 0)));
            GrowingResource[] there = [.. fields.In(land.World).Where(each => land.Has(each.Place) && each.Kind.Kind is ResourceKind.Ore or ResourceKind.Fish)];
            Assert.InRange(marked, 40, 200);
            Assert.Equal(marked, there.Length);
            Assert.Equal(sorts.Select(each => each.Id).Order(), there.Select(each => each.Kind.Id).Distinct().Order());
            Assert.All(there, each => Assert.True(soils[elements.SoilAt(land.World, each.Place.X, each.Place.Y)].For(each.Kind) > 0));
        }
    }

    /// <summary>A player's picture of the desert: a dozen stands with nothing. The client draws them and marks 6 cells of all the world.</summary>
    [Fact]
    public async Task The_stands_of_the_desert_have_their_ore()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int ohwymi = 792, sandy = 558;
        await using ResourceFields fields = FieldsOf(folder, new Population(), OreStands.In(new WakfuSettings().ContentFolder));
        GrowingResource[] ore = [.. fields.In(ohwymi).Where(each => each.Kind.Id == sandy)];
        Assert.Equal(54, ore.Length);
        Assert.True(ore.Count(each => Math.Max(Math.Abs(each.Place.X - 8), Math.Abs(each.Place.Y + 154)) <= 13) >= 12);
        var maps = new WorldMaps(folder);
        Assert.All(ore, each => Assert.True(maps.CanStand(each.Place) && maps.IsReached(each.Place), $"{each.Place}"));
    }

    /// <summary>Lands with marks in their ground and nothing in their list for them: the mark says it, alone or with the levels of the land.</summary>
    [Fact]
    public async Task A_mark_that_the_list_of_its_land_forgets_is_filled()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using ResourceFields fields = FieldsOf(folder, new Population());
        const int srambad = 843, enurado = 853, xeloriumPast = 922, moonTunnels = 1053, astrub = 527;
        (long World, int Kind, int Cells)[] wanted = [(srambad, 592, 32), (enurado, 572, 35), (xeloriumPast, 650, 25), (xeloriumPast, 651, 24), (moonTunnels, 652, 49)];
        Assert.All(wanted, each => Assert.Equal(each.Cells, fields.In(each.World).Count(one => one.Kind.Id == each.Kind)));
        Assert.Null(fields.At(new Place(astrub, 74, -53, 0)));       // a single cell with a mark that says little

        IReadOnlyDictionary<int, Resource> all = Resource.All(folder);
        Resource[] fit = [all[365], all[361], all[599], all[363]];
        Territory Land(int from, int upTo) => new(1, 1, from, upTo);
        Assert.Equal([363], ResourceFields.Unlisted(fit, Land(51, 65)).Select(each => each.Id));
        Assert.Equal([599], ResourceFields.Unlisted(fit, Land(171, 185)).Select(each => each.Id));
        Assert.Empty(ResourceFields.Unlisted(fit, Land(1, 230)));
        Assert.Equal([599], ResourceFields.Unlisted([all[599]], Land(1, 230)).Select(each => each.Id));
    }

    private async Task LaterAsync(TimeSpan time)
    {
        _clock.Ahead += time;
        _clock.Advance(TimeSpan.FromSeconds(5));                     // when they are looked at
        await Task.Delay(300);
    }

    [Fact]
    public void Only_what_gives_something_rare_is_the_rare_step()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int apple = 6, cedar = 164, wheat = 23, iron = 37, sturgeon = 252, kamaquat = 667;
        IReadOnlyDictionary<int, Resource> all = Resource.All(folder);
        Assert.Equal([4, 4, 0, 4, 2, 3, 0], new[] { Hazel, apple, cedar, wheat, iron, sturgeon, kamaquat }.Select(id => all[id].RareStep));
        IReadOnlyDictionary<int, LootList> loot = LootList.All(folder);
        IReadOnlyDictionary<int, Item> items = new ItemBook(folder).Items;
        const int uncommon = 2;
        Assert.All(all.Values.Where(each => each.Kind is ResourceKind.Tree or ResourceKind.Crop or ResourceKind.Plant && each.RareStep != 0),
            each => Assert.True(loot[each.Steps[each.RareStep][0].LootList].Entries.All(entry => items[entry.Item].Rarity >= uncommon), $"{each.Id}"));
    }

    [Fact]
    public void A_tree_with_fruit_is_seldom_rare_and_what_grows_by_itself_does_not_begin_so()
    {
        if (MapTests.Client is not { } folder)
            return;
        Resource kind = Resource.All(folder)[Hazel];
        GrowingResource Ripe() => new(kind, new Place(World, 0, 0, 0), 3);
        Assert.Equal((4, 5), (ResourceFields.NextOf(Ripe(), _ => false, () => 0.005), ResourceFields.NextOf(Ripe(), _ => false, () => 0.5)));
        GrowingResource fruit = new(kind, new Place(World, 0, 0, 0), 5), rare = new(kind, new Place(World, 0, 0, 0), 4);
        Assert.Null(ResourceFields.NextOf(fruit, _ => false, () => 0));
        Assert.Null(ResourceFields.NextOf(rare, _ => false, () => 0));
        int often = Enumerable.Range(0, 20_000).Count(_ => ResourceFields.NextOf(Ripe()) == 4);
        Assert.InRange(often, 120, 300);                             // one in a hundred

        // Those of the gardens have no rare step, and grow to the end.
        Assert.Equal(4, ResourceFields.NextOf(new(Resource.All(folder)[164], new Place(World, 0, 0, 0), 3), _ => false, () => 0.99));
    }

    [Fact]
    public async Task Nothing_is_rare_from_the_start()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using ResourceFields fields = FieldsOf(folder, new Population());
        Assert.DoesNotContain(fields.In(World), each => each.Step == each.Kind.RareStep);
    }

    /// <summary>The client has forgotten by then the one that was taken, and is told that there is one again; of the others only the step.</summary>
    [Fact]
    public async Task What_comes_back_is_told_as_something_new_to_those_around()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using ResourceFields fields = FieldsOf(folder, new Population());
        ResourceKind[] sorts = [ResourceKind.Ore, ResourceKind.Fish, ResourceKind.Tree, ResourceKind.Crop, ResourceKind.Plant];
        foreach (GrowingResource one in sorts.Select(kind => fields.In(World).First(each => each.Kind.Kind == kind)).ToList())
        {
            Place near = one.Place with { X = one.Place.X + 3 }, far = one.Place with { X = one.Place.X + 3 * MapBlock.Side };
            await fields.LetGoAsync(one, taken: true);
            Assert.Equal([new ResourceGrows(one.Place.X, one.Place.Y, one.Place.Altitude, ResourceGrows.Gone)], one.News(near));
            await LaterAsync(TimeSpan.FromSeconds(95));
            Assert.Equal(1, one.Step);
            Assert.Equal([new ResourceGrows(one.Place.X, one.Place.Y, one.Place.Altitude, 1), new ResourceAppears(one.Sheet)], one.News(near));
            Assert.Single(one.News(far));
            one.Step = 2;
            Assert.Equal([one.Growth], one.News(near));
        }
    }

    [Fact]
    public async Task A_tree_is_planted_where_another_was_cut_and_grows_there()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using ResourceFields fields = FieldsOf(folder, new Population());
        GrowingResource wild = fields.In(World).First(each => each.Kind.Kind == ResourceKind.Tree && each.Kind.Id != Hazel && fields.ChanceAt(Hazel, each.Place) > 0);
        Assert.False(fields.WouldGrow(Hazel, wild.Place));
        await fields.LetGoAsync(wild, taken: true);
        Assert.True(fields.WouldGrow(Hazel, wild.Place));
        GrowingResource sown = (await fields.PlantAsync(Hazel, wild.Place))!;
        Assert.Same(sown, fields.At(wild.Place));
        Assert.False(fields.WouldGrow(Hazel, wild.Place));
        foreach (int step in new[] { 2, 3 })
        {
            await LaterAsync(TimeSpan.FromSeconds(95));
            Assert.Equal(step, sown.Step);
        }

        await fields.LetGoAsync(sown, taken: true);
        Assert.Same(wild, fields.At(wild.Place));                    // and then the one of before comes back
        await LaterAsync(TimeSpan.FromSeconds(95));
        Assert.Equal(1, wild.Step);
    }
}
