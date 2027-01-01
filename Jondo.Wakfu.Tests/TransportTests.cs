using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>All that takes from one place to another by the client's tables: where it stands, where it leads and what it asks.</summary>
public sealed class TransportTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Astrub = 527, Amakna = 1134, OldContinent = 235;

    /// <summary>
    /// Worlds that nothing standing in them leads out of. Their stories take out whoever they took in (<c>Travels.HasStoryReturn</c>); nobody
    /// else is let in, as in the first ones, which are scenes that the client left unfinished, with neither exit nor story.
    /// </summary>
    private static readonly HashSet<long> _shut = [342, 343, 348, 444, 479, 481, 585, 898, 930, 935, 946, 947, 1098, 1101, 1103];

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
    public void Every_way_that_stands_leads_to_ground_and_there_is_a_way_back()
    {
        if (MapTests.Client is not { } client)
            return;
        const int near = 3;
        var elements = new WorldElements(client);
        var maps = new WorldMaps(client);
        IReadOnlyDictionary<int, Teleporter> teleporters = Teleporter.All(client);
        BoatLink[] links = [.. BoatLink.All(client)];
        Dictionary<long, Station> boats = Station.Boats(client).ToDictionary(each => (long)each.Id), dragos = Station.Dragos(client).ToDictionary(each => (long)each.Id);
        List<string> wrong = [];
        int ways = 0;

        void Arrives(string what, long world, int x, int y, short altitude)
        {
            ways++;
            if (!maps.CanStand(new Place(world, x, y, altitude)) && maps.Nearest(world, x, y, near) is null)
                wrong.Add($"{what}: no ground at {world} {x},{y}");
        }

        bool LeadsOut(WorldElement element, long world) => Scenery.IsShown(element) && element.Kind switch
        {
            ElementKind.Zaap or ElementKind.ZaapOutOnly or ElementKind.HavenExit => true,
            ElementKind.Boat => links.Any(link => link.From == element.Id || link.To == element.Id),
            ElementKind.Teleporter => int.TryParse(element.Parameter, out int id) && teleporters.TryGetValue(id, out Teleporter? there) && there.Exits.Any(exit => exit.World != world),
            _ => false,
        };

        HashSet<long> shut = [];
        foreach (long world in elements.Worlds().Where(maps.Exists))
        {
            WorldElement[] here = [.. elements.Of(world).Values.Where(Scenery.IsShown)];
            foreach (WorldElement each in here)
                switch (each.Kind)
                {
                    case ElementKind.Boat:
                        Arrives($"boat {each.Id}", boats[each.Id].World!.Value, boats[each.Id].X, boats[each.Id].Y, each.Altitude);
                        if (world != OldContinent && !links.Any(link => link.From == each.Id || link.To == each.Id))
                            wrong.Add($"boat {each.Id} of {world} sails nowhere");
                        break;
                    case ElementKind.Drago:
                        Arrives($"drago {each.Id}", world, dragos[each.Id].X, dragos[each.Id].Y, each.Altitude);
                        if (here.Count(other => other.Kind == ElementKind.Drago) < 2)
                            wrong.Add($"drago {each.Id} of {world} flies nowhere");
                        break;
                    case ElementKind.Teleporter when int.TryParse(each.Parameter, out int id) && teleporters.TryGetValue(id, out Teleporter? teleporter):
                        foreach (TeleporterExit exit in teleporter.Exits)
                        {
                            if (!maps.Exists(exit.World))
                            {
                                shut.Add(exit.World);        // the client does not open it
                                continue;
                            }

                            Arrives($"teleporter {id} of {world}", exit.World, exit.X, exit.Y, (short)exit.Altitude);
                            if (exit.World != world && !elements.Of(exit.World).Values.Any(element => LeadsOut(element, exit.World)))
                                shut.Add(exit.World);
                        }

                        break;
                }
        }

        foreach (Station zaap in Station.Zaaps(client))
            Arrives($"zaap {zaap.Id}", zaap.World!.Value, zaap.X, zaap.Y, elements.Of(zaap.World.Value)[zaap.Id].Altitude);
        Assert.Empty(wrong);
        Assert.Equal(_shut.Order(), shut.Order());
        Assert.True(ways > 3000, $"{ways}");
        Assert.All(links, link => Assert.True(boats.ContainsKey(link.From) && boats.ContainsKey(link.To)));
    }

    [Fact]
    public async Task A_boat_only_sails_where_it_may()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int harbour = 31317, bonta = 31318;
        BoatLink[] links = [.. BoatLink.All(folder)];
        BoatLink closed = links.First(each => (each.From == harbour || each.To == harbour) && each.Criterion.StartsWith("(GetRealLevel() >= 51", StringComparison.Ordinal));
        Station boat = Station.Boats(folder).Single(each => each.Id == harbour);
        using FakeClient client = await EnterAsync(new Place(Amakna, boat.X, boat.Y, 6));
        client.Heard.Clear();
        Station apart = Station.Boats(folder).First(each => !links.Any(one => one.Joins(harbour, each.Id)) && each.Id != harbour);
        await SailAsync(closed.From == harbour ? closed.To : closed.From);                            // for those of level 51
        await SailAsync(apart.Id);
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
        Assert.DoesNotContain(client.Heard, each => each.Name == "EnterWorld");

        await SailAsync(bonta);
        await client.WaitForAsync("EnterWorld");
        Assert.Equal(1135, _store.Of(3).Single().Place.World);

        Task SailAsync(long to) => client.SayAsync("TravelRequest", WorldChannel, new WireWriter().Long(harbour).Long(to).ToArray());
    }

    private async Task<FakeClient> EnterAsync(Place place)
    {
        WakfuCharacter character = _store.Add(new WakfuCharacter(0, 3, "Belnador", 1, [8, 1], place) { IsNew = false })!;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(character.Id).LongText(character.Name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "es"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return client;
    }
}
