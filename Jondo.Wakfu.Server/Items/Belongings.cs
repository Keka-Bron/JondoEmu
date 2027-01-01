using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>
/// What a character has: its bags with what there is in them and its equipment. Every change is kept at once and given
/// back as the news of it for the client.
/// </summary>
public sealed partial class Belongings
{
    /// <summary>The bag everybody has from the start; the others have places of their own, apart those made for some things only.</summary>
    public const int Pockets = 2175;
    private static readonly int[] SlotsForAll = [1, 2, 3], SlotsForSome = [4, 5];

    private readonly IWakfuItems _store;
    private readonly ItemBook _book;
    private readonly Dictionary<long, OwnedItem> _items;
    private readonly long _shared;
    private Dictionary<long, OwnedItem>? _sharedPreview;

    /// <summary>
    /// A player moves its things about on a thread of its own, while a fight that another one ends, or the clock, pays it on theirs. So whatever changes them goes one at a
    /// time, and whoever looks over them does it over how they were when it began. With two bags at once, that of the lower number comes first: see <see cref="InTurn"/>.
    /// </summary>
    private readonly Lock _turn = new();
    private OwnedItem[]? _seen;

    private readonly HashSet<long> _changed = [], _gone = [];

    /// <param name="account">Whose it is, for what all its characters share; without it, it is as if it were its own.</param>
    public Belongings(long owner, IWakfuItems store, ItemBook book, long account = 0)
    {
        (Owner, _store, _book, _shared) = (owner, store, book, account == 0 ? 0 : OwnedItem.OwnerOfShared(account));
        _items = store.Of(owner).ToDictionary(item => item.Uid);
        // Older characters may own pets created before the pet column existed.
        foreach (var item in _items.Values.Where(item => item.Pet == null && book.Pets.ContainsKey(item.Kind)).ToArray())
        {
            var born = item with { Pet = book.Pets[item.Kind].Born };
            if (store.Replace([item], [born]))
                _items[item.Uid] = born;
        }
        // There were things for quests in the bags once, where the client does not look for them.
        foreach (OwnedItem item in _items.Values.Where(item => item.Bag > 0 && ForQuests(item.Kind) is not null).ToList())
        {
            Drop(item);
            PutForQuests(item.Kind, item.Quantity);
        }

        Keep();
        if (_items.Values.Any(item => item.Bag == OwnedItem.IsBag))
            return;
        Put(new OwnedItem(store.NextUid(), owner, Pockets) { Bag = OwnedItem.IsBag });
        Keep();
    }

    public long Owner { get; }

    /// <summary>What it has among its equipment, for one build or another, and so in no bag.</summary>
    public IEnumerable<OwnedItem> Equipment => All().Where(item => item.Bag == OwnedItem.Worn);

    /// <summary>The bags, the first of them the pockets.</summary>
    public IEnumerable<OwnedItem> Bags => All().Where(item => item.Bag == OwnedItem.IsBag).OrderBy(bag => bag.Place);

    public OwnedItem? Find(long uid)
    {
        using var turn = _turn.EnterScope();
        return _items.GetValueOrDefault(uid);
    }

    private IEnumerable<OwnedItem> All()
    {
        foreach (OwnedItem item in Seen())
            yield return item;
    }

    private OwnedItem[] Seen()
    {
        using var turn = _turn.EnterScope();
        return _seen ??= [.. _items.Values];
    }

    public Item? KindOf(OwnedItem item) => _book.Items.GetValueOrDefault(item.Kind);

    public IEnumerable<OwnedItem> In(long bag) => All().Where(item => item.Bag == bag).OrderBy(item => item.Place);

    private IEnumerable<OwnedItem> Carried => Bags.ToList().SelectMany(bag => In(bag.Uid));

    /// <summary>The bags as the client fills them (frG): those made for some things only before the others, and then by their place.</summary>
    private List<OwnedItem> BagsToFill => [.. Bags.OrderBy(bag => !IsForSome(bag))];

    private bool IsForSome(OwnedItem bag) => _book.Bags.GetValueOrDefault(bag.Kind) is { Types.Count: > 0 };

