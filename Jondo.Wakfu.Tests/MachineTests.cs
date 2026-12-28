using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Machines, seats and the breaking of items, in the tavern of Astrub.</summary>
public sealed class MachineTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3, GetsUpSlowly = 2;
    private const long Tavern = 527, Machine = 27025, Stool = 23671;
    private const int Croupier = 162, Seeds = 5182, Token = 20478;
    private const short Sits = 6, Sitting = 16;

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
    public async Task Machines_change_things_seats_are_taken_and_items_break()
    {
        if (MapTests.Client is not { } folder)
            return;
        Item breaks = new ItemBook(folder).Items.Values.First(item => item is { BreaksInto: Item.Shard, Worth: > 2 });
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(Tavern, -1, -4, 2)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());

            await GiveAsync(Token);
            await client.SayAsync("MachineExchangeRequest", WorldChannel, new WireWriter().Int(Croupier).Long(Machine).Int(Seeds).Short(1).Long(id).ToArray());
            await client.WaitForItemAsync();                     // the token goes
            await client.WaitForAsync("InventoryChanges");       // and the seeds come

            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(Stool).Short(Sits).ToArray());
            Assert.Equal(Stool, (await client.WaitForAsync("ElementChanges")).Long());
            WireReader sits = await client.WaitForAsync("SitsDown");
            Assert.Equal((1, Sitting, Stool, id), ((int)sits.Byte(), sits.Short(), sits.Long(), sits.Long()));
            await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(GetsUpSlowly).Short(Sitting).ToArray());
            WireReader up = await client.WaitForAsync("GetsUp");
            Assert.Equal((GetsUpSlowly, Sitting, id), ((byte)up.Byte(), up.Short(), up.Long()));

            const int farmer = 64;
            await client.SayAsync("ArtisansRequest", WorldChannel, Farmers());
            Assert.Equal((0, 0), await PageAsync());             // nobody is in the book
            await client.SayAsync("ArtisanRequest", WorldChannel, new WireWriter().Long(id).Bool(true).ToArray());
            await client.SayAsync("ArtisanRulesRequest", WorldChannel, new WireWriter().Long(id).Int(farmer).Byte(3).Int(0).Bool(true).ToArray());
            await client.SayAsync("ArtisansRequest", WorldChannel, Farmers());
            Assert.Equal((1, 1), await PageAsync());

            static byte[] Farmers() => new WireWriter().Int(farmer).Short(0).Int(0).Int(0).Bool(false).ToArray();

            async Task<(int, int)> PageAsync()
            {
                WireReader page = await client.WaitForAsync("Artisans");
                page.Int();
                return (page.Int(), page.Int());
            }

            long uid = await GiveAsync(breaks.Id);
            await client.SayAsync("RecycleRequest", WorldChannel, new WireWriter().Short(1).Long(uid).ToArray());
            WireReader broken = await client.WaitForAsync("ItemsRecycled");
            double expected = breaks.Worth * (breaks.MostSockets > 0 ? 1.2 : 1);
            Assert.InRange(broken.Int(), (int)expected, (int)expected + 1);
            Assert.Equal(1, broken.Int());
        }

        async Task<long> GiveAsync(int item)
        {
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {item} 1").ToArray());
            WireReader got = await client.WaitForItemAsync();
            got.Bool();
            return got.Long();
        }
    }
}
