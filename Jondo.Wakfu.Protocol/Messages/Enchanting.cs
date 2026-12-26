using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

public enum SocketAction : byte
{
    More = 0,
    Colours = 1,
    Order = 2,
}

/// <summary>What another item just like it is given up for.</summary>
public enum SacrificeFor : byte
{
    Charges = 0,
    Socket = 1,
    Colour = 2,
}

public enum EnchantingError : byte
{
    None = 0,
    InFight = 1,
    InTrade = 2,
    NotAtTable = 3,
    NoPlayer = 4,
    NoItem = 5,
    WrongItem = 6,
    WrongAction = 7,
    WrongBonus = 8,
}

/// <summary>How an item is after being enchanted; or why it cannot be.</summary>
public abstract record EnchantingDone(EnchantingError Error, long Character, ItemSheet? Item) : IToClient
{
    public virtual void Write(WireWriter writer)
    {
        writer.Byte((int)Error);
        if (Item is null)
            return;
        byte[] sockets = Item.PackSockets().ToArray();
        writer.Long(Character).Long(Item.Uid).Short(sockets.Length).Raw(sockets);
    }
}

public sealed record SocketBonusesDone(EnchantingError Error, long Character = 0, ItemSheet? Item = null) : EnchantingDone(Error, Character, Item);

public sealed record SocketActionDone(EnchantingError Error, long Character = 0, ItemSheet? Item = null, SocketAction Action = default) : EnchantingDone(Error, Character, Item)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        if (Item is not null)
            writer.Byte((int)Action);
    }
}

public sealed record SacrificeDone(EnchantingError Error, long Character = 0, ItemSheet? Item = null, SacrificeFor For = default) : EnchantingDone(Error, Character, Item)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        if (Item is not null)
            writer.Byte((int)For);
    }
}

public sealed record SublimationPut(EnchantingError Error, long Character = 0, ItemSheet? Item = null) : EnchantingDone(Error, Character, Item);

public sealed record SublimationTaken(EnchantingError Error, long Character = 0, ItemSheet? Item = null) : EnchantingDone(Error, Character, Item);

/// <param name="Bonuses">The item of the bonus each socket is to have, and all the shards in it; none empties it.</param>
public sealed record SocketBonusesRequest(long Item, IReadOnlyDictionary<int, (int Bonus, int Shards)> Bonuses)
{
    public static SocketBonusesRequest Read(WireReader body)
    {
        long item = body.Long();
        Dictionary<int, (int, int)> bonuses = [];
        for (int left = body.Byte(); left > 0; left--)
        {
            int socket = body.Byte(), bonus = body.Int();
            bonuses[socket] = (bonus, bonus == 0 ? 0 : body.Int());
        }

        return new(item, bonuses);
    }
}

public sealed record SacrificeRequest(long Item, SacrificeFor For, long Other, int Socket = 0, int Colour = 0)
{
    public static SacrificeRequest Read(WireReader body)
    {
        var asked = new SacrificeRequest(body.Long(), (SacrificeFor)body.Byte(), body.Long());
        return asked.For == SacrificeFor.Colour ? asked with { Socket = body.Byte(), Colour = body.Byte() } : asked;
    }
}
