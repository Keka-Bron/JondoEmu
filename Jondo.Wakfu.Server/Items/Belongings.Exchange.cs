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
        using var turn = source._turn.EnterScope();
        _items = new(source._items);
        _preview = true;
    }

    /// <summary>The order in which two of them are taken, always the same, so that two players who change things at once do not wait for each other for ever.</summary>
    private static (Belongings First, Belongings Then) InTurn(Belongings one, Belongings other) => one.Owner <= other.Owner ? (one, other) : (other, one);

    /// <summary>Changes the things of two characters of a player at once: either all of it is kept, or nothing has changed.</summary>
    /// <param name="how">Does it with the two of them, and says whether it can be.</param>
    private static bool Together(Belongings one, Belongings other, Func<Belongings, Belongings, bool> how)
    {
        (Belongings low, Belongings high) = InTurn(one, other);
        using var turn = low._turn.EnterScope();
        using var turnOfOther = high._turn.EnterScope();
        var (first, second) = (new Belongings(one), new Belongings(other));
        if (!how(first, second))
            return false;
        List<OwnedItem> before = [], after = [];
        first.ChangesSince(one, before, after);
        second.ChangesSince(other, before, after);
        if (!one._store.Replace(before, after))
            return false;
        first.ApplyTo(one);
        second.ApplyTo(other);
        return true;
    }

    /// <summary>Hands things of the bags to another character of the same player: with those alike, or wherever there is room.</summary>
    /// <param name="into">The bag they should go to, if they have room there.</param>
    /// <returns>What changes for the one and for the other; what cannot go stays.</returns>
    public (IReadOnlyList<ItemChange> Gone, IReadOnlyList<ItemChange> Come) Hand(Belongings other, IEnumerable<long> uids, long into)
    {
        List<ItemChange> gone = [], come = [];
        if (!IsAnother(other))
            return (gone, come);
        bool done = Together(this, other, (own, its) =>
        {
            foreach (long uid in uids.Distinct())
            {
                if (own.Find(uid) is not { Bag: > 0, Locked: false } item || !own.MayGoTo(its, item))
                    continue;
                if (its.Find(into) is { Bag: OwnedItem.IsBag } wanted && its.Fits(wanted, item.Kind) && its.FreePlace(wanted) is { } place)
                {
                    own.GiveTo(its, item, into, place);
                    come.Add(new ItemPut(item.Sheet, into, place, Quiet: true));
                }
                else if (its.HasRoom(item, item.Quantity))
                {
                    own.Drop(item);
                    come.AddRange(its.Add(item.Kind, item.Quantity, out _, item with { Owner = its.Owner }));
                }
                else
                    continue;
                gone.Add(new ItemGone(uid));
            }

            return gone.Count > 0;
        });
        return done ? (gone, come) : ([], []);
    }

    /// <summary>Puts among its equipment something of the bags of another character of the same player.</summary>
    /// <returns>What changes for that one; null when it cannot be.</returns>
    public ItemChange? WearFrom(Belongings other, long uid) => Together(other, this, (its, own) =>
    {
        if (its.Find(uid) is not { Bag: > 0, Quantity: 1 } item || !its.MayGoTo(own, item))
            return false;
        its.GiveTo(own, item with { Locked = false }, OwnedItem.Worn, 0);
        return true;
    }) ? new ItemGone(uid) : null;

    internal static bool Exchange(ExchangeOffer first, ExchangeOffer second, out List<ItemChange> one, out List<ItemChange> two)
    {
        one = [];
        two = [];
        (Belongings low, Belongings high) = InTurn(first.Bags, second.Bags);
        using var turn = low._turn.EnterScope();
        using var turnOfOther = high._turn.EnterScope();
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
        using var turn = _turn.EnterScope();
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
        using var turn = target._turn.EnterScope();
        target._seen = null;
        foreach (long uid in _gone)
            target._items.Remove(uid);
        foreach (long uid in _changed)
            if (_items.TryGetValue(uid, out var item))
                target._items[uid] = item;
    }
}
