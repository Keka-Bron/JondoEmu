using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>Gives each player its belongings and does what it asks for with them.</summary>
public sealed partial class ItemHandler(IWakfuItems store, IWakfuBuilds builds, Action<string> log)
{
    internal Func<WakfuConnection, int>? SharedSeeds { get; set; }

    private const int UidsAtOnce = 50;

    internal Func<WakfuConnection, long, int, Task> GrantedAsync { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>The items of the client; without its folder nobody has anything.</summary>
    public ItemBook? Book { get; private set; }
    public ItemEffects? Effects { get; private set; }

    /// <summary>Whether somebody has its hands full, such as in a fight: then what it wears stays as it is.</summary>
    public Func<WakfuConnection, bool> IsBusy { get; set; } = _ => false;

    /// <summary>Somebody has got something that its whole account shares: it may let it do more in the worlds.</summary>
    public Func<WakfuConnection, Task> SharedAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>The effects a character has from its guild.</summary>
    public Func<long, IReadOnlyList<int>> FromGuild { get; set; } = _ => [];

    /// <summary>The level of what the territories of a nation give to its people.</summary>
    public Func<int, int> FromLands { get; set; } = _ => 0;

    /// <summary>What it wears with the looks its player has chosen.</summary>
    public Func<WakfuCharacter, IReadOnlyList<WornPiece>, IReadOnlyList<WornPiece>> Dress { get; set; } = (_, worn) => worn;

    public void UseClient(string folder, SpellBook spells)
    {
        var book = new ItemBook(folder);
        (Book, Effects) = (book, new ItemEffects(book, spells));
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["RevealItemRequest"] = (client, body) => RevealAsync(client, body.Long());
        handlers["ChooseElementsRequest"] = (client, body) => ChooseAsync(client, ChooseElementsRequest.Read(body));
        handlers["MoveItemRequest"] = (client, body) => MoveAsync(client, MoveItemRequest.Read(body));
        handlers["CarryBagRequest"] = (client, body) => CarryAsync(client, CarryBagRequest.Read(body));
        handlers["BagShiftRequest"] = (client, body) => ShiftAsync(client, body.Long(), body.Byte());
        handlers["PutBagAwayRequest"] = (client, body) => PutAwayAsync(client, PutBagAwayRequest.Read(body));
        handlers["MoreUidsRequest"] = (client, _) => client.SendAsync(new MoreUids(NewUids()));
        handlers["DropOnBagRequest"] = (client, body) => DropAsync(client, DropOnBagRequest.Read(body));
        handlers["LockItemsRequest"] = (client, body) =>
        {
            LockItemsRequest lockings = LockItemsRequest.Read(body);
            foreach (Belongings belongings in AllOf(client))
                belongings.Lock(lockings.Uids, lockings.Locked);
            return Task.CompletedTask;
        };
        handlers["DeleteItemRequest"] = (client, body) => DeleteAsync(client, body.Long());
        handlers["SortBagRequest"] = (client, body) => SortAsync(client, SortBagRequest.Read(body));
        handlers["HandItemsRequest"] = (client, body) => HandAsync(client, HandItemsRequest.Read(body));
        handlers["MakeSetRequest"] = (client, body) => MakeSetAsync(client, body.Short(), body.Long());
    }

    public Belongings? Of(WakfuCharacter character) => Book is { } book ? new Belongings(character.Id, store, book, character.AccountId) : null;

    /// <summary>Tells a player of what its account has for the quests of all its characters.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Belongings is not { } belongings)
            return;
        var shared = belongings.SharedItems.ToDictionary();
        if (SharedSeeds?.Invoke(client) is > 0 and var count)
            shared[Shop.ShopWallet.SeedIcon] = count;
        await client.SendAsync(new KnownAccountItems(shared));
        if (client.Belongings != belongings || client.Character?.Id != belongings.Owner || client.IsSimulated)
            return;
        // Its client keeps them from one world to the next, and would add again those it is told of twice.
        await WaitingItems.ShowAsync(client, [.. belongings.Pending().Where(item => client.Waiting.All(each => each.Uid != item.Uid))]);
    }

    internal bool HasQuestItem(long character, int kind) =>
        store.Of(character).Any(item => item.Bag == OwnedItem.ForQuests && item.Kind == kind && item.Quantity > 0);

    public long Kamas(long account) => store.Kamas(account);

