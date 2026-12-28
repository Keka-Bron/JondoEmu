using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>A socket of an item, with the rune in it if there is one.</summary>
/// <param name="Colour">1 red, 2 green, 3 blue, 4 white, which takes any.</param>
/// <param name="Rune">The item in it; 0 is none.</param>
/// <param name="Shards">How much its rune has grown.</param>
public readonly record struct Socket(int Colour, int Rune = 0, int Shards = 0);

/// <summary>An item somebody has, in the three ways the client reads one: among many, as news and as protobuf.</summary>
/// <param name="Kind">Its row in the table of items.</param>
public sealed record ItemSheet(long Uid, int Kind, int Quantity)
{
    /// <summary>The elements it gives mastery and resistance in, for those that give it in some of them; a bit for each.</summary>
    public int Damage { get; init; }
    public int Resistance { get; init; }

    /// <summary>Its sockets, once they have been revealed.</summary>
    public IReadOnlyList<Socket> Sockets { get; init; } = [];

    /// <summary>The sublimations it has, by their items: the one that goes by the colours, and the epic or relic one.</summary>
    public int Sublimation { get; init; }
    public int SpecialSublimation { get; init; }

    /// <summary>How many times more its sockets can be changed.</summary>
    public int Charges { get; init; }

    /// <summary>When it is a pet or a mount, how it is.</summary>
    public PetSheet? Pet { get; init; }

    /// <summary>The experience of the companion that comes out of it, when one has been in the game before.</summary>
    public long? Companion { get; init; }

    /// <summary>The item it has been given the looks of; 0 when it has its own.</summary>
    public int Look { get; init; }

    public bool IsEnchanted => Sockets.Count > 0 || SpecialSublimation != 0;

    private bool HasElements => (Damage | Resistance) != 0;

    internal void Write(WireWriter writer)
    {
        writer.Long(Uid).Int(Kind).Short(Quantity);
        WriteParts(writer);
        writer.Bool(Look != 0);
        if (Look != 0)
            writer.Int(Look);
    }

    internal void WriteParts(WireWriter writer)
    {
        writer.Bool(Pet is not null);
        Pet?.Write(writer);
        writer.Bool(false);                              // experience of its own
        writer.Bool(IsEnchanted);
        if (IsEnchanted)
        {
            writer.Short(Sockets.Count);
            for (int place = 0; place < Sockets.Count; place++)
                writer.Byte(place).Int(Sockets[place].Rune).Byte(Sockets[place].Colour).Int(Sockets[place].Shards);
            writer.Short(0).Int(Sublimation).Int(SpecialSublimation).Byte(Charges); // and before them, no more properties
        }

        writer.Bool(Companion is not null);
        if (Companion is { } experience)
            writer.Long(experience);
        writer.Bool(false);                              // who it is bound to
        writer.Bool(HasElements);
        if (HasElements)
            writer.Byte(Damage).Byte(Resistance);
        writer.Bool(false);                              // what has been merged into it
    }

    internal ProtoWriter Pack()
    {
        ProtoWriter item = new ProtoWriter().Number(1, Uid).Number(2, Kind).Number(3, Quantity);
        if (Pet is not null)
            item.Message(50, Pet.Pack());
        if (IsEnchanted)
            item.Message(52, PackSockets());
        if (Companion is { } experience)
            item.Message(54, new ProtoWriter().Number(1, experience));
        if (Look != 0)
            item.Number(58, Look);
        return HasElements ? item.Message(56, new ProtoWriter().Number(1, Damage).Number(2, Resistance)) : item;
    }

    internal ProtoWriter PackSockets()
    {
        var sockets = new ProtoWriter();
        for (int place = 0; place < Sockets.Count; place++)
            sockets.Message(1, new ProtoWriter().Number(10, place).Number(11, Sockets[place].Rune).Number(12, Sockets[place].Colour).Number(14, Sockets[place].Shards));
        if (Sublimation != 0)
            sockets.Number(3, Sublimation);
        if (SpecialSublimation != 0)
            sockets.Number(4, SpecialSublimation);
        return Charges != 0 ? sockets.Number(9, Charges) : sockets;
    }

