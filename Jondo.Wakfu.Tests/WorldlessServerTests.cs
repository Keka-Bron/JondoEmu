using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// A server that has not read the worlds of a client -- it has not found one, or it is still at it -- has no spells to give,
/// nobody to show and nothing to teach: it lets nobody in, and says so in the words of the client.
/// </summary>
public sealed class WorldlessServerTests : IDisposable
{
    private const byte Channel = 2;
    private const int Island = 5160, GodOfTheBreed = 22339;

    private readonly CharacterStore _store = new();
    private readonly List<string> _log = [];

    public void Dispose() => _store.Dispose();

    private WakfuServer Open(bool needsWorlds)
    {
        var server = new WakfuServer(new WakfuSettings { Port = 0, NeedsWorlds = needsWorlds }, new FakeAccounts(), _store.Storage, line => { lock (_log) _log.Add(line); });
        server.Start();
        return server;
    }

    private static async Task<int> SignInAsync(WakfuServer server)
    {
        using FakeClient client = await FakeClient.ConnectAsync(server.Port);
        var (salt, key) = await client.AskKeyAsync();
        await client.SayTokenAsync(salt, key, "one");
        return (await client.HearAsync("DispatchLoginResult"))!.Byte();
    }

    [Fact]
    public async Task Nobody_comes_in_before_the_worlds_have_been_read()
    {
        await using WakfuServer server = Open(needsWorlds: true);
        Assert.Equal(LoginCode.Maintenance, await SignInAsync(server));
        lock (_log) Assert.Contains(_log, line => line.Contains("worlds", StringComparison.Ordinal));

        // Nor with a ticket of before.
        using (FakeClient world = await FakeClient.ConnectAsync(server.Port))
        {
            await world.AskKeyAsync(world: true);
            Assert.Equal(LoginCode.Maintenance, (await world.EnterWorldAsync("a ticket")).Byte());
        }

        if (MapTests.Client is not { } client)
            return;
        server.UseClient(client);
        Assert.Equal(LoginCode.Accepted, await SignInAsync(server));
    }

    /// <summary>Those that were made when it did let them in: nothing they lacked was kept, so they have it all the next time.</summary>
    [Fact]
    public async Task One_made_without_worlds_is_whole_once_there_are()
    {
        if (MapTests.Client is not { } folder)
            return;
        int poor;
        await using (WakfuServer empty = Open(needsWorlds: false))
            poor = await MakeAsync(empty, "Belnador");

        await using WakfuServer server = Open(needsWorlds: true);
        server.UseClient(folder);
        int usual = await MakeAsync(server, "Toralins");
        Assert.True(usual > poor, $"{usual} bytes with spells and {poor} without");

        long id = _store.Of(3).Single(each => each.Name == "Belnador").Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            Assert.Equal(usual, (await client.WaitForAsync("CharacterInformation")).Left);
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", Channel, new WireWriter().ShortText("en").ToArray());
            WireReader scene = await client.WaitForAsync("SceneMoment");
            Assert.Equal((false, GodOfTheBreed), (scene.Bool(), scene.Int()));
            // Its first quest comes with the scene, a little after.
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!_store.Storage.Quests.Of(id).Started.ContainsKey(Island))
                await Task.Delay(20, patience.Token);
        }
    }

    /// <returns>How much its client is told of it.</returns>
    private static async Task<int> MakeAsync(WakfuServer server, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterCreationRequest", Channel, 
                new WireWriter().Long(-1).Short(8).ShortText(name).Bool(true).Short(4).Raw([8, 1, 16, 2]).ToArray());
            Assert.Equal(0, (await client.WaitForAsync("CharacterCreationResult")).Byte());
            int told = (await client.WaitForAsync("CharacterInformation")).Left;
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", Channel, new WireWriter().ShortText("en").ToArray());
            return told;
        }
    }
}