    /// <summary>Whether something is only for quests, and then whether the account shares it.</summary>
    private bool? ForQuests(int kind) => _book.Items.GetValueOrDefault(kind) switch
    {
        { IsForAccountQuests: true } => _shared != 0,
        { IsForQuests: true } => false,
        _ => null,
    };

    /// <summary>Those for quests, by their kind: of the character, and of its account. Those may have changed with another character.</summary>
    public IReadOnlyDictionary<int, int> QuestItems =>
        All().Where(item => item.Bag == OwnedItem.ForQuests).GroupBy(item => item.Kind).ToDictionary(same => same.Key, same => same.Sum(item => item.Quantity));
    public IReadOnlyDictionary<int, int> SharedItems => (_shared == 0 ? [] : _sharedPreview?.Values.ToList() ?? _store.Of(_shared))
        .GroupBy(item => item.Kind).ToDictionary(same => same.Key, same => same.Sum(item => item.Quantity));

    /// <summary>Puts some more of something for quests with the others, or takes some away.</summary>
    /// <returns>What has changed; null when there already was all that a character can have of it, which is one pile.</returns>
    private ItemChange? PutForQuests(int kind, int by)
    {
        bool shared = ForQuests(kind) == true;
        OwnedItem? there = ((IEnumerable<OwnedItem>)(shared ? _sharedPreview?.Values.ToList() ?? _store.Of(_shared) : All())).FirstOrDefault(item => item.Bag == OwnedItem.ForQuests && item.Kind == kind);
        int now = Math.Clamp((there?.Quantity ?? 0) + by, 0, shared ? short.MaxValue : Math.Max(1, StackOf(kind)));
        if (now == (there?.Quantity ?? 0))
            return null;
        OwnedItem item = (there ?? new OwnedItem(_store.NextUid(), shared ? _shared : Owner, kind) { Bag = OwnedItem.ForQuests }) with { Quantity = now };
        if (shared && _sharedPreview != null)
        {
            if (now == 0)
                _sharedPreview.Remove(item.Uid);
            else
                _sharedPreview[item.Uid] = item;
        }
        else if (shared)
            _store.Save(now > 0 ? [item] : [], now > 0 ? [] : [item.Uid]);
        else if (now > 0)
            Put(item);
        else
            Drop(item);
        return shared ? new AccountItemChange(kind, now - (there?.Quantity ?? 0)) : new QuestItemChange(kind, now, there is null);
    }

    /// <summary>How many of a kind there are in the bags, or among the things for quests.</summary>
    public int Count(int kind) => ForQuests(kind) is { } shared ? (shared ? SharedItems : QuestItems).GetValueOrDefault(kind) : Carried.Where(item => item.Kind == kind).Sum(item => item.Quantity);

    public IReadOnlyList<BagSheet> Sheets =>
    [
        .. Bags.Select(bag => new BagSheet(bag.Uid, bag.Kind, bag.Place, SizeOf(bag),
            [.. In(bag.Uid).Select(item => (item.Place, item.Sheet))], [.. In(bag.Uid).Where(item => item.Locked).Select(item => item.Uid)])),
    ];

    private int SizeOf(OwnedItem bag) => _book.Bags.GetValueOrDefault(bag.Kind)?.Size ?? 0;

    private int StackOf(int kind) => _book.Items.GetValueOrDefault(kind)?.Stack ?? 1;

    private bool Fits(OwnedItem bag, int kind) =>
        _book.Bags.GetValueOrDefault(bag.Kind) is { } what
        && (what.Types.Count == 0 || (_book.Items.GetValueOrDefault(kind) is { } item && _book.FamiliesOf(item.Type).Any(what.Types.Contains)));

