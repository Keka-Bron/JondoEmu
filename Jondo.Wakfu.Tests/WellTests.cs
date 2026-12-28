using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The wells and fountains of the world, which the client calls by the name of what is in them.</summary>
public sealed class WellTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Astrub = 527, Water = 2340, Opens = 22;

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

    /// <summary>A well has always water: it gives some each time, nothing else, and it does not go away.</summary>
    [Fact]
    public async Task A_well_gives_water_as_often_as_it_is_asked()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int inAstrub = 25111;
        WorldElement well = new WorldElements(folder).Of(Astrub)[inAstrub];
        Assert.Equal(ElementKind.LootChest, well.Kind);
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(Astrub, well.X - 1, well.Y, well.Altitude)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            int others = _store.Storage.Items.Of(id).Count;
            for (int times = 1; times <= 2; times++)
            {
                await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(well.Id).Short(Opens).ToArray());
                await client.WaitForAsync("InventoryChanges");
                Assert.Equal((times * 5, others), (_store.Storage.Items.Of(id).Where(item => item.Kind == Water).Sum(item => item.Quantity), _store.Storage.Items.Of(id).Count(item => item.Kind != Water)));
            }
        }
    }
}