    public CharacterBuilds BuildsOf(WakfuCharacter character, Belongings? belongings) => new(character, builds, belongings) { Shared = () => FromGuild(character.Id), FromLands = () => FromLands(character.Nation), Dressed = worn => Dress(character, worn) };

    /// <summary>What a character is seen to wear.</summary>
    public IReadOnlyList<WornPiece> Seen(WakfuCharacter character) => BuildsOf(character, Of(character)).Seen;

    /// <summary>What the client needs to draw those characters, before it hears of them.</summary>
    public async Task SendOutfitsAsync(WakfuConnection client, IReadOnlyList<WakfuCharacter> characters)
    {
        await client.SendAsync(new AccountEquipment(characters.ToDictionary(
            character => character.Id, IReadOnlyList<EquipmentSheet> (character) => [.. BuildsOf(character, null).All.Select(build => build.Equipment)])));
        foreach (WakfuCharacter character in characters)
            await client.SendAsync(EquipmentOf(character.Id, client.Belongings?.Owner == character.Id ? client.Belongings : Of(character)));
    }

    public static CharacterEquipment EquipmentOf(long character, Belongings? belongings) =>
        new(character) { Items = ItemSheet.PackAll(belongings?.Equipment.Select(item => item.Sheet) ?? []) };

    /// <summary>Of what a player wants to wear, all that it can: its own, of its level, in its place and none twice.</summary>
    public IReadOnlyDictionary<int, long> Wearable(Belongings? belongings, IReadOnlyDictionary<int, long> wanted, int level) =>
        belongings is not null ? Wearable(belongings.Owner, uid => belongings.Find(uid) is { Bag: >= OwnedItem.Worn } item ? item : null, wanted, level) : new Dictionary<int, long>();

    /// <param name="owner">Who wants to wear it, for the log.</param>
    /// <param name="find">Finds an item among those it can put on.</param>
    public IReadOnlyDictionary<int, long> Wearable(long owner, Func<long, OwnedItem?> find, IReadOnlyDictionary<int, long> wanted, int level)
    {
        Dictionary<int, long> worn = [];
        if (Book is not { } book)
            return worn;
        List<Item> kinds = [];
        HashSet<WornAt> blocked = [];
        foreach (var (position, uid) in wanted.OrderBy(each => each.Key))
        {
            if (find(uid) is not { Quantity: 1 } item || worn.ContainsValue(uid)
                || book.Items.GetValueOrDefault(item.Kind) is not { } kind || !book.Fits(kind, level) || Unrevealed(item, kind)
                || book.Types.GetValueOrDefault(kind.Type) is not { } type || !type.Positions.Contains((WornAt)position) || blocked.Contains((WornAt)position)
                || kinds.Any(other => other.Id == kind.Id || (other.Rarity == kind.Rarity && kind.Rarity is Item.Relic or Item.Epic)))
            {
                log($"{owner} cannot wear {uid} at {position}");
                continue;
            }

            kinds.Add(kind);
            blocked.UnionWith(type.Blocks);
            worn[position] = uid;
        }

        return worn;
    }

    private bool Unrevealed(OwnedItem item, Item kind) =>
        (kind.MostSockets > 0 && item.Sockets.Count == 0)
        || (item.Damage == 0 && Effects?.ElementsOf(kind, Bonuses.SomeMastery) > 0) || (item.Resistance == 0 && Effects?.ElementsOf(kind, Bonuses.SomeResistance) > 0);

    /// <summary>Finds out how many sockets an item has, and of which colours.</summary>
    private async Task RevealAsync(WakfuConnection client, long uid)
    {
        if (With(client, uid) is not { } belongings || belongings.Find(uid) is not { Sockets.Count: 0 } item
            || belongings.KindOf(item) is not { MostSockets: > 0 } kind)
            return;
        await IdentifyAsync(client, belongings, item, each => WithSockets(each, kind));
    }

    /// <summary>The sockets of an item that has never been looked at.</summary>
    private static OwnedItem WithSockets(OwnedItem item, Item kind) => kind.MostSockets == 0 || item.Sockets.Count > 0 ? item
        : item with { Sockets = [.. Enumerable.Range(0, SocketRolls.Count(kind, Random.Shared)).Select(_ => new Socket(SocketRolls.Colour(Random.Shared)))] };