    /// <summary>
    /// Puts something new in the bags: first with those alike, then wherever there is room, in the bags made for it
    /// before the others.
    /// </summary>
    /// <returns>What has changed; what finds no room is left out and said in <paramref name="left"/>.</returns>
    public IReadOnlyList<ItemChange> Add(int kind, int quantity, out int left, OwnedItem? like = null)
    {
        using var turn = _turn.EnterScope();
        left = quantity;
        if (!_book.Items.ContainsKey(kind))
            return [];
        if (ForQuests(kind) is not null)
        {
            left = 0;
            ItemChange? change = PutForQuests(kind, quantity);
            Keep();
            return change is null ? [] : [change];
        }

        OwnedItem made = like ?? new OwnedItem(0, Owner, kind) { Pet = _book.Pets.GetValueOrDefault(kind)?.Born };
        List<ItemChange> news = [];
        int stack = StackOf(kind);
        foreach (OwnedItem item in BagsToFill.SelectMany(bag => In(bag.Uid)).Where(item => item.Is(made) && item.Quantity < stack).ToList())
        {
            int more = Math.Min(left, stack - item.Quantity);
            if (more <= 0)
                break;
            left -= more;
            news.Add(new ItemCount(item.Uid, Put(item with { Quantity = item.Quantity + more }).Quantity));
        }

        foreach (OwnedItem bag in BagsToFill.Where(bag => Fits(bag, kind)))
            while (left > 0 && FreePlace(bag) is { } place)
            {
                OwnedItem item = Put(made with
                {
                    Uid = like is not null && left <= stack ? like.Uid : _store.NextUid(), Quantity = Math.Min(left, stack), Bag = bag.Uid, Place = place,
                });
                left -= item.Quantity;
                news.Add(new ItemPut(item.Sheet, bag.Uid, place, Quiet: false));
            }

        Keep();
        return news;
    }

    /// <summary>Puts something new in one place of a bag, which is free or has others alike with room for all of it.</summary>
    /// <returns>What has changed; null when it does not fit there.</returns>
    public ItemChange? PutAt(OwnedItem item, long to, int place)
    {
        using var turn = _turn.EnterScope();
        if (Find(to) is not { Bag: OwnedItem.IsBag } bag || place < 0 || place >= SizeOf(bag) || !Fits(bag, item.Kind))
            return null;
        ItemChange news;
        if (In(to).FirstOrDefault(each => each.Place == place) is not { } there)
            news = new ItemPut(Put(item with { Owner = Owner, Bag = to, Place = place }).Sheet, to, place, Quiet: true);
        else if (there.Is(item) && there.Quantity + item.Quantity <= StackOf(item.Kind))
            news = new ItemCount(there.Uid, Put(there with { Quantity = there.Quantity + item.Quantity }).Quantity);
        else
            return null;
        Keep();
        return news;
    }

    public long NextUid() => _store.NextUid();

    /// <summary>So many of something as items of their own, that are in no bag yet.</summary>
    public IReadOnlyList<OwnedItem> Apart(int kind, int quantity)
    {
        var made = new OwnedItem(0, Owner, kind) { Pet = _book.Pets.GetValueOrDefault(kind)?.Born };
        return [.. Enumerable.Range(0, quantity).Chunk(StackOf(kind)).Select(some => made with { Uid = _store.NextUid(), Quantity = some.Length })];
    }

    /// <summary>Takes one of a pile apart, to the first free place of the bags; the others stay where they were.</summary>
    /// <returns>What has changed and the number of that one, which is its own when it was alone; null when it has no room.</returns>
    public (IReadOnlyList<ItemChange> News, long One)? TakeOneApart(long uid)
    {
        using var turn = _turn.EnterScope();
        if (Find(uid) is not { Quantity: > 1 } item)
            return ([], uid);
        foreach (OwnedItem bag in Bags.Where(bag => Fits(bag, item.Kind)).ToList())
            if (FreePlace(bag) is { } place)
            {
                OwnedItem one = Put(item with { Uid = _store.NextUid(), Quantity = 1, Bag = bag.Uid, Place = place });
                Put(item with { Quantity = item.Quantity - 1 });
                Keep();
                return ([new ItemCount(uid, item.Quantity - 1), new ItemPut(one.Sheet, bag.Uid, place, Quiet: true)], one.Uid);
            }

        return null;
    }

    /// <summary>Whether so many of something would all find a place.</summary>
    public bool HasRoom(OwnedItem like, int quantity)
    {
        if (ForQuests(like.Kind) is not null)
            return true;
        int stack = StackOf(like.Kind);
        long room = Carried.Where(item => item.Is(like)).Sum(item => (long)Math.Max(0, stack - item.Quantity))
            + Bags.Where(bag => Fits(bag, like.Kind)).Sum(bag => (long)(SizeOf(bag) - In(bag.Uid).Count()) * stack);
        return room >= quantity;
    }

