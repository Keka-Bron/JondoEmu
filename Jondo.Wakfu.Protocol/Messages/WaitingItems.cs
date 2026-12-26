using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Items that wait for room in the bags of a character: the client opens a window for them as soon as there is one.</summary>
public sealed record ItemsWait(long CharacterId, IReadOnlyList<ItemSheet> Items) : IToClient
{
    private const int Added = 0;

    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId);
        foreach (ItemSheet item in Items)
        {
            writer.Byte(Added);
            item.Write(writer);
        }
    }
}

/// <summary>Some of what waited does no longer: how many are left of each.</summary>
public sealed record WaitingTaken(long CharacterId, IReadOnlyList<(long Uid, int Left)> Items) : IToClient
{
    /// <summary>For the bag it goes to: none, as what the bags get is told apart.</summary>
    private const int Gone = 1, Fewer = 2, Nowhere = -1;

    public void Write(WireWriter writer)
    {
        writer.Long(CharacterId);
        foreach (var (uid, left) in Items)
        {
            writer.Byte(left > 0 ? Fewer : Gone).Long(uid);
            if (left > 0)
                writer.Short(left);
            writer.Long(Nowhere).Short(Nowhere);
        }
    }
}

/// <summary>To put something that waits in a place of a bag.</summary>
public readonly record struct WaitingMoveRequest(long Uid, int Quantity, long Bag, int Place)
{
    public static WaitingMoveRequest Read(WireReader body)
    {
        (long uid, int quantity) = (body.Long(), body.Short());
        body.Byte();
        return new(uid, quantity, body.Long(), body.Short());
    }
}
