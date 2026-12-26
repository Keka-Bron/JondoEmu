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
                await client.WaitForAsync("InventoryChanges");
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
}
