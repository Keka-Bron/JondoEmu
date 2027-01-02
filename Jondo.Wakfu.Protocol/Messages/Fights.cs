using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What the client calls the kinds of fight; each has its own rules on its side.</summary>
public enum FightKind
{
    Duel = 65,

    /// <summary>Somebody has attacked another who had not agreed to it.</summary>
    Players = 1,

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
    /// <summary>A cell out of the fight, which can be seen through; the others say which floor of theirs is the ground.</summary>
    public const ushort Outside = 0xFEFF;

    /// <summary>The mark of the cells that are the edge of the fight: the client puts there the area that the fight names as such.</summary>
    public const ushort Edge = 0x80;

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

/// <summary>Somebody has marked a cell for those of its side, or taken the mark away.</summary>
/// <param name="Shape">One of those the client has.</param>
public sealed record FightMark(int FightId, Cell Cell, long FighterId, byte Shape, bool Stays) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        Cell.Write(writer);
        writer.Long(FighterId).Byte(Shape).Bool(Stays);
    }
}

/// <summary>Whose turn it is and who comes after.</summary>
public sealed record FightTimeline(short Round, int Turns, IReadOnlyList<(long Id, int Initiative)> Order, int Current)
{
    /// <summary>How far the turns are: none yet, or in the middle of the current one.</summary>
    private const int Initial = 0, InTurn = 1, BetweenTurns = 2;

    /// <summary>The current turn is over, and the next has not begun.</summary>
    public bool Between { get; init; }

    /// <summary>When the current turn is over, by the client's clock; nothing while there is none.</summary>
    public long TurnEnds { get; init; }

    /// <summary>Those knocked out who may still be raised: the round of their next turn, and their place among the others.</summary>
    public IReadOnlyList<(long Id, short Round, int Place)> Waiting { get; init; } = [];

    public byte[] Pack()
    {
        var writer = new WireWriter().Short(Round).Int(Turns).Byte(Between ? BetweenTurns : Current < 0 ? Initial : InTurn).Moment(TurnEnds);
        // Between two turns nobody is playing. Each time it is told of the turns the client puts its camera, at once, on whoever it says that is (aIW.i), and with the one
        // who had just finished the view jumped there and came back after every death. So this round begins with who comes next, and those who have played wait for the next.
        bool nobody = Between && Current >= 0;
        foreach (var round in new[] { Order.Skip(nobody ? Current + 1 : 0).ToList(), Order })   // the order of what is left of this round, and the one of the next
        {
            writer.Byte(round.Count);
            foreach (var (id, _) in round)
                writer.Long(id);
        }

        writer.Byte(Order.Count);
        foreach (var (place, (id, _)) in Order.Index())  // the last round of which each one has ended its turn: the turns left are counted from it (Th.a)
            writer.Long(id).Short(place < Current || place == Current && Between ? Round : Math.Max(0, Round - 1));
        writer.Byte(nobody ? -1 : Current);
        writer.Byte(Waiting.Count);
        foreach (var (id, round, place) in Waiting)
            writer.Long(id).Short(round).Int(nobody && round == Round ? Math.Max(0, place - Current - 1) : place).Short(0);   // and what is to happen on its turn, which nobody asks for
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

    /// <summary>
    /// What is on it when the fight is shown to somebody who was not there. The client puts them on without carrying them out, for what
    /// they change is in its gauges already; only the spells they lend are put again on their bar (cno.eGZ of the client).
    /// </summary>
    public IReadOnlyList<EffectExecution> Effects { get; init; } = [];

    /// <summary>The client reads the length in a short with its sign: what would not fit is left out rather than losing the whole fight.</summary>
    private const int MostBytes = short.MaxValue;

    internal byte[] PackEffects()
    {
        if (Effects.Count == 0)
            return NoEffects;
        int count = 0;
        var all = new WireWriter();
        foreach (EffectExecution effect in Effects)
        {
            byte[] body = (effect with { Done = true }).Body();
            const int around = sizeof(short) + 2 * sizeof(int);
            if (all.Length + body.Length + around + sizeof(short) > MostBytes)
                break;
            all.Int(effect.Kind).Short(body.Length).Raw(body).Int(0); // no date: it is told when it goes
            count++;
        }

        return new WireWriter().Short(count).Raw(all.ToArray()).ToArray();
    }
}

/// <summary>Something that lies on the ground of a fight already going.</summary>
/// <param name="Row">Its row in the client's table, and <paramref name="Uid"/> the number it is known by.</param>
/// <param name="Carrier">Who has it around, or nobody.</param>
public sealed record FightGroundThing(long Row, long Uid, Cell Cell, long OwnerId, int Level, int Direction, long Carrier)
{
    private const int Unlimited = -1;

