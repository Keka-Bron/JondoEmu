using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

public sealed partial class Belongings
{
    internal IReadOnlyList<OwnedItem> Pending() => _store.Waiting(Owner);

    internal bool Queue(IReadOnlyList<OwnedItem> pending) =>
        pending.All(i => i.Owner == Owner && i.Bag == OwnedItem.Pending) && _store.Replace([], pending);

    internal bool Discard(IReadOnlyList<OwnedItem> pending) =>
        pending.All(i => i.Owner == Owner && i.Bag == OwnedItem.Pending) && _store.Replace(pending, []);

    internal bool Claim(OwnedItem item, int quantity, (long Bag, int Place)? position, out int left, out List<ItemChange> news)
    {
        left = item.Quantity;
        news = [];
        if (item.Owner != Owner || item.Bag != OwnedItem.Pending || quantity <= 0 ||
            quantity > item.Quantity || ForQuests(item.Kind) != null)
            return false;
        using var turn = _turn.EnterScope();
        var preview = new Belongings(this);
        var part = item with { Uid = quantity == item.Quantity ? item.Uid : NextUid(), Quantity = quantity };
        if (position is { } to)
        {
            if (preview.PutAt(part, to.Bag, to.Place) is not { } change)
                return false;
            news.Add(change);
        }
        else
        {
            news.AddRange(preview.Add(item.Kind, quantity, out int extra, part));
            quantity -= extra;
            if (quantity == 0)
                return false;
        }
        List<OwnedItem> before = [item], after = [];
        preview.ChangesSince(this, before, after);
        if (quantity < item.Quantity)
            after.Add(item with { Quantity = item.Quantity - quantity });
        if (!_store.Replace(before, after))
            return false;
        preview.ApplyTo(this);
        left -= quantity;
        return true;
    }

    // Stage a single craft. Shared quest ingredients, freed slots, results and
    // overflow must either all be durable or all remain as they were.
    internal bool Manufacture(IReadOnlyDictionary<int, int> ingredients, IReadOnlyList<(int Item, int Quantity)> products,
        out List<ItemChange> news, out List<OwnedItem> pending, long account = 0, long debit = 0, long credit = 0,
        IReadOnlyList<OwnedItem>? recycled = null, long orbs = 0)
    {
        news = [];
        pending = [];
        using var turn = _turn.EnterScope();
        var preview = new Belongings(this);
        Dictionary<long, OwnedItem> shared = [];
        if (_shared != 0 && ingredients.Keys.Concat(products.Select(p => p.Item)).Any(k => ForQuests(k) == true))
        {
            shared = _store.Of(_shared).ToDictionary(i => i.Uid);
            preview._sharedPreview = new(shared);
        }
        List<OwnedItem> waiting = [];
        foreach (var item in recycled ?? [])
        {
            if (item.Locked || item.Owner != Owner || KindOf(item) is not { BreaksInto: > 0 })
                return false;
            if (item.Bag == OwnedItem.Pending)
                waiting.Add(item);
            else if (item.Bag > 0 && preview.Find(item.Uid) == item)
                news.AddRange(preview.Remove(item.Uid));
            else
                return false;
        }
        foreach (var (kind, count) in ingredients)
        {
            if (count <= 0 || preview.Count(kind) < count)
                return false;
            if (ForQuests(kind) != null)
            {
                if (preview.Take(kind, count) is not { Count: > 0 } taken)
                    return false;
                news.AddRange(taken);
                continue;
            }
            int left = count;
            // What is locked can be used up as well, by the client's own words, after the rest; and ours: what has been enchanted after what has not.
            foreach (var item in preview.Carried.Where(i => i.Kind == kind).OrderBy(i => i.Locked).ThenBy(i => i.Care).ThenBy(i => i.Quantity).ToArray())
            {
                int amount = Math.Min(left, item.Quantity);
                news.AddRange(preview.Remove(item.Uid, amount));
                left -= amount;
                if (left == 0)
                    break;
            }
        }
        foreach (var (kind, quantity) in products)
        {
            if (quantity <= 0 || !_book.Items.ContainsKey(kind))
                return false;
            int previous = ForQuests(kind) != null ? preview.Count(kind) : 0;
            news.AddRange(preview.Add(kind, quantity, out int left));
            if (ForQuests(kind) != null && preview.Count(kind) - previous != quantity)
                return false;
            if (left > 0)
                pending.AddRange(preview.Apart(kind, left).Select(item => item with { Bag = OwnedItem.Pending }));
        }

        List<OwnedItem> before = waiting, after = [.. pending];
        preview.ChangesSince(this, before, after);
        if (preview._sharedPreview is { } current)
        {
            before.AddRange(shared.Values.Where(i => current.GetValueOrDefault(i.Uid) != i));
            after.AddRange(current.Values.Where(i => shared.GetValueOrDefault(i.Uid) != i));
        }
        if (!_store.Replace(before, after, account, debit, credit, Owner, orbs))
            return false;
        preview.ApplyTo(this);
        return true;
    }
}
