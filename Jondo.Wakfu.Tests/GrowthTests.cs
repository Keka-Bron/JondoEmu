using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>How the resources of the worlds come back, and what of them is rare.</summary>
public sealed class GrowthTests
{
    private const int World = 527, Hazel = 15;

    private readonly HandClock _clock = new();
    private WakfuRules _rules = new();

    private ResourceFields FieldsOf(string folder, Population population, IReadOnlyList<OreStands>? unmarked = null, IWakfuGround? ground = null)
    {
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        return new ResourceFields(folder, maps, new WorldElements(folder), new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds)), population, _clock) { Unmarked = unmarked ?? [], Ground = ground, Rules = () => _rules };
    }

    /// <summary>Goes on, a look at a time, until something has come of it: how fast the machine is does not matter.</summary>
    private async Task UntilAsync(Func<bool> done)
    {
        for (int looks = 0; !done(); looks++)
        {
            Assert.True(looks < 3000, "nothing came of it");
            _clock.Advance(TimeSpan.FromSeconds(5));
            await Task.Delay(10);
        }
    }

    /// <summary>Lets some time go by, until the ore that is taken at its beginning is there again: all are looked at in the same go.</summary>
    private async Task PassAsync(ResourceFields fields, TimeSpan time)
    {
        GrowingResource ore = fields.In(World).First(each => each.Kind.Kind == ResourceKind.Ore && each.Step != Resource.Taken);
        await fields.LetGoAsync(ore, taken: true);
        _clock.Ahead += time;
        await UntilAsync(() => fields.At(ore.Place)!.Step != Resource.Taken);  // it answers once all have been looked at
    }

    /// <summary>"If you destroy monsters and resources in this area, they won't just reappear by themselves", says the client, and has a mark for those that do.</summary>
    [Fact]
    public async Task What_is_cut_does_not_come_back_unless_the_server_says_so()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long firstIsland = 1385;
        await using ResourceFields fields = FieldsOf(folder, new Population());
        GrowingResource First(long world, ResourceKind kind) => fields.In(world).First(each => each.Kind.Kind == kind);
        GrowingResource[] cut = [First(World, ResourceKind.Tree), First(World, ResourceKind.Crop), First(World, ResourceKind.Plant)];
        GrowingResource[] back = [First(World, ResourceKind.Ore), First(World, ResourceKind.Fish), First(firstIsland, ResourceKind.Plant)];
        foreach (GrowingResource each in cut.Concat(back))
            await fields.LetGoAsync(each, taken: true);
        (int, int) tree = (cut[0].Place.X, cut[0].Place.Y);
        Assert.True(cut[0].Kind.Blocks);
        Assert.Contains(tree, fields.InTheWay(cut[0].Place));                   // while it falls
        for (int time = 0; time < 3; time++)
        {
            await PassAsync(fields, TimeSpan.FromMinutes(10));
            Assert.All(cut, each => Assert.Equal(Resource.Taken, each.Step));
            Assert.All(back, each => Assert.NotEqual(Resource.Taken, each.Step));
        }

        Assert.DoesNotContain(tree, fields.InTheWay(cut[0].Place));
        _rules = _rules with { PlantsComeBack = true };
        await PassAsync(fields, TimeSpan.FromMinutes(10));
        Assert.All(cut, each => Assert.NotEqual(Resource.Taken, each.Step));
        Assert.False(new WakfuRules().PlantsComeBack);
    }

    /// <summary>The server of a player is off most of the day: what he has cut is not there the next day, and what he has sown has gone on growing.</summary>
    [Fact]
    public async Task What_has_been_cut_and_sown_is_so_after_a_night_with_the_server_off()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        Place where, spot;
        int many;
        await using (ResourceFields fields = FieldsOf(folder, new Population(), ground: store.Storage.Ground))
        {
            GrowingResource[] wild = [.. fields.In(World).Where(each => each.Kind.Kind == ResourceKind.Tree && each.Kind.Id != Hazel && fields.ChanceAt(Hazel, each.Place) > 0).Take(3)];
            many = fields.In(World).Count(each => each.Kind.Kind == ResourceKind.Tree && each.Step != Resource.Taken);
            foreach (GrowingResource each in wild)
                await fields.LetGoAsync(each, taken: true);
            (where, spot) = (wild[0].Place, wild[1].Place);
            Assert.NotNull(await fields.PlantAsync(Hazel, spot));
            await fields.ClearAsync([(await fields.PlantAsync(Hazel, wild[2].Place))!]);
            Assert.Single(await fields.ScatterAsync(Hazel, 1, [.. Enumerable.Range(2, 6).Select(x => fields.FloorAt(where with { X = where.X + x })).OfType<Place>()], 1, new Random(1)));     // of an event, for a while
        }

        _clock.Ahead += TimeSpan.FromHours(9);
        await using (ResourceFields fields = FieldsOf(folder, new Population(), ground: store.Storage.Ground))
        {
            Assert.Equal(Resource.Taken, fields.At(where)!.Step);
            Assert.Equal(many - 3 + 1, fields.In(World).Count(each => each.Kind.Kind == ResourceKind.Tree && each.Step != Resource.Taken));
            GrowingResource sown = fields.At(spot)!;
            Assert.Equal((Hazel, 1), (sown.Kind.Id, sown.Step));
            await UntilAsync(() => fields.At(spot)!.Step != 1);
            Assert.InRange(sown.Step, 3, 5);                                    // all it had time for, at once
            await fields.LetGoAsync(sown, taken: true);
        }

        await using ResourceFields last = FieldsOf(folder, new Population(), ground: store.Storage.Ground);
        Assert.Equal((false, Resource.Taken), (last.At(spot)!.Planted, last.At(spot)!.Step));
    }

    /// <summary>Of a few players: a kind that they have used up would never be there again for anybody.</summary>
    [Fact]
    public async Task A_protector_sows_some_of_what_its_land_has_lost()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using ResourceFields fields = FieldsOf(folder, new Population(), ground: store.Storage.Ground);
        Territory land = Territory.All(folder).First(each => each.Id == 75701);           // the fields of Astrub
        GrowingResource[] Alive(int kind) => [.. fields.In(World).Where(each => each.Kind.Id == kind && land.Has(each.Place) && each.Step != Resource.Taken)];
        const int wheat = 23;
        GrowingResource[] all = Alive(wheat);
        Assert.True(all.Length > 12);
        foreach (GrowingResource each in all.Skip(1))
            await fields.LetGoAsync(each, taken: true);
        await PassAsync(fields, TimeSpan.FromHours(5));
        Assert.Same(all[0], Assert.Single(Alive(wheat)));                       // while there is one left it is for the players
        await fields.LetGoAsync(all[0], taken: true);
        await PassAsync(fields, TimeSpan.FromMinutes(50));
        Assert.Empty(Alive(wheat));
        await PassAsync(fields, TimeSpan.FromMinutes(20));
        GrowingResource[] sown = Alive(wheat);
        Assert.Equal(Math.Max(3, all.Length / 4), sown.Length);
        Assert.All(sown, each => Assert.True(each.Planted && fields.ChanceAt(wheat, each.Place) > 0));
        await UntilAsync(() => store.Storage.Ground.Of(World).Count(each => each.Sown) == sown.Length);
        await PassAsync(fields, TimeSpan.FromHours(5));
        Assert.Equal(sown.Length, Alive(wheat).Length);
    }

    /// <summary>What the quests ask to be cut, sown, carried or made of what is cut can always be had: once players have taken all there is of it, some comes again.</summary>
    [Fact]
    public async Task No_quest_is_left_without_its_plant_once_it_has_been_cut()
    {
        if (StoryBook.Shipped is not { } book)
            return;
        QuestContent quests = book.Quests.Content;
        IReadOnlyDictionary<int, LootList> lists = LootList.All(book.Client);
        HashSet<int> gathered = [.. quests.Goals.Values.SelectMany(goal => goal.Gather)];
        HashSet<int> kinds = [.. quests.Goals.Values.SelectMany(goal => goal.Collect.Concat(goal.Plant)).Concat(quests.Counters.Values.SelectMany(count => count.Collect.Concat(count.Plant)))];
        Queue<int> left = new(quests.Goals.Values.SelectMany(goal => goal.Items.Keys.Concat(goal.Make).Concat(goal.Merge)).Concat(quests.Counters.Values.SelectMany(count => count.Item.Concat(count.Make)))
            .Concat(book.Routes.SelectMany(route => route.Takes.Keys)));
        HashSet<int> items = [.. left];
        while (left.TryDequeue(out int item))
            foreach (int part in book.Recipes[item].SelectMany(recipe => recipe.Ingredients).Select(each => each.Item).Where(items.Add))
                left.Enqueue(part);
        bool Gives(LootList? list) => list is not null && list.Entries.Any(entry => items.Contains(entry.Item) || Gives(entry.List));
        bool IsWanted(Resource kind) => kinds.Contains(kind.Id) || kind.Steps.Values.SelectMany(step => step).Any(each => gathered.Contains(each.Id) || Gives(lists.GetValueOrDefault(each.LootList)));

        var maps = new WorldMaps(book.Client);
        var territories = new Territories(book.Client, maps, book.Monsters, new Dungeons(book.Client, maps, book.Monsters));
        await using var fields = new ResourceFields(book.Client, maps, book.Elements, territories, new Population(), _clock) { Rules = () => _rules, OfQuests = book.People.Growths };
        long[] worlds = [.. territories.Worlds.Concat(book.People.Growths.Select(growth => growth.World)).Distinct()];
        (long World, int Kind)[] Alive() => [.. worlds.SelectMany(world => fields.In(world)).Where(each => each.Step != Resource.Taken && IsWanted(each.Kind)).Select(each => (each.Place.World, each.Kind.Id)).Distinct().Order()];
        var before = Alive();
        Assert.True(before.Length > 50, $"{before.Length} kinds in their worlds");
        foreach (GrowingResource each in worlds.SelectMany(world => fields.In(world)).Where(each => IsWanted(each.Kind) && GrowingResource.IsOfTheLand(each.Kind.Kind) || each.Always > 0).ToList())
            await fields.LetGoAsync(each, taken: true);
        var cut = Alive();
        Assert.True(cut.Length < before.Length / 2, $"{cut.Length} of {before.Length} are left");
        Assert.DoesNotContain(cut, each => book.People.Growths.Any(growth => (growth.World, growth.Resource) == each));
        await PassAsync(fields, ResourceFields.Extinct + TimeSpan.FromMinutes(10));
        Assert.Empty(before.Except(Alive()));
    }

    /// <summary>The garden of somebody's own is only looked at when it is there: what grew meanwhile has grown.</summary>
    [Fact]
    public async Task A_garden_grows_while_nobody_sees_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using ResourceFields fields = FieldsOf(folder, new Population());
        Place own = fields.In(World).First(each => each.Kind.Kind == ResourceKind.Tree).Place with { Copy = -7 };
        List<int> told = [];
        fields.Kept = _ => [fields.Restore(Hazel, own, 1, _clock.GetUtcNow() - TimeSpan.FromDays(2), planted: true)!];
        fields.Changed = (_, all) => told.Add(all.Single().Step);
        Assert.Equal(1, fields.At(own)!.Step);
        await UntilAsync(() => told.Count > 0);
        Assert.InRange(told[0], 3, 5);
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

    /// <summary>Two players' pictures of the desert: all the rocks with nothing. The client draws them and marks 6 cells of all the world.</summary>
    [Fact]
    public async Task The_stands_of_the_desert_have_their_ore()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int ohwymi = 792, sandy = 558;
        await using ResourceFields fields = FieldsOf(folder, new Population(), OreStands.In(new WakfuSettings().ContentFolder));
        GrowingResource[] ore = [.. fields.In(ohwymi).Where(each => each.Kind.Id == sandy)];
        Assert.Equal(250, ore.Length);
        Assert.True(ore.Count(each => Math.Max(Math.Abs(each.Place.X - 8), Math.Abs(each.Place.Y + 154)) <= 13) >= 12);
        Assert.All(new[] { (19, -130), (18, -141), (26, -136), (28, -138), (29, -135) }, rock => Assert.Contains(ore, each => (each.Place.X, each.Place.Y) == rock));
        var maps = new WorldMaps(folder);
        Assert.All(ore, each => Assert.True(maps.CanStand(each.Place) && maps.IsReached(each.Place), $"{each.Place}"));
    }

    /// <summary>
    /// Players' pictures of the islets of Bonta's Maritime Route: a precious stone on each rock and strawberries on the grass, that grow again by themselves.
    /// The client draws thirty of those rocks in each of five worlds, and that grass in three of them; Brakmar has its own, with shoals beside it.
    /// </summary>
    [Fact]
    public async Task The_islets_of_the_maritime_routes_have_their_stones_and_their_strawberries()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int stones = 643, strawberry = 591, seaBoowolves = 616, astrub = 527, amakna = 1134, sufokia = 1135, bonta = 1136, brakmar = 1137;
        await using ResourceFields fields = FieldsOf(folder, new Population(), OreStands.In(new WakfuSettings().ContentFolder));
        GrowingResource[] Of(int world, int kind) => [.. fields.In(world).Where(each => each.Kind.Id == kind)];
        Assert.All(new[] { astrub, amakna, sufokia, bonta, brakmar }, world => Assert.Equal(30, Of(world, stones).Length));
        Assert.All(new[] { amakna, sufokia, bonta, brakmar }, world => Assert.InRange(Of(world, strawberry).Length, 30, 70));
        Assert.Empty(Of(astrub, strawberry));
        Assert.All(new[] { (151, -28), (157, -24), (119, 57), (174, -44) }, cell => Assert.Contains(Of(brakmar, strawberry), each => (each.Place.X, each.Place.Y) == cell));
        Assert.Equal(10, Of(brakmar, seaBoowolves).Length);
        Assert.All(new[] { (181, -49), (157, 175), (171, 97), (110, 222), (196, 165) }, cell => Assert.Contains(Of(bonta, strawberry), each => (each.Place.X, each.Place.Y) == cell));
        var maps = new WorldMaps(folder);
        GrowingResource[] all = [.. new[] { astrub, amakna, sufokia, bonta, brakmar }.SelectMany(world => Of(world, stones).Concat(Of(world, strawberry)))];
        Assert.All(all, each => Assert.True(maps.CanStand(each.Place) && maps.IsReached(each.Place), $"{each.Place}"));

        Assert.False(_rules.PlantsComeBack);
        GrowingResource[] taken = [Of(bonta, strawberry)[0], Of(bonta, stones)[0], Of(brakmar, strawberry)[0], Of(brakmar, seaBoowolves)[0]];
        foreach (GrowingResource each in taken)
            await fields.LetGoAsync(each, taken: true);
        Assert.All(taken, each => Assert.Equal(Resource.Taken, each.Step));
        _clock.Ahead += TimeSpan.FromMinutes(5);
        await UntilAsync(() => taken.All(each => each.Step != Resource.Taken));
        Assert.All(taken, each => Assert.Same(each, fields.At(each.Place)));
    }

    /// <summary>
    /// Worlds with no list, whose marks fit several shoals. The salines at night are a copy of a place of Amakna, where the client says which they are; and a mark
    /// that fits only one is filled, however few cells have it.
    /// </summary>
    [Fact]
    public async Task Spots_that_no_list_tells_of_have_what_something_else_of_the_client_says()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using ResourceFields fields = FieldsOf(folder, new Population(), OreStands.In(new WakfuSettings().ContentFolder));
        const int night = 1004, amakna = 1134, grawfish = 403, east = 34, south = 83, reminiscence = 1275, cobalt = 360, mistyIsle = 1401, seaBoss = 835;
        GrowingResource[] salines = [.. fields.In(night).Where(each => each.Kind.Id == grawfish)];
        Assert.Equal(26, salines.Length);
        HashSet<(int, int)> day = [.. fields.In(amakna).Where(each => each.Kind.Id == grawfish).Select(each => (each.Place.X, each.Place.Y))];
        Assert.All(salines, each => Assert.Contains((each.Place.X + east, each.Place.Y + south), day));
        Assert.Equal(4, fields.In(reminiscence).Count(each => each.Kind.Id == cobalt));
        Assert.Equal(49, fields.In(mistyIsle).Count(each => each.Kind.Id == seaBoss));      // 4 of them in a land with no list
        var elements = new WorldElements(folder);
        IReadOnlyDictionary<int, Soil> soils = Soil.All(folder);
        foreach (int world in new[] { night, reminiscence })
            Assert.All(fields.In(world).Where(each => each.Kind.Kind is ResourceKind.Ore or ResourceKind.Fish), each => Assert.True(soils[elements.SoilAt(world, each.Place.X, each.Place.Y)].For(each.Kind) > 0, $"{each.Place}"));

        // What the other lands have by their own lists on the same marks: nearly always the same.
        var listed = Territory.All(folder).Where(land => land.World is not (night or reminiscence)).SelectMany(land => fields.In(land.World)
                .Where(each => land.Has(each.Place) && land.Resources.Contains(each.Kind.Id) && each.Kind.Kind is ResourceKind.Ore or ResourceKind.Fish).Select(each => (Mark: (int)elements.SoilAt(land.World, each.Place.X, each.Place.Y), each.Kind.Id)))
            .ToLookup(each => each.Mark, each => each.Id);
        foreach (int mark in new[] { 190, 192, 193, 237, 246, 243, 168 })
        {
            int here = Assert.Single(fields.In(reminiscence).Where(each => elements.SoilAt(reminiscence, each.Place.X, each.Place.Y) == mark).Select(each => each.Kind.Id).Distinct());
            Assert.True(listed[mark].Count(each => each == here) >= listed[mark].Count() * 0.9, $"{mark}");
        }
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
        _rules = _rules with { PlantsComeBack = true };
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
        Assert.Same(wild, fields.At(wild.Place));                    // and then the one of before comes back, where they do
        await PassAsync(fields, TimeSpan.FromSeconds(95));
        Assert.Equal(Resource.Taken, wild.Step);
        _rules = _rules with { PlantsComeBack = true };
        await PassAsync(fields, TimeSpan.FromSeconds(95));
        Assert.NotEqual(Resource.Taken, wild.Step);
    }

    /// <summary>Kwismas Island has no families of its own, nor has the Trool Fair, which has not even a protector; but the client says that there are walls of snow in one and veins of balloons in the other.</summary>
    [Theory]
    [InlineData(472, 465)]
    [InlineData(337, 410)]
    public async Task What_grows_in_a_land_grows_there_whether_monsters_live_in_it_or_not(long world, int resource)
    {
        if (MapTests.Client is not { } folder)
            return;
        Assert.Contains(Territory.All(folder), land => land.World == world && land.Resources.Contains(resource) && land.Families.Count == 0);
        await using ResourceFields fields = FieldsOf(folder, new Population());
        Assert.Contains(fields.In(world), each => each.Kind.Id == resource && each.Step != Resource.Taken);
    }
}
