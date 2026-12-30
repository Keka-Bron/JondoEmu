using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What is not told, because nobody would see it or it is known already.</summary>
public sealed class TrafficTests : IAsyncLifetime
{
    private const int Tofu = 4015, Incarnam = 1076;

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private TcpClient _far = null!;
    private WakfuConnection _player = null!;

    public async Task InitializeAsync()
    {
        _listener.Start();
        Task<TcpClient> comes = _listener.AcceptTcpClientAsync();
        _far = new TcpClient();
        await _far.ConnectAsync((IPEndPoint)_listener.LocalEndpoint);
        _player = new WakfuConnection(await comes, ProtocolProfile.For("1.94.3"));
    }

    public Task DisposeAsync()
    {
        _player.HangUp();
        _far.Dispose();
        _listener.Stop();
        return Task.CompletedTask;
    }

    private void Stand(Place where) => _player.Character = new WakfuCharacter(7, 3, "Belnador", 8, [1, 2], where);

    private static MonsterGroups Tofus(string client, HandClock clock, Func<WakfuConnection, bool> fights) =>
        new(new WorldMaps(client), Monster.All(client), [new MonsterArea(Incarnam, 28, -8, 10, 1, [Tofu]) { Smallest = 2, Biggest = 2, MaxLevel = 2 }], clock, new Random(7)) { IsFighting = fights };

    /// <summary>The whole of a town and its fields was told to whoever stood in it: 190 messages at once on coming, and 45 walks at a time.</summary>
    [Fact]
    public async Task Only_what_a_screen_can_show_soon_is_told()
    {
        if (MapTests.Client is not { } client)
            return;
        await using MonsterGroups groups = Tofus(client, new HandClock(), _ => false);
        MonsterGroup group = groups.In(Incarnam)[0];
        async Task<bool> SeenFromAsync(int cells)
        {
            Stand(group.Middle with { X = group.Middle.X + cells });
            await groups.LookAsync(_player);
            return group.Watchers.Contains(_player);
        }

        Assert.False(await SeenFromAsync(60));
        Assert.False(await SeenFromAsync(40));
        Assert.True(await SeenFromAsync(34));          // from one end of the screen to the other, for whoever walks across it
        Assert.True(await SeenFromAsync(40));          // it is kept a little farther than it came
        Assert.False(await SeenFromAsync(50));
    }

    [Fact]
    public async Task Monsters_walk_for_those_who_see_them_and_not_for_who_is_in_a_fight()
    {
        if (MapTests.Client is not { } client)
            return;
        bool fights = true;
        var clock = new HandClock();
        await using MonsterGroups groups = Tofus(client, clock, _ => fights);
        MonsterGroup group = groups.In(Incarnam)[0];
        Stand(group.Middle);
        await groups.LookAsync(_player);
        async Task<bool> WalkAsync()
        {
            Place[] before = [.. group.Monsters.Select(each => each.Place)];
            for (int tick = 0; tick < 40; tick++)
            {
                clock.Advance(MonsterGroups.BetweenWalks);
                await Task.Delay(5);
                if (!before.SequenceEqual(group.Monsters.Select(each => each.Place)))
                    return true;
            }

            return false;
        }

        Assert.False(await WalkAsync());
        fights = false;
        Assert.True(await WalkAsync());
    }
}
