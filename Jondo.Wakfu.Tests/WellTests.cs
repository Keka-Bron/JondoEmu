using Jondo.Wakfu.Protocol.Messages;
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
    private readonly HandClock _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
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

    /// <summary>
    /// A well has always water: one draws for the time of its row, with its gesture, and then has as much as the client says; nothing else, and the well does not go away.
    /// Before that time, or if one leaves it, there is nothing.
    /// </summary>
    [Fact]
    public async Task A_well_gives_water_as_often_as_it_is_asked_once_it_has_been_drawn()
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
            int Drawn() => _store.Storage.Items.Of(id).Where(item => item.Kind == Water).Sum(item => item.Quantity);
            async Task BeginAsync()
            {
                await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(well.Id).Short(Opens).ToArray());
                WireReader begins = await client.WaitForAsync("DrawStarts");
                Assert.Equal((Occupation.Begins, Occupation.Drawing, id, well.Id, 2000), ((byte)begins.Byte(), begins.Short(), begins.Long(), begins.Long(), begins.Long()));
            }
            async Task EndAsync(byte how)
            {
                await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(how).Short(Occupation.Drawing).ToArray());
                await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
                await client.WaitForAsync("PlayedTime");
            }

            await EndAsync(OccupationEndRequest.Done);       // of none
            await BeginAsync();
            await EndAsync(OccupationEndRequest.Done);       // too soon
            await BeginAsync();
            _clock.Ahead += TimeSpan.FromSeconds(2);
            await EndAsync(OccupationEndRequest.Left);
            Assert.Equal(0, Drawn());
            for (int times = 1; times <= 2; times++)
            {
                await BeginAsync();
                _clock.Ahead += TimeSpan.FromSeconds(2);
                await EndAsync(OccupationEndRequest.Done);
                await EndAsync(OccupationEndRequest.Done);   // only once for each
                Assert.Equal((times * 100, others), (Drawn(), _store.Storage.Items.Of(id).Count(item => item.Kind != Water)));
            }
        }
    }

    /// <summary>How much water a well gives is in the client: a list with nothing else in it.</summary>
    [Fact]
    public void The_client_has_a_list_with_the_water_of_a_well()
    {
        if (MapTests.Client is not { } folder)
            return;
        LootListEntry water = Assert.Single(LootList.All(folder)[2508].Entries);
        Assert.Equal((Water, 100, 100), (water.Item, water.Fewest, water.Most));
    }
}