    /// <summary>What only its kind has at the end, as the client reads it (fD of each kind of area): nothing for most.</summary>
    public byte[] Own { get; init; } = [];

    public byte[] Pack()
    {
        var writer = new WireWriter().Long(Row).Long(Uid);
        Cell.Write(writer);
        writer.Long(OwnerId).Int(Level).Int(Direction).Byte(Unlimited).Long(Carrier);
        return writer.Raw(Own).ToArray();
    }
}

public sealed record FightCreation(
    int FightId, FightKind Kind, FightGround Ground, FightTimeline Timeline, IReadOnlyList<FightMember> Members,
    long AttackerId, long AttackedId) : FightNotice(FightId)
{
    public IReadOnlyList<FightGroundThing> Things { get; init; } = [];

    /// <summary>The area of the client that is the edge of a fight and neither does nor shows anything.</summary>
    public const int NoBorder = 378;

    /// <summary>The area that is all along the edge of the fight.</summary>
    public int Border { get; init; } = NoBorder;

    /// <summary>The edge can be hit like anybody, so its number must be nobody else's.</summary>
    public static long BorderOf(int fightId) => 1L << 48 | (uint)fightId;

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        byte[] ground = Ground.Pack(), timeline = Timeline.Pack();
        writer.Byte((int)Kind).Long(FightId).Long(Border).Long(BorderOf(FightId));
        writer.Block(ground).Short(timeline.Length).Raw(timeline);
        writer.Long(AttackerId).Long(AttackedId).Bool(false); // not coming back to it
        writer.Byte(Members.Count);
        foreach (FightMember member in Members)
        {
            writer.Long(member.Id).Byte(0).Byte(member.Team).Byte(FightMember.InPlay);
            writer.Short(member.Data.Length).Raw(member.Data);
            byte[] effects = member.PackEffects();
            writer.Short(effects.Length).Raw(effects);
        }

        writer.Byte(0).Byte(0).Byte(0).Int(Things.Count); // things of the world, two kinds of leave to pass, and what lies on the ground
        foreach (FightGroundThing thing in Things)
            writer.Block(thing.Pack());
    }
}

public sealed record FightCreationEnd(int FightId) : FightNotice(FightId);

/// <summary>How far a fight is, for those who see it from outside.</summary>
public enum FightStage
{
    Placement = 1,
    Going = 2,
}

/// <summary>The whole of a fight for somebody who only watches it.</summary>
public sealed record FightWatched(FightCreation Fight, FightStage Stage, SpeedGauge Speed) : IToClient
{
    public void Write(WireWriter writer)
    {
        Fight.Write(writer);
        writer.Byte((int)Stage).Block(Speed.Pack());
    }
}

/// <summary>A fight as those around see it: where it is, who is in it and whether one could join.</summary>
public sealed record OutsideFight(
    int FightId, FightKind Kind, FightStage Stage, FightGround Ground, IReadOnlyList<(long Id, int Team)> Members,
    long AttackerId, long AttackedId) : FightNotice(FightId)
{
    /// <summary>The area along its edge, as in <see cref="FightCreation"/>.</summary>
    public int Border { get; init; } = FightCreation.NoBorder;

    /// <summary>For each side, whether it takes nobody else, and whether it asks for help.</summary>
    public IReadOnlyList<bool> Locked { get; init; } = [false, false];
    public IReadOnlyList<bool> Calling { get; init; } = [false, false];

    /// <summary>When it broke out: the client counts from then.</summary>
    public DateTimeOffset Since { get; init; }

    /// <summary>The turn its panel shows; each new one is told with <see cref="FightRound"/>.</summary>
    public int Round { get; init; }

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Byte((int)Kind).Long(Border).Long(FightCreation.BorderOf(FightId));
        writer.Short(Round).Moment(Since);
        writer.Byte(2).Long(AttackerId).Long(AttackedId).Short(Members.Count);
        foreach (var (id, team) in Members)
            writer.Long(id).Byte(team);
        writer.Byte((int)Stage).Bool(Locked[0]).Bool(Locked[1]).Bool(Calling[0]).Bool(Calling[1]).Byte(0);
        writer.Raw(Ground.Pack());
    }
}