    /// <summary>An item turns out to be what it is. Of a pile only one does: it goes to the first free place, and the others stay where they were.</summary>
    private static async Task IdentifyAsync(WakfuConnection client, Belongings belongings, OwnedItem item, Func<OwnedItem, OwnedItem> how)
    {
        if (belongings.TakeOneApart(item.Uid) is not { } apart)
        {
            await client.SendAsync(new ItemRevealed(item.Sheet, NoRoom: true));
            return;
        }

        if (apart.News.Count > 0)
            await client.SendAsync(new InventoryChanges(apart.News, Announced: false));
        await client.SendAsync(new ItemRevealed(belongings.Change(apart.One, how)!.Sheet));
    }

    private async Task ChooseAsync(WakfuConnection client, ChooseElementsRequest asked)
    {
        if (With(client, asked.Uid) is not { } belongings || Effects is not { } effects || belongings.Find(asked.Uid) is not { } item || belongings.KindOf(item) is not { } kind)
            return;
        int four = ItemEffects.Four.Aggregate(0, (marks, element) => marks | 1 << (int)element);
        bool Fine(int marks, int action) => (marks & ~four) == 0 && int.PopCount(marks) == effects.ElementsOf(kind, action);
        if (!Fine(asked.Damage, Bonuses.SomeMastery) || !Fine(asked.Resistance, Bonuses.SomeResistance))
        {
            log($"character {belongings.Owner} chooses elements that item {item.Kind} does not have");
            return;
        }

        // For what has elements to choose its client asks this alone, also for the sockets it is still waiting to see.
        await IdentifyAsync(client, belongings, item, each => WithSockets(each, kind) with { Damage = asked.Damage, Resistance = asked.Resistance });
    }

    /// <summary>Gives something to a player.</summary>
    /// <param name="waits">Whether what finds no room in the bags waits for it, or is left out.</param>
    /// <returns>How many it has got.</returns>
    public async Task<int> GiveAsync(WakfuConnection client, int kind, int quantity, bool announced = true, bool waits = true)
    {
        if (client.Belongings is not { } belongings || quantity <= 0)
            return 0;
        if (kind == Pacts.Merit.Orb)
            return await PayOrbsAsync(client, belongings.Owner, quantity) ? quantity : 0;
        if (waits && Book?.Items.ContainsKey(kind) == true && !belongings.HasRoom(new OwnedItem(0, belongings.Owner, kind), quantity))
        {
            if (!belongings.Manufacture(new Dictionary<int, int>(), [(kind, quantity)], out var granted, out var pending))
                return 0;
            if (granted.Count > 0)
            {
                await client.SendAsync(new InventoryChanges(granted, announced));
                await GrantedAsync(client, belongings.Owner, kind);
            }
            await WaitingItems.ShowAsync(client, pending);
            return quantity;
        }
        IReadOnlyList<ItemChange> news = belongings.Add(kind, quantity, out int left);
        if (news.Count > 0)
        {
            await client.SendAsync(new InventoryChanges(news, announced));
            await GrantedAsync(client, belongings.Owner, kind);
        }
        if (news.Any(change => change is AccountItemChange))
            await SharedAsync(client);
        if (left <= 0)
            return quantity;
        log($"character {belongings.Owner} has no room for {left} of item {kind}");
        if (!waits || Book?.Items.ContainsKey(kind) != true)
            return quantity - left;
        await WaitingItems.KeepAsync(client, belongings.Apart(kind, left));
        return quantity;
    }

    /// <summary>Gives something to one of the characters of a player that are together, in its own bags; what a hero has no room for goes to the one that leads.</summary>
    public async Task<int> GiveToAsync(WakfuConnection client, long character, int kind, int quantity, bool announced = true)
    {
        if (character == client.Character?.Id || quantity <= 0 || BagsOf(client, character) is not { } belongings)
            return await GiveAsync(client, kind, quantity, announced);
        if (kind == Pacts.Merit.Orb)
            return await PayOrbsAsync(client, character, quantity) ? quantity : 0;
        IReadOnlyList<ItemChange> news = belongings.Add(kind, quantity, out int left);
        if (news.Count > 0)
        {
            await client.SendAsync(new InventoryChanges(news, announced) { CharacterId = character });
            await GrantedAsync(client, character, kind);
        }
        if (news.Any(change => change is AccountItemChange))
            await SharedAsync(client);
        return left <= 0 ? quantity : quantity - left + await GiveAsync(client, kind, left, announced);
    }