    /// <summary>Takes some of a kind out of the bags; null, and nothing done, when there are not so many.</summary>
    public IReadOnlyList<ItemChange>? Take(int kind, int quantity)
    {
        using var turn = _turn.EnterScope();
        if (Count(kind) < quantity)
            return null;
        List<ItemChange> news = [];
        if (ForQuests(kind) is not null)
        {
            if (PutForQuests(kind, -quantity) is { } change)
                news.Add(change);
            Keep();
            return news;
        }

        foreach (OwnedItem item in Carried.Where(item => item.Kind == kind).OrderBy(item => item.Quantity).ToList())
        {
            if (quantity <= 0)
                break;
            int taken = Math.Min(quantity, item.Quantity);
            quantity -= taken;
            news.AddRange(Less(item, taken));
        }

        Keep();
        return news;
    }

    /// <summary>Some of one item less, or the whole of it.</summary>
    public IReadOnlyList<ItemChange> Remove(long uid, int quantity = int.MaxValue)
    {
        using var turn = _turn.EnterScope();
        IReadOnlyList<ItemChange> news = Find(uid) is { Bag: > 0 } item ? Less(item, quantity) : [];
        Keep();
        return news;
    }

    private IReadOnlyList<ItemChange> Less(OwnedItem item, int quantity)
    {
        if (quantity < item.Quantity)
            return [new ItemCount(item.Uid, Put(item with { Quantity = item.Quantity - quantity }).Quantity)];
        Drop(item);
        return [new ItemGone(item.Uid)];
    }

    /// <summary>
    /// Puts an item in a place of a bag by the client's own rules, for it has done the same: with others alike it joins
    /// them, and with something else there the two change places.
    /// </summary>
    /// <param name="apart">The number the client gives to those that go, when some stay.</param>
    /// <param name="other">Whose the bag is, when it is of another character of the same player.</param>
    /// <returns>False when the rules say no: the client has to be told how things are.</returns>
    public bool Move(long uid, long to, int place, long apart = 0, int quantity = 0, Belongings? other = null)
    {
        if (IsAnother(other))
            return Together(this, other!, (own, its) => own.Place(its, uid, to, place, apart, quantity));
        using var turn = _turn.EnterScope();
        if (!Place(this, uid, to, place, apart, quantity))
            return false;
        Keep();
        return true;
    }

    private bool Place(Belongings its, long uid, long to, int place, long apart, int quantity)
    {
        if (Find(uid) is not { Bag: > 0 } item || its.Find(to) is not { Bag: OwnedItem.IsBag } bag || place < 0 || place >= its.SizeOf(bag) || !its.Fits(bag, item.Kind)
            || !MayGoTo(its, item))
            return false;
        OwnedItem? there = its.In(to).FirstOrDefault(each => each.Place == place);
        if (there == item)
            return false;
        if (apart < 0)
            apart = _store.NextUid();                                               // its client had run out of numbers
        int going = apart != 0 ? quantity : item.Quantity;
        if (going <= 0 || going > item.Quantity || (apart != 0 && (Find(apart) is not null || its.Find(apart) is not null)))
            return false;
        if (there is null)
        {
            if (going == item.Quantity)
                GiveTo(its, item, to, place);
            else
            {
                Put(item with { Quantity = item.Quantity - going });
                its.Put(item with { Uid = apart, Owner = its.Owner, Quantity = going, Bag = to, Place = place, Locked = false });
            }
        }
        else if (there.Is(item))
        {
            int more = Math.Min(going, StackOf(item.Kind) - there.Quantity);
            its.Put(there with { Quantity = there.Quantity + more });
            Less(item, more);
        }
        else if (going < item.Quantity || Find(item.Bag) is not { } from || !Fits(from, there.Kind) || !its.MayGoTo(this, there))
            return false;
        else
        {
            GiveTo(its, item, to, place);
            its.GiveTo(this, there, item.Bag, item.Place);
        }

        return true;
    }