/// <summary>Somebody comes to a fight that is not going yet.</summary>
public sealed record FightJoin(int FightId, long FighterId, int Team, byte[] Data) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Byte(0).Byte(Team).Short(Data.Length).Raw(Data);
        writer.Int(FightMember.NoEffects.Length).Raw(FightMember.NoEffects).Bool(false); // and it was not among the scenery
    }
}

/// <summary>Why somebody cannot join, by the client's numbers.</summary>
public sealed record FightJoinError(int Error) : IToClient
{
    public const int NotInFight = 1022, OnlyDuringPlacement = 1024, Locked = 1025, Full = 1027, MonsterTeam = 1040, TooFar = 1042, NoRoom = 1043;

    public void Write(WireWriter writer) => writer.Int(Error);
}

/// <summary>Somebody asks to come to the player's fight, which is locked.</summary>
public sealed record FightJoinQuestion(long CharacterId) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId);
}

/// <summary>One side of a fight takes nobody else, or does again.</summary>
/// <param name="ByItself">By the option of whoever began it: the client says so instead of who has done it.</param>
public sealed record FightLock(int FightId, bool Locked, long ById, int Team, bool ByItself = false) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Byte(!Locked ? 0 : ByItself ? 2 : 1).Long(ById).Byte(Team);
    }
}

public sealed record FightHelpCall(int FightId, long FighterId, bool Calling) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Bool(Calling);
    }
}

/// <summary>Somebody has gone away from a fight that goes on.</summary>
public sealed record FighterFled(int FightId, int Number, long FighterId) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId);
    }
}

/// <summary>Somebody wants to fight the player for fun.</summary>
public sealed record DuelInvitation(long FromId, byte Kind) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(FromId).Byte(Kind);
}

/// <summary>Why a duel that was asked for is not to be.</summary>
public sealed record DuelAnswer(byte Reason) : IToClient
{
    /// <summary><see cref="NotAvailable"/> speaks of whoever has asked: only the other one is told so.</summary>
    public const byte Refused = 1, NotFound = 2, AskedAgain = 3, Withdrawn = 4, NoneNow = 5, NotAvailable = 6, NoGround = 7;

    public void Write(WireWriter writer) => writer.Byte(Reason);
}

/// <param name="Locks">Whether its own side is locked from the start.</param>
public sealed record DuelRequest(long TargetId, byte Kind, bool Locks = false)
{
    /// <summary>A friendly one, and one in an arena; whoever is asked is told which. To attack somebody there is <see cref="FightAttackRequest"/>.</summary>
    public const byte Friendly = 1, InArena = 2;

    public static DuelRequest Read(WireReader body)
    {
        long target = body.Long();
        Cell.Read(body);                                 // where it was seen
        bool locks = body.Bool();
        return new(target, body.Byte(), locks);
    }
}

/// <summary>What the player says to somebody who wants a duel, or to come to its fight.</summary>
/// <param name="Locks">Whether its own side of the duel is locked from the start.</param>
public sealed record FightRequestAnswer(long FromId, bool Accepted, bool Locks = false)
{
    public static FightRequestAnswer Read(WireReader body) => new(body.Long(), body.Bool(), body.Left > 0 && body.Bool());
}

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

/// <summary>The turns as they stand, for a client that has lost track of them and asks.</summary>
public sealed record MonsterWave(int FightId, int Number, int Wave) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Int(Wave);
    }
}

public sealed record FightTimelineNow(int FightId, FightTimeline Timeline) : IToClient
{
    public void Write(WireWriter writer)
    {
        const int turns = 0;                             // the only part its client reads of a fight by itself
        byte[] timeline = Timeline.Pack(), fight = SerialParts.Pack((turns, new WireWriter().Short(timeline.Length).Raw(timeline).ToArray()));
        writer.Int(FightId).Short(fight.Length).Raw(fight);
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
    /// <summary>What it has won for its gauge by playing fast, and the seconds it has taken.</summary>
    public int Points { get; init; }
    public int Seconds { get; init; }

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Int(Points).Int(Seconds);
    }
}