    /// <summary>Gives a player what it has gathered. Of a seed it had none of, its client makes a shortcut.</summary>
    public async Task GiveGatheredAsync(WakfuConnection client, int kind, int quantity, int craft)
    {
        if (client.Belongings is not { } belongings || quantity is <= 0 or > sbyte.MaxValue || Book?.Items.GetValueOrDefault(kind) is not { } item
            || !item.Actions.Any(action => action.Kind == ItemUses.Use.Seed) || !belongings.HasRoom(new OwnedItem(0, belongings.Owner, kind), quantity))
        {
            await GiveAsync(client, kind, quantity);
            return;
        }

        IReadOnlyList<ItemChange> news = InventoryChanges.Joined(belongings.Add(kind, quantity, out _));
        if (news.Where(change => change is not ItemPut).ToArray() is { Length: > 0 } more)
            await client.SendAsync(new InventoryChanges(more, Announced: true));
        if (news.OfType<ItemPut>().ToArray() is { Length: > 0 } fresh)
            await client.SendAsync(new CollectDone(craft, fresh));
    }

    /// <summary>Takes something from a player; false, and nothing done, when it does not have so many.</summary>
    public async Task<bool> TakeAsync(WakfuConnection client, int kind, int quantity)
    {
        if (client.Belongings?.Take(kind, quantity) is not { } news)
            return false;
        await client.SendAsync(new InventoryChanges(news, Announced: true));
        return true;
    }

    /// <summary>
    /// What a way asks of all that a player leads, as its client counts it (fqj): an item for each of them, out of the bags of any; one of a
    /// quest, each has to have its own; and one of the quests of the account, once.
    /// </summary>
    internal IReadOnlyList<(Belongings Bags, int Kind, int Quantity)>? ForAll(WakfuConnection client, int kind, int each)
    {
        Belongings[] all = [.. AllOf(client)];
        if (client.Belongings is not { } own || Book?.Items.GetValueOrDefault(kind) is not { } item)
            return null;
        if (item.IsForAccountQuests)
            return own.Count(kind) >= each ? [(own, kind, each)] : null;
        if (item.IsForQuests)
            return all.All(bags => bags.Count(kind) >= each) ? [.. all.Select(bags => (bags, kind, each))] : null;
        return Among(client, new Dictionary<int, int> { [kind] = each * all.Length });
    }

    internal async Task TakeAsync(WakfuConnection client, IEnumerable<(Belongings Bags, int Kind, int Quantity)> from)
    {
        foreach (var (bags, kind, quantity) in from)
            if (bags.Take(kind, quantity) is { } news)
                await client.SendAsync(new InventoryChanges(news, Announced: true) { CharacterId = bags.Owner });
    }

    /// <summary>Takes an item out of the bags of a player to keep it somewhere else.</summary>
    public async Task<OwnedItem?> TakeOutAsync(WakfuConnection client, long uid)
    {
        if (With(client, uid) is not { } belongings || belongings.Find(uid) is not { Bag: > 0 } item)
            return null;
        await client.SendAsync(new InventoryChanges(belongings.Remove(uid), Announced: false));
        return item;
    }

    /// <summary>Gives a player something that was kept somewhere else, as it was.</summary>
    public async Task PutAsync(WakfuConnection client, OwnedItem item, int quantity)
    {
        if (client.Belongings is not { } belongings)
            return;
        OwnedItem given = item with { Uid = store.NextUid(), Owner = belongings.Owner, Quantity = quantity, Locked = false };
        await client.SendAsync(new InventoryChanges(belongings.Add(item.Kind, quantity, out _, given), Announced: true));
    }

    /// <summary>Puts kamas in a purse before its player has been told how many it has.</summary>
    internal void Endow(long account, long amount)
    {
        if (amount > 0)
            store.Pay(account, amount);
    }

    /// <summary>Puts kamas in the purse of a player, or takes them out; false when it has not so many.</summary>
    public async Task<bool> PayAsync(WakfuConnection client, long amount)
    {
        if (client.Account is not { } account || store.Pay(account.Id, amount) is not { } left)
            return false;
        await client.SendAsync(new PurseChanged(left));
        return true;
    }

