using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>What can be done with the sockets of an item; each gives back the item as it is after, or null when it cannot be done.</summary>
public static class Enchanting
{
    /// <summary>What the bonuses are made of.</summary>
    public const int Shards = 27083;

    /// <summary>How many changes an item given up is worth, and how much of the shards comes back when a bonus goes down.</summary>
    public const int ChargesEach = 7;
    private const double ComesBack = 0.9;

    /// <summary>How many times what is drawn at random is drawn again to have something new.</summary>
    private const int Draws = 15;

    /// <summary>What it costs to go from some shards to others; below zero is what comes back.</summary>
    public static int Cost(int before, int after) => after >= before ? after - before : (int)Math.Ceiling((after - before) * ComesBack);

    /// <summary>Puts bonuses in the sockets.</summary>
    /// <param name="atTable">Away from a table the empty ones can be filled and the others can go up, but nothing goes down or gives its place to another.</param>
    public static (OwnedItem Item, int Cost)? WithBonuses(OwnedItem item, Item kind, IReadOnlyDictionary<int, (int Bonus, int Shards)> wanted, Func<int, Item?> kindOf, bool atTable)
    {
        Socket[] sockets = [.. item.Sockets];
        int cost = 0;
        foreach (var (at, (bonus, shards)) in wanted)
        {
            if (at >= sockets.Length)
                return null;
            Socket before = sockets[at];
            if (!atTable && before.Rune != 0 && (bonus != before.Rune || shards < before.Shards))
                return null;
            if (bonus == 0)
            {
                cost += Cost(before.Shards, 0);
                sockets[at] = new Socket(before.Colour);
                continue;
            }

            if (kindOf(bonus)?.SocketBonus is not { } rules || rules.LevelWith(shards) is var level && (level == 0 || level > rules.HighestIn(kind.Level))
                || (before.Colour != SocketRolls.White && before.Colour != rules.Colour))
                return null;
            cost += Cost(before.Shards, shards);
            sockets[at] = before with { Rune = bonus, Shards = shards };
        }

        return (item with { Sockets = sockets }, cost);
    }

    /// <summary>One of the changes that take a charge.</summary>
    public static OwnedItem? Changed(OwnedItem item, Item kind, SocketAction action, Random dice)
    {
        if (item.Charges <= 0 || item.Sockets.Count == 0)
            return null;
        OwnedItem? after = action switch
        {
            SocketAction.More when item.Sockets.Count < kind.MostSockets => WithSockets(item, SocketRolls.Count(kind, dice), dice),
            SocketAction.Colours when item.Sublimation == 0 && item.Sockets.All(socket => socket.Shards == 0) && item.Sockets.Any(socket => socket.Colour != SocketRolls.White) =>
                item with { Sockets = DrawnAgain(item.Sockets, () => [.. item.Sockets.Select(_ => new Socket(SocketRolls.Colour(dice)))]) },
            SocketAction.Order when item.Sublimation == 0 && item.Sockets.Select(socket => socket.Colour).Distinct().Count() > 1 =>
                item with { Sockets = DrawnAgain(item.Sockets, () => { Socket[] mixed = [.. item.Sockets]; dice.Shuffle(mixed); return mixed; }) },
            _ => null,
        };
        return after is null ? null : after with { Charges = item.Charges - 1 };
    }

    private static OwnedItem WithSockets(OwnedItem item, int count, Random dice) =>
        item with { Sockets = [.. item.Sockets, .. Enumerable.Range(0, Math.Max(0, count - item.Sockets.Count)).Select(_ => new Socket(SocketRolls.Colour(dice)))] };

    private static Socket[] DrawnAgain(IReadOnlyList<Socket> before, Func<Socket[]> draw)
    {
        Socket[] after = draw();
        for (int left = Draws; left > 0 && after.SequenceEqual(before); left--)
            after = draw();
        return after;
    }

    /// <summary>What an item gets when another one like it is given up.</summary>
    /// <param name="sublimationOf">What each sublimation asks for: with one, only the sockets it needs keep their colour.</param>
    public static OwnedItem? Improved(OwnedItem item, Item kind, SacrificeRequest asked, Random dice, Func<int, Sublimation?> sublimationOf) => asked.For switch
    {
        _ when item.Sockets.Count == 0 => null,
        SacrificeFor.Charges when item.Charges == 0 => item with { Charges = ChargesEach },
        SacrificeFor.Socket when item.Sockets.Count < kind.MostSockets => WithSockets(item, item.Sockets.Count + 1, dice),
        SacrificeFor.Colour when asked.Socket < item.Sockets.Count && asked.Colour is >= SocketRolls.Red and <= SocketRolls.Blue && item.Sockets[asked.Socket] is { Shards: 0 } socket
            && socket.Colour != asked.Colour && socket.Colour != SocketRolls.White && !Holds(item, asked.Socket, item.Sublimation == 0 ? null : sublimationOf(item.Sublimation)) =>
            item with { Sockets = [.. item.Sockets.Select((each, at) => at == asked.Socket ? new Socket(asked.Colour) : each)] },
        _ => null,
    };

    /// <summary>Whether a sublimation would not go with its item any more without the colour of one of the sockets.</summary>
    private static bool Holds(OwnedItem item, int socket, Sublimation? sublimation) =>
        sublimation is not null && !FitsColours(sublimation, [.. item.Sockets.Select((each, at) => at == socket ? 0 : each.Colour)]);

    /// <summary>Whether a sublimation can go with an item.</summary>
    public static bool Suits(Sublimation sublimation, OwnedItem item, Item kind) => sublimation switch
    {
        { Epic: true } => kind.Rarity == Item.Epic,
        { Relic: true } => kind.Rarity == Item.Relic,
        _ => item.Sockets.Count > 0 && FitsColours(sublimation, [.. item.Sockets.Select(socket => socket.Colour)]),
    };

    private static bool FitsColours(Sublimation sublimation, int[] colours) => Enumerable.Range(0, Math.Max(0, colours.Length - sublimation.Colours.Count + 1)).Any(from =>
        sublimation.Colours.Select((colour, at) => colour == 0 || colours[from + at] is var has && (has == SocketRolls.White || has == colour)).All(fits => fits));

    public static OwnedItem? Sublimated(OwnedItem item, Item kind, Item with) =>
        with.Sublimation is not { } sublimation || !Suits(sublimation, item, kind) || with.Id == (sublimation.IsSpecial ? item.SpecialSublimation : item.Sublimation) ? null
            : sublimation.IsSpecial ? item with { SpecialSublimation = with.Id } : item with { Sublimation = with.Id };
}
