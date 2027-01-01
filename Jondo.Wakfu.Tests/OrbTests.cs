using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Pacts;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The orbs of glory: a sum of each character, which the machines of Ecaflipus are paid with.</summary>
public sealed class OrbTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3, Worth = 16;
    private const int Orb = 24268;
    private const long Account = 3, Ecaflipus = 967;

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

    private void Carries(long owner, int quantity, long bag) =>
        _store.Storage.Items.Save([new OwnedItem(_store.Storage.Items.NextUid(), owner, Orb) { Bag = bag, Quantity = quantity }], []);

    private int Carried(long owner) => _store.Storage.Items.Of(owner).Concat(_store.Storage.Items.Waiting(owner)).Where(item => item.Kind == Orb).Sum(item => item.Quantity);

    [Fact]
    public void Those_carried_as_items_become_a_sum_once_and_all_together()
    {
        const long one = 101, two = 102, stranger = 109, bag = 55;
        IWakfuItems items = _store.Storage.Items;
        Carries(one, 12, bag);
        Carries(one, 5, OwnedItem.Pending);
        Carries(two, 7, bag);
        Carries(-Account, 3, 1);                             // the chest of the account
        Carries(stranger, 4, bag);

        Assert.Equal((true, true), items.GatherOrbs(Account, one, [one, two], Orb));
        Assert.Equal((20L, 7L, 0L), (items.Orbs(one), items.Orbs(two), items.Orbs(stranger)));
        Assert.Equal((0, 0, 0, 4), (Carried(one), Carried(two), Carried(-Account), Carried(stranger)));
        Assert.Equal((false, false), items.GatherOrbs(Account, one, [one, two], Orb));
        Assert.Equal((20L, 7L), (items.Orbs(one), items.Orbs(two)));

        // When one of them cannot be done none is: nothing is lost, and nothing is counted twice.
        Carries(one, 2, bag);
        Carries(two, 1, bag);
        items.PayOrbs(two, long.MaxValue - 7);
        Assert.Equal((false, false), items.GatherOrbs(Account, one, [one, two], Orb));
        Assert.Equal((20L, 2, 1), (items.Orbs(one), Carried(one), Carried(two)));

        Assert.Null(items.PayOrbs(one, -21));
        Assert.Equal(0, items.PayOrbs(one, -20));
    }

    [Fact]
    public async Task Whoever_comes_in_has_its_orbs_as_the_client_counts_them()
    {
        if (MapTests.Client is null)
            return;
        long id = Add("Belnador", 60), hero = Add("Selmaris", 60);
        long bag = new Belongings(id, _store.Storage.Items, new ItemBook(MapTests.Client)).Bags.First().Uid;
        Carries(id, 12, bag);
        Carries(hero, 7, bag);
        Carries(-Account, 3, 1);
        _store.Storage.Pacts.Save(new MeritRecord(id) { Merit = 4_500, Name = "Belnador" });
        for (int time = 0; time < 2; time++)                 // what has been done is not done again
        {
            using FakeClient client = await ComeAsync(id);
            Assert.Equal((2, 15L), TheWorthOf(client, id));
            Assert.Equal((15L, 7L), (_store.Storage.Items.Orbs(id), _store.Storage.Items.Orbs(hero)));
            Assert.Equal((0, 0, 0), (Carried(id), Carried(hero), Carried(-Account)));
        }
    }

    [Fact]
    public async Task A_machine_of_Ecaflipus_is_paid_with_orbs_and_looks_at_the_rank()
    {
        if (MapTests.Client is not { } folder)
            return;
        var machines = ExchangeMachine.All(folder);
        int[] ofGlory = [124, 125, 126, 127, 128, 134];
        Assert.Equal(ofGlory, machines.Values.Where(each => each.Exchanges.Values.Any(way => way.Orbs != 0)).Select(each => each.Id).Order());
        WorldElement machine = new WorldElements(folder).Of(Ecaflipus).Values.First(each => each.Kind == ElementKind.ExchangeMachine && each.Parameter == "124");
        MachineExchange plain = machines[124].Exchanges.Values.First(way => !way.When.Contains("HasPvpRank")), ranked = machines[124].Exchanges.Values.First(way => way.When.Contains("HasPvpRank(2)"));
        Assert.True(plain is { Orbs: > 0, Wants.Count: 0, Kamas: 0 });

        IWakfuItems items = _store.Storage.Items;
        long id = Add("Belnador", 90, new WorldMaps(folder).Nearest(Ecaflipus, machine.X, machine.Y, 2)!.Value);
        items.PayOrbs(id, 2 * plain.Orbs - 1);
        using FakeClient client = await ComeAsync(id);

        Assert.False(await BuysAsync(plain, 2));             // one is missing
        Assert.Equal(2 * plain.Orbs - 1, items.Orbs(id));
        Assert.True(await BuysAsync(plain, 1));
        Assert.Equal(plain.Orbs - 1, items.Orbs(id));
        Assert.Equal((0, plain.Orbs - 1L), TheWorthOf(client, id));

        items.PayOrbs(id, 10_000);
        Assert.False(await BuysAsync(ranked, 1));
        Assert.Equal(plain.Orbs - 1 + 10_000, items.Orbs(id));
        _store.Storage.Pacts.Save(new MeritRecord(id) { Merit = 4_000, Name = "Belnador" });
        Assert.True(await BuysAsync(ranked, 1));
        Assert.Equal(plain.Orbs - 1 + 10_000 - ranked.Orbs, items.Orbs(id));
        Assert.Equal(2, TheWorthOf(client, id).Rank);

        async Task<bool> BuysAsync(MachineExchange way, short times)
        {
            int Has() => items.Of(id).Concat(items.Waiting(id)).Where(item => item.Kind == way.Gives[0].Item).Sum(item => item.Quantity);
            int had = Has();
            client.Heard.Clear();
            await client.SayAsync("MachineExchangeRequest", WorldChannel, new WireWriter().Int(124).Long(machine.Id).Int(way.Id).Short(times).Long(id).ToArray());
            await SettleAsync(client);
            return Has() > had;
        }
    }

    private long Add(string name, int level, Place? where = null) =>
        _store.Add(new WakfuCharacter(0, Account, name, 8, [1, 2], where ?? new Place(527, 8, 53, 0)) { IsNew = false, Nation = 30, Experience = Experience.Of(level) })!.Id;

    private async Task<FakeClient> ComeAsync(long id)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        string name = _store.Find(id)!.Name;
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        await SettleAsync(client);
        return client;
    }

    /// <summary>Until it has been told all that comes of what it said before.</summary>
    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("BattleListRequest", WorldChannel, []);
        await client.WaitForAsync("BattleList");
    }

    /// <summary>The last its client was told of the rank and the orbs of a character.</summary>
    private static (int Rank, long Orbs) TheWorthOf(FakeClient client, long id)
    {
        byte[] last = client.Heard.Last(each => each.Name == FakeClient.HeardAs("OwnWorth") && each.Body.Length == 20 && each.Body[10] == Worth && new WireReader(each.Body).Long() == id).Body;
        var part = new WireReader(last[11..]);
        return ((byte)part.Byte(), part.Long());
    }
}
