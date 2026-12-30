using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Trade;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The market, from putting something for sale to taking what somebody has given for an offer.</summary>
public sealed class MarketTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Straw = 4278;

    private readonly CharacterStore _store = new();
    private readonly LaterClock _clock = new();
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

    private async Task<(FakeClient Client, long Id)> EnterAsync(string login, long account, string name)
    {
        long id = _store.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new Place(527, -2, -28, 3)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return (client, id);
    }

    private static WireWriter Page(int first = 0) => new WireWriter().Int(first).Byte((int)MarketOrder.Price).Bool(true).Byte(255);

    private static async Task<(int Total, List<ProtoReader> Rows)> ListAsync(FakeClient client, string answer)
    {
        WireReader body = await client.WaitForAsync(answer);
        Assert.Equal((byte)MarketAnswer.Done, body.Byte());
        var list = new ProtoReader(body.Block());
        return ((int)list.Messages(1).Single().Number(3)!, [.. list.Messages(2)]);
    }

    private static async Task<MarketAnswer> AskAsync(FakeClient client, string request, byte[] body, string answer)
    {
        await client.SayAsync(request, WorldChannel, body);
        return (MarketAnswer)(await client.WaitForAsync(answer)).Byte();
    }

    private static byte[] Named(string name, bool offers = false) =>
        Page().Short(1 << 1).ShortText(name).Bool(false).Byte(1).Byte((int)(offers ? MarketSearchFor.Offers : MarketSearchFor.Entries)).ToArray();

    private static byte[] Number(long uid) => new ProtoWriter().Number(1, uid).ToArray();

    [Fact]
    public async Task What_is_for_sale_is_found_bought_and_paid()
    {
        if (MapTests.Client is null)
            return;
        long staff = FakeAccounts.Staff.Length;
        (FakeClient first, long firstId) = await EnterAsync(FakeAccounts.Staff, staff, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        _store.Storage.Items.Pay(staff, 1_000);
        _store.Storage.Items.Pay(5, 1_000);
        using (first)
        using (second)
        {
            await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Straw} 10").ToArray());
            await first.WaitForAsync("InventoryChanges");
            long straw = _store.Storage.Items.Of(firstId).Single(item => item.Kind == Straw).Uid;

            Assert.Equal(MarketAnswer.NotSoMany, await AskAsync(first, "MarketSellRequest", new WireWriter().Long(straw).Int(11).Long(100).Byte(0).ToArray(), "MarketSellResult"));
            Assert.Equal(MarketAnswer.Done, await AskAsync(first, "MarketSellRequest", new WireWriter().Long(straw).Int(8).Long(100).Byte(2).ToArray(), "MarketSellResult"));
            Assert.Equal(1_000, _store.Storage.Items.Kamas(staff));                      // no tax where a protector has set none

            await second.SayAsync("MarketEntriesSearchRequest", WorldChannel, Named("gold ring of nobody"));
            Assert.Equal(0, (await ListAsync(second, "MarketEntriesFound")).Total);
            await second.SayAsync("MarketEntriesSearchRequest", WorldChannel, Named("wheat str"));
            (int total, List<ProtoReader> rows) = await ListAsync(second, "MarketEntriesFound");
            Assert.Equal(1, total);
            Assert.Equal((8L, 100L, "Belnador"), (rows[0].Number(6), rows[0].Number(7), rows[0].Messages(3).Single().Text(2)));
            byte[] entry = Number(rows[0].Number(1)!.Value);

            Assert.Equal(MarketAnswer.WrongParameters, await AskAsync(first, "MarketBuyRequest", new WireWriter().Short(entry.Length).Raw(entry).Int(1).ToArray(), "MarketBuyResult"));
            Assert.Equal(MarketAnswer.Done, await AskAsync(second, "MarketBuyRequest", new WireWriter().Short(entry.Length).Raw(entry).Int(5).ToArray(), "MarketBuyResult"));
            await second.SayAsync("AveragePricesRequest", WorldChannel, []);
            using (var zip = new System.IO.Compression.ZLibStream(new MemoryStream(RestOf(await second.WaitForAsync("AveragePrices"))), System.IO.Compression.CompressionMode.Decompress))
            using (var plain = new MemoryStream())
            {
                zip.CopyTo(plain);
                var prices = new WireReader(plain.ToArray());
                Assert.Equal(1, _store.Storage.Deals.All().OfType<Sale>().Count(sale => sale.Item.Kind == prices.Int()));
                Assert.Equal((1, _store.Storage.Deals.All().OfType<Sale>().Single().Price), (prices.Byte(), prices.Long()));
            }

            Assert.Equal((500L, 5), (_store.Storage.Items.Kamas(5), _store.Storage.Items.Of(secondId).Single(item => item.Kind == Straw).Quantity));
            WireReader sold = await first.WaitForAsync("MarketItemSold");
            sold.Block();
            Assert.Equal((5, 500L), (sold.Int(), sold.Long()));

            await first.SayAsync("MarketSummaryRequest", WorldChannel, []);
            WireReader summary = await first.WaitForAsync("MarketSalesSummary");
            Assert.Equal((0, 5, 500L), (summary.Byte(), summary.Int(), summary.Long()));
            Assert.Equal((1, 0), (summary.Int(), summary.Int()));       // on sale, and over
            Assert.Equal(MarketAnswer.Done, await AskAsync(first, "MarketSalesKamasRequest", [], "MarketSalesKamasResult"));
            Assert.Equal(1_500, _store.Storage.Items.Kamas(staff));
            Assert.Equal(MarketAnswer.Done, await AskAsync(first, "MarketSalesKamasRequest", [], "MarketSalesKamasResult"));
            Assert.Equal(1_500, _store.Storage.Items.Kamas(staff));

            _clock.Later = TimeSpan.FromDays(29);
            await first.SayAsync("MarketExpiredEntriesRequest", WorldChannel, Page().ToArray());
            Assert.Equal(3, (await ListAsync(first, "MarketExpiredEntries")).Rows.Single().Number(6));
            Assert.Equal(MarketAnswer.Done, await AskAsync(first, "MarketExpiredEntryRequest", new WireWriter().Bool(true).ToArray(), "MarketExpiredEntryResult"));
            Assert.Equal(MarketAnswer.UnknownEntry, await AskAsync(first, "MarketExpiredEntryRequest", new WireWriter().Bool(true).ToArray(), "MarketExpiredEntryResult"));
            Assert.Equal(5, _store.Storage.Items.Of(firstId).Where(item => item.Kind == Straw).Sum(item => item.Quantity));

            await first.SayAsync("MarketHistoryRequest", WorldChannel, Page().ShortText("").Byte(255).Byte(255).Long(-1).Long(-1).Byte(4).ToArray());
            (total, rows) = await ListAsync(first, "MarketHistory");
            Assert.Equal((2, 1), (total, rows.Count(row => row.Number(2) == MarketEventSheet.Sold)));
        }
    }

    [Fact]
    public async Task An_offer_is_answered_and_what_is_given_waits()
    {
        if (MapTests.Client is null)
            return;
        long staff = FakeAccounts.Staff.Length;
        (FakeClient first, long firstId) = await EnterAsync(FakeAccounts.Staff, staff, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        _store.Storage.Items.Pay(5, 1_000);
        using (first)
        using (second)
        {
            await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Straw} 10").ToArray());
            await first.WaitForAsync("InventoryChanges");
            long straw = _store.Storage.Items.Of(firstId).Single(item => item.Kind == Straw).Uid;

            byte[] offer = new WireWriter().Int(Straw).Long(50).Int(6).Byte(2).Short(0).Byte(255).Bool(false).Int(-1).Int(-1).ToArray();
            Assert.Equal(MarketAnswer.Done, await AskAsync(second, "MarketOfferRequest", offer, "MarketOfferResult"));
            Assert.Equal(1_000 - 300, _store.Storage.Items.Kamas(5));
            await first.SayAsync("MarketOffersSearchRequest", WorldChannel, Named("wheat", offers: true));
            long uid = (await ListAsync(first, "MarketOffersFound")).Rows.Single().Number(1)!.Value;

            byte[] Give(int many) => new WireWriter().Long(uid).Short(1).Long(0).Long(straw).Int(many).ToArray();
            Assert.Equal(MarketAnswer.MoreThanLeft, await AskAsync(first, "MarketFulfilRequest", Give(7), "MarketFulfilResult"));
            Assert.Equal(MarketAnswer.Done, await AskAsync(first, "MarketFulfilRequest", Give(4), "MarketFulfilResult"));
            Assert.Equal((200L, 6), (_store.Storage.Items.Kamas(staff), _store.Storage.Items.Of(firstId).Single(item => item.Kind == Straw).Quantity));
            WireReader news = await second.WaitForAsync("MarketOfferFulfilled");
            Assert.Equal((Straw, 4, 200L), (news.Int(), news.Int(), news.Long()));

            await second.SayAsync("MarketPurchasesRequest", WorldChannel, Page().ToArray());
            byte[] bought = Number((await ListAsync(second, "MarketPurchases")).Rows.Single().Number(1)!.Value);
            Assert.Equal(MarketAnswer.Done, await AskAsync(second, "MarketPurchaseTakeRequest", new WireWriter().Bool(false).Block(bought).ToArray(), "MarketPurchaseTakenResult"));
            Assert.Equal(MarketAnswer.UnknownEntry, await AskAsync(second, "MarketPurchaseTakeRequest", new WireWriter().Bool(false).Block(bought).ToArray(), "MarketPurchaseTakenResult"));
            Assert.Equal(4, _store.Storage.Items.Of(secondId).Single(item => item.Kind == Straw).Quantity);

            Assert.Equal(MarketAnswer.Done, await AskAsync(second, "MarketOfferCancelRequest", new WireWriter().Long(uid).ToArray(), "MarketOfferCancelResult"));
            Assert.Equal(MarketAnswer.UnknownOffer, await AskAsync(second, "MarketOfferCancelRequest", new WireWriter().Long(uid).ToArray(), "MarketOfferCancelResult"));
            Assert.Equal(700 + 100, _store.Storage.Items.Kamas(5));                      // what nobody has given
        }
    }

    [Fact]
    public async Task The_chest_is_of_the_whole_account()
    {
        if (MapTests.Client is null)
            return;
        long staff = FakeAccounts.Staff.Length;
        (FakeClient first, long id) = await EnterAsync(FakeAccounts.Staff, staff, "Belnador");
        using (first)
        {
            await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Straw} 10").ToArray());
            await first.WaitForAsync("InventoryChanges");
            OwnedItem straw = _store.Storage.Items.Of(id).Single(item => item.Kind == Straw);

            await first.SayAsync("ChestPutRequest", WorldChannel, new WireWriter().Short(1).ShortText("1").Short(1).Long(straw.Uid).Short(5).Short(8).ToArray());
            List<ProtoReader> cells = await CellsAsync(first);
            Assert.Equal((5L, 8L), (cells.Single().Number(1), cells.Single().Messages(2).Single().Number(3)));
            await first.SayAsync("ChestKeepRequest", WorldChannel, new WireWriter().ShortText("1").Bool(true).Short(1).Int(5).ToArray());
            Assert.Equal(1, (await CellsAsync(first)).Single().Number(3));
            await first.SayAsync("ChestMoveRequest", WorldChannel, new WireWriter().ShortText("1").Short(1).Short(5).Short(3).ShortText("2").Int(0).ToArray());
            await CellsAsync(first);
            await first.SayAsync("ChestTakeRequest", WorldChannel, new WireWriter().Long(id).ShortText("1").Short(1).Int(Straw).Short(5).Short(99).Long(straw.Bag).Short(straw.Place).ToArray());
            Assert.Equal(0, (await CellsAsync(first)).Single().Messages(2).Single().Number(3));      // a kept place waits for more
            await first.SayAsync("ChestLookRequest", WorldChannel, new WireWriter().ShortText("2").ShortText("Wood").Bool(true).Byte(255).Byte(0).Byte(16).Bool(false).ToArray());
            await first.WaitForAsync("AccountChestTabLook");
            await first.SayAsync("ChestTabMoveRequest", WorldChannel, new WireWriter().ShortText("2").ShortText("3").ToArray());
            await first.WaitForAsync("AccountChestOrder");
        }

        Assert.Equal(7, _store.Storage.Items.Of(id).Single(item => item.Kind == Straw).Quantity);
        ChestTab tab = Assert.Single(_store.Storage.Chests.Of(staff), each => each.Id == "2");
        Assert.Equal(("Wood", "FF0010", 2), (tab.Name, tab.Colour, tab.Order));
        Assert.Equal([0, 3], _store.Storage.Items.Of(-staff).Select(item => item.Quantity).Order());
    }

    /// <summary>A tab dropped on another takes its place, and those between them move by one; the client is told the place of each that has moved.</summary>
    [Fact]
    public async Task A_tab_of_the_chest_takes_a_place_and_the_others_make_room()
    {
        if (MapTests.Client is null)
            return;
        long staff = FakeAccounts.Staff.Length;
        (FakeClient first, _) = await EnterAsync(FakeAccounts.Staff, staff, "Belnador");
        using (first)
        {
            async Task<Dictionary<string, int>> MoveAsync(string tab, string onto)
            {
                await first.SayAsync("ChestTabMoveRequest", WorldChannel, new WireWriter().ShortText(tab).ShortText(onto).ToArray());
                WireReader body = await first.WaitForAsync("AccountChestOrder");
                return Enumerable.Range(0, body.Short()).ToDictionary(_ => body.ShortText(), _ => body.Int());
            }

            Assert.Equal(new() { ["4"] = 1, ["2"] = 2, ["3"] = 3 }, await MoveAsync("4", "2"));      // up: 1 4 2 3
            Assert.Equal(new() { ["4"] = 0, ["2"] = 1, ["1"] = 2 }, await MoveAsync("1", "2"));      // down: 4 2 1 3
        }

        Assert.Equal(["4", "2", "1", "3"], _store.Storage.Chests.Of(staff).OrderBy(tab => tab.Order).Select(tab => tab.Id));
    }

    private static async Task<List<ProtoReader>> CellsAsync(FakeClient client)
    {
        WireReader body = await client.WaitForAsync("AccountChestCells");
        List<ProtoReader> cells = [];
        for (int left = body.Short(); left > 0; left--)
        {
            body.ShortText();
            cells.AddRange(new ProtoReader(body.Block()).Messages(1));
        }

        return cells;
    }

    [Fact]
    public void Deals_are_kept_with_what_they_have()
    {
        var item = new OwnedItem(7, 0, Straw) { Quantity = 3, Damage = 5, Sockets = [new Socket(2), new Socket(4, 27100, 12)] };
        var entry = new Entry(1, 3, "Belnador", item, 3, 1_000, MarketTime.SevenDays, 123) { Left = 2 };
        var offer = new Offer(2, 5, "Selmaris", new MarketOfferRequest(Straw, 10, 4, MarketTime.FourteenDays, 0, [6, 2], true, -1, -1), 456) { Open = false };
        _store.Storage.Deals.Save(entry, offer);
        IReadOnlyList<Deal> kept = _store.Storage.Deals.All();
        var first = Assert.IsType<Entry>(kept[0]);
        Assert.Equal((2, 3, 5), (first.Left, first.Item.Quantity, first.Item.Damage));
        Assert.Equal(item.Sockets, first.Item.Sockets);
        var second = Assert.IsType<Offer>(kept[1]);
        Assert.False(second.Open);
        Assert.Equal([6, 2], second.Wanted.Sockets);
    }

    [Theory]
    [InlineData(new[] { 1, 2 }, new[] { 2, 1 }, false, true)]
    [InlineData(new[] { 1, 2 }, new[] { 2, 1 }, true, false)]
    [InlineData(new[] { 6, 1 }, new[] { 1 }, false, true)]
    [InlineData(new[] { 5, 1 }, new[] { 1 }, false, false)]
    [InlineData(new[] { 1 }, new[] { 1, 3 }, false, false)]
    public void Sockets_are_those_wanted(int[] wanted, int[] has, bool inOrder, bool fine) =>
        Assert.Equal(fine, SocketMatch.Fits(wanted, [.. has.Select(colour => new Socket(colour))], inOrder));

    private static byte[] RestOf(WireReader body) => body.Raw(body.Left).ToArray();
}
