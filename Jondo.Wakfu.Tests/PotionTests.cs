using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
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

        // Gone and back: it is told again of what it had drunk, and of how long it still has, which is of the time it plays ("playing time").
        await Until(() => !_server.Parts.Population.Everybody().Any());
        _clock.Ahead = TimeSpan.FromMinutes(10);
        using FakeClient again = await PlayAsync(id);
        if (!again.Heard.Any(heard => heard.Name == "WorldEffect"))
            await again.WaitForAsync("WorldEffect");
        await Until(() => Me().States.ContainsKey(ExperienceState));
        Shown(Me().States[ExperienceState]);
        Assert.InRange(LeftOf(ExperienceState), TimeSpan.FromMinutes(119), TimeSpan.FromMinutes(120));
        _clock.Ahead = TimeSpan.FromMinutes(20);

        // The client loses the one of the world when a fight ends, and gets it again with the time it has left.
        var before = Me().States[ExperienceState];
        await _server.States.AgainAsync(Me());
        var after = Me().States[ExperienceState];
        Assert.NotSame(before, after);
        Assert.NotEqual(before.Effects[0].Effect.Uid, after.Effects[0].Effect.Uid);
        Assert.InRange(LeftOf(ExperienceState), TimeSpan.FromMinutes(109), TimeSpan.FromMinutes(110));

        _clock.Ahead = TimeSpan.FromDays(30);
        _clock.Advance(TimeSpan.FromDays(30));
        await again.WaitForAsync("WorldEffectEnds");
        await Until(() => !Me().States.ContainsKey(ExperienceState));
        Assert.Empty(_store.Storage.Traits.Starting(id, "state:"));
    }

    private const int Player = 3, UsedExperiencePotion = 22146, UsedExperienceState = 4872, Broth = 5010, BrothState = 4436, StuffedDragoturkey = 14215, DragoturkeyState = 1043,
        LuckyCandy = 12235, CandyState = 732, WisdomFlask = 18351, FlaskState = 2752, WisdomPotion = 18401;

    private TimeSpan LeftOf(int state) => TimeSpan.FromMilliseconds(Me().States[state].Effects[0].Effect.Lasts!.Value.Left);

    private long Create(string name = "Belnador") =>
        _store.Add(new WakfuCharacter(0, Player, name, 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(200) })!.Id;

    /// <summary>Gives the one that is played something, and has it eaten.</summary>
    private async Task EatAsync(FakeClient client, int item)
    {
        await _server.Parts.Residents.GiveAsync(Me(), item, 1);
        long uid = Me().Belongings!.Bags.ToList().SelectMany(bag => Me().Belongings!.In(bag.Uid)).First(each => each.Kind == item).Uid;
        await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(uid).Byte(0).ToArray());
        await Until(() => Me().Belongings!.Count(item) == 0);
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    /// <summary>
    /// The client takes what its states bring away when it comes into another world and when it plays another build, and its bar of bonuses is made of that alone: the icon of
    /// a potion went away at the first door. It is told again, in the way that is not announced; and every so often, for when it takes it away by itself.
    /// </summary>
    [Fact]
    public async Task What_a_potion_brings_is_told_again_whenever_the_client_loses_it()
    {
        if (MapTests.Client is null)
            return;
        long id = Create();
        using FakeClient client = await PlayAsync(id);
        await EatAsync(client, ExperiencePotion);
        async Task Told(int times)
        {
            string kept = FakeClient.HeardAs("WorldEffectKept");
            for (int left = 40; left > 0 && client.Heard.Count(each => each.Name == kept) < times; left--)
            {
                await Task.Delay(25);
                await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
                await client.WaitForAsync("PlayedTime");
            }

            Assert.Equal(times, client.Heard.Count(each => each.Name == kept));
            Assert.DoesNotContain(client.Heard, each => each.Name == FakeClient.HeardAs("WorldEffect"));
        }

        int brings = Me().States[ExperienceState].Effects.Count - 1;
        client.Heard.Clear();
        await _server.World.TravelAsync(Me(), new Place(713, 0, 0, 0));
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await Told(brings);
        client.Heard.Clear();
        await client.SayAsync("BuildUseRequest", WorldChannel, new WireWriter().Long(id).Byte(1).ToArray());
        await Told(brings);
        client.Heard.Clear();
        _clock.Advance(TimeSpan.FromMinutes(1));
        await Told(brings);
    }

    /// <summary>Of the potions that say so the time goes by for whoever is away too.</summary>
    [Fact]
    public async Task A_potion_of_real_time_runs_down_while_nobody_plays()
    {
        if (MapTests.Client is null)
            return;
        long id = Create();
        using (FakeClient client = await PlayAsync(id))
            await EatAsync(client, UsedExperiencePotion);
        await Until(() => !_server.Parts.Population.Everybody().Any());
        _clock.Ahead = TimeSpan.FromMinutes(50);
        using FakeClient again = await PlayAsync(id);
        await Until(() => Me().States.ContainsKey(UsedExperienceState));
        Assert.InRange(LeftOf(UsedExperienceState), TimeSpan.FromMinutes(69), TimeSpan.FromMinutes(70));
    }

    /// <summary>A server that is killed has written down what was left not long before.</summary>
    [Fact]
    public async Task What_is_left_is_written_down_every_so_often()
    {
        if (MapTests.Client is null)
            return;
        long id = Create();
        using FakeClient client = await PlayAsync(id);
        await EatAsync(client, ExperiencePotion);
        _clock.Ahead = TimeSpan.FromMinutes(30);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await Until(() => TimeSpan.FromMilliseconds(_store.Storage.Traits.Starting(id, "state:").Single().Value) is var left && left <= TimeSpan.FromMinutes(90) && left > TimeSpan.FromMinutes(89));
    }

    /// <summary>What was written down before, the moment when it was to end, is still understood.</summary>
    [Fact]
    public async Task What_was_drunk_with_the_server_before_goes_on()
    {
        if (MapTests.Client is null)
            return;
        long id = Create(), away = Create("Tilvena"), real = _clock.GetUtcNow().AddMinutes(40).ToUnixTimeMilliseconds();
        foreach (long each in new[] { id, away })
            _store.Storage.Traits.Set(each, $"state:{ExperienceState}:223:1", real);
        _store.Storage.Traits.Set(id, $"state:{UsedExperienceState}:223:100", real);
        await _server.DisposeAsync();
        await InitializeAsync();                                                                     // the first time that this one begins
        _clock.Ahead = TimeSpan.FromMinutes(30);
        foreach (long each in new[] { id, away })
        {
            using FakeClient client = await PlayAsync(each);
            await Until(() => Me().States.ContainsKey(ExperienceState));
            Assert.InRange(LeftOf(ExperienceState), TimeSpan.FromMinutes(39), TimeSpan.FromMinutes(40));
            if (each == id)
                Assert.InRange(LeftOf(UsedExperienceState), TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));
            client.Dispose();
            await Until(() => !_server.Parts.Population.Everybody().Any());
        }
    }

    /// <summary>The potion of a hero runs down while it goes with its player, and stands still from when it leaves.</summary>
    [Fact]
    public async Task The_time_of_a_hero_goes_by_only_while_it_is_in_the_party()
    {
        if (MapTests.Client is null)
            return;
        long id = Create(), hero = Create("Tilvena");
        TimeSpan Left() => TimeSpan.FromMilliseconds(_store.Storage.Traits.Starting(hero, "state:").Single().Value);
        using FakeClient client = await PlayAsync(id);
        _store.Storage.Traits.Set(hero, $"state:{ExperienceState}:223:1", (long)TimeSpan.FromMinutes(100).TotalMilliseconds);
        _clock.Ahead = TimeSpan.FromMinutes(30);
        _server.States.Settle();
        Assert.Equal(TimeSpan.FromMinutes(100), Left());                                             // it is not with anybody
        await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(hero).ToArray());
        await client.WaitForAsync("FollowerAnswer");
        _clock.Ahead = TimeSpan.FromMinutes(40);
        _server.States.Settle();
        Assert.InRange(Left(), TimeSpan.FromMinutes(89), TimeSpan.FromMinutes(90));
        _server.States.Count(Me(), [id]);                                                            // it has left the party
        _clock.Ahead = TimeSpan.FromMinutes(70);
        _server.States.Settle();
        Assert.InRange(Left(), TimeSpan.FromMinutes(89), TimeSpan.FromMinutes(90));
        Assert.Contains((ExperienceState, 1), _server.States.LastingOf(hero));
    }

    /// <summary>A dish is there for some fights, which are its level: another one adds its own, and what it gives stays the same. It is still there for who goes and comes back.</summary>
    [Fact]
    public async Task Dishes_of_the_same_kind_add_their_fights_and_another_kind_takes_their_place()
    {
        if (MapTests.Client is null)
            return;
        const int mastery = 120;
        long id = Create();
        int Mastery() => Me().States[BrothState].Effects.Single(each => each.Effect.Kind == mastery).Effect.Value;
        using (FakeClient client = await PlayAsync(id))
        {
            await EatAsync(client, Broth);
            Assert.Equal((5, 10), (Me().States[BrothState].Level, Mastery()));
            await EatAsync(client, Broth);
            Assert.Equal((10, 10), (Me().States[BrothState].Level, Mastery()));
        }

        await Until(() => !_server.Parts.Population.Everybody().Any());
        _clock.Ahead = TimeSpan.FromDays(3);
        using FakeClient again = await PlayAsync(id);
        await Until(() => Me().States.ContainsKey(BrothState));
        Assert.Equal((10, 10), (Me().States[BrothState].Level, Mastery()));
        Assert.Null(Me().States[BrothState].Effects[0].Effect.Lasts);
        await EatAsync(again, StuffedDragoturkey);
        Assert.Equal([DragoturkeyState], Me().States.Keys);
        Assert.Equal((DragoturkeyState, 10), Assert.Single(_server.States.LastingOf(id)));
    }

    /// <summary>One fight less after each that is won, and none after those that are lost.</summary>
    [Theory]
    [InlineData(true, false, FightKind.Monsters, 4, 4)]
    [InlineData(true, true, FightKind.Monsters, 4, 4)]
    [InlineData(false, true, FightKind.Monsters, 5, 5)]
    [InlineData(true, false, FightKind.Duel, 4, 5)]                                                  // the flask only counts those with monsters
    public async Task What_lasts_for_some_fights_counts_those_that_are_won(bool won, bool fell, FightKind kind, int dish, int flask)
    {
        if (MapTests.Client is null)
            return;
        long id = Create();
        using FakeClient client = await PlayAsync(id);
        await EatAsync(client, Broth);
        await EatAsync(client, WisdomPotion);
        await EatAsync(client, WisdomFlask);                                                         // it takes the place of the potion
        await EatAsync(client, LuckyCandy);
        await EatAsync(client, ExperiencePotion);
        Assert.Equal(new[] { BrothState, FlaskState, CandyState, ExperienceState }.Order(), Me().States.Keys.Order());
        _server.States.Fought(Me(), id, won, fell, (int)kind);
        await _server.States.AgainAsync(Me());
        Assert.Equal((dish, flask), (Me().States[BrothState].Level, Me().States[FlaskState].Level));
        Assert.False(Me().States.ContainsKey(CandyState));                                           // it is for the next one, whatever comes of it
        Assert.InRange(LeftOf(ExperienceState), TimeSpan.FromMinutes(119), TimeSpan.FromMinutes(120));
        for (int left = dish; left > 0; left--)
            _server.States.Fought(Me(), id, won: true, fell: false, (int)FightKind.Monsters);
        await _server.States.AgainAsync(Me());
        Assert.False(Me().States.ContainsKey(BrothState));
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
        const int ofGuilds = 32;                             // the client takes all of those away each time that it hears what a guild does for somebody
        Assert.DoesNotContain(state.Effects, each => (int?)each.Effect.Origin?.Kind == ofGuilds);
    }
}
