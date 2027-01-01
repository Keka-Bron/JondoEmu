using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What grows in the worlds of which there are several at a time, as the cemetery of the fair, and in that of everybody.</summary>
public sealed class CopyGrowthTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Cemetery = 343, Astrub = 527;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new() { Ahead = TimeSpan.FromHours(12) - DateTime.Now.TimeOfDay };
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

    private async Task<(FakeClient Client, WakfuConnection Player)> ComesAsync(string login, int account, string name)
    {
        long id = _store.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new Place(Astrub, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(200) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettledAsync(client);
        return (client, _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id));
    }

    private static async Task SettledAsync(FakeClient client)
    {
        await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
        await client.WaitForAsync("PingResult");
    }

    private async Task GoesAsync(FakeClient client, WakfuConnection player, Place place)
    {
        await _server.Parts.World.TravelAsync(player, place);
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettledAsync(client);
    }

    /// <summary>Gets what there is in a cell; whether it has been got.</summary>
    private async Task<bool> GetsAsync(FakeClient client, WakfuConnection player, GrowingResource there)
    {
        Collect gives = there.Kind.Steps[there.Step].First(each => each.LootList != 0);
        _store.Storage.Crafts.Add(player.Account!.Id, gives.Craft, 10_000_000);
        await client.SayAsync("CollectRequest", WorldChannel, new ProtoWriter().Number(1, gives.Id).Number(2, there.Place.X).Number(3, there.Place.Y).ToArray());
        await SettledAsync(client);
        _clock.Ahead += TimeSpan.FromMilliseconds(gives.Milliseconds);
        await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Collecting).ToArray());
        WireReader grows;
        do                                               // its client sees it go
            grows = await client.WaitForAsync("ResourceGrows");
        while ((grows.Int(), grows.Int()) != (there.Place.X, there.Place.Y));
        await SettledAsync(client);
        return there.Step == Resource.Taken;
    }

    [Fact]
    public async Task What_is_got_in_one_copy_is_still_there_in_another()
    {
        if (MapTests.Client is null)
            return;
        ResourceFields fields = _server.Fields!;
        WorldMaps maps = _server.World.Maps!;
        GrowingResource earth = fields.In(Cemetery).First(each => maps.Steps(each.Place).Any());
        Place beside = maps.Steps(earth.Place).First().Place;
        var (one, first) = await ComesAsync("one", 3, "Belnador");
        var (two, second) = await ComesAsync("four", 4, "Selmaris");
        using (one)
        using (two)
        {
            await GoesAsync(one, first, beside);
            await GoesAsync(two, second, beside);
            (Place here, Place there) = (first.Character!.Place, second.Character!.Place);
            Assert.True(here.Copy > 0 && there.Copy > 0 && here.Copy != there.Copy, $"{here} {there}");

            GrowingResource own = fields.At(earth.Place with { Copy = here.Copy })!, other = fields.At(earth.Place with { Copy = there.Copy })!;
            Assert.Equal((here.Copy, there.Copy), (own.Place.Copy, other.Place.Copy));
            Assert.True(await GetsAsync(one, first, own));
            Assert.NotEqual(Resource.Taken, other.Step);
            Assert.True(await GetsAsync(two, second, other));
            Assert.NotEqual(Resource.Taken, fields.At(earth.Place)!.Step);

            // Once nobody has been there for long it is let go of, and not before.
            await GoesAsync(one, first, new Place(Astrub, 8, 53, 0));
            await PassAsync(TimeSpan.FromMinutes(5));
            Assert.Same(own, fields.At(own.Place));
            await PassAsync(ResourceFields.Unvisited);
            Assert.NotSame(own, fields.At(own.Place));
            Assert.Same(other, fields.At(other.Place));
        }

        async Task PassAsync(TimeSpan time)
        {
            _clock.Ahead += time;
            for (int look = 0; look < 3; look++)         // what grows is looked at every few seconds
            {
                _clock.Advance(TimeSpan.FromSeconds(10));
                await Task.Delay(100);
            }
        }
    }

    [Fact]
    public async Task In_the_world_of_everybody_what_one_gets_is_gone_for_all()
    {
        if (MapTests.Client is null)
            return;
        ResourceFields fields = _server.Fields!;
        WorldMaps maps = _server.World.Maps!;
        GrowingResource wheat = fields.In(Astrub).First(each => each.Kind is { Kind: ResourceKind.Crop, Level: 1 } && each.Step == 2 && maps.Steps(each.Place).Any());
        Place beside = maps.Steps(wheat.Place).First().Place;
        var (one, first) = await ComesAsync("one", 3, "Belnador");
        var (two, second) = await ComesAsync("four", 4, "Selmaris");
        using (one)
        using (two)
        {
            await _server.Parts.World.TravelAsync(first, beside);
            await _server.Parts.World.TravelAsync(second, beside);
            await SettledAsync(one);
            await SettledAsync(two);
            Assert.True(await GetsAsync(one, first, wheat));
            WireReader grows;
            do
                grows = await two.WaitForAsync("ResourceGrows");
            while ((grows.Int(), grows.Int()) != (wheat.Place.X, wheat.Place.Y));
        }
    }
}
