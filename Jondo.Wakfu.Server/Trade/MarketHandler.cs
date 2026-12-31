using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Trade;

/// <summary>The market: things for sale, offers to buy, and what waits for each account when somebody has answered them.</summary>
public sealed partial class MarketHandler
{
    /// <summary>How many of each an account may have at once.</summary>
    private const int MostEntries = 400, MostOffers = 400;

    private const int MostTogether = 5_000;
    private const long HighestPrice = 999_999_999_999;

    /// <summary>What is taken of a price where there is no protector; less when it is for a short time.</summary>
    private const float Tax = 0.05f;

    /// <summary>How many the client shows at once in each of its lists.</summary>
    private const int Searched = 9, Alike = 5, Own = 8, Waiting = 10, Events = 11;

    private readonly IWakfuDeals _store;
    private readonly ItemHandler _items;
    private readonly Population _population;
    private readonly Scenery _scenery;
    private readonly TimeProvider _clock;
    private readonly Action<string> _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<long, Deal> _deals;
    private long _last;

    public MarketHandler(IWakfuDeals store, ItemHandler items, Population population, Scenery scenery, TimeProvider clock, Action<string> log)
    {
        (_store, _items, _population, _scenery, _clock, _log) = (store, items, population, scenery, clock, log);
        _deals = store.All().ToDictionary(deal => deal.Uid);
        _last = _deals.Keys.DefaultIfEmpty().Max();
    }

    public ItemNames? Names { get; set; }

    /// <summary>What whoever looks after a place takes of some kamas; null where there is nobody to.</summary>
    public Func<Place, long, long?> RuledTax { get; set; } = (_, _) => null;

    /// <summary>A tax has been paid somewhere.</summary>
    public Action<Place, long> Taxed { get; set; } = (_, _) => { };

    /// <summary>Ours: how far back what has been sold counts for what things go for.</summary>
    private static readonly TimeSpan Lately = TimeSpan.FromDays(7);