    /// <summary>All the items somebody has among its equipment.</summary>
    public static byte[] PackAll(IEnumerable<ItemSheet> items)
    {
        var all = new ProtoWriter();
        foreach (ItemSheet item in items)
            all.Message(1, item.Pack());
        return all.ToArray();
    }
}

/// <summary>To give an item the looks of another, which is used up with the thing that does it.</summary>
public readonly record struct LookMergeRequest(long With, long Uid, long Other)
{
    public static LookMergeRequest Read(WireReader body) => new(body.Long(), body.Long(), body.Long());
}

/// <summary>An item has now the looks of another.</summary>
public sealed record LookMerged(long Uid, int Look) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Uid).Int(Look);
}

/// <summary>An item has its own looks again.</summary>
public sealed record LookUnmerged(long Uid) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Uid);
}

/// <summary>What an item has turned out to be: its elements and its sockets.</summary>
/// <param name="NoRoom">It stays as it was, for the others of its pile have nowhere to go.</param>
public sealed record ItemRevealed(ItemSheet Item, bool NoRoom = false) : IToClient
{
    private const int NoError = 0, NotEnoughSpace = 1;

    public void Write(WireWriter writer)
    {
        byte[] sockets = Item.PackSockets().ToArray();
        writer.Int(NoRoom ? NotEnoughSpace : NoError).Long(Item.Uid).Bool(false);
        if ((Item.Damage | Item.Resistance) != 0)
            writer.Int(2).Byte(Item.Damage).Byte(Item.Resistance);
        else
            writer.Int(0);
        writer.Block(sockets);
    }
}

/// <summary>The elements a player chooses for an item that gives something in some of them; a bit for each.</summary>
public readonly record struct ChooseElementsRequest(long Uid, int Damage, int Resistance)
{
    public static ChooseElementsRequest Read(WireReader body) => new(body.Long(), body.Byte(), body.Byte());
}

/// <summary>A bag with what it has in each of its places.</summary>
/// <param name="Slot">Which of the bags of its owner it is.</param>
public sealed record BagSheet(long Uid, int Kind, int Slot, int Size, IReadOnlyList<(int Place, ItemSheet Item)> Items, IReadOnlyList<long> Locked)
{
    private const int NotBound = 0;

    internal void Write(WireWriter writer)
    {
        writer.Long(Uid).Int(Kind).Byte(Slot).Short(Size).Byte(NotBound);
        writer.Short(Items.Count);
        foreach (var (place, item) in Items)
        {
            writer.Short(place);
            item.Write(writer);
        }

        writer.Short(Locked.Count);
        foreach (long uid in Locked)
            writer.Long(uid);
    }
}

/// <summary>Something that has happened to an item of the bags.</summary>
public abstract record ItemChange(long Uid)
{
    internal abstract void Write(WireWriter writer);
}

/// <param name="Quiet">Whether the client is not to say that there is something new.</param>
public sealed record ItemPut(ItemSheet Item, long Bag, int Place, bool Quiet) : ItemChange(Item.Uid)
{
    private const int Kind = 0, OwnLook = 0;

    internal override void Write(WireWriter writer)
    {
        writer.Byte(Kind).Int(Item.Kind).Short(Item.Quantity).Long(Bag).Short(Place).Bool(Quiet);
        Item.WriteParts(writer);
        writer.Int(OwnLook);
    }
}

public sealed record ItemGone(long Uid) : ItemChange(Uid)
{
    internal override void Write(WireWriter writer) => writer.Byte(1);
}

public sealed record ItemCount(long Uid, int Quantity) : ItemChange(Uid)
{
    internal override void Write(WireWriter writer) => writer.Byte(2).Short(Quantity);
}

