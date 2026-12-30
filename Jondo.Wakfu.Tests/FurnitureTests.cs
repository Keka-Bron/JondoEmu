using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The furniture that is learnt from items and put in the haven bag and the haven places.</summary>
public sealed class FurnitureTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Stool = 17552, KeyOfTheFirst = 32864;
    private const short Takes = 23, Turns = 29, Sits = 6;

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
    public void Every_piece_of_furniture_has_a_model()
    {
        if (MapTests.Client is not { } client)
            return;
        IReadOnlyDictionary<int, ElementModel> models = ElementModel.All(client);
        IReadOnlyDictionary<int, int> furniture = ItemUses.FurnitureOf(new ItemBook(client).Items.Values);
        Assert.True(furniture.Count > 1000);
        Assert.All(furniture.Values, model => Assert.True(models.ContainsKey(model)));
        Assert.Equal(ElementKind.Stool, models[furniture[Stool]].Kind);
        Assert.All(models.Values, model => Assert.True(model.State >= 0));
    }

    [Fact]
    public async Task One_learns_a_seat_and_puts_it_moves_it_and_sits_on_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        long account = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, account, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            async Task ArriveAsync()
            {
                await client.WaitForAsync("EnterWorld");
                await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                await client.WaitForAsync("ActorSpawnPhase");
            }

            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await ArriveAsync();
            foreach (int item in new[] { KeyOfTheFirst, Stool })
            {
                await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {item} 1").ToArray());
                await client.WaitForItemAsync();
            }

            await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(new ItemBook(folder).Items[Stool].Actions[0].Id)
                .Long(_store.Storage.Items.Of(id).Single(each => each.Kind == Stool).Uid).ToArray());
            WireReader learnt = await client.WaitForAsync("FurnitureLearnt");
            Assert.Equal((1, Stool), (learnt.Int(), learnt.Int()));

            await client.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(0).ToArray());
            await ArriveAsync();
            Task PutAsync(int x, int y) => client.SayAsync("FurniturePutRequest", WorldChannel, new WireWriter().Int(Stool).Long(4646).Int(x).Int(y).Short(0).Int(3).ToArray());
            IReadOnlyList<PlacedFurniture> InTheBag() => _store.Storage.Furniture.Of(HavenBag.World, HavenBag.CopyOf(id));
            await PutAsync(8, 1);                            // a room that no gem has opened
            await PutAsync(2, 1);
            await client.WaitForAsync("ElementsPut");
            PlacedFurniture seat = Assert.Single(InTheBag());
            Assert.Equal((Stool, 2, 1, 3), (seat.Item, seat.X, seat.Y, seat.Turn));
            await PutAsync(2, 1);                            // there is one already
            await PutAsync(3, 1);
            await client.WaitForAsync("ElementsPut");
            Assert.Equal(2, InTheBag().Count);

            Task ActAsync(long uid, short action) => client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(uid).Short(action).ToArray());
            await ActAsync(seat.Uid, Turns);
            await client.WaitForAsync("ElementChanges");
            Assert.Equal(1, InTheBag()[0].Turn);
            Task MoveAsync(int x, int y) => client.SayAsync("FurnitureMoveRequest", WorldChannel, new WireWriter().Long(seat.Uid).Int(x).Int(y).Short(0).Int(1).ToArray());
            await MoveAsync(3, 1);                           // where the other is
            await client.WaitForAsync("ElementChanges");
            Assert.Equal((2, 1), (InTheBag()[0].X, InTheBag()[0].Y));
            await MoveAsync(0, 1);
            await client.WaitForAsync("ElementChanges");
            Assert.Equal((0, 1), (InTheBag()[0].X, InTheBag()[0].Y));

            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".goto 9 0 2").ToArray());
            await client.WaitForAsync("ActorTeleport");
            await ActAsync(seat.Uid, Sits);
            await client.WaitForAsync("SitsDown");
            await ActAsync(InTheBag()[1].Uid, Takes);
            Assert.Equal(1, (await client.WaitForAsync("ElementsGone")).Short());
            Assert.Equal(seat.Uid, Assert.Single(InTheBag()).Uid);
            await client.SayAsync("LeaveHavenBagRequest", WorldChannel, []);
            await ArriveAsync();

            await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            await ArriveAsync();
            var cell = new Place(1440, 14, 5, 0);
            await client.SayAsync("RanchFurnishRequest", WorldChannel, new WireWriter().Int(Stool).Int(1).Int(cell.X).Int(cell.Y).ToArray());
            WireReader put = await client.WaitForAsync("RanchFurnished");
            Assert.True(put.Long() == cell.World && put.Bool());
            seat = Assert.Single(_store.Storage.Furniture.Of(cell.World, HavenBag.CopyOf(account)));
            await ActAsync(seat.Uid, Takes);
            await client.WaitForAsync("RanchFurnitureGone");
            Assert.Empty(_store.Storage.Furniture.Of(cell.World, HavenBag.CopyOf(account)));
        }
    }

    /// <summary>A bookcase holds books, each in its place, and a dummy an emblem or a costume: they leave the bags, and come back as they were.</summary>
    [Fact]
    public async Task Books_go_in_a_bookcase_and_a_dummy_is_dressed()
    {
        if (MapTests.Client is null)
            return;
        const int account = 3, bookcase = 14423, dummy = 14737, treatise = 8053, other = 8071, costume = 12180, bound = 12176, places = 10, nothing = -1;
        long id = _store.Add(new WakfuCharacter(0, account, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        _store.Storage.Furniture.Save(HavenBag.World, HavenBag.CopyOf(id), [new PlacedFurniture(901, bookcase, 1, 1, 0, 3), new PlacedFurniture(902, dummy, 2, 2, 0, 3)]);
        OwnedItem Has(long uid, int kind, int place) => new(uid, id, kind) { Bag = _store.Storage.Items.Of(id).Single(each => each.Bag == OwnedItem.IsBag).Uid, Place = place, Damage = kind == costume ? 3 : 0 };
        _ = new Belongings(id, _store.Storage.Items, new ItemBook(MapTests.Client));
        _store.Storage.Items.Save([Has(801, treatise, 0), Has(802, other, 1), Has(803, costume, 2), Has(804, bound, 3)], []);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(0).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            PlacedFurniture Piece(long uid) => _store.Storage.Furniture.Of(HavenBag.World, HavenBag.CopyOf(id)).Single(each => each.Uid == uid);
            bool InBags(int kind) => _store.Storage.Items.Of(id).Any(each => each.Kind == kind && each.Bag > 0);
            async Task<WireReader> DoAsync(long piece, short what, Action<WireWriter> how)
            {
                WireWriter body = new WireWriter().Long(piece).Short(what);
                how(body);
                await client.SayAsync("FurnitureContentRequest", WorldChannel, body.ToArray());
                WireReader changed;
                do                                       // other things of the bag change meanwhile
                    changed = await client.WaitForAsync("ElementChanges");
                while (changed.Long() != piece);
                return changed;
            }

            byte[] Shelf(params int[] books) => [.. new WireWriter().Short(places).ToArray(), .. Enumerable.Range(0, places).SelectMany(at => new WireWriter().Int(books.ElementAtOrDefault(at)).ToArray())];
            void Shows(WireReader changed, byte[] part) => Assert.True(changed.Rest().AsSpan().IndexOf(part) >= 0);

            Shows(await DoAsync(901, 1, body => body.Long(801).Byte(0)), Shelf(treatise));
            Shows(await DoAsync(901, 1, body => body.Long(802).Byte(2)), Shelf(treatise, 0, other));
            Assert.False(InBags(treatise) || InBags(other));
            Shows(await DoAsync(901, 4, body => body.Byte(0).Byte(2)), Shelf(other, 0, treatise));
            Shows(await DoAsync(901, 3, body => body.Byte(0)), Shelf(0, 0, treatise));
            Assert.True(InBags(other) && !InBags(treatise));

            await client.SayAsync("FurnitureContentRequest", WorldChannel, new WireWriter().Long(902).Short(2).Long(804).ToArray());   // its client says so: not what is bound
            Shows(await DoAsync(902, 2, body => body.Long(803)), new WireWriter().Int(costume).Long(803).Int(costume).Short(1).ToArray());
            Assert.Equal((costume, false), (Piece(902).Shown!.Kind, InBags(costume)));
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(902).Short(Takes).ToArray());            // not with something on it
            await client.SayAsync("FurnitureContentRequest", WorldChannel, new WireWriter().Long(902).Short(2).Long(801).ToArray());   // nor does a book suit it
            Shows(await DoAsync(902, 2, body => body.Long(nothing)), new WireWriter().Int(nothing).ToArray());
            Assert.Equal(3, _store.Storage.Items.Of(id).Single(each => each.Kind == costume).Damage);
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(902).Short(Takes).ToArray());
            await client.WaitForAsync("ElementsGone");
            Assert.Equal(901, Assert.Single(_store.Storage.Furniture.Of(HavenBag.World, HavenBag.CopyOf(id))).Uid);
        }
    }

    /// <summary>A door is opened and shut, also by a visitor, and nobody goes through it while it is shut; one for the guild asks for that of the owner.</summary>
    [Fact]
    public async Task Doors_are_opened_and_shut()
    {
        if (MapTests.Client is null)
            return;
        const int door = 17073, guildDoor = 17217;
        const short opens = 17, closes = 18;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        long owner = _store.Add(new WakfuCharacter(0, 5, "Selmaris", 8, [1, 2], new Place(527, 8, 54, 0)) { IsNew = false })!.Id;
        foreach (long bag in new[] { id, owner })
            _store.Storage.Furniture.Save(HavenBag.World, HavenBag.CopyOf(bag), [new PlacedFurniture(901, door, 1, 1, 0, 3), new PlacedFurniture(902, guildDoor, 2, 2, 0, 3)]);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(0).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            WakfuConnection? Here() => _server.Parts.Population.Everybody().SingleOrDefault(each => each.Character?.Id == id);
            for (int tries = 0; tries < 200 && Here() is null; tries++)
                await Task.Delay(25);
            WakfuConnection side = Here()!;
            async Task<(short State, bool Blocks)> DoAsync(long uid, short action)
            {
                await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(uid).Short(action).ToArray());
                WireReader changed;
                do
                    changed = await client.WaitForAsync("ElementChanges");
                while (changed.Long() != uid);
                byte[] body = changed.Rest();
                int at = body.AsSpan().IndexOf(new WireWriter().Short(0).Bool(true).Bool(true).Bool(false).Bool(false).ToArray());      // state 0, seen, usable, taken by nobody, in nobody's way
                return at >= 0 ? ((short)0, false) : ((short)1, true);
            }

            Assert.Equal((0, false), await DoAsync(901, opens));
            Assert.True(_store.Storage.Furniture.Of(HavenBag.World, HavenBag.CopyOf(id)).Single(each => each.Uid == 901).IsOpen);
            Assert.Equal((1, true), await DoAsync(901, closes));
            Assert.Equal((0, false), await DoAsync(902, opens));             // its owner needs no guild

            side.Character = side.Character! with { Place = side.Character.Place with { Copy = HavenBag.CopyOf(owner) } };                  // a visitor, of no guild
            Assert.Equal((0, false), await DoAsync(901, opens));
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(902).Short(opens).ToArray());
            Assert.Equal((1, true), await DoAsync(901, closes));
            Assert.All(_store.Storage.Furniture.Of(HavenBag.World, HavenBag.CopyOf(owner)), each => Assert.False(each.IsOpen));
        }
    }
}
