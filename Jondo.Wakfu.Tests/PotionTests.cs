using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What has been drunk shows on who drank it, comes back with it and goes when its time is over.</summary>
public sealed class PotionTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int ExperiencePotion = 27576, ExperienceState = 6254, Nothing = 400, PassedCharacteristic = 39;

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

    private async Task<FakeClient> PlayAsync(long id)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
        return client;
    }

    private WakfuConnection Me() => _server.Parts.Population.Everybody().Single();

    private static async Task Until(Func<bool> holds)
    {
        for (int left = 500; !holds() && left > 0; left--)
            await Task.Delay(10);
        Assert.True(holds());
    }

    [Fact]
    public async Task A_bonus_potion_is_shown_by_the_effects_of_its_state_until_it_ends()
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(40) })!.Id;
        using (FakeClient client = await PlayAsync(id))
        {
            await _server.Parts.Residents.GiveAsync(Me(), ExperiencePotion, 1);
            long uid = Me().Belongings!.Bags.ToList().SelectMany(bag => Me().Belongings!.In(bag.Uid)).First(item => item.Kind == ExperiencePotion).Uid;
            await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(uid).Byte(0).ToArray());
            await Until(() => Me().States.ContainsKey(ExperienceState));
            Shown(Me().States[ExperienceState]);
            Assert.Equal((long)TimeSpan.FromMinutes(120).TotalMilliseconds, Me().States[ExperienceState].Effects[0].Effect.Lasts!.Value.Left);
            await client.WaitForAsync("WorldEffect");
        }

        // Gone and back: it is told again of what it had drunk, and of how long it still has.
        await Until(() => !_server.Parts.Population.Everybody().Any());
        _clock.Ahead = TimeSpan.FromMinutes(10);
        using FakeClient again = await PlayAsync(id);
        if (!again.Heard.Any(heard => heard.Name == "WorldEffect"))
            await again.WaitForAsync("WorldEffect");
        await Until(() => Me().States.ContainsKey(ExperienceState));
        Shown(Me().States[ExperienceState]);
        Assert.InRange(Me().States[ExperienceState].Effects[0].Effect.Lasts!.Value.Left, (long)TimeSpan.FromMinutes(100).TotalMilliseconds, (long)TimeSpan.FromMinutes(110).TotalMilliseconds);

        // The client loses the one of the world when a fight ends, and gets it again with the time it has left.
        var before = Me().States[ExperienceState];
        await _server.States.AgainAsync(Me());
        var after = Me().States[ExperienceState];
        Assert.NotSame(before, after);
        Assert.NotEqual(before.Effects[0].Effect.Uid, after.Effects[0].Effect.Uid);
        Assert.InRange(after.Effects[0].Effect.Lasts!.Value.Left, (long)TimeSpan.FromMinutes(100).TotalMilliseconds, (long)TimeSpan.FromMinutes(110).TotalMilliseconds);

        _clock.Ahead = TimeSpan.FromDays(30);
        _clock.Advance(TimeSpan.FromDays(30));
        await again.WaitForAsync("WorldEffectEnds");
        await Until(() => !Me().States.ContainsKey(ExperienceState));
        Assert.Empty(_store.Storage.Traits.Starting(id, "state:"));
    }

    /// <summary>The line may break while somebody drinks: the potion is gone, and what it does is there when that player is back.</summary>
    [Fact]
    public async Task A_line_that_breaks_while_drinking_does_not_waste_the_potion()
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(40) })!.Id;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        var gone = new WakfuConnection(socket, ProtocolProfile.For("1.94.3")) { Character = _store.Of(3).Single(), InWorld = true };
        socket.Close();
        await _server.States.PutAsync(gone, ExperienceState, 0, keeps: true);
        Assert.Single(_store.Storage.Traits.Starting(id, "state:"));
        Assert.NotEmpty(gone.States[ExperienceState].Effects);
    }

    /// <summary>The window of states of the client is made of the effects that come from the state, not of the state alone.</summary>
    private static void Shown(WorldState state)
    {
        int[] of = [.. state.Effects.Where(each => each.Effect.Origin is not null).Select(each => each.Effect.Kind)];
        Assert.Contains(Nothing, of);
        Assert.Contains(PassedCharacteristic, of);
    }
}