/// <summary>A fighter looks another way, without doing anything else.</summary>
public sealed record FighterTurned(int FightId, int Number, long FighterId, int Direction) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Byte(Direction);
    }
}

/// <summary>A fighter says something: over its head, and in the chat under its name (aUZ of the client).</summary>
/// <param name="Text">Which of the client's own texts of fights it is (content.47).</param>
/// <param name="Waits">Whether the client stops for a moment before it shows what comes next.</param>
public sealed record FighterSays(int FightId, int Number, long FighterId, int Text, bool Waits) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Int(Text).Bool(Waits);
    }
}

/// <summary>A fighter walks; the first cell is where it was.</summary>
public sealed record FighterMove(int FightId, int Number, long FighterId, int Direction, IReadOnlyList<Cell> Path)
    : FightAction(FightId, Number)
{
    /// <summary>Step by step; from one hour of a dial to another, going and coming in the client's drawing; from one portal to another; over rails.</summary>
    public const int Walking = 0, OnDial = 2, ThroughGate = 3, OnRails = 4;

    public int Way { get; init; } = Walking;

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Byte(Direction).Byte(Way); // the way first: in the place of the other, half of them are a jump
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

/// <summary>A fighter uses something it wears or carries, such as its weapon.</summary>
/// <param name="Item">Its row in the table of items.</param>
public sealed record FightItemUse(int FightId, int Number, long FighterId, int Item, int Level, Cell Target) : FightAction(FightId, Number)
{
    public bool Critical { get; init; }

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Int(Item).Short(Level);
        writer.Bool(false).Bool(false).Bool(Critical);   // nothing of its own to say, and not missed
        Target.Write(writer);
    }
}

/// <summary>
/// Says that a spell went, besides drawing it: only from this does the client count it, and shows as used up what cannot go again
/// in the turn, on the same target or until some turns later. It also writes who has cast what.
/// </summary>
public sealed record SpellCastNotice(int FightId, int Number, long CasterId, long SpellUid, int SpellId, int Level, Cell Target)
    : FightAction(FightId, Number)
{
    public bool Critical { get; init; }

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(CasterId).Int(SpellId).Bool(Critical).Bool(false); // not missed
        writer.Long(SpellUid).Int(SpellId).Short(Level);
        Target.Write(writer);
    }
}

/// <summary>Everything a fighter has cast that still counts, for a client that was not there: in what round each spell went last, and how many times in this turn.</summary>
public sealed record SpellHistory(int FightId, long FighterId, IReadOnlyDictionary<int, int> LastRound, IReadOnlyDictionary<int, int> ThisTurn)
    : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        const int perSpell = 2 * sizeof(int), lists = 4;
        writer.Long(FighterId).Int(lists + perSpell * (LastRound.Count + ThisTurn.Count));
        foreach (IReadOnlyDictionary<int, int> list in new[] { LastRound, ThisTurn })
        {
            writer.Byte(list.Count);
            foreach (var (spell, number) in list)
                writer.Int(spell).Int(number);
        }

        writer.Byte(0).Byte(0);                          // those on each target go by a number that only its own machine knows, and the objects
    }
}

