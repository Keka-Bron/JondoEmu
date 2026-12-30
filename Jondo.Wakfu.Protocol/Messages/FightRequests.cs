using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Somebody shows a cell to those of its side, for a moment.</summary>
public sealed record CellShown(int FightId, Cell Cell, long ById) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        Cell.Write(writer);
        writer.Long(ById);
    }
}

/// <summary>The player attacks somebody it sees.</summary>
/// <param name="Locks">Whether the player has its own fights locked by themselves, which is one of its options.</param>
public sealed record FightAttackRequest(long TargetId, Cell Cell, bool Locks = false)
{
    public static FightAttackRequest Read(WireReader body) => new(body.Long(), Cell.Read(body), body.Left > 0 && body.Bool());
}

/// <summary>A fighter is wanted on another cell before the fight starts.</summary>
public sealed record FightPlacementRequest(long FighterId, Cell Cell)
{
    public static FightPlacementRequest Read(WireReader body) => new(body.Long(), Cell.Read(body));
}

public sealed record FightReadyRequest(bool Ready)
{
    public static FightReadyRequest Read(WireReader body) => new(body.Bool());
}

/// <summary>A fighter uses something it wears or carries on a cell.</summary>
/// <param name="ItemUid">The item itself, by its own number.</param>
public sealed record FightItemUseRequest(long FighterId, long ItemUid, Cell Target)
{
    /// <param name="skilled">Whether it comes with the skill it is used through.</param>
    public static FightItemUseRequest Read(WireReader body, bool skilled)
    {
        long fighter = body.Long();
        if (skilled)
            body.Long();
        long item = body.Long();
        body.Byte();
        return new(fighter, item, Cell.Read(body));
    }
}

/// <summary>The player has one of its fighters look another way, with the arrows or the keys.</summary>
public sealed record FightDirectionRequest(long FighterId, int Direction)
{
    public static FightDirectionRequest Read(WireReader body) => new(body.Long(), body.Byte());
}

/// <summary>A fighter wants to walk along those cells.</summary>
public sealed record FighterPathRequest(long FighterId, IReadOnlyList<Cell> Path)
{
    private const int CellSize = 10;

    public static FighterPathRequest Read(WireReader body)
    {
        long fighter = body.Long();
        List<Cell> path = [];
        while (body.Left >= CellSize)
            path.Add(Cell.Read(body));
        return new FighterPathRequest(fighter, path);
    }
}

public sealed record FighterTurnEndRequest(long FighterId, short Round)
{
    public static FighterTurnEndRequest Read(WireReader body) => new(body.Long(), body.Short());
}

public sealed record FightSpellCastRequest(long CasterId, long SpellUid, Cell Target)
{
    public static FightSpellCastRequest Read(WireReader body) => new(body.Long(), body.Long(), Cell.Read(body));
}