    /// <summary>Whether it is of another character; the same one may have been taken out of the database twice.</summary>
    private bool IsAnother(Belongings? other) => other is not null && other.Owner != Owner;

    /// <summary>What belongs to one character stays with it, whatever its player does.</summary>
    private bool MayGoTo(Belongings other, OwnedItem item) => other == this || KindOf(item)?.IsOfOneCharacter != true;

    private void GiveTo(Belongings other, OwnedItem item, long bag, int place)
    {
        if (other != this)
            Drop(item);
        other.Put(item with { Owner = other.Owner, Bag = bag, Place = place });
    }

    /// <summary>
    /// Puts what is in some bags in order from their first places on; those that are the same for the order go by their kind and how
    /// many they are, as the client has it. With several bags each thing goes to the first that takes it as they are filled, so that
    /// those made for it have it. What is locked stays where it is, by the client's own words.
    /// </summary>
    /// <returns>What has changed place.</returns>
    public IReadOnlyList<ItemChange> Sort(IReadOnlyCollection<OwnedItem> bags, Func<OwnedItem, IComparable> key, bool fromTheMost)
    {
        using var turn = _turn.EnterScope();
        List<OwnedItem> before = [.. bags.SelectMany(bag => In(bag.Uid)).Where(item => !item.Locked)];
        List<OwnedItem> after = [.. fromTheMost ? before.OrderByDescending(key).ThenByDescending(item => item.Kind).ThenByDescending(item => item.Quantity)
            : before.OrderBy(key).ThenBy(item => item.Kind).ThenBy(item => item.Quantity)];
        List<(OwnedItem Bag, Queue<int> Free)> room = [.. BagsToFill.Where(bag => bags.Any(each => each.Uid == bag.Uid)).Select(bag =>
            (bag, new Queue<int>(Enumerable.Range(0, SizeOf(bag)).Except(In(bag.Uid).Where(item => item.Locked).Select(item => item.Place)))))];
        List<OwnedItem> moved = [];
        foreach (OwnedItem item in after)
        {
            // With hardly a place free, two bags for some things may leave one of them without any: then each bag by itself.
            if (room.FirstOrDefault(each => each.Free.Count > 0 && (room.Count == 1 || Fits(each.Bag, item.Kind))) is not { Bag: { } bag, Free: { } free })
                return room.Count == 1 ? [] : [.. bags.SelectMany(each => Sort([each], key, fromTheMost))];
            OwnedItem put = item with { Bag = bag.Uid, Place = free.Dequeue() };
            if (put != item)
                moved.Add(put);
        }

        if (moved.Count == 0)
            return [];
        foreach (OwnedItem item in moved)
            Put(item);
        Keep();
        return [.. moved.Select(item => new ItemGone(item.Uid)), .. moved.Select(item => new ItemPut(item.Sheet, item.Bag, item.Place, Quiet: true))];
    }

    /// <summary>Puts an item wherever there is room for it in another bag, which may be of another character of the same player.</summary>
    public IReadOnlyList<ItemChange> MoveInto(long uid, OwnedItem bag, Belongings? other = null)
    {
        other = IsAnother(other) ? other! : this;
        if (Find(uid) is not { Bag: > 0 } item || item.Bag == bag.Uid || !other.Fits(bag, item.Kind) || other.FreePlace(bag) is not { } place || !Move(uid, bag.Uid, place, other: other))
            return [];
        return [new ItemGone(uid), new ItemPut(item.Sheet, bag.Uid, place, Quiet: true)];
    }

    /// <summary>Puts an item of the bags among the equipment; null when it is not there or is one of several.</summary>
    public ItemChange? Wear(long uid)
    {
        using var turn = _turn.EnterScope();
        if (Find(uid) is not { Bag: > 0, Quantity: 1 } item)
            return null;
        Put(item with { Bag = OwnedItem.Worn, Place = 0, Locked = false });
        Keep();
        return new ItemGone(uid);
    }