/// <summary>Something for quests that a character has: its client keeps them apart, by their kind and in no bag.</summary>
/// <param name="Quantity">How many there are now.</param>
/// <param name="IsNew">Whether there were none before.</param>
public sealed record QuestItemChange(int Kind, int Quantity, bool IsNew = false) : ItemChange(0)
{
    private const byte Added = 0, Removed = 1, Counted = 2;

    internal override void Write(WireWriter writer)
    {
        writer.Byte(Quantity <= 0 ? Removed : IsNew ? Added : Counted).Int(Kind);
        if (Quantity > 0)
            writer.Short(Quantity);
    }
}

/// <summary>The same for what all the characters of the account share.</summary>
/// <param name="By">How many more there are, or less.</param>
public sealed record AccountItemChange(int Kind, int By) : ItemChange(0)
{
    internal override void Write(WireWriter writer) => writer.Int(Kind).Int(By);
}

/// <summary>What changes among the things for quests of a character.</summary>
public sealed record QuestItemChanges(long CharacterId, IReadOnlyList<QuestItemChange> Changes) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId);
        foreach (QuestItemChange change in Changes)
            change.Write(writer);
    }
}

public sealed record AccountItemChanged(AccountItemChange Change) : IToClient
{
    public void Write(WireWriter writer) => Change.Write(writer);
}

/// <summary>The things for quests that all the characters of the account share, by their kind.</summary>
public sealed record KnownAccountItems(IReadOnlyDictionary<int, int> Known) : IToClient
{
    /// <summary>The place of this among all that the client keeps with the account.</summary>
    private const int InventoryBlock = 4;

    public void Write(WireWriter writer)
    {
        var all = new ProtoWriter();
        foreach ((int kind, int quantity) in Known)
            all.Message(1, new ProtoWriter().Number(1, kind).Number(2, quantity));
        writer.Int(1).Int(InventoryBlock).Block(all.ToArray());
    }
}

/// <summary>What changes in the bags of the player and of its heroes: the client finds by itself whose each item and each bag is.</summary>
/// <param name="Announced">Whether the client tells of it on the screen.</param>
public sealed record InventoryChanges(IReadOnlyList<ItemChange> Changes, bool Announced) : IToClient
{
    /// <summary>Whose the things for quests among them are; 0 is of the one played.</summary>
    public long CharacterId { get; init; }

    /// <summary>These changes in as many messages as they need: what is for quests goes in others.</summary>
    /// <param name="bags">What tells of those of the bags.</param>
    public static IEnumerable<IToClient> Apart(long characterId, IReadOnlyList<ItemChange> changes, Func<IReadOnlyList<ItemChange>, IToClient> bags)
    {
        List<ItemChange> own = [.. changes.Where(change => change is not (QuestItemChange or AccountItemChange))];
        if (own.Count > 0)
            yield return bags(own);
        List<QuestItemChange> quests = [.. changes.OfType<QuestItemChange>()];
        if (quests.Count > 0)
            yield return new QuestItemChanges(characterId, quests);
        foreach (AccountItemChange change in changes.OfType<AccountItemChange>())
            yield return new AccountItemChanged(change);
    }

    /// <summary>The client keeps a single change for each number: how many there are of something just put goes with its putting.</summary>
    public static IReadOnlyList<ItemChange> Joined(IReadOnlyList<ItemChange> changes)
    {
        List<ItemChange> all = [];
        foreach (ItemChange change in changes)
            if (change is ItemCount count && all.FindLastIndex(each => each.Uid == change.Uid) is >= 0 and var at && all[at] is ItemPut put)
                all[at] = put with { Item = put.Item with { Quantity = count.Quantity } };
            else
                all.Add(change);
        return all;
    }

    public void Write(WireWriter writer)
    {
        writer.Bool(Announced);
        foreach (ItemChange change in Joined(Changes))
        {
            writer.Long(change.Uid);
            change.Write(writer);
        }
    }
}

