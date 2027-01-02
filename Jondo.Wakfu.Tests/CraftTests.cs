using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What the ground gives and what is made of it.</summary>
public sealed class CraftTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Farmer = 64;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new();
    private WakfuServer _server = null!;
    private WakfuRules _rules = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_player_leaving_between_resource_updates_stops_receiving_the_batch(bool switchCharacter)
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        var place = new Place(527, 8, 53, 0);
        var client = new WakfuConnection(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
        {
            Character = new WakfuCharacter(1, 3, "Belnador", 8, [], place),
        };
        var kind = new Resource(1, ResourceKind.Ore);
        var first = new GrowingResource(kind, place, 1);
        var second = new GrowingResource(kind, place with { X = 9 }, 2);
        using var updates = ResourceFields.VisibleTo(client, [first, second]).GetEnumerator();
        Assert.True(updates.MoveNext());
        Assert.Same(first, updates.Current);
        client.StepOut();
        if (switchCharacter)
            client.Character = new WakfuCharacter(2, 3, "Selmaris", 8, [], place);
        Assert.False(updates.MoveNext());
    }

    [Fact]
    public void A_ripe_plant_does_not_become_rare_by_being_looked_at_again_and_again()
    {
        var kind = new Resource(1, ResourceKind.Plant) { Steps = Enumerable.Range(1, 4).ToDictionary(step => step, step => (IReadOnlyList<Collect>)[new(step, 72, 1, 1500, LootList: step, 1)]) };
        GrowingResource[] ripe = [.. Enumerable.Range(0, 1000).Select(x => new GrowingResource(kind, new Place(527, x, 0, 0), 3))];
        int rare = ripe.Count(each => Enumerable.Range(0, 100).Any(_ => ResourceFields.NextOf(each) is not null));
        Assert.InRange(rare, 1, 150);
        Assert.All(ripe, each =>
        {
            each.Step = 2;
            Assert.Equal(3, ResourceFields.NextOf(each));
        });
    }

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => _rules }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public void Crafts_go_up_as_the_client_counts()
    {
        Assert.Equal([0, 19, 75, 7500, 8534], new[] { 1, 2, 3, 21, 22 }.Select(CraftExperience.Of));
        Assert.Equal([1, 1, 2, 3, 21, 22], new long[] { 0, 18, 19, 150, 7501, 8534 }.Select(CraftExperience.LevelAt));
        Assert.Equal((150L, 150L, 75L, 0L), (CraftExperience.Gain(1, 1, 1.5f), CraftExperience.Gain(21, 1, 1.5f), CraftExperience.Gain(26, 1, 1.5f), CraftExperience.Gain(31, 1, 1.5f)));
    }

    [Fact]
    public void A_list_gives_one_of_its_things_each_time()
    {
        var list = new LootList(1, 1, [new(5, 0.5, 1, 3), new(6, 0.5, 2, 2)]);
        var luck = new Random(1);
        List<(int Item, int Quantity)> all = [.. Enumerable.Range(0, 200).SelectMany(_ => list.Draw(luck))];
        Assert.Equal(200, all.Count);
        Assert.All(all, each => Assert.True(each is (5, >= 1 and <= 3) or (6, 2)));
    }

    [Fact]
    public void Every_recipe_and_table_is_read()
    {
        if (MapTests.Client is not { } client)
            return;
        IReadOnlyDictionary<int, Recipe> recipes = Recipe.All(client);
        IReadOnlyDictionary<int, CraftTable> tables = CraftTable.All(client);
        IReadOnlyDictionary<int, Item> items = new ItemBook(client).Items;
        Assert.True(recipes.Count > 5000 && tables.Count > 20);
        Assert.All(recipes.Values, recipe => Assert.True(recipe.Luck is > 0 and <= 100 && recipe.Products.All(product => product.Quantity > 0)));
        Assert.True(recipes.Values.Count(recipe => recipe.Products.All(product => items.ContainsKey(product.Item))) > 5000);
        Assert.Contains(tables.Values, table => table.Craft == Farmer && table.Recipes.Count > 0 && table.Recipes.All(recipes.ContainsKey));
    }

    [Fact]
    public async Task The_masters_teach_their_crafts()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int baker = 40, chef = 76, any = 4478, menu = 4493, asks = 10923, asksForBaker = 10963;
        IReadOnlyDictionary<int, Dialog> dialogs = Dialog.All(folder);
        Assert.Equal([baker, chef], Teaching.CraftsOf(dialogs[any].Replies.First(reply => reply.Id == asks)));
        Assert.Equal(menu, Teaching.Offer(dialogs.Values, any, [chef, baker]));
        Assert.Equal(0, Teaching.Offer(dialogs.Values, any, [baker, 1]));

        var character = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false });
        Assert.NotNull(character);
        long id = character.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(any).Int(asks).ToArray());
            Assert.Equal(menu, (await client.WaitForAsync("DialogStep")).Int());
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(menu).Int(asksForBaker).ToArray());
            Assert.Equal(baker, (await client.WaitForAsync("CraftLearnt")).Int());
            Assert.Equal([baker], _store.Storage.Crafts.Of(3).Keys);
        }
    }

    [Theory]
    [InlineData(Occupation.Making, OccupationEndRequest.Done)]
    [InlineData(Occupation.Planting, OccupationEndRequest.Left)]
    [InlineData(Occupation.Trapping, OccupationEndRequest.Done, true)]
    [InlineData(Occupation.Trapping, OccupationEndRequest.Done, false, 200)]
    [InlineData(Occupation.Trapping, OccupationEndRequest.Done, false, 50)]
    public async Task Only_the_current_occupation_can_end_the_harvest(short previous, byte state, bool quick = false, int speed = 100)
    {
        if (MapTests.Client is not { } client)
            return;
        _rules = new WakfuRules { CraftExperienceBonusPercent = 40, GatheringSpeedPercent = speed };
        var maps = new WorldMaps(client);
        var elements = new WorldElements(client);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        await using var fields = new ResourceFields(client, maps, elements, new Territories(client, maps, kinds, new Dungeons(client, maps, kinds)), new Population());
        Assert.True(fields.In(527).Count > 800);
        GrowingResource wheat = fields.In(527).First(each => each.Kind is { Kind: ResourceKind.Crop, Level: 1 } && each.Step == 2);

        _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], wheat.Place with { X = wheat.Place.X + 1 }) { IsNew = false });
        long id = _store.Of(3).Single().Id;
        (FakeClient arrived, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = arrived;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await me.WaitForAsync("ResourcesAppear");

        Collect straw = wheat.Kind.Steps[2][0];
        if (quick)                                       // its client halves the time that it shows as well
            _server.Parts.Population.Everybody().Single().States[HeroTests.ExceptionalCraftsman] = new WorldState(HeroTests.ExceptionalCraftsman, 1, [], []);
        await me.SayAsync("CollectRequest", WorldChannel, new ProtoWriter().Number(1, straw.Id).Number(2, wheat.Place.X).Number(3, wheat.Place.Y).ToArray());
        WireReader begins = await me.WaitForAsync("CollectStarts");
        Assert.Equal((Occupation.Begins, Occupation.Collecting, id, straw.Milliseconds / (quick ? 2L : 1) * 100 / speed), (begins.Byte(), begins.Short(), begins.Long(), begins.Long()));
        _clock.Ahead += TimeSpan.FromMilliseconds(straw.Milliseconds * 100d / speed);
        await me.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(state).Short(previous).ToArray());
        await me.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
        await me.WaitForAsync("PingResult");
        Assert.False(_store.Storage.Crafts.Of(3).ContainsKey(Farmer));

        await me.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Collecting).ToArray());
        WireReader grows;
        do                                               // the others grow meanwhile
            grows = await me.WaitForAsync("ResourceGrows");
        while ((grows.Int(), grows.Int()) != (wheat.Place.X, wheat.Place.Y));
        Assert.Equal((wheat.Place.Altitude, (short)ResourceGrows.Gone), (grows.Short(), grows.Short()));
        WireReader learnt = await me.WaitForAsync("CraftExperienceGain");
        Assert.Equal((Farmer, 210L), (learnt.Int(), learnt.Long()));            // 150, and what the operator adds
        Assert.Equal(210, _store.Storage.Crafts.Of(3)[Farmer]);
    }

    /// <summary>A player's report: fishing and mining raised the stasis of the character, and so did all that was gathered in a haven bag. In the client only plants and wildlife are life.</summary>
    [Theory]
    [InlineData(ResourceKind.Crop, WakfuGauge.Destroys)]
    [InlineData(ResourceKind.Ore, 0)]
    [InlineData(ResourceKind.Fish, 0)]
    public async Task Only_what_is_alive_gives_stasis_when_it_is_taken(ResourceKind sort, int change)
    {
        if (MapTests.Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        await using var fields = new ResourceFields(client, maps, new WorldElements(client), new Territories(client, maps, kinds, new Dungeons(client, maps, kinds)), new Population());
        // Each in its cell with the same step as in the server, which has made them with the same lot; taken whole, which is what moves the gauge.
        Collect? Whole(GrowingResource resource) => resource.Kind.Steps[resource.Step].FirstOrDefault(each => each is { Next: 0, Item: 0 } && each.When.Length == 0);
        Place? Beside(GrowingResource resource) => new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Select(side => fields.FloorAt(resource.Place with { X = resource.Place.X + side.Item1, Y = resource.Place.Y + side.Item2 })).FirstOrDefault(each => each is not null);
        GrowingResource there = fields.In(527).First(each => each.Kind.Kind == sort && Whole(each) is not null && Beside(each) is not null);
        Collect gives = Whole(there)!;
        _store.Storage.Crafts.Add(3, gives.Craft, CraftExperience.Of(gives.Level));
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], Beside(there)!.Value) { IsNew = false })!.Id;
        (FakeClient me, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient arrived = me;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await me.WaitForAsync("ResourcesAppear");
        await me.SayAsync("CollectRequest", WorldChannel, new ProtoWriter().Number(1, gives.Id).Number(2, there.Place.X).Number(3, there.Place.Y).ToArray());
        await me.WaitForAsync("CollectStarts");
        _clock.Ahead += TimeSpan.FromMilliseconds(gives.Milliseconds);
        await me.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Collecting).ToArray());
        await me.WaitForAsync("CraftExperienceGain");
        await me.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
        await me.WaitForAsync("PingResult");
        Assert.Equal(change, (int)(_store.Storage.Traits.Of(id, Trait.Gauge) ?? 0));
        Assert.Equal(change != 0, me.Heard.Any(each => each.Name == "WakfuGaugeNow"));

        // The same crop in a haven bag, which is somebody's own copy of its world; but not in another own place, such as a ranch.
        GrowingResource At(Place place) => new(there.Kind, place, there.Step);
        Assert.Equal(change != 0, WakfuGauge.Counts(At(there.Place)));
        Assert.False(WakfuGauge.Counts(At(new Place(Server.Homes.HavenBag.World, 1, 1, 0) { Copy = -id })));
    }

    /// <summary>Trees that have all been taken are still a sort of their territory: its client shuts the window of a clan member who has no sort at all.</summary>
    [Fact]
    public async Task A_territory_keeps_its_sorts_of_resource_when_there_are_none_left()
    {
        if (MapTests.Client is not { } client)
            return;
        const int plains = 75601, trees = (int)ResourceKind.Tree;
        var maps = new WorldMaps(client);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        await using var fields = new ResourceFields(client, maps, new WorldElements(client), new Territories(client, maps, kinds, new Dungeons(client, maps, kinds)), new Population());
        Territory land = Territory.All(client).First(each => each.Id == plains);
        Assert.True(fields.Count(land)[trees] > 0);
        Assert.Equal(0, fields.Count(land with { Squares = new HashSet<(int, int)>() })[trees]);
    }

    /// <summary>The client looks for where to stand in a straight line: up to three steps from a shoal, and beside everything else.</summary>
    [Fact]
    public async Task A_line_is_cast_from_as_far_as_the_client_does_and_all_else_is_got_from_beside()
    {
        if (MapTests.Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        await using var fields = new ResourceFields(client, maps, new WorldElements(client), new Territories(client, maps, kinds, new Dungeons(client, maps, kinds)), new Population());
        Collect? Gives(GrowingResource resource) => resource.Kind.Steps[resource.Step].FirstOrDefault();
        // From where the client would stand, coming from one of its sides: the first cell with floor.
        Place? From(GrowingResource resource, int steps) => new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Select(side => Enumerable.Range(1, steps)
                .Select(far => fields.FloorAt(resource.Place with { X = resource.Place.X + side.Item1 * far, Y = resource.Place.Y + side.Item2 * far })).ToArray())
            .Where(way => way[^1] is not null && (resource.Kind.Kind != ResourceKind.Fish || way.SkipLast(1).All(each => each is null))).Select(way => way[^1]).FirstOrDefault();
        GrowingResource shoal = fields.In(527).First(each => each.Kind.Kind == ResourceKind.Fish && Gives(each) is not null && From(each, 3) is not null);
        GrowingResource ore = fields.In(527).First(each => each.Kind.Kind == ResourceKind.Ore && Gives(each) is not null && From(each, 1) is not null && From(each, 2) is not null);
        foreach (GrowingResource each in new[] { shoal, ore })
            _store.Storage.Crafts.Add(3, Gives(each)!.Craft, CraftExperience.Of(Gives(each)!.Level));

        async Task<bool> GetsAsync(GrowingResource resource, int steps)
        {
            Collect gives = Gives(resource)!;
            long id = _store.Add(new WakfuCharacter(0, 3, $"Belnador{(char)('a' + _store.Of(3).Count)}", 8, [1, 2], From(resource, steps)!.Value) { IsNew = false })!.Id;
            (FakeClient me, _) = await FakeClient.ArriveAsync(_server.Port, "one");
            using (me)
            {
                await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
                await me.WaitForAsync("EnterWorld");
                await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                await me.WaitForAsync("ResourcesAppear");
                await me.SayAsync("CollectRequest", WorldChannel, new ProtoWriter().Number(1, gives.Id).Number(2, resource.Place.X).Number(3, resource.Place.Y).ToArray());
                await me.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
                await me.WaitForAsync("PingResult");
                return me.Heard.Any(each => each.Name == "CollectStarts");
            }
        }

        Assert.True(await GetsAsync(shoal, 3));
        Assert.True(await GetsAsync(ore, 1));
        Assert.False(await GetsAsync(ore, 2));
    }

    /// <summary>What trappers get only of the dead, to the end: the body disappears after the harvest.</summary>
    [Fact]
    public async Task A_trapper_gets_something_of_a_body()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int larva = 1790;
        MonsterCollect trap = Monster.All(folder)[larva].Collects.First(each => each.Dead);
        _store.Storage.Crafts.Add(3, trap.Craft, CraftExperience.Of(trap.Level));
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        (FakeClient arrived, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient me = arrived;
        await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await me.WaitForAsync("EnterWorld");
        await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await me.WaitForAsync("ResourcesAppear");
        Place here = _server.Parts.Population.Everybody().Single().Character!.Place;
        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        MonsterGroup group = (await monsters.BringAsync(new MonsterArea(here.World, here.X, here.Y, 2, 1, [larva]) { Smallest = 1, Biggest = 1 }))[0];
        long before = group.Monsters[0].Id;
        Assert.True(monsters.Take(group));
        await monsters.BeatenAsync(group);
        await monsters.LeaveBodiesAsync(group);
        long body = Enumerable.Range(1, 200).Select(each => before - each).First(each => monsters.OfActor(each, fallen: true)?.BodiesOf == group);

        async Task TrapAsync() => await me.SayAsync("MonsterCollectRequest", WorldChannel, new ProtoWriter().Number(1, trap.Id).Number(2, body).ToArray());
        await TrapAsync();
        await me.WaitForAsync("MonsterCollectStarts");
        _clock.Ahead += TimeSpan.FromMilliseconds(trap.Milliseconds);
        await me.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Trapping).ToArray());
        Assert.Equal(trap.Craft, (await me.WaitForAsync("CraftExperienceGain")).Int());
        Assert.Null(monsters.OfActor(body, fallen: true));
    }

    /// <summary>The dominant ones have the green circle under them, for who is there when they come and for who comes later.</summary>
    [Fact]
    public async Task Whoever_sees_a_dominant_group_sees_its_circle()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int gobball = 2;
        int dominant = Monster.All(folder).Values.First(kind => kind.Rank == MonsterRank.Dominant).Id;
        var here = new Place(527, 8, 53, 0);
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], here) { IsNew = false })!.Id;
        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        async Task<MonsterGroup> BringAsync(params int[] kinds) =>
            Assert.Single(await monsters.BringAsync(new MonsterArea(here.World, here.X, here.Y, 2, 1, kinds) { Together = true, Passing = true }));

        MonsterGroup first = await BringAsync(dominant, gobball);
        (FakeClient me, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (me)
        {
            await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await me.WaitForAsync("EnterWorld");
            await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await me.WaitForAsync("ResourcesAppear");
            MonsterGroup second = await BringAsync(dominant), usual = await BringAsync(gobball);
            await me.SayAsync("PlayedTimeRequest", WorldChannel, []);
            await me.WaitForAsync("PlayedTime");
            Assert.All([.. first.Monsters, .. second.Monsters], monster => Assert.True(me.HasHeard("ActorParticle", monster.Id)));
            Assert.DoesNotContain(usual.Monsters, monster => me.HasHeard("ActorParticle", monster.Id));
            Assert.True(me.HasHeard("ActorSpawn", usual.Monsters[0].Id));
        }
    }

    [Fact]
    public async Task The_client_is_told_how_each_seed_has_gone()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        await using var fields = new ResourceFields(folder, maps, new WorldElements(folder), new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds)), new Population());
        GrowingResource wheat = fields.In(527).First(each => each.Kind is { Kind: ResourceKind.Crop, Level: 1 } && each.Step == 2);
        const int seeds = 2;
        Item seed = new ItemBook(folder).Items.Values.First(item => item.Actions.Any(action => action.Kind == seeds && action.Values.LastOrDefault() == wheat.Kind.Id.ToString()));
        _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], wheat.Place with { X = wheat.Place.X + 1 }) { IsNew = false });
        long id = _store.Of(3).Single().Id;
        (FakeClient me, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (me)
        {
            await me.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await me.WaitForAsync("EnterWorld");
            await me.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await me.WaitForAsync("ResourcesAppear");
            WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character!.Id == id);
            await _server.Items.GiveGatheredAsync(side, seed.Id, 5, craft: 64);
            WireReader gathered = await me.WaitForAsync("CollectDone");       // its client makes a shortcut of it
            (_, byte done, _, _, byte craft, _, _) = (gathered.Int(), gathered.Byte(), gathered.Int(), gathered.Int(), gathered.Byte(), gathered.Byte(), gathered.Short());
            Assert.Equal((5, 64, 1), (done, craft, gathered.Short()));
            (long told, int kind, byte count) = (gathered.Long(), gathered.Int(), gathered.Byte());
            Assert.Equal((seed.Id, 5), (kind, count));
            Assert.Contains(side.Belongings!.Bags.ToList(), bag => side.Belongings.In(bag.Uid).Any(item => item.Uid == told));
            long uid = side.Belongings!.Bags.ToList().SelectMany(bag => side.Belongings.In(bag.Uid)).First(item => item.Kind == seed.Id).Uid;
            Task PlantAsync(int x, int y) =>
                me.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(seed.Actions.First(action => action.Kind == seeds).Id).Long(uid).Int(x).Int(y).ToArray());
            async Task<bool> EndsAsync()
            {
                WireReader ends = await me.WaitForAsync("PlantEnds");
                (_, _) = (ends.Long(), ends.Int());
                return ends.Bool();
            }

            await PlantAsync(wheat.Place.X, wheat.Place.Y);
            Assert.False(await EndsAsync());             // there is wheat there
            Place free = (from x in Enumerable.Range(-3, 7) from y in Enumerable.Range(-3, 7) select wheat.Place with { X = wheat.Place.X + x, Y = wheat.Place.Y + y })
                .First(cell => fields.FloorAt(cell) is { } floor && fields.WouldGrow(wheat.Kind.Id, floor));
            _server.Crafts.PlantRoll = () => 0;
            _rules = new WakfuRules { GatheringSpeedPercent = 200 };         // half the time
            await PlantAsync(free.X, free.Y);
            WireReader begins = await me.WaitForAsync("PlantStarts");
            Assert.Equal((Occupation.Begins, Occupation.Planting, id, 64), (begins.Byte(), begins.Short(), begins.Long(), begins.Int()));
            Assert.Equal(CraftHandler.SeedTime(1, 1) / 2, begins.Int());
            _clock.Ahead += TimeSpan.FromSeconds(3);
            await me.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Planting).ToArray());
            Assert.True(await EndsAsync());
            WireReader gauge = await me.WaitForAsync("WakfuGaugeNow");       // creating life is wakfu
            Assert.Equal((id, WakfuGauge.Creates), (gauge.Long(), gauge.Int()));
        }
    }
}
