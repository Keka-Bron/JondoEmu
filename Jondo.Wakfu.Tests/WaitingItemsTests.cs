using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Tests;

/// <summary>What is given to somebody whose bags are full.</summary>
public sealed class WaitingItemsTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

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

    [Fact]
    public async Task A_character_can_retrieve_pending_items_after_a_server_restart()
    {
        if (MapTests.Client is not { } folder)
            return;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new WakfuSettings().Start) { IsNew = false })!.Id;
        var book = new ItemBook(folder);
        var bags = new Belongings(id, _store.Storage.Items, book);
        var waiting = Assert.Single(bags.Apart(4278, 3)) with { Bag = OwnedItem.Pending };
        Assert.True(bags.Queue([waiting]));
        await _server.DisposeAsync();
        await InitializeAsync();
        (FakeClient visitor, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using var client = visitor;
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        var reply = await client.WaitForAsync("ItemsWait");
        Assert.Equal((id, (byte)0, waiting.Uid, 4278), (reply.Long(), reply.Byte(), reply.Long(), reply.Int()));
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());     // it has loaded another world, and has them still
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
        Assert.Single(client.Heard, each => each.Name == "ItemsWait");
        await client.SayAsync("WaitingTakeAllRequest", WorldChannel, new WireWriter().Long(id).Long(id).Short(1).Long(waiting.Uid).ToArray());
        await client.WaitForAsync("WaitingTaken");
        Assert.Empty(_store.Storage.Items.Waiting(id));
        Assert.Equal(3, new Belongings(id, _store.Storage.Items, book).Count(4278));
    }

    [Fact]
    public async Task Unseen_overflow_survives_closing_a_full_temporary_inventory()
    {
        if (MapTests.Client is not { } folder) return;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new WakfuSettings().Start) { IsNew = false })!.Id;
        var bags = new Belongings(id, _store.Storage.Items, new ItemBook(folder));
        var pending = Enumerable.Range(0, 101).Select(_ => bags.Apart(4278, 1).Single() with { Bag = OwnedItem.Pending }).ToList();
        Assert.True(bags.Queue(pending));
        (FakeClient visitor, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using var client = visitor;
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ItemsWait");
        var me = _server.Parts.Population.Everybody().Single();
        Assert.Equal(100, me.Waiting.Count);
        var shown = me.Waiting.Select(item => item.Uid).ToHashSet();
        var hidden = pending.Single(i => me.Waiting.All(w => w.Uid != i.Uid));
        await client.SayAsync("WaitingCloseRequest", WorldChannel, []);
        var removed = await client.WaitForAsync("WaitingTaken");
        Assert.Equal(id, removed.Long());
        for (int i = 0; i < 100; ++i)
        {
            Assert.Equal(1, removed.Byte());
            Assert.True(shown.Remove(removed.Long()));
            Assert.Equal(-1, removed.Long());
            Assert.Equal(-1, removed.Short());
        }
        Assert.Empty(shown);
        var next = await client.WaitForAsync("ItemsWait");
        Assert.Equal((id, (byte)0, hidden.Uid), (next.Long(), next.Byte(), next.Long()));
        Assert.Equal(hidden.Uid, Assert.Single(_store.Storage.Items.Waiting(id)).Uid);
    }

    [Fact]
    public async Task Both_eliocalypse_rewards_can_be_taken_together_after_making_room()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        var filler = book.Items.Values.First(item => item.Stack == 1 && item.CanBeTraded && !item.IsForAccountQuests && !item.IsForQuests);
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new WakfuSettings().Start) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
            await client.WaitForAsync("PlayedTime");
            var me = _server.Parts.Population.Everybody().Single();
            var bags = me.Belongings!;
            bags.Add(filler.Id, bags.FreePlaces, out int left);
            Assert.Equal(0, left);
            Assert.Equal(0, bags.FreePlaces);
            int[] rewards = [29422, 29423];
            var take = new WireWriter().Long(id).Long(id).Short(2);
            foreach (int kind in rewards)
            {
                await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {kind} 1").ToArray());
                var pending = await client.WaitForAsync("ItemsWait");
                Assert.Equal(id, pending.Long());
                pending.Byte();
                take.Long(pending.Long());
                Assert.Equal(kind, pending.Int());
                Assert.Equal(0, bags.Count(kind));
            }
            foreach (var item in _store.Storage.Items.Of(id).Where(item => item.Kind == filler.Id).Take(2))
                await client.SayAsync("DeleteItemRequest", WorldChannel, new WireWriter().Long(item.Uid).ToArray());
            byte[] request = take.ToArray();
            await client.SayAsync("WaitingTakeAllRequest", WorldChannel, request);
            await client.WaitForAsync("WaitingTaken");
            await client.SayAsync("WaitingTakeAllRequest", WorldChannel, request);
            await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
            await client.WaitForAsync("PlayedTime");
            Assert.Empty(me.Waiting);
            var reloaded = new Belongings(id, _store.Storage.Items, book);
            Assert.All(rewards, kind => Assert.Equal(1, reloaded.Count(kind)));
        }
    }

    [Fact]
    public async Task What_finds_no_room_waits_until_it_is_put_somewhere_broken_or_given_up()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        Item[] hats = [.. book.Items.Values.Where(item => item.Type == 134 && item.BreaksInto > 0).Take(4)];
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new WakfuSettings().Start) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            Task Give(Item what, int many) => client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {what.Id} {many}").ToArray());
            IEnumerable<OwnedItem> Kept(Item what) => _store.Storage.Items.Of(id).Where(item => item.Kind == what.Id);
            async Task<long> WaitsAsync(Item what)
            {
                await Give(what, 1);
                WireReader waits = await client.WaitForAsync("ItemsWait");
                Assert.Equal((id, (byte)0), (waits.Long(), waits.Byte()));
                long uid = waits.Long();
                Assert.Equal(what.Id, waits.Int());
                return uid;
            }

            await Give(hats[0], 200 * hats[0].Stack);           // more than all the bags
            await client.WaitForAsync("ItemsWait");
            await client.SayAsync("WaitingCloseRequest", WorldChannel, []);
            await client.WaitForAsync("WaitingTaken");
            // The first window holds 100 stacks. Discard the remainder only after it becomes visible.
            var remainder = await client.WaitForAsync("ItemsWait");
            Assert.Equal((id, (byte)0), (remainder.Long(), remainder.Byte()));
            remainder.Long();
            Assert.Equal(hats[0].Id, remainder.Int());
            await client.SayAsync("WaitingCloseRequest", WorldChannel, []);
            await client.WaitForAsync("WaitingTaken");
            await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
            await client.WaitForAsync("PlayedTime");
            Assert.Empty(_store.Storage.Items.Waiting(id));
            int full = Kept(hats[0]).Count();
            Assert.InRange(full, 1, 199);

            // it waits until there is a place, and goes to it
            long waiting = await WaitsAsync(hats[1]);
            Assert.Empty(Kept(hats[1]));
            (OwnedItem first, OwnedItem last) = (Kept(hats[0]).First(), Kept(hats[0]).Last());   // what they break into takes the first place
            await client.SayAsync("RecycleRequest", WorldChannel, new WireWriter().Short(2).Long(first.Uid).Long(last.Uid).ToArray());
            await client.WaitForAsync("ItemsRecycled");
            await client.SayAsync("WaitingMoveRequest", WorldChannel, new WireWriter().Long(waiting).Short(1).Byte(0).Long(last.Bag).Short(last.Place).ToArray());
            WireReader taken = await client.WaitForAsync("WaitingTaken");
            Assert.Equal((id, (byte)1, waiting), (taken.Long(), taken.Byte(), taken.Long()));
            Assert.Equal((last.Bag, last.Place), Kept(hats[1]).Select(item => (item.Bag, item.Place)).Single());

            // broken where it waits, and given up
            await Give(hats[0], 5 * hats[0].Stack);
            await client.WaitForAsync("ItemsWait");
            waiting = await WaitsAsync(hats[2]);
            await client.SayAsync("WaitingBreakRequest", WorldChannel, new WireWriter().Long(id).Short(1).Long(waiting).ToArray());
            await client.WaitForAsync("ItemsRecycled");
            waiting = await WaitsAsync(hats[3]);
            await client.SayAsync("WaitingCloseRequest", WorldChannel, []);
            await client.WaitForAsync("WaitingTaken");
            await client.SayAsync("WaitingTakeAllRequest", WorldChannel, new WireWriter().Long(id).Long(id).Short(1).Long(waiting).ToArray());
            await Give(hats[2], 1);
            await client.WaitForAsync("ItemsWait");
            Assert.Empty(Kept(hats[3]));
        }
    }
}
