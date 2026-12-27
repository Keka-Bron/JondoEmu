using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What has come of something asked of the market, by the client's numbers.</summary>
public enum MarketAnswer : byte
{
    Done = 0,
    NotAvailable = 5,
    WrongParameters = 6,
    NotEnoughKamas = 10,
    TooManyThings = 11,
    NotInTheBags = 12,
    UnknownItem = 14,
    ItemOfItsOwner = 15,
    NotSoMany = 16,
    BagsFull = 18,
    NotAsWanted = 20,
    UnknownEntry = 21,
    UnknownOffer = 23,
    MoreThanLeft = 24,
}

/// <summary>For how long something is offered, and the share of the tax that is paid for it.</summary>
public enum MarketTime : byte
{
    SevenDays = 0,
    FourteenDays = 1,
    TwentyEightDays = 2,
}

/// <summary>What a search is for; the answer goes back with the same.</summary>
public enum MarketSearchFor : byte
{
    Entries = 1,
    LikeTheOneToSell = 2,
    Offers = 3,
    OffersForTheOneToSell = 4,
}

public enum MarketOrder : byte
{
    Number = 0,
    Kind = 1,
    Name = 2,
    Price = 3,
    Quantity = 4,
    Sockets = 5,
    Expiry = 6,
    Level = 7,
}

/// <summary>A part of a longer list.</summary>
public sealed record MarketPage(int First, MarketOrder Order, bool Ascending, int Parameter)
{
    public static MarketPage Read(WireReader body) => new(body.Int(), (MarketOrder)body.Byte(), body.Bool(), body.Byte());
}

/// <summary>Everything the player asks of what it looks for; what it does not ask is null or empty.</summary>
public sealed record MarketSearch(MarketPage Page)
{
    public IReadOnlyList<int> Types { get; init; } = [];
    public string? Name { get; init; }
    public bool WholeName { get; init; }

    /// <summary>In which the name is, by the client's number.</summary>
    public int Language { get; init; }
    public int? MinLevel { get; init; }
    public int? MaxLevel { get; init; }

    /// <summary>Only the cheapest of each kind, or the one that pays best.</summary>
    public bool OnlyBest { get; init; }
    public long? MinPrice { get; init; }
    public long? MaxPrice { get; init; }

    /// <summary>Only what the character can wear.</summary>
    public bool OnlyMine { get; init; }
    public int? MinQuantity { get; init; }
    public int? MaxQuantity { get; init; }
    public IReadOnlyList<int> Rarities { get; init; } = [];

    /// <summary>The sockets it has to have, by the numbers of <see cref="WantedSocket"/>.</summary>
    public IReadOnlyList<int> Sockets { get; init; } = [];
    public bool SocketsInOrder { get; init; }
    public int? Sublimation { get; init; }
    public int? BestSublimation { get; init; }
    public IReadOnlyList<int> Kinds { get; init; } = [];

    /// <summary>Between which numbers each characteristic has to be.</summary>
    public IReadOnlyDictionary<int, (int Min, int Max)> Characteristics { get; init; } = new Dictionary<int, (int, int)>();

    public static MarketSearch Read(WireReader body, bool ofOffers)
    {
        MarketPage page = MarketPage.Read(body);
        int has = (ushort)body.Short();
        bool Has(int bit) => (has & 1 << bit) != 0;
        T[] Many<T>(int count, Func<T> one) => [.. Enumerable.Range(0, count).Select(_ => one())];
        var search = new MarketSearch(page);
        if (Has(0))
            search = search with { Types = Many(body.Short(), () => (int)body.Short()) };
        if (Has(1))
            search = search with { Name = body.ShortText(), WholeName = body.Bool(), Language = body.Byte() };
        if (Has(2))
            search = search with { MinLevel = body.Short() };
        if (Has(3))
            search = search with { MaxLevel = body.Short() };
        search = search with { OnlyBest = Has(4) };
        if (Has(5))
            search = search with { MinPrice = body.Long() };
        if (Has(6))
            search = search with { MaxPrice = body.Long() };
        search = search with { OnlyMine = Has(7) };
        if (Has(8))
            search = search with { MinQuantity = body.Int() };
        if (Has(9))
            search = search with { MaxQuantity = body.Int() };
        if (Has(10))
            search = search with { Rarities = Many(body.Byte(), () => (int)body.Byte()) };
        if (Has(11))
            search = search with { Sockets = Many(body.Byte(), () => (int)body.Byte()), SocketsInOrder = body.Bool() };
        if (Has(12))
            search = search with { Sublimation = body.Int() };
        if (Has(13))
            search = search with { BestSublimation = body.Int() };
        if (Has(14))
            search = search with { Kinds = ofOffers ? Many(body.Short(), body.Int) : [body.Int()] };
        if (Has(15) && !ofOffers)
            search = search with { Characteristics = Many(body.Byte(), () => (Which: (int)body.Short(), Min: body.Int(), Max: body.Int())).DistinctBy(each => each.Which).ToDictionary(each => each.Which, each => (each.Min, each.Max)) };
        return search;
    }
}