    /// <summary>Something of the equipment that is no more, before its client has been told of it.</summary>
    public void Forget(long uid)
    {
        using var turn = _turn.EnterScope();
        if (Find(uid) is not { Bag: OwnedItem.Worn } item)
            return;
        Drop(item);
        Keep();
    }

    /// <summary>Puts back in the bags something of the equipment; null when there is no room for it.</summary>
    public ItemChange? TakeOff(long uid)
    {
        using var turn = _turn.EnterScope();
        if (Find(uid) is not { Bag: OwnedItem.Worn } item || Room(item.Kind) is not { } room)
            return null;
        Put(item with { Bag = room.Bag.Uid, Place = room.Place });
        Keep();
        return new ItemPut(item.Sheet, room.Bag.Uid, room.Place, Quiet: true);
    }

    /// <summary>Room left in the bags for things that do not go with others.</summary>
    public int FreePlaces => Bags.Where(bag => _book.Bags[bag.Kind].Types.Count == 0).Sum(bag => SizeOf(bag) - In(bag.Uid).Count());

    /// <summary>Save the pet and consume its supply in one transaction.</summary>
    /// <param name="from">Who has the supply, when it is another of the same player.</param>
    internal bool Care(OwnedItem pet, PetSheet next, OwnedItem? supply, int count, out List<ItemChange> news, Belongings? from = null)
    {
        news = [];
        if (from == this)
            from = null;
        (Belongings first, Belongings then) = InTurn(this, from ?? this);
        using var turn = first._turn.EnterScope();
        using var turnOfOther = then._turn.EnterScope();
        if (pet.Pet == null || pet.Pet.Kind != next.Kind || Find(pet.Uid) != pet || pet.Pet == next
            || count < 0 || (supply == null) != (count == 0))
            return false;
        var preview = new Belongings(this);
        Belongings? other = from is null ? null : new Belongings(from);
        if (supply != null)
        {
            if (supply.Uid == pet.Uid || supply.Bag <= 0 || supply.Quantity < count || (from ?? this).Find(supply.Uid) != supply)
                return false;
            news.AddRange((other ?? preview).Remove(supply.Uid, count));
        }
        preview.Change(pet.Uid, item => item with { Pet = next });
        List<OwnedItem> before = [], after = [];
        preview.ChangesSince(this, before, after);
        other?.ChangesSince(from!, before, after);
        if (!_store.Replace(before, after))
            return false;
        preview.ApplyTo(this);
        other?.ApplyTo(from!);
        return true;
    }

    /// <summary>Changes something an item has of its own, such as its elements or its sockets.</summary>
    public OwnedItem? Change(long uid, Func<OwnedItem, OwnedItem> how)
    {
        using var turn = _turn.EnterScope();
        if (Find(uid) is not { } item)
            return null;
        OwnedItem changed = Put(how(item));
        Keep();
        return changed;
    }

    /// <summary>Carries another bag, which was an item in one of them.</summary>
    /// <param name="slot">Its place among the bags; when it is not for it, the first free one that is.</param>
    /// <param name="from">Who has it, when that is another character of the same player.</param>
    /// <returns>The bag, and what changes where it was: one of a pile leaves the others there. Null when it cannot be.</returns>
    public (OwnedItem Bag, ItemChange Left)? Carry(long uid, int slot, Belongings? from = null)
    {
        (OwnedItem, ItemChange)? carried = null;
        if (IsAnother(from))
            return Together(from!, this, (its, own) => (carried = own.CarryOf(its, uid, slot)) is not null) ? carried : null;
        using var turn = _turn.EnterScope();
        if ((carried = CarryOf(this, uid, slot)) is not null)
            Keep();
        return carried;
    }

    private (OwnedItem Bag, ItemChange Left)? CarryOf(Belongings its, long uid, int slot)
    {
        if (its.Find(uid) is not { Bag: > 0 } item || !its.MayGoTo(this, item) || _book.Bags.GetValueOrDefault(item.Kind) is not { } kind)
            return null;
        IEnumerable<int> free = (kind.Types.Count > 0 ? SlotsForSome : SlotsForAll).Except(Bags.Select(bag => bag.Place));
        if (free.OrderBy(each => each != slot).Select(each => (int?)each).FirstOrDefault() is not { } place)
            return null;
        OwnedItem bag = item with { Owner = Owner, Bag = OwnedItem.IsBag, Place = place, Locked = false, Quantity = 1 };
        if (item.Quantity > 1)
            return (Put(bag with { Uid = _store.NextUid() }), its.Less(item, 1)[0]);
        if (its != this)
            its.Drop(item);
        return (Put(bag), new ItemGone(uid));
    }

