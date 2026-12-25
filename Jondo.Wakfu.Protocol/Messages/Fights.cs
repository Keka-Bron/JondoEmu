using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What the client calls the kinds of fight; each has its own rules on its side.</summary>
public enum FightKind
{
    Duel = 65,

    /// <summary>Against monsters, losing nothing when beaten.</summary>
    Monsters = 24,
}

/// <summary>A cell with its height.</summary>
public readonly record struct Cell(int X, int Y, short Altitude)
{
    public void Write(WireWriter writer) => writer.Int(X).Int(Y).Short(Altitude);

    public static Cell Read(WireReader body) => new(body.Int(), body.Int(), body.Short());
}

/// <summary>Anything told of one fight begins by its number.</summary>
public abstract record FightNotice(int FightId) : IToClient
{
    public virtual void Write(WireWriter writer) => writer.Int(FightId);
}

/// <summary>Something done in a fight. The client plays them in order, each one numbered.</summary>
public abstract record FightAction(int FightId, int Number) : FightNotice(FightId)
{
    private const int NoTrigger = -1;

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Int(Number).Int(NoTrigger);
    }
}

/// <summary>The square of ground a fight takes, cell by cell from the first corner.</summary>
public sealed record FightGround(long World, int X, int Y, int Width, int Height, IReadOnlyList<ushort> Cells)
{
    /// <summary>A cell out of the fight; the others say which floor of theirs is the ground.</summary>
    public const ushort Outside = 0xFFFF;

    /// <summary>No side starts from there.</summary>
    public const byte NoSide = 0xFF;

    /// <summary>Which side may start from each cell.</summary>
    public required IReadOnlyList<byte> Sides { get; init; }

    public short LowestAltitude { get; init; }
    public short HighestAltitude { get; init; }

    /// <summary>Where each fighter stands, by its place in the fight.</summary>
    public IReadOnlyList<(int Slot, int Cell)> Standing { get; init; } = [];

    public byte[] Pack()
    {
        var writer = new WireWriter()
            .Short((int)World).Short(0).Int(X).Int(Y).Int(Width).Int(Height)
            .Short(LowestAltitude).Short(HighestAltitude).Short(Cells.Count);
        foreach (ushort cell in Cells)
            writer.Short(cell);
        writer.Bool(true);
        foreach (byte side in Sides)
            writer.Byte(side);
        writer.Bool(false);                              // the client reads the ground from its own files
        writer.Byte(0).Byte(0);
        writer.Byte(Standing.Count);
        foreach (var (slot, cell) in Standing)
            writer.Byte(slot).Int(cell);
        return writer.ToArray();
    }
}

/// <summary>Whose turn it is and who comes after.</summary>
public sealed record FightTimeline(short Round, int Turns, IReadOnlyList<(long Id, int Initiative)> Order, int Current)
{
    public byte[] Pack()
    {
        var writer = new WireWriter().Short(Round).Int(Turns).Byte(0).Long(0);
        foreach (int _ in Enumerable.Range(0, 2))        // the order of this round, and the one of the next
        {
            writer.Byte(Order.Count);
            foreach (var (id, _) in Order)
                writer.Long(id);
        }

        writer.Byte(Order.Count);
        foreach (var (id, _) in Order)
            writer.Long(id).Short(Round);                // the last round each one has begun
        writer.Byte(Current);
        writer.Byte(0);                                  // summoners
        writer.Byte(Order.Count);
        foreach (var (id, initiative) in Order)
            writer.Long(id).Int(initiative);
        return writer.ToArray();
    }
}

/// <summary>One of those who fight; its data is a serialized character of the fighter's form.</summary>
public sealed record FightMember(long Id, int Team, byte[] Data)
{
    public const int InPlay = 1;

    /// <summary>No effect running on it.</summary>
    internal static readonly byte[] NoEffects = new WireWriter().Short(0).ToArray();
}

