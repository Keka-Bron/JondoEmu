using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What becomes of the outlaws of a nation.</summary>
public sealed class PrisonTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Bonta = 31, Prisoner = 367, Pebbles = 8202, File = 8159;
    private const int Scene = 613, Falls = 3784, HasServed = 20015, StaysIn = 20001, ClockIsOver = 10006703, IGiveUp = 10854;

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

    private static Prison ThePrison => Prison.All(new WorldElements(MapTests.Client!), new WorldMaps(MapTests.Client!)).Single(each => each.Nation == Bonta);

    private async Task<(FakeClient Client, long Id)> EnterAsync(string login, string name, Place at, int nation, int score)
    {
        long id = _store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], at) { IsNew = false, Nation = nation })!.Id;
        _store.Storage.Nations.AddScore(id, Bonta, score);
        return (await ComeAsync(login, id, name), id);
    }

    private async Task<FakeClient> ComeAsync(string login, long id, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await LoadsAsync(client);
        return client;
    }

    private static async Task LoadsAsync(FakeClient client)
    {
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettleAsync(client);
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    private Place Where(long id) => _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id).Character!.Place;

    private int Score(long id) => _store.Storage.Nations.ScoresOf(id).GetValueOrDefault(Bonta);

    private static Task UseAsync(FakeClient client, WorldElement what) => client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(what.Id).Short(0).ToArray());

    private static async Task<(int Scene, int Moment)> HearMomentAsync(FakeClient client)
    {
        WireReader moment = await client.WaitForAsync("SceneMoment");
        moment.Bool();
        int which = moment.Int();
        return (moment.Int(), which);
    }

    [Fact]
    public void Each_nation_has_a_prison_with_a_door_between_its_cells_and_the_street()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyList<Prison> all = Prison.All(new WorldElements(folder), new WorldMaps(folder));
        Assert.Equal([30, 31, 32, 33], all.Select(each => each.Nation));
        Assert.Equal((new Place(1225, 3, -7, 0), new Place(1225, 3, -5, 0)), (all[0].Cell, all[0].Outside));
        IReadOnlyDictionary<int, Teleporter> ways = Teleporter.All(folder);
        Assert.Equal([1134, 1136, 1137, 1135], all.Select(each => ways[each.WayOut].Exits.Single().World)); // the capital of each
    }

    [Fact]
    public async Task An_outlaw_that_a_citizen_beats_goes_to_prison_and_makes_up_what_it_owes()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int owes = 200, law = 50;
        var maps = new WorldMaps(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var territories = new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds));
        Place land = territories.All.Where(each => each.Protector.Nation == Bonta).SelectMany(each => territories.Of(each.World).Where(one => one.Protector.Id == each.Protector.Id)).First().Ground[0];
        Prison prison = ThePrison;
        (FakeClient citizen, long guard) = await EnterAsync("one", "Belnador", land, Bonta, 0);
        (FakeClient outlaw, long id) = await EnterAsync("other", "Selmaris", land, 30, -50);
        using (citizen)
        {
            byte[] attack = new WireWriter().Long(id).Int(0).Int(0).Short(0).Bool(false).ToArray();
            await citizen.SayAsync("FightAttackRequest", WorldChannel, attack);
            await citizen.WaitForAsync("VicinityChat");          // one point too many to be an outlaw
            _store.Storage.Nations.AddScore(id, Bonta, 50 - owes);
            await citizen.SayAsync("FightAttackRequest", WorldChannel, attack);
            await outlaw.WaitForAsync("FightCreationEnd");
            await outlaw.SayAsync("FightGiveUpRequest", WorldChannel, []);
            await outlaw.WaitForAsync("FightReport");
            await outlaw.SayAsync("FightLeft", WorldChannel, []);
            WireReader dead = await outlaw.WaitForAsync("Dead");
            Assert.Equal((Occupation.Begins, Occupation.Dead, id, 1, false), (dead.Byte(), dead.Short(), dead.Long(), dead.Int(), dead.Bool())); // only the prison is left to it
            await citizen.WaitForAsync("CitizenScore");
            Assert.Equal(law, Score(guard));

            await outlaw.SayAsync("RespawnRequest", WorldChannel, []);
            await outlaw.WaitForAsync("EnterWorld");
            await outlaw.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            Assert.Equal((Scene, Falls), await HearMomentAsync(outlaw));
            Assert.Equal(Bonta, (await outlaw.WaitForAsync("SentenceBegins")).Int());
            await SettleAsync(outlaw);
            WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            Assert.Equal((prison.Cell, true), (side.Character!.Place, side.States.ContainsKey(Prisoner)));

            // It cannot get away, by the door or in its haven bag.
            await UseAsync(outlaw, prison.Door);
            Assert.Equal((Scene, StaysIn), await HearMomentAsync(outlaw));
            await outlaw.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(0).ToArray());
            await outlaw.WaitForAsync("HavenBagRefused");

            // Ten minutes are a hundred points; what it is out of the game does not count.
            _clock.Ahead += TimeSpan.FromMinutes(10);
        }

        outlaw.Dispose();
        for (int left = 100; left > 0 && _server.Parts.Population.Everybody().Any(); left--)
            await Task.Delay(20);
        Assert.InRange(Score(id), -owes + 100, -owes + 101);
        _clock.Ahead += TimeSpan.FromHours(5);
        using FakeClient again = await ComeAsync("other", id, "Selmaris");
        Assert.Contains(again.Heard, each => each.Name == "SentenceBegins");
        Assert.DoesNotContain(again.Heard, each => each.Name == "SceneMoment");
        Assert.Equal(prison.Cell, Where(id));
        await again.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(ClockIsOver).ToArray()); // before its time
        await again.WaitForAsync("SentenceBegins");

        // Each pebble is a minute less, and it leaves no more than it owes.
        Assert.True(_store.Storage.Items.Of(id).All(item => item.Kind != Pebbles));
        WakfuConnection its = _server.Parts.Population.Everybody().Single();
        its.Belongings!.Add(Pebbles, 4, out _);
        await UseAsync(again, prison.Container);
        await again.WaitForAsync("CitizenScore");
        Assert.InRange(Score(id), -60, -58);
        its.Belongings.Add(Pebbles, 40, out _);
        await UseAsync(again, prison.Container);
        while (await HearMomentAsync(again) != (Scene, HasServed)) { }
        Assert.Equal((0, 34), (Score(id), its.Belongings.Count(Pebbles)));
        await UseAsync(again, prison.Door);
        await SettleAsync(again);
        Assert.Equal(prison.Outside, Where(id));
        Assert.False(its.States.ContainsKey(Prisoner));
        await again.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(0).ToArray());
        Assert.True((await again.WaitForAsync("HavenBagEntered")).Bool());
    }

    [Fact]
    public async Task Whoever_gives_itself_up_to_the_guard_owes_a_fifth_less_and_a_file_may_get_it_out()
    {
        if (MapTests.Client is null)
            return;
        Prison prison = ThePrison;
        (FakeClient client, long id) = await EnterAsync("one", "Belnador", prison.Outside, Bonta, -1000);
        using (client)
        {
            await GiveUpAsync();
            await client.WaitForAsync("SentenceBegins");
            Assert.Equal((prison.Cell, -800), (Where(id), Score(id)));
            WakfuConnection side = _server.Parts.Population.Everybody().Single();
            side.Belongings!.Add(File, 1, out _);
            await UseAsync(client, prison.Grating);
            WireReader what = await client.WaitForAnyAsync("SceneMoment");
            Assert.Equal(0, side.Belongings.Count(File));
        }
    }

    /// <summary>What the content makes of the reply to the guards.</summary>
    private Task GiveUpAsync() =>
        _server.Parts.Residents.DoAsync(_server.Parts.Population.Everybody().Single(), NpcContent.Load(new WakfuSettings().ContentFolder).Deeds[IGiveUp]);

    [Fact]
    public async Task The_clock_of_the_client_ends_the_sentence()
    {
        if (MapTests.Client is null)
            return;
        Prison prison = ThePrison;
        (FakeClient client, long id) = await EnterAsync("one", "Belnador", prison.Outside, Bonta, -100);
        using (client)
        {
            await GiveUpAsync();
            await client.WaitForAsync("SentenceBegins");
            _clock.Ahead += TimeSpan.FromSeconds(80 * 6 - 5);    // the client rounds up
            await client.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(ClockIsOver).ToArray());
            while (await HearMomentAsync(client) != (Scene, HasServed)) { }
            Assert.Equal(0, Score(id));
        }
    }
}
