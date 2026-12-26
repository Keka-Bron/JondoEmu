using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The haven worlds of the guilds: who has one, who goes in, and what is built there.</summary>
public sealed class HavenWorldTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3, SocialChannel = 6;
    private const long GuildId = 1, World = -GuildId, Entrance = 31090, Exit = -1, Collector = -2, Clerk = -999_999, Manage = 241;
    private const int HavenBonus = 84, Hall = 246, HouseSite = 151, House = 152, WoodSite = 55, Bush = 334, Front = 17069, Straw = 4278;

    private readonly CharacterStore _store = new();
    private readonly LaterClock _clock = new();
    private readonly long _staff = FakeAccounts.Staff.Length;
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = Serve();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private WakfuServer Serve()
    {
        var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        if (MapTests.Client is { } client)
            server.UseClient(client);
        server.Start();
        return server;
    }

    private long Add(long account, string name) =>
        _store.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new WorldMaps(MapTests.Client!).Nearest(527, 2, 22)!.Value) { IsNew = false })!.Id;

    /// <summary>A guild of a master and somebody of its lowest rank, which has learnt to have a haven world.</summary>
    private async Task FoundAsync(long master, long other, Func<HavenWorld, HavenWorld>? how = null)
    {
        _store.Storage.Guilds.Save(new Guild(GuildId, "The Loose Cogs", 7)
        {
            Level = 10, Bonuses = [new(HavenBonus, 1, 2)], Ranks = [new(1_001, "Best", 0, 0), new(1_002, "Worst", 0, 1)],
            Members = [new(master, _staff, "Belnador", 1_001, 0, 0, 8, false), new(other, 5, "Selmaris", 1_002, 0, 0, 8, false)],
        });
        if (how is not null)
            _store.Storage.HavenWorlds.Save(how(HavenWorld.New(GuildId, _clock.GetUtcNow())));
        await _server.DisposeAsync();
        _server = Serve();
        await _server.LookAtGuildsAsync();
    }

    private async Task<FakeClient> ComeAsync(string login, long id, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await LoadAsync(client);
        return client;
    }

    private static async Task LoadAsync(FakeClient client)
    {
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
    }

    private static async Task GoInAsync(FakeClient client)
    {
        await client.SayAsync("HavenWorldEnterRequest", WorldChannel, new WireWriter().Long(GuildId).Long(Entrance).ToArray());
        await client.WaitForAsync("HavenWorldComing");
        await LoadAsync(client);
        await client.WaitForAsync("ElementsPut");
    }

    private static async Task<(HavenChange Change, HavenProblem Problem)> DoAsync(FakeClient client, HavenChange change)
    {
        var body = new WireWriter().Long(0);
        change.Write(body);
        await client.SayAsync("HavenChangeRequest", WorldChannel, body.ToArray());
        WireReader answer = await client.WaitForAsync("HavenChanged");
        return (HavenChange.Read((HavenAct)answer.Byte(), answer), (HavenProblem)answer.Int());
    }

    private static HavenChange Act(HavenAct act, int x = 0, int y = 0, int kind = 0, long uid = 0) => new(act, 77, false, 0, 0) { X = x, Y = y, Kind = kind, Uid = uid };

    private HavenWorld Kept => _store.Storage.HavenWorlds.All().Single();

    [Fact]
    public void The_client_says_what_a_haven_world_is_made_of()
    {
        if (MapTests.Client is not { } client)
            return;
        IReadOnlyDictionary<int, HavenGround> grounds = HavenGround.All(client);
        Assert.Equal(735, grounds.Count);
        Assert.True(HavenGround.Prices(client).Count(each => HavenGround.IsLand(each.Key) && grounds.ContainsKey(each.Key)) > 300);
        Assert.Equal((null, (short)0), (grounds[HavenGround.Sea].At(4, 4)?.Altitude, grounds[HavenWorld.Grass].At(4, 4)!.Value.Altitude));

        var catalog = new HavenCatalog(client);
        IReadOnlyDictionary<int, BuildingShape> shapes = BuildingShape.All(client);
        Assert.True(catalog.Kinds.Count > 150);
        Assert.All(catalog.Kinds, kind =>
        {
            Assert.All(kind.Skins.Values.Append(kind.Look), look => Assert.True(shapes.ContainsKey(look)));
            if (catalog.Next(kind.Id) is { } next && catalog.Kind(next.To) is { } after)
                Assert.Equal((shapes[kind.Look].Width, shapes[kind.Look].Height), (shapes[after.Look].Width, shapes[after.Look].Height));
        });
        HavenBuildingKind first = catalog.Kind(Hall)!, last = catalog.Kind(407)!;
        Assert.True(catalog.DoesFor(last, 12) && catalog.DoesFor(first, 12) && !catalog.DoesFor(first, 13));
        Assert.Equal((false, true), (catalog.IsDone(catalog.Kind(HouseSite)!), catalog.IsDone(catalog.Kind(House)!)));
        Assert.Equal(101, catalog.EndOf(HouseSite));
        Assert.Contains(new WorldElements(client).Of(527).Values, element => element is { Id: Entrance, Kind: ElementKind.HavenEntrance });
        Assert.True(new WorldMaps(client).CanStand(new Place(527, 93, -41, 8)));             // where the client says one comes out
    }

    [Fact]
    public async Task A_guild_that_has_learnt_it_gets_a_world_others_may_visit()
    {
        if (MapTests.Client is null)
            return;
        long masterId = Add(_staff, "Belnador"), otherId = Add(5, "Selmaris"), strangerId = Add(6, "Ondrel");
        await FoundAsync(masterId, otherId);
        Assert.Equal((4, Hall, 0), (Kept.Land.Count, Kept.Buildings.Single().Kind, Kept.Resources));
        using FakeClient master = await ComeAsync(FakeAccounts.Staff, masterId, "Belnador");
        using FakeClient stranger = await ComeAsync("others", strangerId, "Ondrel");

        await stranger.SayAsync("HavenWorldListRequest", SocialChannel, new WireWriter().LongText("cogs").Int(1).Bool(true).Bool(true).ToArray());
        WireReader list = await stranger.WaitForAsync("HavenWorldList");
        Assert.Equal((1, 1, GuildId, 7L, "The Loose Cogs", 0, true, false), (list.Int(), list.Int(), list.Long(), list.Long(), list.LongText(), list.Int(), list.Bool(), list.Bool()));

        Place outside = _store.Find(strangerId)!.Place;
        await stranger.SayAsync("HavenWorldEnterRequest", WorldChannel, new WireWriter().Long(9).Long(Entrance).ToArray());
        Assert.Equal((int)HavenEntry.Unknown, (await stranger.WaitForAsync("HavenWorldClosed")).Byte());
        await stranger.SayAsync("HavenWorldEnterRequest", WorldChannel, new WireWriter().Long(GuildId).Long(Entrance).ToArray());
        WireReader coming = await stranger.WaitForAsync("HavenWorldComing");
        coming.Raw(coming.Short());
        var buildings = new WireReader(coming.Raw(coming.Short()));
        Assert.Equal((1L, Hall, 0, -9, -90), (buildings.Long(), buildings.Short(), buildings.Int(), buildings.Short(), buildings.Short()));
        Assert.Equal((0, GuildId), (coming.Short(), coming.Long()));
        await LoadAsync(stranger);
        await stranger.WaitForAsync("ElementsPut");
        Assert.Equal(HavenWorld.Arrival with { World = World }, _store.Find(strangerId)!.Place);

        await stranger.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(Clerk).Long(Manage).ToArray());                   // too far
        Step[] up = [.. Enumerable.Repeat(new Step(7, 0), 18), .. Enumerable.Repeat(new Step(1, 0), 3), .. Enumerable.Repeat(new Step(7, 0), 5)];
        var walk = new WireWriter().Int(1);
        new WalkPath(0, -33, 0, up).Write(walk);
        await stranger.SayAsync("WalkRequest", WorldChannel, walk.ToArray());                                                             // over the bridge to the grass
        await stranger.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(Clerk).Long(Manage).ToArray());
        Assert.Equal((int)HavenProblem.WrongGuild, (await stranger.WaitForAsync("HavenManaged")).Int());
        Assert.Equal((3, -56), (_store.Find(strangerId)!.Place.X, _store.Find(strangerId)!.Place.Y));

        await master.SayAsync("HavenWorldLockRequest", SocialChannel, []);
        WireReader about = await master.WaitForAsync("HavenWorldInformation");
        Assert.Equal((true, GuildId), (about.Bool(), about.Long()));
        await LoadAsync(stranger);                                                                                                        // it is put out
        Assert.Equal(outside, _store.Find(strangerId)!.Place);
        await stranger.SayAsync("HavenWorldEnterRequest", WorldChannel, new WireWriter().Long(GuildId).Long(Entrance).ToArray());
        Assert.Equal((int)HavenEntry.NotOfTheGuild, (await stranger.WaitForAsync("HavenWorldClosed")).Byte());

        await GoInAsync(master);
        await master.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(Exit).Short(5).ToArray());
        await LoadAsync(master);
        Assert.Equal(527, _store.Find(masterId)!.Place.World);

        await GoInAsync(master);
        await master.SayAsync("GuildExcludeRequest", SocialChannel, new WireWriter().Long(otherId).ToArray());
        await master.SayAsync("GuildDisbandRequest", SocialChannel, []);                                                                  // and the world goes with the guild
        await LoadAsync(master);
        Assert.Equal(527, _store.Find(masterId)!.Place.World);
    }

    [Fact]
    public async Task One_builds_raises_moves_and_destroys()
    {
        if (MapTests.Client is null)
            return;
        long masterId = Add(_staff, "Belnador"), otherId = Add(5, "Selmaris");
        await FoundAsync(masterId, otherId, world => world with { Resources = 5_000_000 });
        using (FakeClient master = await ComeAsync(FakeAccounts.Staff, masterId, "Belnador"))
        using (FakeClient other = await ComeAsync("other", otherId, "Selmaris"))
        {
            Assert.Equal(HavenProblem.NoWorld, (await DoAsync(master, Act(HavenAct.Build, -18, -72, HouseSite))).Problem);
            await GoInAsync(master);
            await GoInAsync(other);
            Assert.Equal(HavenProblem.NoRight, (await DoAsync(other, Act(HavenAct.Build, -18, -72, HouseSite))).Problem);
            Assert.Equal(HavenProblem.NoMoney, (await DoAsync(master, Act(HavenAct.Build, -18, -72, HouseSite))).Problem);
            _store.Storage.Items.Pay(_staff, 1_000_000);
            Assert.Equal(HavenProblem.NoRoom, (await DoAsync(master, Act(HavenAct.Build, 0, -80, HouseSite))).Problem);                 // the hall is there
            Assert.Equal(HavenProblem.NoRoom, (await DoAsync(master, Act(HavenAct.Build, -20, -72, HouseSite))).Problem);               // and the sea there
            Assert.Equal(HavenProblem.UnknownKind, (await DoAsync(master, Act(HavenAct.Build, -18, -72, WoodSite))).Problem);           // it only comes from another
            Assert.Equal(HavenProblem.NoBuildings, (await DoAsync(master, Act(HavenAct.Build, -18, -72, 113))).Problem);                // it needs a better hall

            (HavenChange built, HavenProblem problem) = await DoAsync(master, Act(HavenAct.Build, -18, -72, HouseSite));
            Assert.Equal((HavenProblem.None, 77L, 2L), (problem, built.Number, built.Uid));
            WireReader seen = await other.WaitForAsync("HavenBuilt");
            Assert.Equal((2L, HouseSite, 0, -18, -72), (seen.Long(), seen.Short(), seen.Int(), seen.Short(), seen.Short()));
            Assert.Equal(4_300_000, Kept.Resources);
            Assert.Equal(800_000, _store.Storage.Items.Kamas(_staff));
            Assert.Equal(HavenProblem.NoWorkers, (await DoAsync(master, Act(HavenAct.Build, -9, -72, HouseSite))).Problem);
            Assert.Equal(HavenProblem.NotFinished, (await DoAsync(master, Act(HavenAct.Raise, uid: 2))).Problem);

            _clock.Later = TimeSpan.FromHours(49);
            await _server.LookAtGuildsAsync();
            WireReader finished = await other.WaitForAsync("HavenBuildingFinished");
            Assert.Equal((HouseSite, House), (finished.Int(), finished.Int()));

            Assert.Equal(HavenProblem.None, (await DoAsync(master, Act(HavenAct.Move, 9, -72, uid: 2))).Problem);
            Assert.Equal(HavenProblem.NoRoom, (await DoAsync(master, Act(HavenAct.Move, 0, -76, uid: 2))).Problem);
            Assert.Equal(HavenProblem.NoItem, (await DoAsync(master, Act(HavenAct.Dress, kind: Front, uid: 2))).Problem);
            await master.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Front} 1").ToArray());
            await master.WaitForAsync("InventoryChanges");
            Assert.Equal(HavenProblem.None, (await DoAsync(master, Act(HavenAct.Dress, kind: Front, uid: 2))).Problem);
            WireReader dressed = await other.WaitForAsync("HavenBuildingDressed");
            Assert.Equal((2L, Front), (dressed.Long(), dressed.Int()));

            Assert.Equal(HavenProblem.None, (await DoAsync(master, Act(HavenAct.Build, 11, -73 + 9, Bush))).Problem);                    // beside the house, on the grass it leaves
            Assert.Equal(HavenProblem.CannotBeDestroyed, (await DoAsync(master, Act(HavenAct.Destroy, uid: 1))).Problem);
            Assert.Equal(HavenProblem.NoBuildings, (await DoAsync(master, Act(HavenAct.Raise, uid: 1))).Problem);                        // three houses before a better hall

            Assert.Equal(HavenProblem.PlotTaken, (await DoAsync(master, Act(HavenAct.AddPlot, 0, -4))).Problem);
            Assert.Equal(HavenProblem.UnknownPlot, (await DoAsync(master, Act(HavenAct.AddPlot, 0, -3))).Problem);
            Assert.Equal(HavenProblem.None, (await DoAsync(master, Act(HavenAct.AddPlot, 1, -4))).Problem);
            WireReader plot = await other.WaitForAsync("HavenPlot");
            Assert.Equal((1, -4), (plot.Short(), plot.Short()));
            int lake = HavenGround.All(MapTests.Client).First(each => HavenGround.IsLand(each.Key) && each.Value.At(4, 4) is null && HavenGround.Prices(MapTests.Client).ContainsKey(each.Key)).Key;
            Assert.Equal(HavenProblem.SomethingThere, (await DoAsync(master, Act(HavenAct.ChangeGround, 1, -8, lake))).Problem);          // the house is on it
            _store.Storage.Items.Pay(_staff, 1_000_000);
            Assert.Equal(HavenProblem.None, (await DoAsync(master, Act(HavenAct.ChangeGround, 3, -8, lake))).Problem);
            Assert.Equal(lake, Kept.GroundAt(3, -8));
        }

        HavenWorld before = Kept;
        await _server.DisposeAsync();
        _server = Serve();
        using FakeClient again = await ComeAsync(FakeAccounts.Staff, masterId, "Belnador");                                              // it left the game there, and comes back there
        Assert.Equal(World, _store.Find(masterId)!.Place.World);
        await again.SayAsync("HavenWorldInformationRequest", SocialChannel, new WireWriter().Long(GuildId).ToArray());
        WireReader about = await again.WaitForAsync("HavenWorldInformation");
        about.Raw(1 + 8 + 8);
        Assert.Equal(("The Loose Cogs", before.Resources), (about.LongText(), about.Int()));
        about.Raw(2);
        Assert.Equal((3, 5 + 4), (about.Int(), before.Plots.Count()));
        Assert.Equal(HavenProblem.None, (await DoAsync(again, Act(HavenAct.Destroy, uid: 2))).Problem);
        Assert.Equal(1, _store.Storage.Items.Of(masterId).Where(item => item.Kind == Front).Sum(item => item.Quantity));                  // its front comes back
        Assert.DoesNotContain(Kept.Buildings, building => building.Uid == 2);
    }

    [Fact]
    public async Task Items_become_resources_and_the_houses_open_the_chest()
    {
        if (MapTests.Client is not { } folder)
            return;
        long masterId = Add(_staff, "Belnador"), otherId = Add(5, "Selmaris");
        await FoundAsync(masterId, otherId, world => (world with { Resources = HavenWorld.MostResources - 30 }).With(new HavenBuilding(2, 81, 9, -72, _clock.GetUtcNow())));
        using FakeClient master = await ComeAsync(FakeAccounts.Staff, masterId, "Belnador");
        await GoInAsync(master);
        await master.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Straw} 40").ToArray());
        await master.WaitForAsync("InventoryChanges");
        OwnedItem straw = _store.Storage.Items.Of(masterId).Single(item => item.Kind == Straw);
        int worth = Math.Max(1, new ItemBook(folder).Items[Straw].Level);

        var up = new WireWriter().Int(1);
        new WalkPath(0, -33, 0, [.. Enumerable.Repeat(new Step(7, 0), 18)]).Write(up);
        await master.SayAsync("WalkRequest", WorldChannel, up.ToArray());
        await master.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(Collector).Short(12).ToArray());
        Assert.Equal(HavenWorld.MostResources - 30, (await master.WaitForAsync("HavenCollector")).Int());
        await master.SayAsync("HavenCollectRequest", WorldChannel, new WireWriter().Long(Collector).Long(straw.Uid).Short(40).ToArray());
        Assert.Equal(HavenWorld.MostResources - 30 % worth, (await master.WaitForAsync("HavenCollector")).Int());                         // no more than fits
        Assert.Equal(40 - 30 / worth, _store.Storage.Items.Of(masterId).Single(item => item.Kind == Straw).Quantity);

        long chest = -(2 * 16 + 1);                                                                                                       // the second thing of the house
        var on = new WireWriter().Int(1);
        new WalkPath(0, -51, 0, [.. Enumerable.Repeat(new Step(1, 0), 3), .. Enumerable.Repeat(new Step(7, 0), 14), .. Enumerable.Repeat(new Step(1, 0), 4)]).Write(on);
        await master.SayAsync("WalkRequest", WorldChannel, on.ToArray());
        await master.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(chest).Short(12).ToArray());
        WireReader opened = await master.WaitForAsync("GuildChestOpened");
        Dictionary<int, bool> boxes = Enumerable.Range(0, opened.Int()).ToDictionary(_ => opened.Int(), _ => opened.Bool());
        Assert.Equal((36, "4,5"), (boxes.Count, string.Join(',', boxes.Where(box => box.Value).Select(box => box.Key))));                  // a wooden house gives two boxes

        byte[] Put(int box, int place) => new WireWriter().Int(box).Byte(0).Long(straw.Uid).Int(Straw).Short(3).Byte(place).ToArray();
        await master.SayAsync("GuildChestTabRequest", WorldChannel, new WireWriter().Int(4).ToArray());
        await master.WaitForAsync("GuildChestContent");
        await master.SayAsync("GuildChestRequest", WorldChannel, Put(6, 1));                                                              // a box of better houses
        await master.SayAsync("GuildChestRequest", WorldChannel, Put(4, 6));                                                              // and a place that is not there
        await master.SayAsync("GuildChestRequest", WorldChannel, Put(5, 6));
        var content = new ProtoReader((await master.WaitForAsync("GuildChestContent")).Rest());
        ProtoReader[] shown = [.. content.Messages(1)];
        Assert.Equal((3, 0, 1), (shown.Length, shown[0].Messages(3).Count(), shown[1].Messages(3).Count()));
    }
}
