using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Trade;

public sealed partial class MarketHandler
{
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
            if (sell is null && listings < 4 && held is { Quantity: > 1 } && offers.Count(e => e.Account >= SimulatedAccounts.First) < 3)
                sell = new(held.Uid, Math.Min(held.Quantity - 1, dice.Next(3, 11)), price, MarketTime.SevenDays);
            if (held is null && cheapest is { Price: > 0 } && cheapest.Price <= Math.Min(price, budget)
                && bag.KindOf(cheapest.Item) is { CanBeTraded: true })
                buy = new(cheapest.Uid, (int)Math.Min(Math.Min(cheapest.Left, 5), budget / cheapest.Price));
        }
        if (buy != null && (sell == null || dice.Next(2) == 0))
        {
            await BuyAsync(bot, buy);
            return true;
        }
        return sell != null && await SellAsync(bot, sell) == MarketAnswer.Done;
    }
}
