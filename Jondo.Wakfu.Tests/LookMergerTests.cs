using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Tests;

/// <summary>Items that take the looks of others.</summary>
public sealed class LookMergerTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Merger = 52;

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
    public async Task A_hat_takes_the_looks_of_another_and_gets_its_own_back()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        Item merger = book.Items.Values.First(item => item.Actions.Any(action => action.Kind == Merger));
        Item[] hats = [.. book.Items.Values.Where(item => item.Type == 134 && !item.Properties.Contains(25)).Take(2)];
        Item ring = book.Items.Values.First(item => item.Type == 103);
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new WakfuSettings().Start) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            foreach (Item item in (Item[])[merger, .. hats, ring])
            {
                await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {item.Id} 1").ToArray());
                await client.WaitForAsync("InventoryChanges");
            }

            OwnedItem Kept(Item kind) => _store.Storage.Items.Of(id).First(item => item.Kind == kind.Id);
            Task Merge(Item what, Item other) => client.SayAsync("LookMergeRequest", WorldChannel,
                new WireWriter().Long(Kept(merger).Uid).Long(Kept(what).Uid).Long(Kept(other).Uid).ToArray());
            long hat = Kept(hats[0]).Uid;
            await Merge(hats[0], ring);                  // not of the same family: nothing happens
            await Merge(hats[0], hats[1]);
            WireReader merged = await client.WaitForAsync("LookMerged");
            Assert.Equal((hat, hats[1].Id), (merged.Long(), merged.Int()));
            Assert.Equal(hats[1].Id, Kept(hats[0]).Look);
            Assert.Contains(_store.Storage.Items.Of(id), item => item.Kind == ring.Id);
            Assert.DoesNotContain(_store.Storage.Items.Of(id), item => item.Kind == merger.Id || item.Kind == hats[1].Id);

            await client.SayAsync("LookUnmergeRequest", WorldChannel, new WireWriter().Long(hat).ToArray());
            Assert.Equal(hat, (await client.WaitForAsync("LookUnmerged")).Long());
            Assert.Equal(0, Kept(hats[0]).Look);
        }
    }
}