/// <summary>What an offer to buy says of each socket: a colour as items have it, or one of these.</summary>
public static class WantedSocket
{
    public const int None = 0, Some = 5, Anything = 6;
}

/// <summary>The history of an account in the market.</summary>
public sealed record MarketHistorySearch(MarketPage Page, string Name, int Language, int? What, long MinPrice, long MaxPrice, int Since)
{
    public const int OneDay = 0, OneWeek = 1, OneMonth = 2, SixMonths = 3, All = 4;

    public static MarketHistorySearch Read(WireReader body)
    {
        MarketPage page = MarketPage.Read(body);
        string name = body.ShortText();
        int language = body.Byte(), what = body.Byte();
        return new(page, name, language, what == byte.MaxValue ? null : what, body.Long(), body.Long(), body.Byte());
    }
}

/// <summary>Puts something for sale.</summary>
public sealed record MarketSellRequest(long Uid, int Quantity, long Price, MarketTime Time)
{
    public static MarketSellRequest Read(WireReader body) => new(body.Long(), body.Int(), body.Long(), (MarketTime)body.Byte());
}

/// <summary>Offers to buy something from whoever has it.</summary>
public sealed record MarketOfferRequest(int Kind, long Price, int Quantity, MarketTime Time, int Level, IReadOnlyList<int> Sockets, bool SocketsInOrder, int Sublimation, int BestSublimation)
{
    public static MarketOfferRequest Read(WireReader body) =>
        new(body.Int(), body.Long(), body.Int(), (MarketTime)body.Byte(), body.Short(),
            [.. Enumerable.Range(0, Math.Max(0, (int)(sbyte)body.Byte())).Select(_ => (int)body.Byte())], body.Bool(), body.Int(), body.Int());
}

/// <summary>Gives somebody what it has offered to buy, from several places of the bags.</summary>
public sealed record MarketFulfilRequest(long Offer, IReadOnlyList<(long Uid, int Quantity)> Items)
{
    public static MarketFulfilRequest Read(WireReader body)
    {
        long offer = body.Long();
        return new(offer, [.. Enumerable.Range(0, body.Short()).Select(_ =>
        {
            body.Long();                                 // the bag or the offer, which is known
            return (body.Long(), body.Int());
        })]);
    }
}

/// <summary>Something of the market the player points at with the whole of it; only its number counts. Null is all of them.</summary>
public static class MarketPointer
{
    public static long NumberOf(byte[] body) => new ProtoReader(body).Number(1) ?? 0;

    public static long? OneOrAll(WireReader body) => body.Bool() ? null : NumberOf(body.Block());
}

/// <summary>Buys some of what is for sale.</summary>
public sealed record MarketBuyRequest(long Entry, int Quantity)
{
    public static MarketBuyRequest Read(WireReader body) => new(MarketPointer.NumberOf(body.Raw(body.Short())), body.Int());
}

public sealed record MarketEntrySheet(long Uid, ItemSheet Item, long SellerAccount, string Seller, int AtFirst, int Left, long Price, MarketTime Time, long Expires)
{
    internal ProtoWriter Pack() => new ProtoWriter().Number(1, Uid).Message(2, Item.Pack())
        .Message(3, new ProtoWriter().Number(1, SellerAccount).Text(2, Seller))
        .Number(5, AtFirst).Number(6, Left).Number(7, Price).Number(8, (int)Time).Number(9, Expires);
}