/// <summary>What an effect does to somebody at once, such as taking health away.</summary>
/// <param name="Kind">The client's number for that kind of effect.</param>
/// <param name="EffectUid">The row of its own table with that very effect.</param>
public sealed record EffectExecution(int FightId, int Number, int Kind, long EffectUid, long CasterId, long TargetId, int Value)
    : FightAction(FightId, Number)
{
    /// <summary>What has no row of its own, such as what is spent, or a state itself: with another's row the client shows its amount as if it were that effect.</summary>
    public const long NoRow = -1;

    /// <summary>For what falls on a cell and on nobody.</summary>
    public const long Nobody = 0;

    /// <summary>The cells somebody is moved through, the last one where it stays: what pushes and pulls need.</summary>
    public IReadOnlyList<Cell> Path { get; init; } = [];

    /// <summary>Where somebody goes at once; for two that change places, where the caster goes and where the other one does.</summary>
    public Cell? Lands { get; init; }
    public Cell? OtherLands { get; init; }

    /// <summary>The number of an effect that stays, by which it is taken away later; the others need none.</summary>
    public long Uid { get; init; }

    /// <summary>For what is left on the ground, its number and level; and where it is.</summary>
    public GroundLeft? Ground { get; init; }
    public Cell? At { get; init; }

    /// <summary>For a summon, who it is.</summary>
    public SummonSheet? Summon { get; init; }

    /// <summary>For armour, how much more there was room for: the client gives no more than this.</summary>
    public int? Room { get; init; }

    /// <summary>It stays until it is told to go: without this the client keeps for ever what is not a state.</summary>
    public bool Stays { get; init; }

    /// <summary>
    /// When it goes: in which round, at the start or at the end of the turn of whom. The client writes "N turns left" beside the icon
    /// with it, and nothing without it (bSr.m); it is told all the same when it goes.
    /// </summary>
    public (long Clock, int Round, bool AtEnd)? Ends { get; init; }

    /// <summary>How it has ended, for the few effects of which the client asks it.</summary>
    public int? Outcome { get; init; }

    /// <summary>The outcome of a capture that has gone well.</summary>
    public const int Captured = 14;

    /// <summary>It has been carried out, and there is something to undo.</summary>
    public bool Done { get; init; }

    /// <summary>What it comes from: a state with its level, or something on the ground by its number.</summary>
    public (EffectOrigin Kind, long Id)? Origin { get; init; }

    /// <summary>For room for more of something: how much of it comes along, and whether it goes away with the room.</summary>
    public (int Given, bool Lowers)? Boost { get; init; }

    /// <summary>For what is set to be so much: whether the most there can be of it is set too.</summary>
    public bool? SetsMost { get; init; }

    /// <summary>What only some effects say, by the number of its field.</summary>
    public IReadOnlyList<(int Field, long Value)> Detail { get; init; } = [];

    /// <summary>Whether its row waits for something, which has happened: the client leaves such a row undone unless it is told so (aVD.cYv).</summary>
    public bool SetOff { get; init; }

    /// <summary>For a state, which one and its level, in one number.</summary>
    public int? State { get; init; }

    /// <summary>
    /// For a state that ends by the clock outside fights: when it began, by the clock of the game, and how long it still has,
    /// both in milliseconds. The client counts the time left from them; without them it shows none.
    /// </summary>
    public (long Since, long Left)? Lasts { get; init; }

    /// <summary>The state and its level as the client keeps them together.</summary>
    public static int StateOf(int id, int level) => id << 16 | (level & 0xFFFF);

    /// <summary>What a cast or a walk costs to whoever does it.</summary>
    public static EffectExecution Spend(int fight, int number, long fighter, int action, int movement, int wakfu) =>
        new(fight, number, EffectKind.Spending, NoRow, fighter, fighter, wakfu << 16 | movement << 8 | action);

    /// <summary>The stasis points of a cast, which go apart from the others.</summary>
    public static EffectExecution SpendStasis(int fight, int number, long fighter, int stasis) =>
        new(fight, number, EffectKind.SpendingStasis, NoRow, fighter, fighter, stasis);

    /// <summary>The breeze that a spell takes from a Huppermage, below zero, or gives to it.</summary>
    public static EffectExecution SpendBreeze(int fight, int number, long fighter, int breeze) =>
        new(fight, number, EffectKind.SpendingBreeze, NoRow, fighter, fighter, breeze);

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        byte[] bytes = Body();
        writer.Bool(SetOff).Int(Kind).Short(bytes.Length).Raw(bytes);
    }

    /// <summary>The effect itself, the same whether it is carried out, put on or taken away.</summary>
    internal byte[] Body()
    {
        ProtoWriter effect = new ProtoWriter()
            .Number(1, Uid != 0 ? Uid : Number).Number(2, EffectUid).Number(3, EffectUid).Number(4, Value);
        if (At is { } at)
            effect.Message(5, Point(at));
        effect.Number(6, CasterId);
        if (Summon is null && TargetId != Nobody)        // whoever is called is not there yet for the client
            effect.Number(7, TargetId);
        if (Path.Count > 0)
            effect.Message(8, new ProtoWriter().Message(70, Path.Aggregate(new ProtoWriter(), (path, cell) => path.Message(1, Point(cell)))));
        else if (Lands is { } there)
        {
            ProtoWriter more = Detailed(new ProtoWriter().Message(15, Point(there)).Flag(33, true));
            effect.Message(8, OtherLands is { } other ? more.Message(23, Point(other)) : more);
        }

        else if (Ground is { } ground)                  // and going when the effect does
            effect.Message(8, new ProtoWriter().Number(14, ground.Level).Number(16, ground.Facing).Flag(17, false).Number(21, ground.Uid));
        else if (Summon is { } summon)
            effect.Message(8, new ProtoWriter().Bytes(1, summon.Pack())).Message(12, new ProtoWriter().Number(4, summon.Id));
        else if (Room is { } room)
            effect.Message(8, new ProtoWriter().Number(12, (int)Characteristic.Armor).Number(19, room).Number(25, Value));
        else if (Boost is { } boost)
            effect.Message(8, new ProtoWriter().Number(10, boost.Given).Flag(31, boost.Given != 0).Flag(32, boost.Lowers));
        else if (SetsMost is { } most)                   // and the amount is not a share
            effect.Message(8, new ProtoWriter().Flag(17, most).Flag(18, false));
        else if (State is { } state)                     // no turns: the client knows how long it is
            effect.Message(8, new ProtoWriter().Number(10, state).Number(13, Uid).Flag(17, false).Flag(18, false).Number(19, 0)
                .Number(21, -1).Number(22, Lasts?.Left ?? -1).Moment(50, Lasts?.Since ?? 0));
        else if (Detail.Count > 0)
            effect.Message(8, Detailed(new ProtoWriter()));
        if (Origin is { } from)
            effect.Number(9, (int)from.Kind).Number(10, from.Id);
        if (Stays || Outcome is not null)
            effect.Message(11, new ProtoWriter().Flag(1, Stays).Number(2, Outcome ?? -1).Message(3, new ProtoWriter().Number(1, Ends?.Clock ?? 0).Number(2, Ends?.Round ?? -1).Flag(3, Ends?.AtEnd == true))
                .Number(4, -1).Flag(5, Done));
        return effect.ToArray();
    }

    private ProtoWriter Detailed(ProtoWriter to) => Detail.Aggregate(to, (writer, each) => writer.Number(each.Field, each.Value));

    private static ProtoWriter Point(Cell cell) => new ProtoWriter().Number(1, cell.X).Number(2, cell.Y).Number(3, cell.Altitude);
}

