using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Somebody wants to exchange things with the player.</summary>
public sealed record ExchangeInvitation(long Id, long FromId) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Id).Long(FromId);
}

/// <summary>What has come of asking for an exchange.</summary>
public sealed record ExchangeAnswer(long Id, byte Answer, long FirstId, long SecondId) : IToClient
{
    public const byte Asked = 0, Busy = 1, Refused = 2, Accepted = 3, Ignored = 4;

    public void Write(WireWriter writer) => writer.Long(Id).Byte(Answer).Long(FirstId).Long(SecondId);
}

public sealed record ExchangeEnd(long Id, byte Reason) : IToClient
{
    public const byte Done = 0, LeftByFirst = 1, LeftBySecond = 2, Failed = 3;

    public void Write(WireWriter writer) => writer.Long(Id).Byte(Reason);
}

/// <summary>Somebody puts something in its side of an exchange, or takes it back.</summary>
public abstract record ExchangeItem(long Id, long UserId, long Uid, int Kind, int Quantity) : IToClient
{
    /// <summary>What an item may have besides its number, its kind and how many it is.</summary>
    private const int Parts = 8;

    public void Write(WireWriter writer) =>
        writer.Long(Id).Long(UserId).Byte(0).Short(Quantity).Long(Uid).Int(Kind).Short(Quantity).Raw(new byte[Parts]);
}

public sealed record ExchangeItemAdded(long Id, long UserId, long Uid, int Kind, int Quantity) : ExchangeItem(Id, UserId, Uid, Kind, Quantity);

public sealed record ExchangeItemRemoved(long Id, long UserId, long Uid, int Kind, int Quantity) : ExchangeItem(Id, UserId, Uid, Kind, Quantity);

public sealed record ExchangeKamas(long Id, long UserId, long Kamas) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Id).Long(UserId).Byte(0).Long(Kamas);
}

public sealed record ExchangeReady(long Id, long UserId, bool Ready) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Id).Long(UserId).Bool(Ready);
}

/// <summary>About one thing of an exchange.</summary>
public sealed record ExchangeItemRequest(long Uid, long Id, int Quantity)
{
    public static ExchangeItemRequest Read(WireReader body) => new(body.Long(), body.Long(), body.Short());
}

public sealed record ExchangeItemsRequest(long Id, IReadOnlyList<long> Uids)
{
    public static ExchangeItemsRequest Read(WireReader body)
    {
        long id = body.Long();
        var uids = new long[Math.Clamp(body.Int(), 0, body.Left / sizeof(long))];
        for (int at = 0; at < uids.Length; at++)
            uids[at] = body.Long();
        return new(id, uids);
    }
}
