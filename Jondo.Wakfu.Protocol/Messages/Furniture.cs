using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>The account may put some more pieces of furniture, by their items.</summary>
public sealed record FurnitureLearnt(params IReadOnlyList<int> Items) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Items.Count);
        foreach (int item in Items)
            writer.Int(item);
        writer.Bool(false);
    }
}

/// <summary>The player puts a piece of furniture in its haven bag.</summary>
public readonly record struct FurniturePutRequest(int Item, long Model, int X, int Y, short Altitude, int Turn)
{
    public static FurniturePutRequest Read(WireReader body) => new(body.Int(), body.Long(), body.Int(), body.Int(), body.Short(), body.Int());
}

/// <summary>The player puts one it has already put somewhere else.</summary>
public readonly record struct FurnitureMoveRequest(long Uid, int X, int Y, short Altitude, int Turn)
{
    public static FurnitureMoveRequest Read(WireReader body) => new(body.Long(), body.Int(), body.Int(), body.Short(), body.Int());
}

/// <summary>The player puts a piece of furniture in its ranch.</summary>
public readonly record struct RanchFurnishRequest(int Item, int Turn, int X, int Y)
{
    public static RanchFurnishRequest Read(WireReader body) => new(body.Int(), body.Int(), body.Int(), body.Int());
}

/// <summary>There is one more in a ranch, or it could not be put.</summary>
public sealed record RanchFurnished(long World, int Sector, RanchPiece? Piece) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Bool(Piece is not null);
        if (Piece is null)
            return;
        Piece.Write(writer);
        writer.Int(Sector);
    }
}

/// <summary>One of a ranch has another place, or stays where it was.</summary>
public sealed record RanchFurnitureMoved(long World, int Sector, long Uid, RanchPiece? Piece) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Bool(Piece is not null).Long(Uid);
        if (Piece is not null)
            writer.Byte(Piece.Direction).Int(Piece.X).Int(Piece.Y).Int(Sector);
    }
}

/// <summary>One of a ranch is there no more, or could not be taken away.</summary>
public sealed record RanchFurnitureGone(long World, int Sector, long? Uid) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Bool(Uid is not null);
        if (Uid is { } uid)
            writer.Long(uid).Int(Sector).Bool(true);
    }
}
