using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Worlds that are not the same for everybody: haven bags, and dungeons of a party.</summary>
public sealed class HavenBagTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Craft = 4264;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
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
    public async Task One_goes_in_opens_a_room_and_comes_out()
    {
        if (MapTests.Client is null)
            return;
        long staff = FakeAccounts.Staff.Length;
        var outside = new Place(527, 8, 53, 0);
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [1, 2], outside) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Craft} 1").ToArray());
            await client.WaitForAsync("InventoryChanges");

            await client.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(0).ToArray());
            WireReader entered = await client.WaitForAsync("HavenBagEntered");
            Assert.True(entered.Bool() && entered.Bool());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            Assert.Equal(HavenBag.World, _store.Of(staff).Single().Place.World);

            OwnedItem gem = _store.Storage.Items.Of(id).Single(item => item.Kind == Craft);
            await client.SayAsync("HavenGemPutRequest", WorldChannel, new WireWriter().Long(gem.Uid).Byte(1).Byte(0).ToArray());
            WireReader put = await client.WaitForAsync("HavenGemPut");
            Assert.Equal((gem.Uid, (byte)1), (put.Long(), put.Byte()));
            Assert.DoesNotContain(_store.Storage.Items.Of(id), item => item.Kind == Craft);
            Assert.Equal(Craft, _store.Storage.HavenBags.Of(id).Rooms[1].Gem);

            await client.SayAsync("HavenGemTakeRequest", WorldChannel, new WireWriter().Long(gem.Bag).Byte(gem.Place).Byte(1).Bool(true).ToArray());
            await client.WaitForAsync("HavenGemTaken");
            Assert.Equal(gem, _store.Storage.Items.Of(id).Single(item => item.Kind == Craft));

            // The first room keeps its lock, and the gem it had comes to where the other was; dragged back, all is as before.
            await client.SayAsync("HavenGemPutRequest", WorldChannel, new WireWriter().Long(gem.Uid).Byte(0).Byte(0).ToArray());
            await client.WaitForAsync("HavenGemPut");
            await client.WaitForAsync("InventoryChanges");
            Assert.Equal(new HavenRoom(Craft, gem.Uid, Locked: true), _store.Storage.HavenBags.Of(id).Rooms[0]);
            OwnedItem first = _store.Storage.Items.Of(id).Single(item => HavenBag.IsGem(item.Kind));
            Assert.Equal((HavenBag.FirstGem, gem.Bag, gem.Place, 1), (first.Kind, first.Bag, first.Place, first.Quantity));
            await client.SayAsync("HavenGemPutRequest", WorldChannel, new WireWriter().Long(first.Uid).Byte(0).Byte(0).ToArray());
            await client.WaitForAsync("HavenGemPut");
            await client.WaitForAsync("InventoryChanges");
            Assert.Equal(new HavenRoom(HavenBag.FirstGem, first.Uid, Locked: true), _store.Storage.HavenBags.Of(id).Rooms[0]);
            Assert.Equal(gem, _store.Storage.Items.Of(id).Single(item => HavenBag.IsGem(item.Kind)));

            await client.SayAsync("LeaveHavenBagRequest", WorldChannel, []);
            await client.WaitForAsync("HavenBagLeft");
            await client.WaitForAsync("EnterWorld");
            Assert.Equal(outside, _store.Of(staff).Single().Place);
        }
    }

    [Fact]
    public async Task The_orchestrion_plays_what_its_owner_chooses_for_whoever_is_in_the_bag()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long orchestrion = 32433, noTune = 1;
        const int opensWindow = 3241;
        (short list, long tune) = Tunes.Read(folder).All.First(each => each.List > 0);
        var outside = new Place(527, 8, 53, 0);
        long owner = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], outside) { IsNew = false })!.Id;
        long guest = _store.Add(new WakfuCharacter(0, 4, "Tibelia", 8, [1, 2], outside) { IsNew = false })!.Id;
        async Task<FakeClient> Comes(string account, long id, string name)
        {
            (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, account);
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            return client;
        }

        static async Task Goes(FakeClient client, long whose, bool own)
        {
            await client.SayAsync(own ? "EnterHavenBagRequest" : "VisitHavenBagRequest", WorldChannel, new WireWriter().Long(own ? 0 : whose).ToArray());
            WireReader entered = await client.WaitForAsync("HavenBagEntered");
            Assert.Equal((true, own), (entered.Bool(), entered.Bool()));
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
        }

        using FakeClient host = await Comes("one", owner, "Belnador"), visitor = await Comes("four", guest, "Tibelia");
        await Goes(host, owner, own: true);
        await Goes(visitor, owner, own: false);
        await host.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(orchestrion).Short(0).ToArray());
        WireReader script = await host.WaitForAsync("ElementScript");
        Assert.Equal((orchestrion, opensWindow), (script.Long(), script.Int()));

        // Neither what the client does not have nor what a visitor asks for is played.
        await host.SayAsync("HavenBagTuneRequest", WorldChannel, new WireWriter().Short(list).Long(noTune).ToArray());
        await visitor.SayAsync("HavenBagTuneRequest", WorldChannel, new WireWriter().Short(list).Long(tune).ToArray());
        await host.SayAsync("HavenBagTuneRequest", WorldChannel, new WireWriter().Short(list).Long(tune).ToArray());
        foreach (FakeClient each in new[] { host, visitor })
        {
            WireReader now = await each.WaitForAsync("HavenBagTune");
            Assert.Equal((list, tune), (now.Short(), now.Long()));
        }

        Assert.Equal(new HavenTune(list, tune), _store.Storage.HavenBags.Of(owner).Tune);
        Assert.Null(_store.Storage.HavenBags.Of(guest).Tune);
        await visitor.SayAsync("LeaveHavenBagRequest", WorldChannel, []);
        await visitor.WaitForAsync("HavenBagLeft");
        await visitor.WaitForAsync("EnterWorld");
        await visitor.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await visitor.WaitForAsync("ActorSpawnPhase");
        await Goes(visitor, owner, own: false);
        WireReader restored = await visitor.WaitForAsync("HavenBagTune");
        Assert.Equal((list, tune), (restored.Short(), restored.Long()));

        // Whoever comes in later, or again, hears it too: its client has forgotten it with the world it left.
        await visitor.SayAsync("LeaveHavenBagRequest", WorldChannel, []);
        await visitor.WaitForAsync("EnterWorld");
        await visitor.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await visitor.WaitForAsync("ActorSpawnPhase");
        await Goes(visitor, owner, own: false);
        WireReader again = await visitor.WaitForAsync("HavenBagTune");
        Assert.Equal((list, tune), (again.Short(), again.Long()));

        await host.SayAsync("HavenBagTuneRequest", WorldChannel, new WireWriter().Short(-1).Long(-1).ToArray());
        WireReader none = await visitor.WaitForAsync("HavenBagTune");
        Assert.Equal((0, 0L), (none.Short(), none.Long()));
        Assert.Null(_store.Storage.HavenBags.Of(owner).Tune);
    }

    [Fact]
    public async Task A_bag_stays_in_the_street_while_its_owner_is_in_it()
    {
        if (MapTests.Client is null)
            return;
        const long first = 1L << 40;
        const short ofItsState = 2, ofItsOwn = 3, itIsOut = 2;
        var outside = new Place(527, 8, 53, 0);
        async Task<(FakeClient Client, long Id)> Comes(string account, string name, Place at)
        {
            long id = _store.Add(new WakfuCharacter(0, account.Length, name, 8, [1, 2], at) { IsNew = false })!.Id;
            (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, account);
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await LoadsAsync(client);
            return (client, id);
        }

        static async Task LoadsAsync(FakeClient client)
        {
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            do
                await client.WaitForAsync("ActorSpawnPhase");
            while (client.Heard[^1].Body[0] != 0);
        }

        static byte[]? Bag(FakeClient client, string message, long id, short part = ofItsOwn)
        {
            foreach (var (name, body) in client.Heard.Where(each => each.Name == message))
            {
                var all = new WireReader(body);
                for (int left = message == "ElementsPut" ? all.Short() : 1; left > 0; left--)
                {
                    long element = all.Long();
                    if (message == "ElementsPut")
                        all.Long();
                    byte[] data = all.Raw(all.Short());
                    if (message == "ElementsPut")
                        all.Long();
                    if (element == id)
                        return SerialParts.Unpack(data)[part];
                }
            }

            return null;
        }

        static (bool Locked, long Owner, string Name) Read(byte[] bag, long id, Place at)
        {
            var part = new WireReader(bag);
            Assert.Equal((id, at.X, at.Y, at.Altitude), (part.Long(), part.Int(), part.Int(), part.Short()));
            bool locked = part.Bool();
            Assert.False(part.Bool());
            part.Long();
            return (locked, part.Long(), part.ShortText());
        }

        static Task Visits(FakeClient client, long owner) => client.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(owner).ToArray());

        (FakeClient host, long owner) = await Comes("one", "Belnador", outside);
        (FakeClient guest, _) = await Comes("four", "Tibelia", outside with { X = 9 });
        using (host)
        using (guest)
        {
            long id = first + owner;
            await Visits(guest, owner);                          // it is not there yet
            await guest.WaitForAsync("HavenBagRefused");
            await Visits(host, 0);
            await guest.WaitForAsync("ElementsPut");
            Assert.Equal((false, owner, "Belnador"), Read(Bag(guest, "ElementsPut", id)!, id, outside));
            Assert.Equal(itIsOut, new WireReader(Bag(guest, "ElementsPut", id, ofItsState)!).Short());
            await host.WaitForAsync("EnterWorld");
            await LoadsAsync(host);

            // Whoever comes later sees it as well, and too far away it cannot be gone into.
            (FakeClient late, _) = await Comes("later", "Selmaris", outside with { X = 13 });
            using (late)
            {
                Assert.NotNull(Bag(late, "ElementsPut", id));
                await Visits(late, owner);
                await late.WaitForAsync("HavenBagRefused");
            }

            guest.Heard.Clear();
            await host.SayAsync("HavenBagLockRequest", WorldChannel, [1]);
            while (Bag(guest, "ElementChanges", id) is null)
                await guest.WaitForAsync("ElementChanges");
            Assert.True(Read(Bag(guest, "ElementChanges", id)!, id, outside).Locked);
            await Visits(guest, owner);
            await guest.WaitForAsync("HavenBagRefused");
            await host.SayAsync("HavenBagLockRequest", WorldChannel, [0]);
            await guest.WaitForAsync("ElementChanges");

            await Visits(guest, owner);
            Assert.True((await guest.WaitForAsync("HavenBagEntered")).Bool());
            await guest.WaitForAsync("EnterWorld");
            await LoadsAsync(guest);
            await host.SayAsync("LeaveHavenBagRequest", WorldChannel, []);
            await host.WaitForAsync("EnterWorld");
            await guest.WaitForAsync("HavenBagLeft");            // with nobody at home it is shut
            await guest.WaitForAsync("EnterWorld");
            guest.Heard.Clear();
            await LoadsAsync(guest);
            Assert.Null(Bag(guest, "ElementsPut", id));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_bag_is_left_open_only_by_who_says_so(bool stays)
    {
        if (MapTests.Client is null)
            return;
        var outside = new Place(527, 8, 53, 0);
        long owner = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], outside) { IsNew = false })!.Id;
        long guest = _store.Add(new WakfuCharacter(0, 4, "Tibelia", 8, [1, 2], outside) { IsNew = false })!.Id;
        async Task<FakeClient> Comes(string account, long id, string name)
        {
            (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, account);
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            return client;
        }

        FakeClient host = await Comes("one", owner, "Belnador");
        using FakeClient visitor = await Comes("four", guest, "Tibelia");
        using (host)
        {
            await host.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(0).ToArray());
            await visitor.WaitForAsync("ElementsPut");
            await host.WaitForAsync("EnterWorld");
            await host.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await host.WaitForAsync("ActorSpawnPhase");
            await host.SayAsync("HavenBagStaysRequest", WorldChannel, [(byte)(stays ? 1 : 0)]);
            await host.SayAsync("PlayedTimeRequest", WorldChannel, []);
            await host.WaitForAsync("PlayedTime");
        }

        if (stays)
        {
            for (int left = 100; left > 0 && _server.Parts.Population.Everybody().Count() > 1; left--)
                await Task.Delay(20);
            await visitor.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(owner).ToArray());
            await visitor.WaitForAsync("EnterWorld");
            await visitor.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await visitor.WaitForAsync("ActorSpawnPhase");
            using FakeClient again = await Comes("one", owner, "Belnador"); // it comes out of it, and shuts it
            await visitor.WaitForAsync("HavenBagLeft");
        }
        else
            await visitor.WaitForAsync("ElementsGone");
    }

    [Fact]
    public async Task Trees_are_planted_in_the_gardens_stay_there_and_go_with_their_gem()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int garden = 4266, elm = 679, wheat = 23, garden1 = 1;
        long staff = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {garden} 1").ToArray());
            await client.WaitForAsync("InventoryChanges");
            await client.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(0).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            ResourceFields fields = _server.Crafts.Fields!;
            Place cell = new(HavenBag.World, 3, 8, 0) { Copy = HavenBag.CopyOf(id) }, show = cell with { Y = 3 };
            Assert.False(fields.WouldGrow(elm, cell));
            OwnedItem gem = _store.Storage.Items.Of(id).Single(item => item.Kind == garden);
            await client.SayAsync("HavenGemPutRequest", WorldChannel, new WireWriter().Long(gem.Uid).Byte(garden1).Byte(0).ToArray());
            await client.WaitForAsync("HavenGemPut");
            Assert.Equal((true, true, false), (fields.WouldGrow(elm, cell), fields.WouldGrow(wheat, cell), fields.WouldGrow(elm, show)));
            Assert.Equal((100, 60), (fields.ChanceAt(elm, cell), fields.ChanceAt(wheat, cell)));

            Assert.NotNull(await fields.PlantAsync(elm, cell, staff));
            await client.WaitForAsync("ResourceAppears");
            Assert.False(fields.WouldGrow(elm, cell));
            RanchGrowth kept = Assert.Single(_store.Storage.HavenBags.Of(id).Growing);
            Assert.Equal((elm, 3, 8, true), (kept.Kind, kept.X, kept.Y, kept.Planted));
            Assert.Null(fields.At(cell with { Copy = HavenBag.CopyOf(id + 1) }));

            // Another server finds it where it was.
            await using (var again = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }))
            {
                again.UseClient(folder);
                Assert.Equal(elm, again.Crafts.Fields!.At(cell)?.Kind.Id);
            }

            await client.SayAsync("HavenGemTakeRequest", WorldChannel, new WireWriter().Long(gem.Bag).Byte(gem.Place).Byte(garden1).Bool(true).ToArray());
            await client.WaitForAsync("HavenGemTaken");
            WireReader gone = await client.WaitForAsync("ResourceGrows");
            Assert.Equal((3, 8, 0, ResourceGrows.Gone), (gone.Int(), gone.Int(), gone.Short(), gone.Short()));
            Assert.Empty(_store.Storage.HavenBags.Of(id).Growing);
            Assert.Null(fields.At(cell));
        }
    }

    [Fact]
    public void Rooms_have_floor_where_a_gem_is()
    {
        var bag = new HavenBag(7);
        Assert.True(bag.HasFloor(0, 5));
        Assert.False(bag.HasFloor(0, 6));
        Assert.False(bag.HasFloor(6, 0));
        bag = bag.With(3, new HavenRoom(Craft, 1));
        Assert.True(bag.HasFloor(6, 0));
        Assert.Null(HavenBag.RoomAt(-1, 2));
        Assert.Equal(8, HavenBag.RoomAt(17, 17));
        Assert.Equal(HavenBag.KindOf(4262), HavenBag.KindOf(11098));
    }

    [Fact]
    public void A_party_goes_into_the_same_copy_and_nobody_else()
    {
        const long dungeon = 50;
        WakfuConnection one = Loose(), other = Loose(), stranger = Loose();
        var copies = new WorldCopies { IsForParties = world => world == dungeon, PartyOf = client => client == stranger ? [stranger] : [one, other], IsKept = (_, _) => true };
        var door = new Place(dungeon, 1, 1, 0);
        one.Character = new WakfuCharacter(1, 1, "One", 8, [], copies.Into(one, 1, door, new Place(9, 0, 0, 0)));
        Assert.NotEqual(0, one.Character.Place.Copy);
        Assert.Equal(one.Character.Place.Copy, copies.Into(other, 2, door, new Place(9, 0, 0, 0)).Copy);
        Assert.NotEqual(one.Character.Place.Copy, copies.Into(stranger, 3, door, new Place(9, 0, 0, 0)).Copy);
        Assert.Equal(0, copies.Into(one, 1, new Place(9, 0, 0, 0), door).Copy);
        Assert.Equal(one.Character.Place.Copy, copies.Into(one, 1, door, null).Copy);              // back in the game, to the one it left
        Assert.Equal(one.Character.Place.Copy, copies.Into(one, 1, door, new Place(9, 0, 0, 0) { Copy = -1 }).Copy); // and from its own bag
        Assert.NotEqual(one.Character.Place.Copy, copies.Into(one, 1, door, new Place(527, 0, 0, 0)).Copy);          // but by the door it is a new one

        // One that is made anew for somebody who was already far inside begins at its door.
        copies.IsKept = (_, _) => false;
        copies.DoorOf = _ => door;
        Assert.Equal((1, 1), copies.Into(one, 1, door with { X = 90 }, null) is var back ? (back.X, back.Y) : default);
    }

    private static WakfuConnection Loose()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var client = new System.Net.Sockets.TcpClient();
        client.Connect((System.Net.IPEndPoint)listener.LocalEndpoint);
        return new WakfuConnection(client, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3")) { InWorld = true };
    }
}
