using System.Net;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Who gets into a rift, and what its altar shows: the client leaves both to the server.</summary>
public sealed class RiftEntranceTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const short Enters = 11;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, new HandClock());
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

    private async Task<(FakeClient Client, WakfuConnection Side)> StandAsync(Place place, int level)
    {
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], place) { IsNew = false, Experience = Experience.Of(level) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettleAsync(client);
        return (client, _server.Parts.Population.Everybody().Single());
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    public static TheoryData<int> All()
    {
        var all = new TheoryData<int>();
        foreach (int id in new[] { 3, 4, 5, 6, 7, 8, 19, 20, 25, 37 })
            all.Add(id);
        return all;
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task Only_four_and_only_of_its_level_get_into_a_rift(int id)
    {
        if (MapTests.Client is not { } folder)
            return;
        Rift rift = Rift.All(folder)[id];
        long world = Dungeon.All(folder).Values.Single(each => each.World == rift.World).Entry;
        WorldElement door = new WorldElements(folder).Of(world).Values.Single(each => each.Kind == ElementKind.RiftEntrance && each.Parameter == $"{id}");
        Place beside = new WorldMaps(folder).Nearest(world, door.X, door.Y)!.Value;
        (FakeClient client, WakfuConnection side) = await StandAsync(beside, rift.Level - 1);
        using (client)
        {
            async Task<long> EnterAsync()
            {
                await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(door.Id).Short(Enters).ToArray());
                await SettleAsync(client);
                return side.Character!.Place.World;
            }

            Assert.Equal(world, await EnterAsync());
            side.Character = side.Character! with { Experience = Experience.Of(rift.Level) };
            Challenger own = _server.Parts.Fights.Challengers!.Of(side.Character, side, side.Builds);
            Challenger[] with = [.. Enumerable.Range(1, 5).Select(at => own with { Id = own.Id + at, Kind = ActorKind.Companion })];
            _server.Parts.Fights.FollowersOf = _ => with;
            Assert.Equal(world, await EnterAsync());
            with = with[..4];
            Assert.Equal(world, await EnterAsync());
            with = with[..3];
            Assert.Equal(rift.World, await EnterAsync());
        }
    }

    /// <summary>The altar is at a side of the room: with the ground about whoever is next to it, half of the room was shut.</summary>
    [Theory]
    [MemberData(nameof(All))]
    public void The_ground_of_a_rift_is_its_whole_room_from_its_altar(int id)
    {
        if (MapTests.Client is not { } folder)
            return;
        const int most = 220;                                // the smallest of the ten rooms has 236 cells
        Rift rift = Rift.All(folder)[id];
        WorldElement altar = new WorldElements(folder).Of(rift.World).Values.Single(element => element.Kind == ElementKind.Activable);
        var maps = new WorldMaps(folder);
        Place by = maps.Nearest(rift.World, altar.X, altar.Y)!.Value;
        Arena whole = Arena.Fullest(by, maps);
        Assert.True(whole.Count > most, $"{whole.Count} cells, and {new Arena(by, maps).Count} about the altar");
        Assert.True(whole.Holds(by));
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task To_consult_the_altar_opens_the_rules_of_its_rift(int id)
    {
        if (MapTests.Client is not { } folder)
            return;
        Rift rift = Rift.All(folder)[id];
        WorldElement altar = new WorldElements(folder).Of(rift.World).Values.Single(element => element.Kind == ElementKind.Activable);
        (FakeClient client, WakfuConnection side) = await StandAsync(new WorldMaps(folder).Nearest(rift.World, altar.X, altar.Y)!.Value, rift.Level);
        using (client)
        {
            ActivableAction last = Activable.All(folder)[int.Parse(altar.Parameter)].Actions[^1];
            // The client says the number of the group of what is chosen, and here there is one for each thing to do.
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(altar.Id).Short((short)(Activable.All(folder)[int.Parse(altar.Parameter)].Actions.Count - 1)).ToArray());
            WireReader page = await client.WaitForAsync("ElementScript").WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(altar.Id, page.Long());
            int shown = page.Int();
            string when = last.Groups[0].Steps.Single(step => step.Id == shown).When;
            Assert.True(rift.Ultimate || when.Contains($"GetInstanceId() == {rift.World}"));    // the hard ones have an altar each
            Assert.Null(_server.Parts.Fights.Of(side));
        }
    }
}