/// <summary>A bag that was carried is an item now: its client does the changes, which put it in another, and then takes the bag away.</summary>
/// <param name="CharacterId">Whose the bag it goes to is.</param>
public sealed record BagPutAway(long CharacterId, long Bag, IReadOnlyList<ItemChange> Changes) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId).Long(Bag);
        foreach (ItemChange change in InventoryChanges.Joined(Changes))
        {
            writer.Long(change.Uid);
            change.Write(writer);
        }
    }
}

/// <summary>A character carries another bag, which was an item until now.</summary>
public sealed record BagCarried(long CharacterId, BagSheet Bag) : IToClient
{
    public void Write(WireWriter writer)
    {
        var bag = new WireWriter();
        Bag.Write(bag);
        writer.Long(CharacterId).Block(bag.ToArray());   // what changes in the others would go after
    }
}

/// <summary>Numbers for the client to give to the items it splits.</summary>
public sealed record MoreUids(IReadOnlyList<long> Uids) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Bool(false).Byte(Uids.Count);             // besides those it still has
        foreach (long uid in Uids)
            writer.Long(uid);
    }
}

/// <summary>An item somebody is seen to wear.</summary>
/// <param name="Look">The cosmetic it is seen as; 0 is as it is.</param>
public readonly record struct WornPiece(int Position, int Kind, int Look = 0)
{
    internal void Write(WireWriter writer) => writer.Byte(Position).Int(Kind).Int(Look);
}

/// <summary>What everybody sees somebody wear.</summary>
public sealed record WornSeen(long ActorId, IReadOnlyList<WornPiece> Items) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(ActorId).Byte(Items.Count);
        foreach (WornPiece piece in Items)
            piece.Write(writer);
    }
}

/// <summary>To carry a bag that is still an item inside another.</summary>
/// <param name="Slot">Which of the places for bags.</param>
public readonly record struct CarryBagRequest(long Uid, long From, long CharacterId, int Slot)
{
    public static CarryBagRequest Read(WireReader body) => new(body.Long(), body.Long(), body.Long(), (sbyte)body.Byte());
}

/// <summary>To put an empty bag inside another, as an item.</summary>
public readonly record struct PutBagAwayRequest(long Into, long Uid, int Place)
{
    public static PutBagAwayRequest Read(WireReader body)
    {
        var (into, uid) = (body.Long(), body.Long());
        body.Long();                                     // the two of them again
        body.Long();
        return new(into, uid, (sbyte)body.Byte());
    }
}

/// <summary>
/// An item put in another place. The client has done it already, by the same rules as the server; when only some of
/// them go, it has also given a number to those.
/// </summary>
public readonly record struct MoveItemRequest(long Uid, long To, long From, int Place, long Apart, int Quantity)
{
    public static MoveItemRequest Read(WireReader body)
    {
        var (uid, to, from, place) = (body.Long(), body.Long(), body.Long(), body.Short());
        return body.Bool() ? new(uid, to, from, place, body.Long(), body.Short()) : new(uid, to, from, place, 0, 0);
    }
}

/// <summary>An item dropped on a bag, wherever there is room in it.</summary>
public readonly record struct DropOnBagRequest(long Bag, int Slot, long Uid)
{
    public static DropOnBagRequest Read(WireReader body) => new(body.Long(), body.Byte(), body.Long());
}

/// <summary>The bags put in order, by one of the client's ways.</summary>
public readonly record struct SortBagsRequest(int Order, long CharacterId, int Bags)
{
    public static SortBagsRequest Read(WireReader body) => new(body.Byte(), body.Long(), body.Byte());
}

public readonly record struct LockItemsRequest(long CharacterId, IReadOnlyList<long> Uids, bool Locked)
{
    public static LockItemsRequest Read(WireReader body)
    {
        long character = body.Long();
        long[] uids = [.. Enumerable.Range(0, body.Short()).Select(_ => body.Long())];
        return new(character, uids, body.Bool());
    }
}
