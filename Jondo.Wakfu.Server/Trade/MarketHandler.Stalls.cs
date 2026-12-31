using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Trade;

/// <summary>
/// The stalls: many goods that the server keeps on sale while its simulated players trade. Nobody is behind them. What is paid there goes to nobody, and they buy
/// nothing, so that no kamas come out of them. Whatever a person sells is taken off them at once and stays off while it is for sale.
/// </summary>
public sealed partial class MarketHandler
{
    /// <summary>Whose they are: a range of its own among the accounts of the simulated players, that nobody ever comes in with.</summary>
    internal const long FirstStall = SimulatedAccounts.First + 5000;
    private const int Stalls = 12;

    internal static bool IsStall(long account) => account is >= FirstStall and < FirstStall + Stalls;

    /// <summary>Ours: how often they are looked after, how likely an empty place is to be filled each time, and how long something stays before it makes room for something else.</summary>
    private static readonly TimeSpan _tending = TimeSpan.FromMinutes(1);
    private const int OneIn = 8, FewestHours = 36, MostHours = 7 * 24;

    internal IReadOnlyList<Shelf> Shelves { get; private set; } = [];

    /// <summary>The materials that the merchants see to are not on the stalls, and the most these pay for one counts as what the game gives for it.</summary>
    internal void UseGoods(ItemBook book, IReadOnlyCollection<Recipe> recipes, IReadOnlySet<int> found, IReadOnlyDictionary<int, double> paid)
    {
        Dictionary<int, double> all = new(paid);
        foreach (var (kind, anchor) in Staples)
            all[kind] = Math.Max(all.GetValueOrDefault(kind), 3 * anchor);
        Shelves = StallGoods.Of(book, recipes, found, all, Staples.Select(each => each.Kind).ToHashSet());
    }

    private readonly Random _lots = new();
    private readonly string[] _keepers = [.. Enumerable.Range(0, Stalls).Select(which => CharacterNames.MakeUp(new Random(7919 * (which + 1))))];
    private bool _stocked;
    private DateTimeOffset _tendAt;

    /// <summary>Puts on the stalls what is missing, or takes all of it away when the operator does not want them.</summary>
    internal void TendStalls(bool wanted)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        if (now < _tendAt && wanted == _stocked || Shelves.Count == 0)
            return;
        _tendAt = now + _tending;
        lock (_gate)
        {
            List<Entry> mine = [.. _deals.Values.OfType<Entry>().Where(entry => IsStall(entry.Account) && entry.Open)];
            HashSet<int> ofPeople = [.. _deals.Values.OfType<Entry>().Where(entry => entry.Account < SimulatedAccounts.First && entry.Open && !IsOver(entry)).Select(entry => entry.Item.Kind)];
            HashSet<int> known = [.. Shelves.SelectMany(shelf => shelf.Goods).Select(good => good.Kind.Id)];
            List<Entry> gone = [.. mine.Where(entry => !wanted || IsOver(entry) || entry.Left <= 0 || ofPeople.Contains(entry.Item.Kind) || !known.Contains(entry.Item.Kind))];
            TakeOff(gone);
            bool first = wanted && !_stocked && mine.Count == gone.Count;
            _stocked = wanted;
            if (!wanted)
                return;
            HashSet<int> there = [.. mine.Except(gone).Select(entry => entry.Item.Kind)];
            List<Entry> news = [];
            foreach (Shelf shelf in Shelves)
            {
                List<Good> left = [.. shelf.Goods.Where(good => !there.Contains(good.Kind.Id) && !ofPeople.Contains(good.Kind.Id))];
                for (int missing = shelf.Places - shelf.Goods.Count(good => there.Contains(good.Kind.Id)); missing > 0 && left.Count > 0; missing--)
                    if (first || _lots.Next(OneIn) == 0)
                    {
                        Good good = Drawn(left);
                        left.Remove(good);
                        there.Add(good.Kind.Id);
                        news.Add(OnSale(good, now));
                    }
            }

            if (news.Count == 0)
                return;
            _store.Save(news);
            foreach (Entry entry in news)
                _deals[entry.Uid] = entry;
            if (first)
                _log($"the stalls of the market have {news.Count} things on sale");
        }
    }

    /// <summary>A person sells something: the stalls leave it to it.</summary>
    private void LeaveTo(int kind)
    {
        lock (_gate)
            TakeOff([.. _deals.Values.OfType<Entry>().Where(entry => IsStall(entry.Account) && entry.Open && entry.Item.Kind == kind)]);
    }

    private void TakeOff(IReadOnlyList<Entry> gone)
    {
        if (gone.Count == 0)
            return;
        _store.Forget([.. gone.Select(entry => entry.Uid)]);
        foreach (Entry entry in gone)
            _deals.Remove(entry.Uid);
    }

    /// <summary>One of some goods, the rarer ones less often.</summary>
    private Good Drawn(List<Good> goods)
    {
        int lot = _lots.Next(goods.Sum(good => StallGoods.LikelinessOf(good.Kind)));
        return goods.Find(good => (lot -= StallGoods.LikelinessOf(good.Kind)) < 0) ?? goods[^1];
    }

    private Entry OnSale(Good good, DateTimeOffset now)
    {
        long uid = ++_last;
        int keeper = _lots.Next(Stalls), quantity = _lots.Next(good.Fewest, good.Most + 1);
        long price = good.Price + good.Price * _lots.Next(0, 21) / 100;
        Element[] elements = [.. ItemEffects.Four];
        _lots.Shuffle(elements);
        int Marks(int action) => _items.Effects is { } effects ? elements.Take(effects.ElementsOf(good.Kind, action)).Sum(element => 1 << (int)element) : 0;
        var item = new OwnedItem(uid, 0, good.Kind.Id)
        {
            Quantity = quantity, Damage = Marks(Bonuses.SomeMastery), Resistance = Marks(Bonuses.SomeResistance),
            Sockets = good.Kind.MostSockets == 0 ? [] : [.. Enumerable.Range(0, SocketRolls.Count(good.Kind, _lots)).Select(_ => new Socket(SocketRolls.Colour(_lots)))],
        };
        return new Entry(uid, FirstStall + keeper, _keepers[keeper], item, quantity, price, MarketTime.SevenDays, (now + TimeSpan.FromHours(_lots.Next(FewestHours, MostHours))).ToUnixTimeMilliseconds());
    }
}