public sealed record MarketOfferSheet(long Uid, int Kind, long BuyerAccount, string Buyer, long Price, int Quantity, MarketTime Time, long Expires)
{
    /// <summary>0 is any.</summary>
    public int Level { get; init; }
    public IReadOnlyList<int> Sockets { get; init; } = [];
    public bool SocketsInOrder { get; init; }
    public int Sublimation { get; init; }
    public int BestSublimation { get; init; }

    internal ProtoWriter Pack()
    {
        ProtoWriter offer = new ProtoWriter().Number(1, Uid).Number(2, Kind).Number(3, BuyerAccount).Text(4, Buyer)
            .Number(7, Price).Number(8, Quantity).Number(9, (int)Time).Number(10, Expires);
        if (Level > 0)
            offer.Number(11, Level);
        foreach (int socket in Sockets)
            offer.Number(12, socket);
        offer.Flag(13, SocketsInOrder);
        if (Sublimation > 0)
            offer.Number(14, Sublimation);
        if (BestSublimation > 0)
            offer.Number(15, BestSublimation);
        return offer;
    }
}

public sealed record MarketSaleSheet(long Uid, ItemSheet Item, int Quantity, long Price, long At)
{
    internal ProtoWriter Pack() => new ProtoWriter().Number(1, Uid).Message(2, Item.Pack()).Number(3, Quantity).Number(5, Price).Number(6, At);
}

public sealed record MarketPurchaseSheet(long Uid, long Offer, ItemSheet Item, int Quantity, long Price, long At)
{
    internal ProtoWriter Pack() =>
        new ProtoWriter().Number(1, Uid).Number(2, Offer).Message(3, Item.Pack()).Number(4, Quantity).Number(5, Price).Number(6, At);
}

public sealed record MarketEventSheet(long Uid, int What, long Account, long Total, int Quantity, long At, ItemSheet Item)
{
    public const int NotSold = 0, Sold = 1, NotBought = 2, Bought = 3;

    internal ProtoWriter Pack() => new ProtoWriter().Number(1, Uid).Number(2, What).Number(3, Account).Number(4, Total)
        .Number(5, Quantity).Number(6, At).Message(7, Item.Pack());
}

/// <summary>A part of a list of the market.</summary>
/// <param name="Now">The time of the server, in milliseconds; null for the lists that do not say it.</param>
public abstract record MarketList(int First, int Total, long? Now) : IToClient
{
    protected abstract IReadOnlyList<ProtoWriter> Rows { get; }

    public virtual void Write(WireWriter writer)
    {
        IReadOnlyList<ProtoWriter> rows = Rows;
        ProtoWriter list = new ProtoWriter().Message(1, new ProtoWriter().Number(1, First).Number(2, rows.Count).Number(3, Total));
        foreach (ProtoWriter row in rows)
            list.Message(2, row);
        if (Now is { } now)
            list.Number(3, now);
        writer.Byte((byte)MarketAnswer.Done).Block(list.ToArray());
    }
}

public abstract record MarketEntries(int First, int Total, long Time, IReadOnlyList<MarketEntrySheet> Entries) : MarketList(First, Total, Time)
{
    protected override IReadOnlyList<ProtoWriter> Rows => [.. Entries.Select(entry => entry.Pack())];
}

public abstract record MarketOffers(int First, int Total, long Time, IReadOnlyList<MarketOfferSheet> Offers) : MarketList(First, Total, Time)
{
    protected override IReadOnlyList<ProtoWriter> Rows => [.. Offers.Select(offer => offer.Pack())];
}

public sealed record MarketEntriesFound(int First, int Total, long Time, IReadOnlyList<MarketEntrySheet> Entries, MarketSearchFor For) : MarketEntries(First, Total, Time, Entries)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Byte((byte)For);
    }
}

public sealed record MarketOffersFound(int First, int Total, long Time, IReadOnlyList<MarketOfferSheet> Offers, MarketSearchFor For) : MarketOffers(First, Total, Time, Offers)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Byte((byte)For);
    }
}

public sealed record MarketOwnEntries(int First, int Total, long Time, IReadOnlyList<MarketEntrySheet> Entries) : MarketEntries(First, Total, Time, Entries);

public sealed record MarketExpiredEntries(int First, int Total, long Time, IReadOnlyList<MarketEntrySheet> Entries) : MarketEntries(First, Total, Time, Entries);

public sealed record MarketOwnOffers(int First, int Total, long Time, IReadOnlyList<MarketOfferSheet> Offers) : MarketOffers(First, Total, Time, Offers);

