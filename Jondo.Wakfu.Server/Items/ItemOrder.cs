using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>What the client puts items in order by, in bags and in chests.</summary>
public sealed class ItemOrder(ItemBook book, ItemEffects? effects)
{
    private Item? KindOf(OwnedItem item) => book.Items.GetValueOrDefault(item.Kind);

    public IComparable Rarity(OwnedItem item) => KindOf(item)?.Rarity ?? 0;

    public IComparable Type(OwnedItem item) => KindOf(item) is { } kind ? book.Types.GetValueOrDefault(kind.Type)?.Order ?? 0 : 0;

    public IComparable Level(OwnedItem item) =>
        item.Pet is { } pet && book.Pets.GetValueOrDefault(item.Kind) is { } its ? its.LevelOf(pet) : KindOf(item)?.Level ?? 0;

    /// <summary>First how many sockets there are, then how many of them take anything, and then how much is in them.</summary>
    public static long Sockets(OwnedItem item) =>
        10_000_000L * item.Sockets.Count + 1_000_000L * item.Sockets.Count(socket => socket.Colour == SocketRolls.White) + Math.Min(999_999, Shards(item));

    public static int Shards(OwnedItem item) => item.Sockets.Sum(socket => socket.Shards);

    /// <summary>First the items with the best sublimations, then the scrolls of them, then what could have one, and last the others.</summary>
    public IComparable Sublimation(OwnedItem item)
    {
        const int within = 100;
        if (within * (LevelOf(item.Sublimation) + LevelOf(item.SpecialSublimation)) is > 0 and var worth)
            return worth;
        return KindOf(item) is not { } kind ? -1 : kind.Sublimation is not null ? LevelOf(kind.Id)
            : book.Types.GetValueOrDefault(kind.Type) is { Positions.Count: > 0 } ? 0 : -1;
    }

    /// <summary>The level of the state that a sublimation gives.</summary>
    private int LevelOf(int sublimation) =>
        book.Items.GetValueOrDefault(sublimation) is { } scroll && effects?.EffectsOf(scroll).FirstOrDefault() is { Values.Count: > 1 } effect ? effect.Values[1].Rounded(1) : 0;
}
