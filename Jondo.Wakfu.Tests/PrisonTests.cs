using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Nations;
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

    /// <summary>
    /// Master Bossowl does the papers of whoever wants to be neutral, once every thirty days, and is paid by the level. All that it had done
    /// for the nations goes, and its place in the government too; then it may choose again.
    /// </summary>
    [Fact]
    public async Task Whoever_leaves_its_nation_pays_for_it_and_loses_what_it_had_won()
    {
        if (MapTests.Client is null)
            return;
        const int papers = 1323, wants = 10309, agrees = 10310, isReady = 10314, pays = 10312, price = 25_000, orbs = 24268, minister = 8, account = 3;
        Place besideTheOwl = _server.World.Maps!.Nearest(527, 86, 6)!.Value;
        long id = _store.Add(new WakfuCharacter(0, account, "Belnador", 8, [1, 2], besideTheOwl) { IsNew = false, Nation = Bonta, Experience = Experience.Of(60) })!.Id;
        IWakfuNations nations = _store.Storage.Nations;
        nations.AddScore(id, Bonta, 700);
        nations.AddScore(id, 32, -80);
        nations.Appoint(Bonta, minister, id);
        _store.Storage.Pacts.Save(new Server.Pacts.MeritRecord(id) { Merit = 900, Nation = Bonta, Name = "Belnador" });
        _store.Storage.Items.Pay(account, price + 1 - _store.Storage.Items.Kamas(account));
        long bag = new Server.Items.Belongings(id, _store.Storage.Items, new ItemBook(MapTests.Client)).Bags.First().Uid;
        _store.Storage.Items.Save([new Server.Items.OwnedItem(_store.Storage.Items.NextUid(), id, orbs) { Bag = bag, Quantity = 12 }], []);
        using FakeClient client = await ComeAsync("one", id, "Belnador");

        await TalkAsync();
        Assert.Equal(4128, await SayAsync(2437, wants));
        Assert.DoesNotContain(papers, _store.Storage.Quests.Of(id).Started.Keys);                  // only asking begins nothing
        await SayAsync(4128, agrees);
        Assert.Contains(papers, _store.Storage.Quests.Of(id).Started.Keys);
        await TalkAsync();
        Assert.Equal(4129, await SayAsync(2437, isReady));
        client.Heard.Clear();
        Assert.Equal(12, _store.Storage.Items.Orbs(id));
        Assert.Equal(4130, await SayAsync(4129, pays));
        await SettleAsync(client);
        Assert.Equal((0, 1L), (_store.Find(id)!.Nation, _store.Storage.Items.Kamas(account)));
        Assert.Empty(nations.ScoresOf(id));
        Assert.Empty(nations.Ministers(Bonta));
        Assert.Equal(0, Assert.Single(_store.Storage.Pacts.Ladder()).Merit);
        Assert.Contains(papers, _store.Storage.Quests.Of(id).Finished.Keys);
        Assert.Contains(client.Heard, each => each.Name == FakeClient.HeardAs("CitizenScore"));
        Assert.Equal(0, _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id).Belongings!.Count(orbs));
        Assert.Equal(0, _store.Storage.Items.Orbs(id));

        await client.SayAsync("NationJoinRequest", WorldChannel, new WireWriter().Int(33).Short(0).ToArray());
        await SettleAsync(client);
        Assert.Equal(33, _store.Find(id)!.Nation);
        var asks = _server.Parts.Quests.QuestionsOf(_server.Parts.Population.Everybody().Single(each => each.Character?.Id == id))!;
        Assert.False(asks.Holds($"CanResetAchievement({papers})"));

        async Task TalkAsync()
        {
            long talk = Monster.All(MapTests.Client!)[1709].Actions.First(action => action.Kind == 4).Id;
            await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(_server.Parts.Residents.IdOf(1709)).Long(talk).ToArray());
            await SettleAsync(client);
        }

        async Task<int> SayAsync(int dialog, int reply)
        {
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(dialog).Int(reply).ToArray());
            int next = (await client.WaitForAsync("DialogStep")).Int();
            await SettleAsync(client);
            return next;
        }
    }

    /// <summary>The scroll does it at once, and whoever governs governs no more: who had the most votes after it does.</summary>
    [Fact]
    public async Task A_scroll_makes_a_governor_neutral_and_the_next_one_governs()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int scroll = 16979, said = 19332;
        Place here = _server.World.Maps!.Nearest(527, 0, 32)!.Value;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], here) { IsNew = false, Nation = Bonta })!.Id, next = _store.Add(new WakfuCharacter(0, 7, "Tilvena", 9, [1, 2], here) { IsNew = false, Nation = Bonta })!.Id;
        IWakfuNations nations = _store.Storage.Nations;
        DateTimeOffset election = DateTimeOffset.UtcNow;
        nations.Govern(Bonta, new InOffice(id, election, "", InOffice.NoTitle));
        nations.Appoint(Bonta, 4, next);
        nations.Stand(Bonta, election, id, "Me");
        nations.Stand(Bonta, election, next, "Me too");
        long bag = new Server.Items.Belongings(id, _store.Storage.Items, new ItemBook(folder)).Bags.First().Uid, uid = _store.Storage.Items.NextUid();
        _store.Storage.Items.Save([new Server.Items.OwnedItem(uid, id, scroll) { Bag = bag, Quantity = 1 }], []);
        using FakeClient client = await ComeAsync("one", id, "Belnador");
        await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(new ItemBook(folder).Items[scroll].Actions.Single().Id).Long(uid).Int(0).Int(0).ToArray());
        Assert.Equal((2318, said), await HearMomentAsync(client));
        await SettleAsync(client);
        Assert.Equal(0, _store.Find(id)!.Nation);
        Assert.Null(nations.Governor(Bonta));
        Assert.Empty(nations.Ministers(Bonta));
        Assert.Equal(next, Assert.Single(nations.Candidates(Bonta, election)).CharacterId);
    }

    /// <summary>Its time only counts while it is there; what it has served does not go with a server that is stopped.</summary>
    [Fact]
    public async Task What_has_been_served_is_written_down_when_the_server_stops()
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], ThePrison.Cell) { IsNew = false, Nation = Bonta })!.Id;
        _store.Storage.Nations.AddScore(id, Bonta, -100);
        _store.Storage.Traits.Set(id, Trait.Prison, Bonta);
        using (FakeClient client = await ComeAsync("one", id, "Belnador"))
        {
            _clock.Ahead += TimeSpan.FromSeconds(10 * 6 + 3);
            await _server.DisposeAsync();
            Assert.Equal(-90, Score(id));
        }

        await InitializeAsync();
    }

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