public sealed record FightCreation(
    int FightId, FightKind Kind, FightGround Ground, FightTimeline Timeline, IReadOnlyList<FightMember> Members,
    long AttackerId, long AttackedId) : FightNotice(FightId)
{
    /// <summary>One of the client's own drawings for the edge of a fight.</summary>
    public long Border { get; init; } = 44;

    /// <summary>The edge can be hit like anybody, so its number must be nobody else's.</summary>
    private const long BorderIds = 1L << 48;

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        byte[] ground = Ground.Pack(), timeline = Timeline.Pack();
        writer.Byte((int)Kind).Long(FightId).Long(Border).Long(BorderIds | (uint)FightId);
        writer.Block(ground).Short(timeline.Length).Raw(timeline);
        writer.Long(AttackerId).Long(AttackedId).Bool(false); // not coming back to it
        writer.Byte(Members.Count);
        foreach (FightMember member in Members)
        {
            writer.Long(member.Id).Byte(0).Byte(member.Team).Byte(FightMember.InPlay);
            writer.Short(member.Data.Length).Raw(member.Data);
            writer.Short(FightMember.NoEffects.Length).Raw(FightMember.NoEffects);
        }

        writer.Byte(0).Byte(0).Byte(0).Int(0);           // things of the ground, two kinds of leave to pass, and zones
    }
}

public sealed record FightCreationEnd(int FightId) : FightNotice(FightId);

public sealed record FightPlacementStart(int FightId, int Milliseconds) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Int(Milliseconds);
    }
}

public sealed record FightPlacementEnd(int FightId) : FightNotice(FightId);

public sealed record FighterReady(int FightId, long FighterId, bool Ready) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Bool(Ready);
    }
}

/// <summary>A fighter is put on a cell while everybody takes place.</summary>
public sealed record FighterPlaced(int FightId, long FighterId, Cell Cell) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        Cell.Write(writer.Long(FighterId));
    }
}

public sealed record FightStart(int FightId, int Turns) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Int(Turns);
    }
}

public sealed record FightRound(int FightId, int Number, short Round, FightTimeline Timeline) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        byte[] timeline = Timeline.Pack();
        writer.Short(Round).Short(timeline.Length).Raw(timeline);
    }
}

/// <summary>Whose turn comes next. The client does not start a turn it was not told to make ready for.</summary>
public sealed record FighterTurnReady(int FightId, int Number, long FighterId, long Milliseconds) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Long(Milliseconds);
    }
}

public sealed record FighterTurnStart(int FightId, int Number, long FighterId, long Milliseconds) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Long(Milliseconds);
    }
}

public sealed record FighterTurnEnd(int FightId, int Number, long FighterId) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Int(0).Int(0);            // time kept for later, and time points
    }
}

/// <summary>A fighter walks; the first cell is where it was.</summary>
public sealed record FighterMove(int FightId, int Number, long FighterId, int Direction, IReadOnlyList<Cell> Path)
    : FightAction(FightId, Number)
{
    private const int Walking = 0;

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Byte(Walking).Byte(Direction);
        foreach (Cell cell in Path)
            cell.Write(writer);
    }
}

public sealed record SpellCast(int FightId, int Number, long CasterId, long SpellUid, int SpellId, int Level, Cell Target)
    : FightAction(FightId, Number)
{
    public bool Critical { get; init; }

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(CasterId).Long(SpellUid).Int(SpellId).Short(Level).Int(Number);
        writer.Bool(false).Bool(Critical);               // not missed
        Target.Write(writer);
    }
}

