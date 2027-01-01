using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The digging games of the Trool Fair, and its vein of balloons.</summary>
public sealed class FairTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Bronze = 32038, Silver = 32039, Gold = 32040, Price = 15;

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

    private async Task<(FakeClient Client, WakfuConnection Player)> ComesAsync(Place place, long id = 0)
    {
        const string name = "Belnador";
        if (id == 0)
            id = _store.Add(new WakfuCharacter(0, 3, name, 8, [1, 2], place) { IsNew = false, Experience = Experience.Of(100) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await LoadedAsync(client);
        return (client, _server.Parts.Population.Everybody().Single());
    }

    /// <summary>Where players stand in front of a booth: behind it there is a fence.</summary>
    private Place Before(FairGame game) => _server.World.Maps!.Nearest(FairGame.Fair, game.Booth.X + 1, game.Booth.Y + 1, 4, _server.World.Maps.IsReached)!.Value;

    private static async Task LoadedAsync(FakeClient client)
    {
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettledAsync(client);
    }

    private static async Task SettledAsync(FakeClient client)
    {
        await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
        await client.WaitForAsync("PingResult");
    }

    private static async Task SceneAsync(FakeClient client, int scene, int moment)
    {
        WireReader told;
        do
            (told = await client.WaitForAsync("SceneMoment")).Bool();
        while ((told.Int(), told.Int()) != (moment, scene));
    }

    public static TheoryData<long, int, int?> Prizes => new() { { 343, 0, null }, { 343, 1, Bronze }, { 343, 3, Silver }, { 348, 5, Silver }, { 348, 6, Gold }, { 348, 9, Gold } };

    [Theory]
    [MemberData(nameof(Prizes))]
    public async Task One_digs_for_a_minute_and_comes_out_with_the_token_of_its_tickets(long world, int tickets, int? prize)
    {
        if (MapTests.Client is not { } folder)
            return;
        FairGame game = FairGame.All.Single(each => each.World == world);
        WorldElement booth = _server.Parts.Scenery.Elements!.Of(FairGame.Fair).Values.Single(each => each.Kind == ElementKind.Teleporter && (each.X, each.Y) == game.Booth);
        var (client, player) = await ComesAsync(Before(game));
        using (client)
        {
            await _server.Items.PayAsync(player, 2 * Price);
            await _server.Items.GiveAsync(player, game.Ticket, 7);          // of another time: worth nothing in this one
            await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(booth.Id).Int(Teleporter.All(folder)[int.Parse(booth.Parameter)].Exits.Single().Id).Bool(false).Int(2).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await SceneAsync(client, game.Scene, game.Enters);
            await SettledAsync(client);
            Place inside = player.Character!.Place;
            Assert.Equal((world, true, Price, 0), (inside.World, inside.Copy > 0, (int)_server.Items.Kamas(3), player.Belongings!.Count(game.Ticket)));
            Assert.True(_server.Fields!.In(inside).Count > 200);             // in all the grass: the client does not show where
            WorldElement door = _server.Parts.Scenery.Elements.Of(world)[game.Door];
            Assert.True(_server.Parts.Scenery.Gated(inside, door) is { Blocks: true });

            _clock.Advance(TimeSpan.FromSeconds(6));
            await SceneAsync(client, game.Scene, game.Opens);                // from here on the client counts sixty seconds
            Assert.True(_server.Parts.Scenery.Gated(inside, door) is { Blocks: false });
            await _server.Items.GiveAsync(player, game.Ticket, tickets);
            await Task.Delay(100);                                           // for it to have begun to count
            _clock.Advance(TimeSpan.FromSeconds(58));
            await SettledAsync(client);
            Assert.Equal(world, player.Character!.Place.World);
            _clock.Advance(TimeSpan.FromSeconds(3));
            await SceneAsync(client, game.Scene, game.Over);
            await client.WaitForAsync("EnterWorld");
            await LoadedAsync(client);

            Assert.Equal(FairGame.Fair, player.Character!.Place.World);
            Assert.InRange(Math.Max(Math.Abs(player.Character.Place.X - booth.X), Math.Abs(player.Character.Place.Y - booth.Y)), 0, 4);
            Assert.Equal(0, player.Belongings!.Count(game.Ticket));
            Assert.Equal(prize is null ? [] : [(prize.Value, 1)], new[] { Bronze, Silver, Gold }.Select(each => (each, player.Belongings.Count(each))).Where(each => each.Item2 > 0));
        }
    }

    [Fact]
    public async Task Who_leaves_the_game_in_the_middle_comes_back_beside_its_booth_with_the_prize()
    {
        if (MapTests.Client is null)
            return;
        FairGame game = FairGame.All[0];
        var (client, player) = await ComesAsync(Before(game));
        long id = player.Character!.Id;
        using (client)
        {
            await _server.World.TravelAsync(player, new Place(game.World, -3, -1, 0));
            await client.WaitForAsync("EnterWorld");
            await LoadedAsync(client);
            await _server.Items.GiveAsync(player, game.Ticket, 3);
        }

        for (int i = 0; i < 100 && _server.Parts.Population.Everybody().Count > 0; i++)
            await Task.Delay(50);
        var (again, back) = await ComesAsync(default, id);
        using (again)
            Assert.Equal((FairGame.Fair, 1, 0), (back.Character!.Place.World, back.Belongings!.Count(Silver), back.Belongings.Count(game.Ticket)));
    }

    [Fact]
    public async Task The_vein_of_balloons_takes_a_silver_token()
    {
        if (MapTests.Client is null)
            return;
        const int vein = 410;
        WorldMaps maps = _server.World.Maps!;
        Place? Beside(Place rock) => new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.SelectMany(way => maps.At(rock.World, rock.X + way.Item1, rock.Y + way.Item2).Where(ground => ground.Walkable)
            .Select(ground => (Place?)new Place(rock.World, rock.X + way.Item1, rock.Y + way.Item2, ground.Altitude))).FirstOrDefault();
        GrowingResource there = _server.Fields!.In(FairGame.Fair).First(each => each.Kind.Id == vein && Beside(each.Place) is not null);
        Collect gives = there.Kind.Steps[there.Step].Single();
        Assert.Equal((Silver, true), (gives.Item, gives.Spends));
        var (client, player) = await ComesAsync(Beside(there.Place)!.Value);
        using (client)
        {
            async Task DigsAsync()
            {
                await client.SayAsync("CollectRequest", WorldChannel, new ProtoWriter().Number(1, gives.Id).Number(2, there.Place.X).Number(3, there.Place.Y).ToArray());
                await SettledAsync(client);
                _clock.Ahead += TimeSpan.FromMilliseconds(gives.Milliseconds);
                await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Collecting).ToArray());
                await SettledAsync(client);
            }

            await DigsAsync();
            Assert.NotEqual(Resource.Taken, there.Step);
            await _server.Items.GiveAsync(player, Silver, 2);
            await DigsAsync();
            Assert.Equal((Resource.Taken, 1), (there.Step, player.Belongings!.Count(Silver)));
        }
    }
}
