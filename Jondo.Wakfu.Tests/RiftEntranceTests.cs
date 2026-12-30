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

    /// <summary>The ground of Tainela's rift as three pictures of the game show it, whoever begins it and from wherever.</summary>
    [Fact]
    public void The_ground_of_Tainela_is_that_of_the_game()
    {
        if (MapTests.Client is null)
            return;
        const int world = 1314;
        string[] told =
        [
            "..ooooooooooooooo..", ".o----M----------o.", "o--------P----P---o", "o-----------P-----o", "o---M-oo---..---P-o", "o-----------------o", "o--------M--P--P--o",
            "o----M------------o", "o-----..---oo-----o", "o---------------P-o", "o--------M---M----o", ".o---M-----------o.", "..ooooooooooooooo..",
        ];
        const int left = -14, top = 4;
        foreach (Place from in new Place[] { new(world, -1, 2, 0), new(world, -10, 14, 0) })
        {
            (Arena arena, Placement? placement) = _server.Parts.Fights.RiftGround(from);
            Assert.NotNull(arena.Share(placement!));
            Assert.Equal(told, Enumerable.Range(top, told.Length).Select(y => string.Concat(Enumerable.Range(left, told[0].Length).Select(x =>
                arena.At(x, y) is not { } cell ? '.' : arena.SideOf(cell) is { } side ? "PM"[side] : arena.IsEdge(cell) ? 'o' : '-'))));
            Assert.Equal(told.Sum(row => row.Count(what => what != '.')), arena.Count);
            Assert.Equal(46, placement!.EdgeArea);
        }
    }

    /// <summary>What is told of a ground has to be all there: one cell that the client's map does not have, and the fight would lack it in silence.</summary>
    [Theory]
    [MemberData(nameof(All))]
    public void The_ground_told_of_a_rift_is_in_the_map_of_the_client(int id)
    {
        if (MapTests.Client is not { } folder)
            return;
        Rift rift = Rift.All(folder)[id];
        WorldElement altar = new WorldElements(folder).Of(rift.World).Values.Single(element => element.Kind == ElementKind.Activable);
        Place by = new WorldMaps(folder).Nearest(rift.World, altar.X, altar.Y)!.Value;
        (Arena arena, Placement? placement) = _server.Parts.Fights.RiftGround(by);
        Assert.NotNull(placement);
        Assert.Equal(placement.Ground!.Order(), arena.All.Select(cell => (cell.X, cell.Y)).Order());
        Assert.NotNull(arena.Share(placement));
        Assert.Equal((7, 7), (arena.All.Count(cell => arena.SideOf(cell) == 0), arena.All.Count(cell => arena.SideOf(cell) == 1)));
        Assert.DoesNotContain(arena.All, cell => arena.IsEdge(cell) && arena.SideOf(cell) is not null);
        // Every cell beside one that is out is of the edge, but those round a hole.
        Assert.Subset(arena.All.Where(arena.IsEdge).ToHashSet(), arena.All.Where(cell => !placement.Ground!.Any(other => other.X < cell.X && other.Y == cell.Y)
            || !placement.Ground!.Any(other => other.X > cell.X && other.Y == cell.Y) || !placement.Ground!.Any(other => other.Y < cell.Y && other.X == cell.X)
            || !placement.Ground!.Any(other => other.Y > cell.Y && other.X == cell.X)).ToHashSet());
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