    /// <summary>Takes a bag that is carried to another place, and changes it for the one that is there; never the pockets.</summary>
    /// <returns>The two of them as they are now, the second one if there was any; null when it cannot be.</returns>
    public (OwnedItem Bag, OwnedItem? Other)? Shift(long uid, int place)
    {
        using var turn = _turn.EnterScope();
        bool Fits(OwnedItem bag, int at) => _book.Bags.GetValueOrDefault(bag.Kind) is { } kind && (kind.Types.Count > 0 ? SlotsForSome : SlotsForAll).Contains(at);
        if (Bags.FirstOrDefault(each => each.Uid == uid) is not { Place: not 0 } bag || bag.Place == place || !Fits(bag, place)
            || Bags.FirstOrDefault(each => each.Place == place) is var other && other is not null && !Fits(other, bag.Place))
            return null;
        (OwnedItem, OwnedItem?) moved = (Put(bag with { Place = place }), other is null ? null : Put(other with { Place = bag.Place }));
        Keep();
        return moved;
    }

    /// <summary>Puts an empty bag inside another, which may be of another character of the same player; never the pockets.</summary>
    public ItemPut? PutAway(long uid, long into, int place, Belongings? other = null)
    {
        ItemPut? put = null;
        bool TryPut(Belongings own, Belongings its)
        {
            if (own.Find(uid) is not { Bag: OwnedItem.IsBag, Place: > 0 } bag || uid == into || own.In(uid).Any()
                || its.Find(into) is not { Bag: OwnedItem.IsBag } to || !its.Fits(to, bag.Kind) || !own.MayGoTo(its, bag))
                return false;
            if ((place >= 0 && place < its.SizeOf(to) && its.In(into).All(item => item.Place != place) ? place : its.FreePlace(to)) is not { } where)
                return false;
            own.GiveTo(its, bag, into, where);
            put = new ItemPut(bag.Sheet, into, where, Quiet: true);
            return true;
        }

        if (IsAnother(other))
        {
            Together(this, other!, TryPut);
            return put;
        }

        using var turn = _turn.EnterScope();
        if (TryPut(this, this))
            Keep();
        return put;
    }

    public void Lock(IEnumerable<long> uids, bool locked)
    {
        using var turn = _turn.EnterScope();
        foreach (OwnedItem item in uids.Select(Find).OfType<OwnedItem>().ToList())
            Put(item with { Locked = item.AccountBound || locked });
        Keep();
    }

    private (OwnedItem Bag, int Place)? Room(int kind)
    {
        foreach (OwnedItem bag in BagsToFill.Where(bag => Fits(bag, kind)))
            if (FreePlace(bag) is { } place)
                return (bag, place);
        return null;
    }

    private int? FreePlace(OwnedItem bag)
    {
        HashSet<int> taken = [.. In(bag.Uid).Select(item => item.Place)];
        return Enumerable.Range(0, SizeOf(bag)).Where(place => !taken.Contains(place)).Select(place => (int?)place).FirstOrDefault();
    }

    private OwnedItem Put(OwnedItem item)
    {
        using var turn = _turn.EnterScope();
        _items[item.Uid] = item;
        _seen = null;
        _changed.Add(item.Uid);
        return item;
    }

    private void Drop(OwnedItem item)
    {
        using var turn = _turn.EnterScope();
        _items.Remove(item.Uid);
        _seen = null;
        _gone.Add(item.Uid);
    }

    private void Keep()
    {
        if (_preview)
            return;
        using var turn = _turn.EnterScope();
        if (_changed.Count + _gone.Count > 0)
            _store.Save(_changed.Where(_items.ContainsKey).Select(uid => _items[uid]), _gone);
        _changed.Clear();
        _gone.Clear();
    }
}