/// <summary>What effects come from, by the client's numbers.</summary>
public enum EffectOrigin
{
    State = 1,
    Area = 3,

    /// <summary>A bonus of the gauge of speed, by the number of its effect.</summary>
    SpeedBonus = 21,

    /// <summary>
    /// The world itself: outside fights the client takes away, when it is told to, only what comes from this one or from 32 (bll.f). That other one is of the guilds, and
    /// goes whole each time that the client hears what its guild does for somebody: what had been eaten went with it.
    /// </summary>
    World = 28,
}

/// <summary>Somebody called to a fight, as the client needs to make it: the rest it has in its own tables.</summary>
/// <param name="Properties">Those of its kind too: the client does not look them up, and some say whether it has turns.</param>
/// <param name="Slot">Its number among the bodies in the way on the ground.</param>
public sealed record SummonSheet(long Id, int Breed, int Level, int Health, int Direction, int Slot, int Team, long SummonerId,
    IReadOnlyList<int> Properties)
{
    private const int NotOfItems = -1;

    /// <summary>Its turn is counted from the one of who calls it.</summary>
    /// <summary>How many turns after that of whom comes its own; below zero, before it.</summary>
    public int TurnsAfter { get; init; } = 1;
    public SummonedAfter From { get; init; } = SummonedAfter.Caster;

    /// <summary>For a creature of a Gobgob, its place in it and how much it has of what it would, in parts of one: health, masteries and resistances, and the rest.</summary>
    public (int Place, float Main, float Other)? Captive { get; init; }

    public string Name { get; init; } = "";

    /// <summary>For a double, all that it has copied from another one: the client has none of it in its tables.</summary>
    public DoubleSheet? Copy { get; init; }

    /// <summary>As it goes in the sheet of somebody who was already in the fight.</summary>
    internal byte[] PackForSheet() => Body(new WireWriter(), Captive is null ? NotOfItems : SummonerId, Captive is not null).ToArray();

    public byte[] Pack()
    {
        WireWriter writer = new();
        if (Copy is { } copy)                            // its team, its caller and its turn go without saying
        {
            Body(writer, NotOfItems, false);
            if (!copy.TellsLevels)
                return writer.ToArray();
            writer.Byte(copy.Spells.Count);
            foreach (var (_, id, level) in copy.Spells)
                writer.Int(id).Int(level);
            return writer.ToArray();
        }

        if (Captive is { } captive)
        {
            Body(writer.Float(captive.Main).Float(captive.Other), SummonerId, true);
            return writer.Byte(captive.Place).Byte((int)From).Long(SummonerId).Int(TurnsAfter).ToArray();
        }

        Body(writer.Bool(false), NotOfItems, false);         // who calls it answers for it
        writer.Short(Properties.Count);
        foreach (int property in Properties)
            writer.Byte(property).Byte(1);               // how many times it has it
        return writer.Byte((int)From).Long(SummonerId).Int(TurnsAfter).Byte(Team).ToArray();
    }

    /// <param name="keeper">Whose Gobgob it comes back to.</param>
    private WireWriter Body(WireWriter writer, long keeper, bool fromGobgob)
    {
        writer.Short(Breed).Text(Name).Int(Health).Long(Id).Short(Level).Byte(Slot); // without a name, that of its kind
        writer.Bool(Copy is not null).Raw(Copy?.Pack() ?? []).Bool(false);
        return writer.Int(Direction).Long(keeper).Bool(fromGobgob);
    }
}