    private long Now => _clock.GetUtcNow().ToUnixTimeMilliseconds();

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["MarketEntriesSearchRequest"] = (client, body) =>
        {
            MarketSearch search = MarketSearch.Read(body, ofOffers: false);
            var why = (MarketSearchFor)body.Byte();
            var (total, part) = Find(client, search, SizeOf(why));
            return client.SendAsync(new MarketEntriesFound(search.Page.First, total, Now, [.. part.Select(SheetOf)], why));
        };
        handlers["MarketOffersSearchRequest"] = (client, body) =>
        {
            MarketSearch search = MarketSearch.Read(body, ofOffers: true);
            var why = (MarketSearchFor)body.Byte();
            var (total, part) = Wanted(client, search, SizeOf(why));
            return client.SendAsync(new MarketOffersFound(search.Page.First, total, Now, [.. part.Select(SheetOf)], why));
        };
        handlers["MarketOwnEntriesRequest"] = (client, body) =>
        {
            MarketSearch search = MarketSearch.Read(body, ofOffers: false);
            var (total, part) = Find(client, search, Own, mine: true);
            return client.SendAsync(new MarketOwnEntries(search.Page.First, total, Now, [.. part.Select(SheetOf)]));
        };
        handlers["MarketOwnOffersRequest"] = (client, body) =>
        {
            MarketSearch search = MarketSearch.Read(body, ofOffers: true);
            var (total, part) = Wanted(client, search, Own, mine: true);
            return client.SendAsync(new MarketOwnOffers(search.Page.First, total, Now, [.. part.Select(SheetOf)]));
        };
        handlers["MarketExpiredEntriesRequest"] = (client, body) =>
        {
            var (first, total, part) = Part(body, OfThe<Entry>(client).Where(IsOver).OrderByDescending(entry => entry.Expires));
            return client.SendAsync(new MarketExpiredEntries(first, total, Now, [.. part.Select(SheetOf)]));
        };
        handlers["MarketExpiredOffersRequest"] = (client, body) =>
        {
            var (first, total, part) = Part(body, OfThe<Offer>(client).Where(IsOver).OrderByDescending(offer => offer.Expires));
            return client.SendAsync(new MarketExpiredOffers(first, total, Now, [.. part.Select(SheetOf)]));
        };
        handlers["MarketSalesRequest"] = (client, body) =>
        {
            var (first, total, part) = Part(body, OfThe<Sale>(client).OrderByDescending(sale => sale.At));
            return client.SendAsync(new MarketSales(first, total, [.. part.Select(sale => new MarketSaleSheet(sale.Uid, sale.Item.Sheet, sale.Quantity, sale.Price, sale.At))]));
        };
        handlers["MarketPurchasesRequest"] = (client, body) =>
        {
            var (first, total, part) = Part(body, OfThe<Purchase>(client).OrderByDescending(purchase => purchase.At));
            return client.SendAsync(new MarketPurchases(first, total,
                [.. part.Select(purchase => new MarketPurchaseSheet(purchase.Uid, purchase.Offer, purchase.Item.Sheet, purchase.Quantity, purchase.Price, purchase.At))]));
        };
        handlers["MarketHistoryRequest"] = (client, body) => TellHistoryAsync(client, MarketHistorySearch.Read(body));
        handlers["AveragePricesRequest"] = (client, _) => client.SendAsync(new AveragePrices(Averages()));
        handlers["MarketSummaryRequest"] = (client, _) => SumUpAsync(client);
        handlers["MarketSellRequest"] = async (client, body) => await client.SendAsync(new MarketSellResult(await SellAsync(client, MarketSellRequest.Read(body))));
        handlers["MarketEntryRemoveRequest"] = async (client, body) =>
            await client.SendAsync(new MarketEntryRemoveResult(await GiveBackAsync(client, MarketPointer.NumberOf(body.Rest()))));
        handlers["MarketExpiredEntryRequest"] = TakeUnsoldAsync;
        handlers["MarketBuyRequest"] = (client, body) => BuyAsync(client, MarketBuyRequest.Read(body));
        handlers["MarketSalesKamasRequest"] = (client, _) => CollectAsync(client);
        handlers["MarketOfferRequest"] = async (client, body) => await client.SendAsync(new MarketOfferResult(await OfferAsync(client, MarketOfferRequest.Read(body))));
        handlers["MarketOfferCancelRequest"] = async (client, body) => await client.SendAsync(new MarketOfferCancelResult(await PayBackAsync(client, body.Long())));
        handlers["MarketOffersKamasRequest"] = async (client, _) => await client.SendAsync(new MarketOffersKamasResult(await PayBackAsync(client, null)));
        handlers["MarketFulfilRequest"] = (client, body) => FulfilAsync(client, MarketFulfilRequest.Read(body));
        handlers["MarketPurchaseTakeRequest"] = TakeBoughtAsync;
    }

    private static int SizeOf(MarketSearchFor why) => why is MarketSearchFor.Entries or MarketSearchFor.Offers ? Searched : Alike;

    /// <summary>Somebody has just come in: it hears of what has been sold and bought for it.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Account is null || client.Greeted)
            return;
        List<Sale> sales = [.. OfThe<Sale>(client)];
        if (sales.Count > 0)
            await client.SendAsync(new MarketSoldMeanwhile(SummaryCount(sales.Select(s => s.Quantity)), SummaryAmount(sales.Select(s => (decimal)s.Price * s.Quantity))));
        if (OfThe<Purchase>(client).Count() is var bought and > 0)
            await client.SendAsync(new MarketFulfilledMeanwhile(bought));
    }

    private List<T> All<T>() where T : Deal
    {
        lock (_gate)
            return [.. _deals.Values.OfType<T>()];
    }

    /// <summary>What an account has open.</summary>
    private IEnumerable<T> OfThe<T>(WakfuConnection client) where T : Deal => All<T>().Where(deal => deal.Open && deal.Account == client.Account?.Id);

    private bool IsOver(Entry entry) => entry.Expires <= Now;

    private bool IsOver(Offer offer) => offer.Expires <= Now;

    // Caller holds the market lock. Never await network I/O between reservation and commit.
    private bool Settle(WakfuConnection client, long amount, IReadOnlyList<Deal> changed,
        IReadOnlyList<OwnedItem> outgoing, OwnedItem? incoming, out List<ItemChange> news, Belongings? of = null)
    {
        news = [];
        if (client.Account is not { } account || client.Belongings is not { } own || client.Character?.Id != own.Owner)
            return false;
        Belongings bags = of ?? own;
        Deal[] expected = [.. changed.Select(d => _deals.GetValueOrDefault(d.Uid)).OfType<Deal>()];
        if (!bags.Settle(_store, account.Id, amount, expected, changed, outgoing, incoming, out news))
            return false;
        foreach (var deal in changed)
            _deals[deal.Uid] = deal;
        return true;
    }

    private async Task NotifyAsync(WakfuConnection client, List<ItemChange> news, bool purse, bool received = false)
    {
        if (news.Count > 0)
            await client.SendAsync(new InventoryChanges(news, Announced: received));
        if (purse && client.Account is { } account)
            await client.SendAsync(new PurseChanged(_items.Kamas(account.Id)));
    }

    private static MarketEntrySheet SheetOf(Entry entry) =>
        new(entry.Uid, entry.Item.Sheet, entry.Account, entry.Seller, entry.AtFirst, entry.Left, entry.Price, entry.Time, entry.Expires);

    private static MarketOfferSheet SheetOf(Offer offer) =>
        new(offer.Uid, offer.Wanted.Kind, offer.Account, offer.Buyer, offer.Wanted.Price, offer.Left, offer.Wanted.Time, offer.Expires)
        {
            Level = offer.Wanted.Level, Sockets = offer.Wanted.Sockets, SocketsInOrder = offer.Wanted.SocketsInOrder,
            Sublimation = offer.Wanted.Sublimation, BestSublimation = offer.Wanted.BestSublimation,
        };

    private static (int First, int Total, List<T> Part) Part<T>(WireReader body, IEnumerable<T> all)
    {
        MarketPage page = MarketPage.Read(body);
        List<T> each = [.. all];
        return (page.First, each.Count, [.. each.Skip(page.First).Take(Waiting)]);
    }

    private static (int Total, List<T> Part) Sort<T>(List<T> all, MarketPage page, int size, Func<T, IComparable> by)
    {
        IEnumerable<T> sorted = page.Ascending ? all.OrderBy(by) : all.OrderByDescending(by);
        return (all.Count, [.. sorted.Skip(Math.Max(0, page.First)).Take(size)]);
    }

    private (int Total, List<Entry> Part) Find(WakfuConnection client, MarketSearch search, int size, bool mine = false)
    {
        IEnumerable<Entry> all = All<Entry>().Where(entry => entry.Open && !IsOver(entry) && (!mine || entry.Account == client.Account?.Id));
        List<Entry> found = [.. all.Where(entry =>
            Fits(client, search, entry.Item.Kind, entry.Price, entry.Left)
            && (search.Sockets.Count == 0 || SocketMatch.Fits(search.Sockets, entry.Item.Sockets, search.SocketsInOrder))
            && MatchesScrolls(entry.Item, search.Sublimation, search.BestSublimation)
            && (search.Characteristics.Count == 0 || Gives(entry.Item, search.Characteristics)))];
        if (search.OnlyBest)
            found = [.. found.GroupBy(entry => entry.Item.Kind).Select(kind => kind.MinBy(entry => entry.Price)!)];
        return Sort(found, search.Page, size, entry => search.Page.Order switch
        {
            MarketOrder.Kind => entry.Item.Kind,
            MarketOrder.Name => Names?.Of(entry.Item.Kind, LanguageOf(client)) ?? "",
            MarketOrder.Price => entry.Price,
            MarketOrder.Quantity => entry.Left,
            MarketOrder.Sockets => entry.Item.Sockets.Count,
            MarketOrder.Expiry => entry.Expires,
            MarketOrder.Level => _items.Book?.Items.GetValueOrDefault(entry.Item.Kind)?.Level ?? 0,
            _ => entry.Uid,
        });
    }

    private (int Total, List<Offer> Part) Wanted(WakfuConnection client, MarketSearch search, int size, bool mine = false)
    {
        IEnumerable<Offer> all = All<Offer>().Where(offer => offer.Open && !IsOver(offer) && (!mine || offer.Account == client.Account?.Id));
        List<Offer> found = [.. all.Where(offer =>
            Fits(client, search, offer.Wanted.Kind, offer.Wanted.Price, offer.Left)
            && (search.Sublimation is not { } one || offer.Wanted.Sublimation == one)
            && (search.BestSublimation is not { } best || offer.Wanted.BestSublimation == best))];
        if (search.OnlyBest)
            found = [.. found.GroupBy(offer => offer.Wanted.Kind).Select(kind => kind.MaxBy(offer => offer.Wanted.Price)!)];
        return Sort(found, search.Page, size, offer => search.Page.Order switch
        {
            MarketOrder.Kind => offer.Wanted.Kind,
            MarketOrder.Name => Names?.Of(offer.Wanted.Kind, LanguageOf(client)) ?? "",
            MarketOrder.Price => offer.Wanted.Price,
            MarketOrder.Quantity => offer.Left,
            MarketOrder.Sockets => offer.Wanted.Sockets.Count,
            MarketOrder.Expiry => offer.Expires,
            MarketOrder.Level => _items.Book?.Items.GetValueOrDefault(offer.Wanted.Kind)?.Level ?? 0,
            _ => offer.Uid,
        });
    }

    private static int LanguageOf(WakfuConnection client) => client.Language switch { "fr" => 0, "es" => 2, "pt" => 3, _ => 1 };

    /// <summary>What a search asks of a kind of item and of its price.</summary>
    private bool Fits(WakfuConnection client, MarketSearch search, int kind, long price, int quantity)
    {
        if (_items.Book is not { } book || book.Items.GetValueOrDefault(kind) is not { } item)
            return false;
        return (search.Kinds.Count == 0 || search.Kinds.Contains(kind))
            && (search.Types.Count == 0 || book.FamiliesOf(item.Type).Any(search.Types.Contains))
            && (search.Rarities.Count == 0 || search.Rarities.Contains(item.Rarity))
            && item.Level >= (search.MinLevel ?? 0) && item.Level <= (search.MaxLevel ?? int.MaxValue)
            && price >= (search.MinPrice ?? 0) && price <= (search.MaxPrice ?? long.MaxValue)
            && quantity >= (search.MinQuantity ?? 0) && quantity <= (search.MaxQuantity ?? int.MaxValue)
            && (string.IsNullOrEmpty(search.Name) || Names?.Matches(kind, search.Language, search.Name, search.WholeName) == true)
            && (!search.OnlyMine || (client.Character is { } who && item.Level <= Experience.LevelAt(who.Experience)));
    }

    private bool Gives(OwnedItem item, IReadOnlyDictionary<int, (int Min, int Max)> wanted)
    {
        var all = new Bonuses();
        _items.Effects?.AddTo(all, [item]);
        int some = 0, others = 0;
        if (_items.Effects is { } effects && effects.KindOf(item) is { } kind)
            foreach (SpellEffect effect in effects.EffectsOf(kind))
                if (effect.Action == Bonuses.SomeMastery)
                    some += effect.Values[0].Rounded(kind.Level);
                else if (effect.Action == Bonuses.SomeResistance)
                    others += effect.Values[0].Rounded(kind.Level);
        return wanted.All(each => SearchedStat.Of(each.Key, all, item, some, others) is var has && has >= each.Value.Min && has <= each.Value.Max);
    }

    /// <summary>Whether there is a board of the market near enough; everywhere, before the worlds are read.</summary>
    private bool IsAtBoard(WakfuConnection client) =>
        client.Character is { Place: var place } && _scenery.IsBeside(place, ElementKind.MarketBoard);

    private static double ShareOf(MarketTime time) => time switch { MarketTime.SevenDays => 1.0 / 3, MarketTime.FourteenDays => 0.5, _ => 1 };

    /// <summary>What is paid to have something in the market, and nobody gives back.</summary>
    private long TaxOf(WakfuConnection client, long price, int quantity, MarketTime time) =>
        (long)(price * quantity * ShareOf(time)) is var kamas && client.Character is { } who && RuledTax(who.Place, kamas) is { } tax ? tax : (long)((float)kamas * Tax + 0.5f);

    private long EndOf(MarketTime time) => Now + LengthOf(time);

    private static long LengthOf(MarketTime time) => (long)TimeSpan.FromDays(time switch { MarketTime.SevenDays => 7, MarketTime.FourteenDays => 14, _ => 28 }).TotalMilliseconds;

    private static bool IsFair(long price, int quantity, MarketTime time) =>
        price is > 0 and <= HighestPrice && quantity is > 0 and <= MostTogether && price <= long.MaxValue / quantity && time <= MarketTime.TwentyEightDays;

    private async Task<MarketAnswer> SellAsync(WakfuConnection client, MarketSellRequest asked)
    {
        if (client is not { Belongings: not null, Account: { } account, Character: { } seller } || !IsAtBoard(client))
            return MarketAnswer.NotAvailable;
        if (!IsFair(asked.Price, asked.Quantity, asked.Time))
            return MarketAnswer.WrongParameters;
        if (_items.With(client, asked.Uid) is not { } belongings || belongings.Find(asked.Uid) is not { Bag: > 0 } item)
            return MarketAnswer.UnknownItem;
        if (item.Locked || belongings.KindOf(item) is not { CanBeTraded: true })
            return MarketAnswer.ItemOfItsOwner;
        // Its client offers together all that are alike, whatever the piles and whoever of its characters has them: they go from the bags of one.
        if (_items.AllOf(client).OrderByDescending(each => each.Owner == belongings.Owner).Select(each => (Bags: each, Piles: PilesOf(each, item, asked.Quantity)))
            .FirstOrDefault(each => each.Piles != null) is not { Piles: { } piles } seen)
            return MarketAnswer.NotSoMany;
        long tax = TaxOf(client, asked.Price, asked.Quantity, asked.Time);
        List<ItemChange> news;
        lock (_gate)
        {
            if (OfThe<Entry>(client).Count() >= MostEntries)
                return MarketAnswer.TooManyThings;
            long uid = ++_last;
            var entry = new Entry(uid, account.Id, seller.Name, item with { Uid = uid, Owner = 0, Quantity = asked.Quantity, Bag = 0, Place = 0 },
                asked.Quantity, asked.Price, asked.Time, EndOf(asked.Time));
            if (!Settle(client, -tax, [entry], piles, null, out news, seen.Bags))
                return _items.Kamas(account.Id) < tax ? MarketAnswer.NotEnoughKamas : MarketAnswer.NotAvailable;
        }
        if (!client.IsSimulated)
            LeaveTo(item.Kind);
        Taxed(seller.Place, tax);
        await NotifyAsync(client, news, true);
        _log($"character {seller.Id} sells {asked.Quantity} of item {item.Kind} at {asked.Price}");
        return MarketAnswer.Done;
    }

    /// <summary>So many of those that are like an item, out of as many piles as it takes; null when there are not so many.</summary>
    private static List<OwnedItem>? PilesOf(Belongings bags, OwnedItem item, int quantity)
    {
        List<OwnedItem> piles = [];
        foreach (OwnedItem pile in bags.Bags.SelectMany(bag => bags.In(bag.Uid)).Where(each => !each.Locked && each with { Uid = item.Uid, Owner = item.Owner, Bag = item.Bag, Place = item.Place, Quantity = item.Quantity } == item)
            .OrderByDescending(each => each.Uid == item.Uid).ToList())
            if (quantity > 0)
            {
                piles.Add(pile with { Quantity = Math.Min(quantity, pile.Quantity) });
                quantity -= pile.Quantity;
            }

        return quantity > 0 ? null : piles;
    }

    private bool HasRoom(WakfuConnection client, OwnedItem item, int quantity) =>
        client.Belongings is { } belongings && belongings.HasRoom(item, quantity);

    private async Task<MarketAnswer> GiveBackAsync(WakfuConnection client, long uid)
    {
        List<ItemChange> news;
        lock (_gate)
        {
            var entry = OfThe<Entry>(client).FirstOrDefault(each => each.Uid == uid);
            if (entry == null)
                return MarketAnswer.UnknownEntry;
            if (!HasRoom(client, entry.Item, entry.Left))
                return MarketAnswer.BagsFull;
            var closed = entry with { Open = false, Left = IsOver(entry) ? entry.Left : 0 };
            if (!Settle(client, 0, [closed], [], entry.Item with { Quantity = entry.Left }, out news))
                return MarketAnswer.NotAvailable;
        }
        await NotifyAsync(client, news, false, true);
        return MarketAnswer.Done;
    }

    private async Task TakeUnsoldAsync(WakfuConnection client, WireReader body)
    {
        long? one = MarketPointer.OneOrAll(body);
        List<Entry> over = [.. OfThe<Entry>(client).Where(entry => IsOver(entry) && (one is null || entry.Uid == one))];
        MarketAnswer answer = over.Count == 0 ? MarketAnswer.UnknownEntry : MarketAnswer.Done;
        int given = 0;
        foreach (Entry entry in over)
            if (await GiveBackAsync(client, entry.Uid) is var each and not MarketAnswer.Done)
                answer = each;
            else
                given++;
        await client.SendAsync(new MarketExpiredEntryResult(given > 0 ? MarketAnswer.Done : answer, given));
    }

    private async Task BuyAsync(WakfuConnection client, MarketBuyRequest asked)
    {
        Entry? entry = null;
        List<ItemChange> news = [];
        MarketAnswer answer;
        if (client.Account is not { } buyer || !IsAtBoard(client))
            answer = MarketAnswer.NotAvailable;
        else
        {
            lock (_gate)
            {
                entry = _deals.GetValueOrDefault(asked.Entry) as Entry;
                answer = entry is not { Open: true } || IsOver(entry) ? MarketAnswer.UnknownEntry
                    : asked.Quantity <= 0 || entry.Account == buyer.Id ? MarketAnswer.WrongParameters
                    : asked.Quantity > entry.Left ? MarketAnswer.NotSoMany
                    : !HasRoom(client, entry.Item, asked.Quantity) ? MarketAnswer.BagsFull
                    : MarketAnswer.Done;
                if (answer == MarketAnswer.Done && entry != null)
                {
                    long due = checked(entry.Price * asked.Quantity);
                    var next = entry with { Left = entry.Left - asked.Quantity, Open = entry.Left > asked.Quantity };
                    var sale = new Sale(++_last, entry.Account, entry.Item, asked.Quantity, entry.Price, Now) { Open = !IsStall(entry.Account) };
                    var purchase = new Purchase(++_last, buyer.Id, 0, entry.Item, asked.Quantity, entry.Price, Now) { Open = false };
                    if (!Settle(client, -due, [next, sale, purchase], [], entry.Item with { Quantity = asked.Quantity }, out news))
                        answer = _items.Kamas(buyer.Id) < due ? MarketAnswer.NotEnoughKamas : MarketAnswer.NotAvailable;
                    else
                        entry = next;
                }
            }
        }
        if (answer == MarketAnswer.Done && entry != null)
        {
            await NotifyAsync(client, news, true, true);
            await Population.TellAsync(Playing(entry.Account).Select(seller => (seller,
                (IToClient)new MarketItemSold(entry.Item.Sheet, asked.Quantity, entry.Price * asked.Quantity))));
            _log($"character {client.Character?.Id} buys {asked.Quantity} of item {entry.Item.Kind} for {entry.Price * asked.Quantity}");
        }
        await client.SendAsync(new MarketBuyResult(answer, entry is { Open: false }));
    }

    private IEnumerable<WakfuConnection> Playing(long account) => _population.Everybody().Where(each => each.Account?.Id == account);

    /// <summary>The kamas of what has been sold go to the purse.</summary>
    private async Task CollectAsync(WakfuConnection client)
    {
        long kamas = 0;
        MarketAnswer answer = MarketAnswer.Done;
        lock (_gate)
        {
            var sales = OfThe<Sale>(client).ToList();
            decimal total = sales.Sum(s => (decimal)s.Price * s.Quantity);
            if (total > long.MaxValue || (sales.Count > 0 &&
                !Settle(client, (long)total, [.. sales.Select(s => s with { Open = false })], [], null, out _)))
                answer = MarketAnswer.NotAvailable;
            else
                kamas = (long)total;
        }
        if (kamas > 0)
            await NotifyAsync(client, [], true);
        await client.SendAsync(new MarketSalesKamasResult(answer, kamas));
    }

    private async Task<MarketAnswer> OfferAsync(WakfuConnection client, MarketOfferRequest asked)
    {
        if (client is not { Account: { } account, Character: { } buyer } || !IsAtBoard(client))
            return MarketAnswer.NotAvailable;
        if (!IsFair(asked.Price, asked.Quantity, asked.Time) || _items.Book?.Items.GetValueOrDefault(asked.Kind) is not { CanBeTraded: true })
            return MarketAnswer.WrongParameters;
        long tax = TaxOf(client, asked.Price, asked.Quantity, asked.Time);
        lock (_gate)
        {
            if (OfThe<Offer>(client).Count() >= MostOffers)
                return MarketAnswer.TooManyThings;
            var offer = new Offer(++_last, account.Id, buyer.Name, asked, EndOf(asked.Time));
            if (!Settle(client, -(asked.Price * asked.Quantity + tax), [offer], [], null, out _))
                return MarketAnswer.NotEnoughKamas;
        }
        Taxed(buyer.Place, tax);
        await NotifyAsync(client, [], true);
        _log($"character {buyer.Id} offers {asked.Price} for each of {asked.Quantity} of item {asked.Kind}");
        return MarketAnswer.Done;
    }

    /// <summary>Gives back the kamas of an offer, or without a number those of all that nobody has taken in time.</summary>
    private async Task<MarketAnswer> PayBackAsync(WakfuConnection client, long? uid)
    {
        lock (_gate)
        {
            List<Offer> offers = [.. OfThe<Offer>(client).Where(offer => uid is null ? IsOver(offer) : offer.Uid == uid)];
            if (offers.Count == 0)
                return MarketAnswer.UnknownOffer;
            decimal total = offers.Sum(o => (decimal)o.Wanted.Price * o.Left);
            if (total > long.MaxValue || !Settle(client, (long)total,
                [.. offers.Select(o => o with { Open = false, Left = IsOver(o) ? o.Left : 0 })], [], null, out _))
                return MarketAnswer.NotAvailable;
        }
        await NotifyAsync(client, [], true);
        return MarketAnswer.Done;
    }

    private async Task FulfilAsync(WakfuConnection client, MarketFulfilRequest asked)
    {
        Offer? offer = null;
        List<ItemChange> news = [];
        List<OwnedItem> given = [];
        MarketAnswer answer;
        lock (_gate)
        {
            offer = _deals.GetValueOrDefault(asked.Offer) as Offer;
            given = client.Belongings is not { } belongings ? [] :
                [.. asked.Items.DistinctBy(each => each.Uid).Select(each => belongings.Find(each.Uid) is { Bag: > 0 } item && each.Quantity > 0 && each.Quantity <= item.Quantity ? item with { Quantity = each.Quantity } : null).OfType<OwnedItem>()];
            int many = given.Sum(item => item.Quantity);
            answer = client.Account is null || !IsAtBoard(client) ? MarketAnswer.NotAvailable
                : offer is not { Open: true } || IsOver(offer) ? MarketAnswer.UnknownOffer
                : given.Count == 0 || given.Count != asked.Items.Count || offer.Account == client.Account.Id ? MarketAnswer.WrongParameters
                : given.Any(item => item.Locked || !Suits(item, offer.Wanted)) ? MarketAnswer.NotAsWanted
                : many > offer.Left ? MarketAnswer.MoreThanLeft
                : MarketAnswer.Done;
            if (answer == MarketAnswer.Done)
            {
                offer = offer! with { Left = offer.Left - many, Open = offer.Left > many };
                List<Deal> deals = [offer];
                foreach (OwnedItem item in given)
                {
                    long uid = ++_last;
                    deals.Add(new Purchase(uid, offer.Account, offer.Uid, item with { Uid = uid, Owner = 0, Bag = 0, Place = 0 }, item.Quantity, offer.Wanted.Price, Now));
                    deals.Add(new Sale(++_last, client.Account!.Id, item with { Uid = _last, Owner = 0, Bag = 0, Place = 0 }, item.Quantity, offer.Wanted.Price, Now) { Open = false });
                }

                if (!Settle(client, offer.Wanted.Price * many, deals, given, null, out news))
                {
                    answer = MarketAnswer.NotAvailable;
                    offer = null;
                }
            }
        }

        if (answer == MarketAnswer.Done && offer is not null)
        {
            await NotifyAsync(client, news, true);
            int many = given.Sum(item => item.Quantity);
            await Population.TellAsync(Playing(offer.Account).Select(buyer => (buyer,
                (IToClient)new MarketOfferFulfilled(offer.Wanted.Kind, many, offer.Wanted.Price * many))));
        }

        await client.SendAsync(new MarketFulfilResult(answer, offer is { Open: false }));
    }

    internal static bool MatchesScrolls(OwnedItem item, int? regular, int? special) =>
        (regular is null or <= 0 || item.Sublimation == regular)
        && (special is null or <= 0 || item.SpecialSublimation == special);

    private bool Suits(OwnedItem item, MarketOfferRequest wanted) =>
        item.Kind == wanted.Kind && _items.Book?.Items.GetValueOrDefault(item.Kind) is { CanBeTraded: true }
        && (wanted.Sockets.Count == 0 || SocketMatch.Fits(wanted.Sockets, item.Sockets, wanted.SocketsInOrder))
        && MatchesScrolls(item, wanted.Sublimation, wanted.BestSublimation);

    private async Task TakeBoughtAsync(WakfuConnection client, WireReader body)
    {
        long? one = MarketPointer.OneOrAll(body);
        int taken = 0;
        MarketAnswer answer = MarketAnswer.UnknownEntry;
        foreach (Purchase purchase in OfThe<Purchase>(client).Where(each => one is null || each.Uid == one).ToList())
        {
            List<ItemChange> news;
            lock (_gate)
            {
                if (_deals.GetValueOrDefault(purchase.Uid) is not Purchase { Open: true } pending
                    || pending.Account != client.Account?.Id)
                    continue;
                if (!HasRoom(client, purchase.Item, purchase.Quantity))
                {
                    answer = MarketAnswer.BagsFull;
                    continue;
                }

                if (!Settle(client, 0, [pending with { Open = false }], [], pending.Item with { Quantity = pending.Quantity }, out news))
                {
                    answer = MarketAnswer.NotAvailable;
                    continue;
                }
            }

            await NotifyAsync(client, news, false, true);
            taken++;
        }

        await client.SendAsync(new MarketPurchaseTakenResult(taken > 0 ? MarketAnswer.Done : answer, taken));
    }

    /// <summary>What each thing has gone for lately; for those that nobody has bought, the least that somebody asks.</summary>
    private Dictionary<int, IReadOnlyDictionary<int, long>> Averages()
    {
        long since = Now - (long)Lately.TotalMilliseconds;
        Dictionary<(int Item, int Sockets), long> prices = All<Entry>().Where(entry => entry.Open && !IsOver(entry) && entry.Left > 0)
            .GroupBy(entry => (entry.Item.Kind, SocketsOf(entry.Item))).ToDictionary(same => same.Key, same => same.Min(entry => entry.Price));
        foreach (var same in All<Sale>().Where(sale => sale.At >= since && sale.Quantity > 0).GroupBy(sale => (sale.Item.Kind, SocketsOf(sale.Item))))
            prices[same.Key] = WeightedPrice(same);
        return prices.GroupBy(each => each.Key.Item).ToDictionary(item => item.Key, item => (IReadOnlyDictionary<int, long>)item.ToDictionary(each => each.Key.Sockets, each => each.Value));

        static int SocketsOf(OwnedItem item) => Math.Min(item.Sockets.Count, AveragePrices.MostSockets);
    }

    internal static long WeightedPrice(IEnumerable<Sale> sales)
    {
        decimal value = 0, count = 0;
        foreach (var sale in sales.Where(s => s.Quantity > 0 && s.Price > 0))
        {
            value += (decimal)sale.Price * sale.Quantity;
            count += sale.Quantity;
        }
        return count == 0 ? 0 : (long)(value / count);
    }

    private static long SummaryAmount(IEnumerable<decimal> amounts) => (long)Math.Min(long.MaxValue, amounts.Sum());
    private static int SummaryCount(IEnumerable<int> counts) => (int)Math.Min(int.MaxValue, counts.Sum(c => (long)c));

    private async Task SumUpAsync(WakfuConnection client)
    {
        List<Sale> sales = [.. OfThe<Sale>(client)];
        List<Purchase> purchases = [.. OfThe<Purchase>(client)];
        ILookup<bool, Offer> all = OfThe<Offer>(client).ToLookup(IsOver);
        List<Offer> offers = [.. all[true]];
        await client.SendAsync(new MarketSalesSummary(SummaryCount(sales.Select(s => s.Quantity)), SummaryAmount(sales.Select(s => (decimal)s.Price * s.Quantity)),
            OfThe<Entry>(client).Count(entry => !IsOver(entry)), OfThe<Entry>(client).Count(IsOver)));
        await client.SendAsync(new MarketOffersSummary(purchases.Count, SummaryCount(purchases.Select(p => p.Quantity)), all[false].Count(), offers.Count, SummaryAmount(offers.Select(o => (decimal)o.Wanted.Price * o.Left))));
    }

    private Task TellHistoryAsync(WakfuConnection client, MarketHistorySearch search)
    {
        long account = client.Account?.Id ?? 0;
        IEnumerable<MarketEventSheet> all = All<Deal>().Where(deal => deal.Account == account).Select(deal => deal switch
        {
            Sale sale => new MarketEventSheet(sale.Uid, MarketEventSheet.Sold, account, sale.Price * sale.Quantity, sale.Quantity, sale.At, sale.Item.Sheet),
            Purchase purchase => new MarketEventSheet(purchase.Uid, MarketEventSheet.Bought, account, purchase.Price * purchase.Quantity, purchase.Quantity, purchase.At, purchase.Item.Sheet),
            Entry entry when IsOver(entry) && entry.Left > 0 => new MarketEventSheet(entry.Uid, MarketEventSheet.NotSold, account, entry.Price * entry.Left, entry.Left, entry.Expires, entry.Item.Sheet),
            Offer offer when IsOver(offer) && offer.Left > 0 =>
                new MarketEventSheet(offer.Uid, MarketEventSheet.NotBought, account, offer.Wanted.Price * offer.Left, offer.Left, offer.Expires, new ItemSheet(offer.Uid, offer.Wanted.Kind, offer.Left)),
            _ => null,
        }).OfType<MarketEventSheet>();
        long since = search.Since switch
        {
            MarketHistorySearch.OneDay => Now - (long)TimeSpan.FromDays(1).TotalMilliseconds,
            MarketHistorySearch.OneWeek => Now - (long)TimeSpan.FromDays(7).TotalMilliseconds,
            MarketHistorySearch.OneMonth => _clock.GetUtcNow().AddMonths(-1).ToUnixTimeMilliseconds(),
            MarketHistorySearch.SixMonths => _clock.GetUtcNow().AddMonths(-6).ToUnixTimeMilliseconds(),
            _ => _clock.GetUtcNow().AddYears(-1).ToUnixTimeMilliseconds(),
        };
        List<MarketEventSheet> found = [.. all.Where(each =>
            each.At >= since && (search.What is not { } what || each.What == what)
            && (search.MinPrice < 0 || each.Total >= search.MinPrice) && (search.MaxPrice < 0 || each.Total <= search.MaxPrice)
            && (search.Name.Length == 0 || Names?.Matches(each.Item.Kind, search.Language, search.Name, whole: false) == true)).OrderByDescending(e => e.At).ThenByDescending(e => e.Uid).Take(1000)];
        (int total, List<MarketEventSheet> part) = Sort(found, search.Page, Events, each => search.Page.Order switch
        {
            MarketOrder.Name => Names?.Of(each.Item.Kind, LanguageOf(client)) ?? "",
            MarketOrder.Price => each.Total,
            MarketOrder.Quantity => each.Quantity,
            _ => each.At,
        });
        return client.SendAsync(new MarketHistory(search.Page.First, total, Now, part));
    }
}