    public long Orbs(long character) => store.Orbs(character);

    /// <summary>The worth of one of the characters of a player is not what it was, or its orbs: its client has to know.</summary>
    public Func<WakfuConnection, long, Task> TellWorthAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Something has gone from the chest of an account that was not taken out of it.</summary>
    public Action<long> ChestChanged { get; set; } = _ => { };

    /// <summary>Gives orbs of glory to one of the characters of a player, or takes them from it; false when it has not so many.</summary>
    public async Task<bool> PayOrbsAsync(WakfuConnection client, long character, long amount)
    {
        if (store.PayOrbs(character, amount) is null)
            return false;
        await TellWorthAsync(client, character);
        return true;
    }

    /// <summary>The orbs that the characters of an account still carry as items are theirs as orbs from now on. Before any of its bags are taken out.</summary>
    internal void GatherOrbs(WakfuCharacter comes, IReadOnlyList<long> characters)
    {
        (bool any, bool inChest) = store.GatherOrbs(comes.AccountId, comes.Id, characters, Pacts.Merit.Orb);
        if (any)
            log($"character {comes.Id} comes in: the orbs in the bags of its account are no longer items");
        if (inChest)
            ChestChanged(comes.AccountId);
    }

    /// <summary>Numbers no item has had, for the client to split its own with.</summary>
    /// <summary>A number that none of some things has: those that are no items may keep one from before the server last started.</summary>
    public long FreeUid(IReadOnlySet<long> taken)
    {
        long uid = store.NextUid();
        while (taken.Contains(uid))
            uid = store.NextUid();
        return uid;
    }

    public IReadOnlyList<long> NewUids() => [.. Enumerable.Range(0, UidsAtOnce).Select(_ => store.NextUid())];

    private async Task CarryAsync(WakfuConnection client, CarryBagRequest asked)
    {
        if (BagsOf(client, asked.CharacterId) is not { } belongings || belongings.Carry(asked.Uid, asked.Slot, With(client, asked.Uid)) is not var (bag, left))
        {
            log($"character {client.Character?.Id} cannot carry bag {asked.Uid} at {asked.Slot} of {asked.CharacterId}");
            return;
        }

        await client.SendAsync(new InventoryChanges([left], Announced: false));
        await client.SendAsync(new BagCarried(belongings.Owner, belongings.Sheets.First(sheet => sheet.Uid == bag.Uid)));
    }

    private async Task ShiftAsync(WakfuConnection client, long uid, int place)
    {
        if (With(client, uid)?.Shift(uid, place) is { } moved)
            await client.SendAsync(new BagMoved(uid, moved.Bag.Place, moved.Other is { } other ? (other.Uid, other.Place) : null));
    }

    private async Task PutAwayAsync(WakfuConnection client, PutBagAwayRequest asked)
    {
        if (With(client, asked.Uid) is { } belongings && With(client, asked.Into) is { } other && belongings.PutAway(asked.Uid, asked.Into, asked.Place, other) is { } put)
            await client.SendAsync(new BagPutAway(other.Owner, asked.Uid, [put]));
    }

    private async Task MoveAsync(WakfuConnection client, MoveItemRequest asked)
    {
        if (With(client, asked.Uid) is not { } belongings || With(client, asked.To) is not { } other || !belongings.Move(asked.Uid, asked.To, asked.Place, asked.Apart, asked.Quantity, other))
            log($"character {client.Character?.Id}: item {asked.Uid} does not go to {asked.Place} of bag {asked.To}");
        await Task.CompletedTask;
    }

    private async Task DropAsync(WakfuConnection client, DropOnBagRequest asked)
    {
        if (With(client, asked.Uid) is { } belongings && (With(client, asked.Bag) ?? belongings) is { } other
            && other.Bags.FirstOrDefault(bag => bag.Uid == asked.Bag || (other == belongings && bag.Place == asked.Slot)) is { } bag
            && belongings.MoveInto(asked.Uid, bag, other) is { Count: > 0 } news)
            await TellAsync(client, belongings.Owner, news);
    }

    private async Task DeleteAsync(WakfuConnection client, long uid)
    {
        if (With(client, uid) is { } belongings && belongings.Find(uid) is { Locked: false } && belongings.Remove(uid) is { Count: > 0 } news)
            await client.SendAsync(new InventoryChanges(news, Announced: false));
    }
}
