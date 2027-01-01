using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Items;

/// <summary>An item somebody has: which, how many and where.</summary>
/// <param name="Kind">Its row in the table of items.</param>
public sealed record OwnedItem(long Uid, long Owner, int Kind)
{
    /// <summary>For <see cref="Bag"/>: it is among the equipment; or it is itself one of the bags, and its place is which.</summary>
    public const long Worn = 0, IsBag = -1;

    /// <summary>And also that it is one of the things for quests, which are in no bag.</summary>
    public const long ForQuests = -2, Pending = -3;

    /// <summary>Whose are those that an account shares: a number that nobody else has.</summary>
    public static long OwnerOfShared(long account) => -(1L << 40) - account;

    public int Quantity { get; init; } = 1;

    /// <summary>The bag it is in, by its number.</summary>
    public long Bag { get; init; }
    public int Place { get; init; }

    /// <summary>The elements it gives mastery and resistance in, for those that give it in only some; a bit for each.</summary>
    public int Damage { get; init; }
    public int Resistance { get; init; }

    /// <summary>Its sockets, once they have been revealed.</summary>
    public IReadOnlyList<Socket> Sockets { get; init; } = [];

    /// <summary>The sublimations it has, by their items, and the changes of its sockets that are left.</summary>
    public int Sublimation { get; init; }
    public int SpecialSublimation { get; init; }
    public int Charges { get; init; }

    /// <summary>When it is a pet or a mount, how it is.</summary>
    public PetSheet? Pet { get; init; }

    /// <summary>The experience of the companion in it, when it has been out before.</summary>
    public long? Companion { get; init; }

    /// <summary>The item it has been given the looks of; 0 when it has its own.</summary>
    public int Look { get; init; }

    /// <summary>Whether its player keeps it from being sold or thrown away.</summary>
    public bool Locked { get => AccountBound || field; init; }
    public bool AccountBound { get; init; }
    internal int LockCode => AccountBound ? 2 : Locked ? 1 : 0;

    /// <summary>How much work somebody has put in it: what is used up to make something else is what has least.</summary>
    internal int Care => Sublimation != 0 || SpecialSublimation != 0 ? 1_000 + Sockets.Sum(socket => socket.Shards) : Sockets.Sum(socket => 10 + socket.Shards);

    public ItemSheet Sheet => new(Uid, Kind, Quantity) { Companion = Companion, Damage = Damage, Resistance = Resistance, Sockets = Sockets, Sublimation = Sublimation, SpecialSublimation = SpecialSublimation, Charges = Charges, Pet = Pet, Look = Look };

    /// <summary>Whether both could be together in one place.</summary>
    public bool Is(OwnedItem other) => AccountBound == other.AccountBound && Pet is null && other.Pet is null && Companion is null && other.Companion is null && (Kind, Damage, Resistance, Look) == (other.Kind, other.Damage, other.Resistance, other.Look) && !Sheet.IsEnchanted && !other.Sheet.IsEnchanted;
}

/// <summary>Where the items and the money are kept.</summary>
public interface IWakfuItems
{
    IReadOnlyList<OwnedItem> Of(long characterId);
    IReadOnlyList<OwnedItem> Waiting(long characterId);

    /// <summary>A number that no item has had.</summary>
    long NextUid();

    /// <summary>Keeps some items as they are now and forgets others, all or none.</summary>
    void Save(IEnumerable<OwnedItem> changed, IEnumerable<long> gone);

    /// <summary>Apply a change only if every input still matches the saved inventory.</summary>
    /// <param name="orbs">The orbs of glory that it costs, of the character that <paramref name="payer"/> says.</param>
    bool Replace(IReadOnlyList<OwnedItem> before, IReadOnlyList<OwnedItem> after, long account = 0, long debit = 0, long credit = 0, long payer = 0, long orbs = 0);

    /// <summary>Move both purses and the affected stacks in a single transaction.</summary>
    bool Exchange(long first, long second, long offered, long returned,
        IReadOnlyList<OwnedItem> before, IReadOnlyList<OwnedItem> after);

    /// <summary>The purse is of the account, whichever its character.</summary>
    long Kamas(long accountId);

    /// <summary>Puts in the purse, or takes out with a number below zero; null, and nothing done, when there is not enough.</summary>
    long? Pay(long accountId, long amount);

    /// <summary>The orbs of glory are of each character.</summary>
    long Orbs(long characterId);

    /// <summary>Gives orbs, or takes them with a number below zero; null, and nothing done, when there are not enough.</summary>
    long? PayOrbs(long characterId, long amount);

    /// <summary>
    /// Turns into what each has the orbs that it carries as items, which is how they were given once. Those of the chest that the whole account shares are for
    /// the one that comes in. All or nothing: what is cut in the middle is as it was, and the next time does it.
    /// </summary>
    /// <returns>Whether there were any, and whether some were in that chest.</returns>
    (bool Any, bool InChest) GatherOrbs(long accountId, long comes, IReadOnlyList<long> characters, int kind);
}
