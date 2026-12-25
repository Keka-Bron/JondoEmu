using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>The player attacks somebody it sees.</summary>
public sealed record FightAttackRequest(long TargetId, Cell Cell)
{
    public static FightAttackRequest Read(WireReader body) => new(body.Long(), Cell.Read(body));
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
