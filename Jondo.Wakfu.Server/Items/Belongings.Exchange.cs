using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Items;

internal sealed record ExchangeOffer(Belongings Bags, long Account, long Kamas, IReadOnlyDictionary<long, int> Items);

public sealed partial class Belongings
{
    private readonly bool _preview;

    // Run the same stacking and special-bag placement as Add, without persisting
    // either player's changes until both complete inventories are known to fit.
    private Belongings(Belongings source)
    {
        (Owner, _store, _book, _shared) = (source.Owner, source._store, source._book, source._shared);
        _items = new(source._items);
        _preview = true;
    }

    internal static bool Exchange(ExchangeOffer first, ExchangeOffer second, out List<ItemChange> one, out List<ItemChange> two)
    {
        one = [];
        two = [];
        var a = new Belongings(first.Bags);
        var b = new Belongings(second.Bags);
        if (a.Owner == b.Owner || a._store != b._store || first.Account == second.Account)
            return false;

        // Both outgoing stacks leave first. A full backpack can trade its last slot.
        List<OwnedItem> fromA = [], fromB = [];
        if (!a.OfferItems(first.Items, fromA, one) || !b.OfferItems(second.Items, fromB, two)
            || !a.Receive(fromB, one) || !b.Receive(fromA, two))
            return false;
        List<OwnedItem> before = [], after = [];
        a.ChangesSince(first.Bags, before, after);
        b.ChangesSince(second.Bags, before, after);
        if (!a._store.Exchange(first.Account, second.Account, first.Kamas, second.Kamas, before, after))
            return false;
        a.ApplyTo(first.Bags);
        b.ApplyTo(second.Bags);
        return true;
    }

    internal bool Settle(Trade.IWakfuDeals market, long account, long amount, IReadOnlyList<Trade.Deal> expected,
        IReadOnlyList<Trade.Deal> changes, IReadOnlyList<OwnedItem> outgoing, OwnedItem? incoming, out List<ItemChange> news)
    {
        news = [];
        var preview = new Belongings(this);
        foreach (var stack in outgoing)
        {
            if (preview.Find(stack.Uid) is not { Locked: false, Bag: > 0 } item || stack.Quantity <= 0
                || stack.Quantity > item.Quantity || item with { Quantity = stack.Quantity } != stack
                || KindOf(item) is not { CanBeTraded: true } || ForQuests(item.Kind) != null)
                return false;
            news.AddRange(preview.Remove(stack.Uid, stack.Quantity));
        }
        if (incoming != null && (incoming.Quantity <= 0 ||
            !preview.Receive([incoming with { Uid = _store.NextUid(), Locked = false }], news)))
            return false;
        List<OwnedItem> before = [], after = [];
        preview.ChangesSince(this, before, after);
        if (!market.Settle(account, amount, before, after, expected, changes))
            return false;
        preview.ApplyTo(this);
        return true;
    }

    private bool OfferItems(IReadOnlyDictionary<long, int> items, List<OwnedItem> sent, List<ItemChange> news)
    {
        foreach (var (uid, quantity) in items)
        {
            if (Find(uid) is not { Bag: > 0, Locked: false } item || quantity <= 0 || quantity > item.Quantity
                || KindOf(item) is not { CanBeTraded: true } || ForQuests(item.Kind) != null)
                return false;
            news.AddRange(Remove(uid, quantity));
            sent.Add(item with { Uid = quantity == item.Quantity ? uid : _store.NextUid(), Quantity = quantity, Locked = false });
        }
        return true;
    }

    private bool Receive(IEnumerable<OwnedItem> incoming, List<ItemChange> news)
    {
        foreach (var item in incoming)
        {
            if (ForQuests(item.Kind) != null)
                return false;
            news.AddRange(Add(item.Kind, item.Quantity, out int left, item with { Owner = Owner }));
            if (left != 0)
                return false;
        }
        return true;
    }

    private void ChangesSince(Belongings source, List<OwnedItem> before, List<OwnedItem> after)
    {
        foreach (long uid in _changed.Union(_gone))
        {
            if (source.Find(uid) is { } old)
                before.Add(old);
            if (Find(uid) is { } now)
                after.Add(now);
        }
    }

    private void ApplyTo(Belongings target)
    {
        foreach (long uid in _gone)
            target._items.Remove(uid);
        foreach (long uid in _changed)
            if (_items.TryGetValue(uid, out var item))
                target._items[uid] = item;
    }
}