public sealed record MarketExpiredOffers(int First, int Total, long Time, IReadOnlyList<MarketOfferSheet> Offers) : MarketOffers(First, Total, Time, Offers);

public sealed record MarketSales(int First, int Total, IReadOnlyList<MarketSaleSheet> Sales) : MarketList(First, Total, null)
{
    protected override IReadOnlyList<ProtoWriter> Rows => [.. Sales.Select(sale => sale.Pack())];
}

public sealed record MarketPurchases(int First, int Total, IReadOnlyList<MarketPurchaseSheet> Purchases) : MarketList(First, Total, null)
{
    protected override IReadOnlyList<ProtoWriter> Rows => [.. Purchases.Select(purchase => purchase.Pack())];
}

public sealed record MarketHistory(int First, int Total, long Time, IReadOnlyList<MarketEventSheet> Events) : MarketList(First, Total, Time)
{
    protected override IReadOnlyList<ProtoWriter> Rows => [.. Events.Select(each => each.Pack())];
}

/// <summary>What is waiting for a seller: its kamas, and what nobody has bought.</summary>
public sealed record MarketSalesSummary(int Sold, long Kamas, int OnSale, int Expired) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte((byte)MarketAnswer.Done).Int(Sold).Long(Kamas).Int(OnSale).Int(Expired);
}

/// <summary>What is waiting for whoever has offered to buy: the things, and the kamas nobody has wanted.</summary>
public sealed record MarketOffersSummary(int Purchases, int Items, int Open, int Expired, long Kamas) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte((byte)MarketAnswer.Done).Int(Purchases).Int(Items).Int(Open).Int(Expired).Long(Kamas);
}

/// <summary>What has come of one request; what goes with it is only there when it is done.</summary>
public abstract record MarketResult(MarketAnswer Answer) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte((byte)Answer);
        if (Answer == MarketAnswer.Done)
            WriteMore(writer);
    }

    protected virtual void WriteMore(WireWriter writer)
    {
    }
}

public sealed record MarketSellResult(MarketAnswer Answer) : MarketResult(Answer);

public sealed record MarketOfferResult(MarketAnswer Answer) : MarketResult(Answer);

public sealed record MarketOfferCancelResult(MarketAnswer Answer) : MarketResult(Answer);

public sealed record MarketEntryRemoveResult(MarketAnswer Answer) : MarketResult(Answer);

public sealed record MarketOffersKamasResult(MarketAnswer Answer) : MarketResult(Answer);

public sealed record MarketSalesKamasResult(MarketAnswer Answer, long Kamas) : MarketResult(Answer)
{
    protected override void WriteMore(WireWriter writer) => writer.Long(Kamas);
}

/// <param name="Over">Nothing is left of it.</param>
public sealed record MarketBuyResult(MarketAnswer Answer, bool Over) : MarketResult(Answer)
{
    protected override void WriteMore(WireWriter writer) => writer.Bool(Over);
}

/// <param name="Over">Nothing more is wanted.</param>
public sealed record MarketFulfilResult(MarketAnswer Answer, bool Over) : MarketResult(Answer)
{
    protected override void WriteMore(WireWriter writer) => writer.Bool(Over);
}

public sealed record MarketExpiredEntryResult(MarketAnswer Answer, int Count) : MarketResult(Answer)
{
    protected override void WriteMore(WireWriter writer) => writer.Int(Count);
}

public sealed record MarketPurchaseTakenResult(MarketAnswer Answer, int Count) : MarketResult(Answer)
{
    protected override void WriteMore(WireWriter writer) => writer.Int(Count);
}

/// <summary>News for a seller: somebody has bought.</summary>
public sealed record MarketItemSold(ItemSheet Item, int Quantity, long Kamas) : IToClient
{
    public void Write(WireWriter writer)
    {
        var item = new WireWriter();
        Item.Write(item);
        writer.Block(item.ToArray()).Int(Quantity).Long(Kamas);
    }
}

public sealed record MarketOfferFulfilled(int Kind, int Quantity, long Kamas) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Kind).Int(Quantity).Long(Kamas);
}

/// <summary>What has been sold while the player was away.</summary>
public sealed record MarketSoldMeanwhile(int Count, long Kamas) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Count).Long(Kamas);
}

public sealed record MarketFulfilledMeanwhile(int Count) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Count);
}
