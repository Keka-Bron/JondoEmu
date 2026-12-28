using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Trade;

namespace Jondo.Wakfu.Tests;

public sealed class MarketSettlementTests : IDisposable
{
    private readonly CharacterStore _store = new();
    private const int Straw = 4278;
    private static readonly OwnedItem Stack = new(101, 0, Straw) { Quantity = 5 };
    private static readonly Entry Listing = new(101, 1, "Seller", Stack, 5, 100, MarketTime.SevenDays, 1000);
    public void Dispose() => _store.Dispose();

    [Fact]
    public void Stale_orders_cannot_be_filled_twice_even_from_another_snapshot()
    {
        var db = _store.Storage;
        db.Deals.Save(Listing);
        db.Items.Pay(2, 1000);
        var next = Listing with { Left = 2 };
        Assert.True(db.Deals.Settle(2, -300, [], [], [Listing], [next]));
        Assert.False(db.Deals.Settle(2, -300, [], [], [Listing], [next]));
        Assert.False(db.Deals.Settle(2, -300, [], [], [], [Listing]));
        Assert.Equal(700, db.Items.Kamas(2));
        Assert.Equal(2, Assert.IsType<Entry>(Assert.Single(db.Deals.All())).Left);
    }

    [Fact]
    public async Task Two_collectors_can_only_receive_the_same_sale_once()
    {
        var db = _store.Storage;
        var sale = new Sale(123, 1, Stack, 5, 100, 100);
        db.Deals.Save(sale);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            db.Deals.Settle(1, 500, [], [], [sale], [sale with { Open = false }]))));
        Assert.Single(results, result => result);
        Assert.Equal(500, db.Items.Kamas(1));
        Assert.False(db.Deals.All().Single().Open);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Incomplete_payment_or_no_capacity_leaves_everything_available(bool full)
    {
        if (MapTests.Client is not { } folder)
            return;
        var db = _store.Storage;
        var book = new ItemBook(folder);
        var bags = new Belongings(50, db.Items, book);
        if (full)
        {
            var single = book.Items.Values.First(i => i.Stack == 1 && i.CanBeTraded && !i.IsForAccountQuests && !i.IsForQuests);
            bags.Add(single.Id, bags.FreePlaces, out _);
        }
        long balance = full ? 500 : 499;
        db.Items.Pay(2, balance);
        db.Deals.Save(Listing);
        Assert.False(bags.Settle(db.Deals, 2, -500, [Listing], [Listing with { Left = 0, Open = false }], [], Stack, out _));
        Assert.True(db.Deals.All().Single().Open);
        Assert.Equal(0, bags.Count(Straw));
        Assert.Equal(balance, db.Items.Kamas(2));
        Assert.DoesNotContain(db.Items.Of(50), i => i.Kind == Straw);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void An_item_changed_in_storage_cancels_the_listing_and_its_fee(int change)
    {
        if (MapTests.Client is not { } folder)
            return;
        var db = _store.Storage;
        var bags = new Belongings(10, db.Items, new ItemBook(folder));
        bags.Add(Straw, 5, out _);
        var old = bags.In(bags.Bags.First().Uid).Single();
        var changed = change switch
        {
            0 => old with { Locked = true },
            1 => old with { Look = 12 },
            2 => old with { Sublimation = 35 },
            _ => old with { Quantity = 4 },
        };
        db.Items.Save([changed], []);
        db.Items.Pay(1, 50);
        Assert.False(bags.Settle(db.Deals, 1, -25, [], [Listing], [old], null, out _));
        Assert.Equal(50, db.Items.Kamas(1));
        Assert.Empty(db.Deals.All());
        Assert.Equal(5, bags.Count(Straw));
        Assert.Equal(changed.Look, db.Items.Of(10).Single(i => i.Kind == Straw).Look);
    }

    [Fact]
    public void A_full_purse_keeps_its_pending_sale_until_there_is_room()
    {
        var db = _store.Storage;
        db.Items.Pay(1, long.MaxValue);
        Assert.Null(db.Items.Pay(1, 1));
        Assert.Null(db.Items.Pay(1, long.MinValue));
        var sale = new Sale(4, 1, Stack, 5, 100, 10);
        db.Deals.Save(sale);
        bool Collect() => db.Deals.Settle(1, 500, [], [], [sale], [sale with { Open = false }]);
        Assert.False(Collect());
        Assert.True(db.Deals.All().Single().Open);
        db.Items.Pay(1, -500);
        Assert.True(Collect());
        Assert.Equal(long.MaxValue, db.Items.Kamas(1));
        Assert.False(Collect());
    }

    [Fact]
    public void Ordinary_and_special_sublimations_are_independent()
    {
        var item = Stack with { Sublimation = 44, SpecialSublimation = 77 };
        Assert.True(MarketHandler.MatchesScrolls(item, null, null));
        Assert.True(MarketHandler.MatchesScrolls(item, -1, 77));
        Assert.True(MarketHandler.MatchesScrolls(item, 44, 77));
        Assert.False(MarketHandler.MatchesScrolls(item, 77, 44));
        Assert.False(MarketHandler.MatchesScrolls(Stack, 44, null));
    }

    [Fact]
    public void The_price_index_weights_volume_without_overflow()
    {
        Sale Sold(int count, long price) => new(4, 1, Stack, count, price, 0);
        Assert.Equal(125, MarketHandler.WeightedPrice([Sold(3, 100), Sold(1, 200)]));
        Assert.Equal(999999999999, MarketHandler.WeightedPrice(Enumerable.Repeat(Sold(5000, 999999999999), 3000)));
    }
}
