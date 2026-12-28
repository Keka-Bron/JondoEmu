using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The ground that the server gives to a fight that breaks out in its worlds, with what stands on it.</summary>
public sealed class FightGroundTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int BowMeow = 2616;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } folder)
            _server.UseClient(folder);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private async Task<(FakeClient Client, WakfuConnection Side)> EnterAsync(Place place)
    {
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], place) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
        return (client, _server.Parts.Population.Everybody().Single());
    }

    private async Task<Fight> MeetAsync(WakfuConnection side)
    {
        await _server.Parts.Fights.MeetAsync(side, [BowMeow, BowMeow], new Ordeal(), (_, _) => Task.CompletedTask);
        return Assert.IsType<Fight>(_server.Parts.Fights.Of(side));
    }

    [Fact]
    public async Task Trees_and_statues_are_no_ground_of_a_fight()
    {
        if (MapTests.Client is not { } folder)
            return;
        // Beside a board of Astrub that blocks the way.
        WorldElement thing = new WorldElements(folder).Of(527).Values.Where(each => each.Blocks && Scenery.IsShown(each) && !(each.Kind == ElementKind.MarketBoard))
            .First(each => new Arena(new Place(527, each.X, each.Y, each.Altitude), new WorldMaps(folder)) is var around && around.Count > 150 && around.At(each.X + 1, each.Y) is not null);
        var place = new Place(527, thing.X + 1, thing.Y, thing.Altitude);
        place = place with { Altitude = new Arena(place with { X = thing.X }, new WorldMaps(folder)).At(place.X, place.Y)!.Value.Altitude };
        var (client, side) = await EnterAsync(place);
        using (client)
        {
            ResourceFields fields = _server.Crafts.Fields!;
            int tree = Resource.All(folder).Values.First(kind => kind.Blocks && kind.Kind == ResourceKind.Tree).Id;
            HashSet<(int, int)> trees = [];
            foreach (Cell cell in new Arena(place, new WorldMaps(folder)).Nearest(new Cell(place.X, place.Y, place.Altitude)).Skip(1).Where((_, at) => at % 5 == 0).Take(12).ToList())
                if (await fields.PutAsync(tree, place with { X = cell.X, Y = cell.Y, Altitude = cell.Altitude }, 1) is not null)
                    trees.Add((cell.X, cell.Y));
            Assert.True(trees.Count > 5);
            Fight fight = await MeetAsync(side);
            Assert.DoesNotContain(fight.Arena.All, cell => trees.Contains((cell.X, cell.Y)));
            Assert.DoesNotContain(fight.Arena.All, cell => (cell.X, cell.Y) == (thing.X, thing.Y));
        }
    }

    [Fact]
    public async Task Whoever_fights_in_the_tavern_of_Astrub_starts_in_it()
    {
        if (MapTests.Client is null)
            return;
        var (client, side) = await EnterAsync(new Place(527, -4, 4, 0));
        using (client)
        {
            Fight fight = await MeetAsync(side);
            Assert.True(fight.Arena.Count > 30);
            Assert.DoesNotContain(fight.Arena.All, cell => cell.Y > 7);  // the street, which its client hides from there
            Assert.DoesNotContain(fight.Arena.All, cell => cell.Y > 5 && fight.Arena.SideOf(cell) is not null);
            Assert.All(fight.Fighters, each => Assert.Equal(each.Team, fight.Arena.SideOf(each.Cell)));
        }
    }
}