/// <summary>What an effect does to somebody at once, such as taking health away.</summary>
/// <param name="Kind">The client's number for that kind of effect.</param>
/// <param name="EffectUid">The row of its own table with that very effect.</param>
public sealed record EffectExecution(int FightId, int Number, int Kind, long EffectUid, long CasterId, long TargetId, int Value)
    : FightAction(FightId, Number)
{
    /// <summary>What is spent has no row of its own, and the client takes no effect without one: any does.</summary>
    private const long AnyRow = 223;

    /// <summary>The cells somebody is moved through, the last one where it stays: what pushes and pulls need.</summary>
    public IReadOnlyList<Cell> Path { get; init; } = [];

    /// <summary>Where somebody goes at once; for two that change places, where the caster goes and where the other one does.</summary>
    public Cell? Lands { get; init; }
    public Cell? OtherLands { get; init; }

    /// <summary>The number of an effect that stays, by which it is taken away later; the others need none.</summary>
    public long Uid { get; init; }

    /// <summary>For a state, which one and its level, in one number.</summary>
    public int? State { get; init; }

    /// <summary>The state and its level as the client keeps them together.</summary>
    public static int StateOf(int id, int level) => id << 16 | (level & 0xFFFF);

    /// <summary>What a cast or a walk costs to whoever does it.</summary>
    public static EffectExecution Spend(int fight, int number, long fighter, int action, int movement, int wakfu) =>
        new(fight, number, EffectKind.Spending, AnyRow, fighter, fighter, wakfu << 16 | movement << 8 | action);

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        byte[] bytes = Body();
        writer.Bool(false).Int(Kind).Short(bytes.Length).Raw(bytes); // for real, not only shown
    }

    /// <summary>The effect itself, the same whether it is carried out, put on or taken away.</summary>
    internal byte[] Body()
    {
        ProtoWriter effect = new ProtoWriter()
            .Number(1, Uid != 0 ? Uid : Number).Number(2, EffectUid).Number(3, EffectUid).Number(4, Value).Number(6, CasterId).Number(7, TargetId);
        if (Path.Count > 0)
            effect.Message(8, new ProtoWriter().Message(70, Path.Aggregate(new ProtoWriter(), (path, cell) => path.Message(1, Point(cell)))));
        else if (Lands is { } there)
        {
            ProtoWriter more = new ProtoWriter().Message(15, Point(there)).Flag(33, true);
            effect.Message(8, OtherLands is { } other ? more.Message(23, Point(other)) : more);
        }

        else if (State is { } state)                     // no date and no turns: the client knows how long it is
            effect.Message(8, new ProtoWriter().Number(10, state).Number(13, Uid).Flag(17, false).Flag(18, false).Number(19, 0)
                .Number(21, -1).Number(22, -1).Number(50, 0));
        return effect.ToArray();
    }

    private static ProtoWriter Point(Cell cell) => new ProtoWriter().Number(1, cell.X).Number(2, cell.Y).Number(3, cell.Altitude);
}

/// <summary>An effect that stays is put on somebody, before it is carried out.</summary>
public sealed record EffectApplication(EffectExecution Effect) : FightAction(Effect.FightId, Effect.Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        byte[] body = Effect.Body();
        writer.Int(Effect.Kind).Short(body.Length).Raw(body);
    }
}

/// <summary>An effect that stayed goes, and what it had changed with it.</summary>
public sealed record EffectRemoval(EffectExecution Effect) : FightAction(Effect.FightId, Effect.Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        byte[] body = Effect.Body();
        writer.Int(Effect.Kind).Short(body.Length).Raw(body).Long(Effect.TargetId).Long(Effect.Uid);
    }
}

/// <summary>Somebody has died: until it is told, the client goes on waiting for its turns.</summary>
public sealed record FighterDeath(int FightId, int Number, long FighterId) : FightAction(FightId, Number)
{
    /// <summary>Of the four states of a fighter: playing, knocked out, dead and fled.</summary>
    private const int Dead = 2;

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Byte(Dead);
    }
}

/// <summary>The client plays all it has been told so far.</summary>
public sealed record FightActionsEnd(int FightId) : FightNotice(FightId);

public sealed record FightEnd(int FightId, int Number, IReadOnlyList<long> Winners, IReadOnlyList<long> Losers)
    : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Bool(false);
        foreach (IReadOnlyList<long> side in new[] { Winners, Losers, [] }) // and nobody ran away
        {
            writer.Byte(side.Count);
            foreach (long id in side)
                writer.Long(id);
        }
    }
}

/// <summary>Somebody has learnt from a fight; with a level or more, the client celebrates it.</summary>
public sealed record ExperienceGain(long CharacterId, long Experience, int Levels) : IToClient
{
    public void Write(WireWriter writer) =>
        writer.Bool(false).Byte(1).Long(CharacterId).Long(Experience).Short(Levels).Byte(0); // and none of its spells
}

/// <summary>The health somebody has out of a fight.</summary>
public sealed record HealthNow(long ActorId, int Health, int Most) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(ActorId).Int(Health).Int(Most);
}

/// <summary>The kinds of effect the client knows, by its own numbers.</summary>
public static class EffectKind
{
    public const int NeutralDamage = 1;
    public const int FireDamage = 2;
    public const int EarthDamage = 3;
    public const int WaterDamage = 4;
    public const int AirDamage = 5;
    public const int NeutralHeal = 25;
    public const int Spending = 30;

    public static bool IsDamage(int kind) => kind is >= NeutralDamage and <= AirDamage;
}
