using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Being in a world: who sees whom, and walking.</summary>
public sealed class WorldTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const byte East = 0, South = 2;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public async Task Two_players_see_each_other_come_walk_and_go()
    {
        WakfuCharacter one = Keep(3, "Belnador"), two = Keep(5, "Toralin");
        using FakeClient first = await EnterAsync("one", one);
        FakeClient second = await EnterAsync("other", two);
        Assert.Equal(two.Id, await SpawnedAsync(first));
        Assert.Equal(one.Id, await SpawnedAsync(second));

        await second.SayAsync("WalkRequest", WorldChannel, Walk(two.Place, (South, 0), (East, 2)));
        WireReader walk = await first.WaitForAsync("ActorWalk");
        Assert.Equal(two.Id, walk.Long());
        Assert.Equal((two.Place.X, two.Place.Y), (walk.Int(), walk.Int()));
        Place reached = two.Place with { X = two.Place.X + 2, Altitude = (short)(two.Place.Altitude + 2) };
        Assert.Equal(reached, _store.Of(5).Single().Place);
        Assert.Equal(East, _store.Of(5).Single().Direction);

        second.Dispose();
        WireReader gone = await first.WaitForAsync("ActorDespawn");
        gone.Raw(2);
        Assert.Equal((1, 0, two.Id), (gone.Byte(), gone.Byte(), gone.Long()));
    }

    [Fact]
    public async Task A_walk_from_somewhere_else_is_undone()
    {
        WakfuCharacter one = Keep(3, "Belnador");
        using FakeClient client = await EnterAsync("one", one);
        await client.SayAsync("WalkRequest", WorldChannel, Walk(one.Place with { X = one.Place.X + 30 }, (East, 0)));
        WireReader back = await client.WaitForAsync("ActorTeleport");
        Assert.Equal((one.Id, one.Place.X, one.Place.Y), (back.Long(), back.Int(), back.Int()));
        Assert.Equal(one.Place, _store.Of(3).Single().Place);
    }

    [Fact]
    public async Task Another_walk_may_start_midway()
    {
        WakfuCharacter one = Keep(3, "Belnador");
        using FakeClient client = await EnterAsync("one", one);
        await client.SayAsync("WalkRequest", WorldChannel, Walk(one.Place, (South, 0), (South, 0), (South, 0)));
        Place midway = one.Place with { X = one.Place.X + 1, Y = one.Place.Y + 1 };
        await client.SayAsync("WalkRequest", WorldChannel, Walk(midway, (East, 0)));
        await client.SayAsync("WalkRequest", WorldChannel, Walk(one.Place, (East, 0)));
        await client.WaitForAsync("ActorTeleport");
        Assert.Equal(midway with { X = midway.X + 1, Y = midway.Y - 1 }, _store.Of(3).Single().Place);
    }

    [Fact]
    public async Task Words_reach_those_near_and_a_whisper_only_the_two()
    {
        WakfuCharacter one = Keep(3, "Belnador"), two = Keep(5, "Toralin");
        using FakeClient first = await EnterAsync("one", one);
        using FakeClient second = await EnterAsync("other", two);
        await second.WaitForAsync("ActorSpawnPhase");       // the end of it: only then it is seen by the others

        await first.SayAsync("SpokenLanguagesRequest", WorldChannel, [4, 2]);
        await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(" Hola ").ToArray());
        foreach (FakeClient listener in new[] { first, second })
        {
            WireReader line = await listener.WaitForAsync("VicinityChat");
            Assert.Equal(("Belnador", (byte)4, (byte)2, 3L), (line.ShortText(), line.Byte(), line.Byte(), line.Long()));
            Assert.False(line.Bool());
            Assert.Equal("Hola", line.Text());
        }

        await second.SayAsync("PrivateChatRequest", WorldChannel, new WireWriter().ShortText("belnador").Text("Eh").ToArray());
        foreach (FakeClient listener in new[] { first, second })
        {
            WireReader line = await listener.WaitForAsync("PrivateChat");
            Assert.Equal(("Belnador", 3L, "Toralin"), (line.ShortText(), line.Long(), line.ShortText()));
        }

        await second.SayAsync("PrivateChatRequest", WorldChannel, new WireWriter().ShortText("Nobody").Text("Eh").ToArray());
        Assert.Equal((1, "Nobody"), await NotFoundAsync(second));

        static async Task<(int, string)> NotFoundAsync(FakeClient client)
        {
            WireReader answer = await client.WaitForAsync("WhoIsResult");
            return (answer.Byte(), answer.ShortText());
        }
    }

    [Fact]
    public async Task Only_the_staff_goes_from_world_to_world_by_the_chat()
    {
        WakfuCharacter one = Keep(3, "Belnador"), boss = Keep(FakeAccounts.Staff.Length, "Toralin");
        using FakeClient player = await EnterAsync("one", one), chief = await EnterAsync(FakeAccounts.Staff, boss);
        await player.WaitForAsync("ActorSpawn");

        await player.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".goto 235").ToArray());
        WireReader said = await player.WaitForAsync("VicinityChat");
        Assert.Equal("Belnador", said.ShortText());

        await chief.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".goto 1000000").ToArray());
        await chief.WaitForAsync("VicinityChat");
        if (MapTests.Client is not { } client)
            return;
        _server.UseClient(client);
        await chief.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".goto 235").ToArray());
        await chief.WaitForAsync("EnterWorld");
        await player.WaitForAsync("ActorDespawn");
        Place reached = _store.Of(FakeAccounts.Staff.Length).Single().Place;
        Assert.Equal(235, reached.World);
        Assert.True(new WorldMaps(client).CanStand(reached));
    }

    private WakfuCharacter Keep(long account, string name) =>
        _store.Add(new WakfuCharacter(0, account, name, 1, [8, 1], new WakfuSettings().Start))!;

    private static byte[] Walk(Place from, params (byte Direction, int Rise)[] steps)
    {
        var writer = new WireWriter().Int(1);
        new WalkPath(from.X, from.Y, from.Altitude, [.. steps.Select(step => new Step(step.Direction, (sbyte)step.Rise))])
            .Write(writer);
        return writer.ToArray();
    }

    private static async Task<long> SpawnedAsync(FakeClient client)
    {
        WireReader spawn = await client.WaitForAsync("ActorSpawn");
        Assert.False(spawn.Bool());
        Assert.Equal((1, ActorKind.Player), (spawn.Byte(), spawn.Byte()));
        return spawn.Long();
    }

    private async Task<FakeClient> EnterAsync(string login, WakfuCharacter character)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel,
            new WireWriter().Long(character.Id).LongText(character.Name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "es"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return client;
    }
}
