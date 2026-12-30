using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Trade;

public sealed partial class MarketHandler
{
    /// <summary>Ours: how long something is for sale before a simulated player may buy it: whatever goes cheap is for people first.</summary>
    private static readonly TimeSpan ForPeople = TimeSpan.FromDays(1);

    /// <summary>Whether something for sale is of a person and has been there long enough for any other to buy it.</summary>
    internal static bool MayBuy(Entry entry, long now) =>
        entry.Account < SimulatedAccounts.First && now - (entry.Expires - LengthOf(entry.Time)) >= ForPeople.TotalMilliseconds;

    // Common materials only. These anchors are local economic policy, not official quotes.
    internal static readonly (int Kind, int Anchor)[] Staples =
        [(1723, 5), (2246, 12), (2254, 9), (4441, 7), (6254, 5), (8063, 4), (11528, 12), (4278, 4)];

    internal static long Quote(int anchor, IEnumerable<long> trades, long? competitor, int supply, int caution)
    {
        // A single overpriced listing must never set a bot's willingness to pay.
        var history = trades.Order().ToArray();
        long fair = history.Length == 0 ? anchor : Math.Clamp(history[history.Length / 2], Math.Max(1, anchor / 2), 3L * anchor);
        long price = fair * (100 + (caution - 50) / 5 + (supply == 0 ? 10 : -Math.Min(15, supply * 3))) / 100;
        if (competitor is > 0)
            price = (3 * price + Math.Clamp(competitor.Value, fair / 2, 2 * fair)) / 4;
        return Math.Clamp(price, Math.Max(1, anchor / 2), anchor * 3L);
    }

    // One small delivery per merchant every ten minutes. The cost and listing
    // are committed together, with no free goods, sales records or extra kamas.
    internal static bool CanOrder(long now, long account, int kind, IEnumerable<Entry> entries)
    {
        int listed = 0;
        foreach (var e in entries)
        {
            if (e.Account == account && e.OrderedAt != 0 && now - e.OrderedAt < 600_000) return false;
            if (!e.Open || e.Left == 0 || e.Expires <= now) continue;
            if (e.Item.Kind == kind || (e.Account == account && ++listed >= 4)) return false;
        }
        return true;
    }

    internal async Task<bool> OrderAsync(WakfuConnection bot, int kind, long quote)
    {
        if (bot is not { IsSimulated: true, InWorld: true, Changes: false, Account: { Id: var account },
            Character: { } seller, Belongings: { } bag } || !CitizenProfile.Merchant(account) || !IsAtBoard(bot)
            || Staples.FirstOrDefault(e => e.Kind == kind).Anchor is not (> 0 and var anchor)
            || bag.KindOf(new OwnedItem(0, 0, kind)) is not { CanBeTraded: true }) return false;
        const int quantity = 6;
        const MarketTime term = MarketTime.SevenDays;
        long cost = Math.Max(1, anchor / 2);
        long price = Math.Clamp(quote, cost + 1, 3 * anchor);
        long tax = TaxOf(bot, price, quantity, term);
        List<ItemChange> news;
        lock (_gate)
        {
            long now = Now;
            if (!CanOrder(now, account, kind, _deals.Values.OfType<Entry>()) ||
                _items.Kamas(account) < 20 + cost * quantity + tax) return false;
            long uid = ++_last;
            var lot = new Entry(uid, account, seller.Name, new OwnedItem(uid, 0, kind) { Quantity = quantity },
                quantity, price, term, EndOf(term)) { OrderedAt = now };
            if (!Settle(bot, -cost * quantity - tax, [lot], [], null, out news)) return false;
        }
        Taxed(seller.Place, tax);
        await NotifyAsync(bot, news, true);
        return true;
    }

    internal async Task<bool> TradeAsync(WakfuConnection bot, Random dice)
    {
        if (bot is not { IsSimulated: true, InWorld: true, Changes: false, Account: { Id: var account }, Belongings: { } bag }
            || account < SimulatedAccounts.First || !IsAtBoard(bot))
            return false;
        if (OfThe<Sale>(bot).Any())
            await CollectAsync(bot);
        if (OfThe<Entry>(bot).FirstOrDefault(IsOver) is { } expired)
            await GiveBackAsync(bot, expired.Uid);

        long since = Now - (long)Lately.TotalMilliseconds;
        var active = All<Entry>().Where(e => e.Open && e.Left > 0 && !IsOver(e)).ToLookup(e => e.Item.Kind);
        var sales = All<Sale>().Where(s => s.At >= since).ToLookup(s => s.Item.Kind);
        var profile = CitizenProfile.For(account);
        long purse = _items.Kamas(account);
        // Keep a reserve, never cross another bot, and buy only goods missing from inventory.
        var budget = Math.Min(120, purse / 10);
        var stock = bag.Bags.SelectMany(b => bag.In(b.Uid)).Where(i => !i.Locked && bag.KindOf(i) is { CanBeTraded: true }).ToLookup(i => i.Kind);
        (int Kind, long Price)? missing = null;
        MarketBuyRequest? buy = null;
        MarketSellRequest? sell = null;
        int listings = OfThe<Entry>(bot).Count();
        foreach (var (kind, anchor) in Staples.OrderBy(s => active[s.Kind].Count()).ThenBy(_ => dice.Next()))
        {
            var offers = active[kind];
            if (offers.Any(e => e.Account == account)) continue;
            var cheapest = offers.Where(e => e.Account < SimulatedAccounts.First).MinBy(e => e.Price);
            long price = Quote(anchor, sales[kind].OrderByDescending(s => s.At).Take(31).Select(s => s.Price),
                cheapest?.Price, offers.Count(), profile.Caution);
            var held = stock[kind].MaxBy(i => i.Quantity);
            if (!offers.Any() && held is not { Quantity: > 1 }) missing ??= (kind, price);
            if (sell is null && listings < 4 && held is { Quantity: > 1 } && offers.Count(e => e.Account >= SimulatedAccounts.First) < 3)
                sell = new(held.Uid, Math.Min(held.Quantity - 1, dice.Next(3, 11)), price, MarketTime.SevenDays);
            var wanted = held is null ? offers.Where(e => MayBuy(e, Now)).MinBy(e => e.Price) : null;
            if (wanted is { Price: > 0 } && wanted.Price <= Math.Min(price, budget) && bag.KindOf(wanted.Item) is { CanBeTraded: true })
                buy = new(wanted.Uid, (int)Math.Min(Math.Min(wanted.Left, 5), budget / wanted.Price));
        }
        if (buy != null && (sell == null || dice.Next(2) == 0))
        {
            await BuyAsync(bot, buy);
            return true;
        }
        if (sell != null) return await SellAsync(bot, sell) == MarketAnswer.Done;
        return missing is { } gap && listings < 4 && await OrderAsync(bot, gap.Kind, gap.Price);
    }
}
