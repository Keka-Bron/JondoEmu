using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Pacts;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Finding more for being fair game to the others who do.</summary>
public sealed class PactTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long World = 527;
    private const int Wheat = 1752, Convokes = 0, TakesOut = 31;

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

    private async Task<(FakeClient Client, long Id)> EnterAsync(string login, long account, string name, WorldElement beside)
    {
        long id = _store.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new Place(World, beside.X, beside.Y + 2, beside.Altitude)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return (client, id);
    }

    private static WorldElement The(ElementKind kind) => new WorldElements(MapTests.Client!).Of(World).Values.Single(element => element.Kind == kind);

    [Fact]
    public async Task Whoever_has_a_pact_may_attack_the_others_who_have_one()
    {
        if (MapTests.Client is null)
            return;
        WorldElement board = The(ElementKind.PactBoard);
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador", board);
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris", board);
        using (first)
        using (second)
        {
            byte[] attack = new WireWriter().Long(secondId).Int(0).Int(0).Short(0).Bool(false).ToArray();
            await first.SayAsync("FightAttackRequest", WorldChannel, attack);
            await first.WaitForAsync("VicinityChat");    // it is told why not, instead of nothing at all
            foreach (FakeClient client in new[] { first, second })
            {
                await client.SayAsync("PactRequest", WorldChannel, [(byte)Pact.Opportunist]);
                Assert.Equal((byte)Pact.Opportunist, (await client.WaitForAsync("PactPending")).Byte());
            }

            HashSet<long> settled = [];
            while (settled.Count < 2)                    // each of them in its own time
            {
                WireReader seen = await _clock.UntilAsync(first.WaitForAsync("PactOf"), PactHandler.Settling);
                settled.Add(seen.Long());
                Assert.Equal(((byte)Pact.Opportunist, true), (seen.Byte(), seen.Bool()));
            }

            Assert.Equal([firstId, secondId], settled.Order());

            await first.SayAsync("FightAttackRequest", WorldChannel, attack);
            await second.WaitForAsync("FightCreation");
        }
    }

    [Fact]
    public async Task An_altar_gives_what_a_pact_has_put_apart_while_it_is_awake()
    {
        if (MapTests.Client is null)
            return;
        WorldElement altar = The(ElementKind.PactAltar);
        _store.Storage.Pacts.Save(new PactLedger(3) { Pact = Pact.Cautious, Items = new() { [Wheat] = 7 } });
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador", altar);
        using (client)
        {
            Task Use(int action) => client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(altar.Id).Short(action).ToArray());
            await Use(TakesOut);                         // it sleeps yet
            await Use(Convokes);
            foreach ((AltarState state, TimeSpan lasts) in new[] { (AltarState.Convoking, PactHandler.Convoking), (AltarState.Active, TimeSpan.Zero) })
            {
                WireReader now = await _clock.UntilAsync(client.WaitForAsync("AltarsNow"), PactHandler.Channel);
                Assert.Equal((1, World, (byte)state), (now.Int(), now.Long(), now.Byte()));
                await Task.Delay(50);
                _clock.Advance(lasts);
            }

            await client.SayAsync("PactTakeRequest", WorldChannel, new WireWriter().Int(Wheat).Int(8).Long(id).ToArray()); // more than there is
            await client.SayAsync("PactTakeRequest", WorldChannel, new WireWriter().Int(Wheat).Int(3).Long(id).Long(1).Short(0).ToArray());
            await client.WaitForAsync("PactBag");
            Assert.Equal(7, _store.Storage.Pacts.Of(3).Items[Wheat]); // still locked
            await Use(TakesOut);
            await _clock.UntilAsync(client.WaitForAsync("PactBagEmptied"), PactHandler.Channel);
            Assert.Equal(altar.Id, (await client.WaitForAsync("AltarUsed")).Long());
            Assert.Empty(_store.Storage.Pacts.Of(3).Items);
            Assert.Equal(7, _store.Storage.Items.Of(id).Where(item => item.Kind == Wheat).Sum(item => item.Quantity));
        }
    }

    /// <summary>What does not fit in the bags stays in the pact, and can be taken from the same altar once there is room.</summary>
    [Fact]
    public async Task What_did_not_fit_can_be_taken_from_the_same_altar_afterwards()
    {
        if (MapTests.Client is not { } folder)
            return;
        WorldElement altar = The(ElementKind.PactAltar);
        int alone = new ItemBook(folder).Items.Values.First(item => item.Stack == 1 && item.CanBeTraded).Id;
        _store.Storage.Pacts.Save(new PactLedger(3) { Pact = Pact.Cautious, Items = new() { [alone] = 60 } });
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador", altar);
        using (client)
        {
            Task Use(int action) => client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(altar.Id).Short(action).ToArray());
            await Use(Convokes);
            foreach (TimeSpan lasts in new[] { PactHandler.Convoking, TimeSpan.Zero })
            {
                await _clock.UntilAsync(client.WaitForAsync("AltarsNow"), PactHandler.Channel);
                await Task.Delay(200);
                _clock.Advance(lasts);
            }

            await Use(TakesOut);
            await _clock.UntilAsync(client.WaitForAsync("PactBagEmptied"), PactHandler.Channel);
            await client.WaitForAsync("PactBag");            // whole, so that nothing has to be added to it
            Assert.Equal(2, (await client.WaitForAsync("ActionTakes")).Byte());
            int rest = _store.Storage.Pacts.Of(3).Secured[alone];
            Assert.InRange(rest, 1, 59);
            await client.SayAsync("DeleteItemRequest", WorldChannel, new WireWriter().Long(_store.Storage.Items.Of(id).First(item => item.Kind == alone).Uid).ToArray());
            await client.WaitForAsync("InventoryChanges");
            await Use(TakesOut);
            await _clock.UntilAsync(client.WaitForAsync("PactBagEmptied"), PactHandler.Channel);
            await client.WaitForAsync("PactBag");
            Assert.DoesNotContain(client.Heard, each => each.Name == "PactGives");
            Assert.Equal(rest - 1, _store.Storage.Pacts.Of(3).Secured[alone]);
        }
    }

    private static byte[] Walk(Place from, byte direction, sbyte rise)
    {
        var writer = new WireWriter().Int(1);
        new WalkPath(from.X, from.Y, from.Altitude, [new Step(direction, rise)]).Write(writer);
        return writer.ToArray();
    }

    private async Task WalkAsync(FakeClient client)
    {
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        Place here = side.Character!.Place;
        foreach (var (direction, rise) in from way in new byte[] { 1, 3, 5, 7 } from rise in new sbyte[] { 0, -1, 1, -2, 2 } select (way, rise))
        {
            if (side.Character.Place != here)
                break;
            await client.SayAsync("WalkRequest", WorldChannel, Walk(here, direction, rise));
            await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
            await client.WaitForAsync("PingResult");
        }

        Assert.NotEqual(here, side.Character.Place);
    }

    /// <summary>The client counts ten seconds, and does not let another one be chosen until it hears of this.</summary>
    [Fact]
    public async Task A_pact_is_settled_in_ten_seconds_wherever_one_has_gone()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, _) = await EnterAsync("one", 3, "Belnador", The(ElementKind.PactBoard));
        using (client)
        {
            await client.SayAsync("PactRequest", WorldChannel, [(byte)Pact.Cautious]);
            await client.WaitForAsync("PactPending");
            await WalkAsync(client);
            _clock.Advance(TimeSpan.FromSeconds(10));
            await client.WaitForAsync("OwnPact");
            Assert.Equal(Pact.Cautious, _store.Storage.Pacts.Of(3).Pact);
        }
    }

    [Fact]
    public async Task An_altar_takes_a_while_with_a_bar_that_goes_when_one_walks_away()
    {
        if (MapTests.Client is null)
            return;
        WorldElement altar = The(ElementKind.PactAltar);
        _store.Storage.Pacts.Save(new PactLedger(3) { Pact = Pact.Cautious, Items = new() { [Wheat] = 7 } });
        (FakeClient client, _) = await EnterAsync("one", 3, "Belnador", altar);
        using (client)
        {
            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(altar.Id).Short(Convokes).ToArray());
            WireReader bar = await client.WaitForAsync("ActionTakes");
            Assert.Equal((1, 20_000L), (bar.Byte(), bar.Long()));
            await WalkAsync(client);
            Assert.Equal((byte)2, client.Heard.Last(each => each.Name == "ActionTakes").Body[0]);
            _clock.Advance(PactHandler.Channel);
            await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
            await client.WaitForAsync("PingResult");
            Assert.DoesNotContain(client.Heard, each => each.Name == "AltarsNow");
        }
    }

    [Theory]
    [InlineData(Pact.Opportunist)]
    [InlineData(Pact.Cautious)]
    public async Task What_finds_no_room_in_a_full_pact_goes_to_the_own_bags(Pact pact)
    {
        if (MapTests.Client is not { } folder)
            return;
        int[] others = [.. new ItemBook(folder).Items.Values.Where(item => item.CanBeTraded && item.Id != Wheat).Take(PactBag.Room).Select(item => item.Id)];
        _store.Storage.Pacts.Save(new PactLedger(3) { Pact = pact, Items = others.ToDictionary(item => item, _ => 1) });
        (FakeClient client, _) = await EnterAsync("one", 3, "Belnador", The(ElementKind.PactBoard));
        using (client)
        {
            WakfuConnection side = _server.Parts.Population.Everybody().Single();
            Assert.Equal(pact, side.Pact);
            Assert.Equal((4, 0), await _server.Pacts.ShareAsync(side, Wheat, 4));
            var (own, apart) = await _server.Pacts.ShareAsync(side, others[0], 4);
            Assert.Equal(pact == Pact.Opportunist ? (0, 6) : (4, 1), (own, apart));
        }
    }

    [Fact]
    public async Task A_secured_stack_can_be_split_away_from_the_altar_without_touching_new_loot()
    {
        if (MapTests.Client is null)
            return;
        _store.Storage.Pacts.Save(new PactLedger(3) { Items = new() { [Wheat] = 4 }, Secured = new() { [Wheat] = 7 } });
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador", The(ElementKind.PactBoard));
        using (client)
        {
            foreach (int count in new[] { 8, 3 })
            {
                await client.SayAsync("PactTakeRequest", WorldChannel, new WireWriter().Int(Wheat).Int(count).Long(id).ToArray());
                await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
                await client.WaitForAsync("PingResult");
            }
            var ledger = _store.Storage.Pacts.Of(3);
            Assert.Equal(4, ledger.Items[Wheat]);
            Assert.Equal(4, ledger.Secured[Wheat]);
            Assert.Equal(3, _store.Storage.Items.Of(id).Where(item => item.Kind == Wheat).Sum(item => item.Quantity));
        }
    }

    /// <summary>The client's own rule (a text of its guide): with a pact, neither the dragos nor the items that take one somewhere.</summary>
    [Fact]
    public async Task Whoever_has_a_pact_goes_neither_by_drago_nor_by_item()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int scriptures = 14315, recall = 14306, teleport = 9;
        var book = new ItemBook(folder);
        Assert.Equal(teleport, book.Items[scriptures].Actions[0].Kind);
        Assert.NotEqual(teleport, book.Items[recall].Actions[0].Kind);
        var stations = Station.Dragos(folder).Where(each => each.Criterion.Length == 0).ToDictionary(each => (long)each.Id);
        WorldElement[] dragos = [.. new WorldElements(folder).Of(World).Values.Where(each => each.Kind == ElementKind.Drago && stations.ContainsKey(each.Id)).Take(2)];
        Assert.Equal(2, dragos.Length);
        _store.Storage.Pacts.Save(new PactLedger(3) { Pact = Pact.Cautious });
        byte[] ride = new WireWriter().Long(dragos[0].Id).Long(dragos[1].Id).ToArray();
        foreach (var (login, account, rides) in new[] { ("one", 3L, false), ("other", 5L, true) })
        {
            (FakeClient client, _) = await EnterAsync(login, account, $"Belnador{(rides ? "a" : "")}", dragos[0]);
            using (client)
            {
                Place Now() => _store.Of(account).Single().Place;
                Place before = Now();
                await client.SayAsync("TravelRequest", WorldChannel, ride);
                await client.SayAsync("ElectionRequest", WorldChannel, []);
                await client.WaitForAsync("NationsNow");     // by now the trip has been answered
                Assert.Equal(rides, before != Now());
            }
        }
    }

    [Fact]
    public async Task An_item_does_not_take_away_whoever_has_a_pact()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int scriptures = 14315;
        var book = new ItemBook(folder);
        _store.Storage.Pacts.Save(new PactLedger(3) { Pact = Pact.Cautious });
        WorldElement board = The(ElementKind.PactBoard);
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(World, board.X, board.Y + 2, board.Altitude)) { IsNew = false })!.Id;
        new Belongings(id, _store.Storage.Items, book).Add(scriptures, 1, out _);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            byte[] use = new WireWriter().Int(book.Items[scriptures].Actions[0].Id).Long(_store.Storage.Items.Of(id).Single(each => each.Kind == scriptures).Uid).ToArray();
            await client.SayAsync("ItemUseRequest", WorldChannel, use);
            await client.SayAsync("ElectionRequest", WorldChannel, []);
            await client.WaitForAsync("NationsNow");     // by now the item has been answered
            Assert.Equal(World, _store.Of(3).Single().Place.World);
            Assert.Single(_store.Storage.Items.Of(id), each => each.Kind == scriptures);     // and it has not been used up
            await client.SayAsync("PactRequest", WorldChannel, [(byte)Pact.None]);
            await client.WaitForAsync("PactPending");
            await client.WaitForAsync("OwnPact");
            await client.SayAsync("ItemUseRequest", WorldChannel, use);
            await client.WaitForAsync("EnterWorld");
            Assert.NotEqual(World, _store.Of(3).Single().Place.World);
        }
    }

    [Fact]
    public async Task Deactivation_is_immediate_and_does_not_unlock_loot()
    {
        if (MapTests.Client is null)
            return;
        _store.Storage.Pacts.Save(new PactLedger(3) { Pact = Pact.Cautious, Items = new() { [Wheat] = 4 } });
        (FakeClient client, _) = await EnterAsync("one", 3, "Belnador", The(ElementKind.PactBoard));
        using (client)
        {
            await client.SayAsync("PactRequest", WorldChannel, [(byte)Pact.None]);
            await client.WaitForAsync("PactPending");
            await client.WaitForAsync("OwnPact");
            var ledger = _store.Storage.Pacts.Of(3);
            Assert.Equal(Pact.None, ledger.Pact);
            Assert.Equal(4, ledger.Items[Wheat]);
        }
    }

    [Fact]
    public void Beating_who_is_worth_more_gives_more_and_the_last_ranks_are_for_a_few()
    {
        Assert.True(Merit.Gain(0, 4000) > Merit.Gain(0, 0) && Merit.Gain(0, 0) > Merit.Gain(4000, 0));
        Assert.Equal((0, 3, 9, 8, 7, 6), (Merit.RankOf(1999, 0), Merit.RankOf(6000, 100), Merit.RankOf(18000, 0), Merit.RankOf(18000, 1), Merit.RankOf(18000, 8), Merit.RankOf(18000, 50)));
    }
}
