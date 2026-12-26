using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>The player puts a bag in order.</summary>
/// <param name="Order">By what, even from the least and odd from the most.</param>
/// <param name="Slot">Which of the bags it carries, by its place; 255 for all of them.</param>
public readonly record struct SortBagRequest(int Order, long CharacterId, int Slot)
{
    public static SortBagRequest Read(WireReader body) => new(body.Byte(), body.Long(), body.Byte());
}

/// <summary>The player hands some items from one of its characters to another.</summary>
/// <param name="Bag">The bag they go to; below 0 for any with room.</param>
public sealed record HandItemsRequest(long To, long From, IReadOnlyList<long> Uids, long Bag)
{
    public static HandItemsRequest Read(WireReader body)
    {
        long to = body.Long(), from = body.Long();
        var uids = new long[Math.Max((short)0, body.Short())];
        for (int at = 0; at < uids.Length; at++)
            uids[at] = body.Long();
        return new HandItemsRequest(to, from, uids, body.Long());
    }
}