/// <summary>What a double has of somebody else (ur of the client).</summary>
/// <param name="Kind">Which of the three kinds of doubles it is.</param>
/// <param name="Percent">How much it has of the numbers of the other one.</param>
public sealed record DoubleSheet(int Kind, int Percent, byte[] Appearance, IReadOnlyList<(long Uid, int Id, int Level)> Spells, IReadOnlyList<Gauge> Gauges)
{
    /// <summary>Whether the levels of its spells go once more at the end.</summary>
    public bool TellsLevels { get; init; } = true;

    internal byte[] Pack()
    {
        const int noDrawing = 0;
        var writer = new WireWriter().Int(Percent).Int(noDrawing).Short(Appearance.Length).Raw(Appearance).Byte(Kind).Short(Spells.Count);
        foreach (var (uid, id, level) in Spells)
            writer.Long(uid).Int(id).Short(level);
        FighterSheet.WriteGauges(writer, Gauges);
        return writer.Short(0).ToArray();                // nothing worn that is seen
    }
}

/// <summary>Something on the ground of a fight, by the number it is known by from then on.</summary>
public readonly record struct GroundLeft(long Uid, int Level)
{
    public const int AsItsCaster = -1;

    public int Facing { get; init; } = AsItsCaster;
}

/// <summary>Something that was on the ground is no longer there.</summary>
public sealed record GroundCleared(int FightId, int Number, long Uid) : FightAction(FightId, Number)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(Uid);
    }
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
        // Marked as one that stays, or the client keeps whatever has no turns, such as a trap that has gone off.
        byte[] body = (Effect with { Done = true, Stays = true }).Body();
        writer.Int(Effect.Kind).Short(body.Length).Raw(body).Long(Effect.TargetId).Long(Effect.Uid);
    }
}

/// <summary>Somebody has died. Until it is told, the client goes on waiting for its turns.</summary>
public sealed record FighterDeath(int FightId, int Number, long FighterId) : FightAction(FightId, Number)
{
    /// <summary>Of the four states of a fighter: knocked out, playing, dead and fled.</summary>
    private const int KnockedOut = 0, Dead = 2;

    /// <summary>Whether somebody could still bring it back.</summary>
    public bool CanBeRaised { get; init; }

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Byte(CanBeRaised ? KnockedOut : Dead);
    }
}

/// <summary>Somebody who was knocked out plays again.</summary>
public sealed record FighterBack(int FightId, int Number, long FighterId) : FightAction(FightId, Number)
{
    private const int Playing = 1;

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Byte(Playing);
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
    public const int Spending = 30, SpendingStasis = 1203, SpendingBreeze = 1089;

    public static bool IsDamage(int kind) => kind is >= NeutralDamage and <= AirDamage;
}

/// <summary>From where the place of a creature in the turns is counted, by the client's numbers.</summary>
public enum SummonedAfter { Current = 0, Start = 1, Caster = 2 }
