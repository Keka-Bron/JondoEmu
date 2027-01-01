using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>A creature of somebody's ranches: in one of them, or kept for later.</summary>
/// <param name="Kind">Which of the creatures that can be bred it is.</param>
/// <param name="Born">When, in milliseconds.</param>
public sealed record CreatureSheet(int Kind, long Uid, long Born, string Name)
{
    private const int Nowhere = -1;

    public IReadOnlyDictionary<int, int> Traits { get; init; } = new Dictionary<int, int>();

    public bool Alive { get; init; } = true;

    /// <summary>The ranch and the paddock it is in; null in the reserve, and the client's list of creatures goes by it.</summary>
    public (int Ranch, long Paddock)? Home { get; init; }

    public int X { get; init; }

    public int Y { get; init; }

    public short Altitude { get; init; }

    /// <summary>How much of its cycle has gone by, in milliseconds.</summary>
    public long Elapsed { get; init; }

    public void Write(WireWriter writer)
    {
        writer.Int(Kind).Long(Uid).Moment(Born).Short(Traits.Count);
        foreach (var (trait, value) in Traits)
            writer.Int(trait).Int(value);
        writer.ShortText(Name).Float(1).Bool(Home is null).Int(Home?.Ranch ?? Nowhere).Long(Home?.Paddock ?? Nowhere).Int(X).Int(Y).Short(Altitude).Long(Elapsed).Bool(Alive);
    }
}

public enum CreatureEnd
{
    Unknown = 0,
    Freed = 1,
    OldAge = 2,
}

/// <summary>What is remembered of a creature that is no more.</summary>
/// <param name="Cycles">How many cycles it lived.</param>
/// <param name="Gave">All that it gave: how many of each item.</param>
public sealed record CreatureMemory(long Uid, int Kind, long Born, long Gone, CreatureEnd How, int Cycles, string Name, IReadOnlyDictionary<int, int> Gave) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(Uid).Int(Kind).Moment(Born).Moment(Gone).Byte((int)How).Int(Cycles).ShortText(Name).Int(0).Short(Gave.Count);
        foreach (var (item, quantity) in Gave)
            writer.Int(item).Int(quantity);
    }
}

/// <summary>How something is turned: towards one of the eight ways, or joined to the ones of its sort beside it.</summary>
/// <param name="Joined">Whether <paramref name="Value"/> has a bit for each way in which there is another.</param>
public readonly record struct Turn(bool Joined, int Value)
{
    public static Turn Read(WireReader body) => new(body.Byte() != 0, body.Int());

    public void Write(WireWriter writer) => writer.Byte(Joined ? 1 : 0).Int(Value);
}

/// <summary>Something to use that comes with a building of a ranch.</summary>
/// <param name="Model">Which of the client's models it is made like.</param>
public sealed record RanchPiece(long Uid, long Model, long? Building, int Direction, int X, int Y, short Altitude)
{
    /// <summary>How it looks; the client hears it with the piece itself, not here.</summary>
    public short State { get; init; } = 1;

    public void Write(WireWriter writer) => (Building is { } building ? writer.Long(Uid).Long(Model).Bool(true).Long(building) : writer.Long(Uid).Long(Model).Bool(false))
        .Int(Direction).Int(X).Int(Y).Short(Altitude).Bool(false);
}

/// <summary>A building of a ranch.</summary>
/// <param name="Version">Which of its looks it has: the empty one or the full one.</param>
/// <param name="Holds">Which item is in it; -1 for nothing. The client looks for it among the items that the building takes, and says that there is nothing in it when it is none of them.</param>
public sealed record RanchBuildingSheet(long Uid, int Kind, int Version, Turn Turn, int X, int Y, int Holds, int Quantity)
{
    public IReadOnlyList<RanchPiece> Pieces { get; init; } = [];

    public void WritePieces(WireWriter writer)
    {
        writer.Byte(Pieces.Count);
        foreach (RanchPiece piece in Pieces)
            piece.Write(writer);
    }

    public void Write(WireWriter writer)
    {
        writer.Long(Uid).Int(Kind).Int(Version);
        Turn.Write(writer);
        writer.Int(X).Int(Y).Int(Holds).Int(Quantity);
    }
}

/// <summary>A place closed by fences of one sort, where creatures can be put.</summary>
public sealed record PaddockSheet(long Uid, int Fence, IReadOnlyCollection<(int X, int Y)> Inside, IReadOnlyCollection<(int X, int Y)> Border)
{
    public void Write(WireWriter writer)
    {
        writer.Long(Uid).Int(Fence);
        foreach (IReadOnlyCollection<(int X, int Y)> cells in new[] { Inside, Border })
        {
            writer.Short(cells.Count);
            foreach (var (x, y) in cells)
                writer.Int(x).Int(y);
        }
    }
}

/// <summary>One of the islands of a ranch, with all that is on it.</summary>
/// <param name="Growing">What grows on it: each kind, its step and its cell.</param>
public sealed record SectorSheet(
    int Id, IReadOnlyList<RanchBuildingSheet> Buildings, ILookup<int, PaddockSheet> Paddocks, IReadOnlyList<CreatureSheet> Creatures, IReadOnlyList<(int Kind, int Step, int X, int Y)> Growing)
{
    public IReadOnlyList<RanchPiece> Furniture { get; init; } = [];

    public void Write(WireWriter writer)
    {
        writer.Int(Id).Int(Buildings.Count);
        foreach (RanchBuildingSheet building in Buildings)
            building.Write(writer);
        RanchPiece[] pieces = [.. Buildings.SelectMany(building => building.Pieces), .. Furniture];
        writer.Int(pieces.Length);
        foreach (RanchPiece piece in pieces)
            piece.Write(writer);
        writer.Int(Paddocks.Count);
        foreach (IGrouping<int, PaddockSheet> fence in Paddocks)
        {
            writer.Int(fence.Key).Short(fence.Count());
            foreach (PaddockSheet paddock in fence)
                paddock.Write(writer);
        }

        writer.Int(Creatures.Count);
        foreach (CreatureSheet creature in Creatures)
            creature.Write(writer);
        writer.Int(Growing.Count);
        foreach (var (kind, step, x, y) in Growing)
            writer.Int(kind).Byte(step).Int(x).Int(y);
    }
}

/// <summary>Something that a creature gave, waiting in the chest of the ranch.</summary>
/// <param name="Taken">Whether it is there no more.</param>
public sealed record RanchReward(long Uid, int Item, int Quantity, long Creature, long When, bool Taken = false)
{
    public void Write(WireWriter writer) => writer.Long(Uid).Int(Item).Short(Quantity).Long(Creature).Moment(When).Bool(Taken);
}

/// <summary>A ranch: its islands, the bridges between them, and what its creatures have given.</summary>
public sealed record RanchSheet(IReadOnlyList<SectorSheet> Sectors, IReadOnlyList<int> Bridges, IReadOnlyList<RanchReward> Rewards)
{
    public void Write(WireWriter writer)
    {
        writer.Int(Sectors.Count);
        foreach (SectorSheet sector in Sectors)
            sector.Write(writer);
        writer.Int(Bridges.Count);
        foreach (int bridge in Bridges)
            writer.Int(bridge).Byte(1);
        writer.Int(Rewards.Count);
        foreach (RanchReward reward in Rewards)
            reward.Write(writer);
        writer.Long(0);
    }
}

/// <summary>What an account knows of ranches: its creatures, its ranches and the buildings it has learnt.</summary>
public sealed record KnownRanches(IReadOnlyList<CreatureSheet> Creatures, IReadOnlyList<CreatureMemory> Gone, IReadOnlyDictionary<int, RanchSheet> Ranches, IReadOnlyList<int> Buildings) : IToClient
{
    private const int Part = 18;

    public void Write(WireWriter writer)
    {
        var creatures = new WireWriter().Int(Creatures.Count);
        foreach (CreatureSheet creature in Creatures)
            creature.Write(creatures);
        creatures.Int(Gone.Count);
        foreach (CreatureMemory memory in Gone)
            memory.Write(creatures);

        var ranches = new WireWriter().Short(Ranches.Count);
        foreach (var (id, ranch) in Ranches)
        {
            ranches.Int(id);
            ranch.Write(ranches);
        }

        var buildings = new WireWriter().Int(Buildings.Count);
        foreach (int building in Buildings)
            buildings.Int(building);
        buildings.Int(0);                                // the ones not looked at yet
        writer.Int(1).Int(Part).Block(creatures.ToArray()).Block(ranches.ToArray()).Block(buildings.ToArray());
    }
}

/// <summary>The ranch somebody is about to go into.</summary>
/// <param name="Owner">Whose it is, by account.</param>
/// <param name="Ranch">How it is; null for one of its own, which the client takes from what it knows of its account, so that what changes there shows in its list of creatures too.</param>
public sealed record RanchComing(long Owner, long World, RanchSheet? Ranch) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(Owner).Long(World).Bool(Ranch is not null);
        Ranch?.Write(writer);
    }
}

/// <summary>Whether somebody could go into the ranch it asked for.</summary>
public sealed record RanchOpened(bool Done) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(Done);
}

/// <summary>Creatures come to somebody's reserve, or go from it.</summary>
public sealed record CreaturesChange(bool Come, IReadOnlyList<CreatureSheet> Creatures) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Bool(Come).Int(Creatures.Count);
        foreach (CreatureSheet creature in Creatures)
            creature.Write(writer);
    }
}

/// <summary>Somebody learns to make buildings.</summary>
public sealed record BuildingsLearnt(IReadOnlyList<int> Buildings) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Buildings.Count);
        foreach (int building in Buildings)
            writer.Int(building);
    }
}

/// <summary>New buildings in a ranch.</summary>
public sealed record RanchBuilt(long World, int Sector, IReadOnlyList<RanchBuildingSheet> Buildings) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Int(Sector).Short(Buildings.Count);
        foreach (RanchBuildingSheet building in Buildings)
        {
            building.Write(writer);
            building.WritePieces(writer);
        }
    }
}

/// <summary>A building is elsewhere, looks different or holds something else; or could not be moved.</summary>
public sealed record RanchBuildingMoved(long World, int Sector, long Uid, RanchBuildingSheet? Building) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Bool(Building is not null);
        if (Building is null)
        {
            writer.Long(Uid);
            return;
        }

        Building.Write(writer);
        writer.Int(Sector);
        Building.WritePieces(writer);
    }
}

/// <summary>A building is no more; or could not be taken away.</summary>
public sealed record RanchBuildingGone(long World, int Sector, long? Uid) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Bool(Uid is not null);
        if (Uid is { } uid)
            writer.Long(uid).Int(Sector).Bool(true);
    }
}

/// <summary>How much there is now in a building.</summary>
public sealed record RanchBuildingFilled(long World, long Uid, int Quantity) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World).Long(Uid).Int(Quantity);
}

/// <summary>The paddocks that the fences of a sort make on an island.</summary>
public sealed record PaddocksChange(long World, int Sector, int Fence, IReadOnlyList<PaddockSheet> Paddocks) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Int(Sector).Int(Fence).Short(Paddocks.Count);
        foreach (PaddockSheet paddock in Paddocks)
            paddock.Write(writer);
    }
}

/// <summary>A bridge is there, or is not.</summary>
public sealed record RanchBridge(long World, int Bridge, bool Built) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World).Int(Bridge).Bool(Built);
}

/// <summary>A creature is put in a paddock.</summary>
public sealed record CreaturePut(long World, CreatureSheet? Creature) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Bool(Creature is not null);
        Creature?.Write(writer);
    }
}

public enum CreatureBack
{
    Done = 1,
    Dead = 2,
    Disabled = 3,
    Not = 99,
}

/// <summary>A creature goes back to the reserve, or why not.</summary>
public sealed record CreatureTaken(long World, CreatureBack Result, long Uid) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Short((int)Result);
        if (Result == CreatureBack.Done)
            writer.Long(Uid);
    }
}

public sealed record CreatureRenamed(long World, long Uid, string Name) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World).Long(Uid).ShortText(Name);
}

/// <summary>Something of a creature changes: how it feels. A trait at 0 is one that it has no more; those that are not told stay.</summary>
public sealed record CreatureTraits(long World, long Uid, IReadOnlyDictionary<int, int> Traits) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Long(Uid).Short(Traits.Count);
        foreach (var (trait, value) in Traits)
            writer.Int(trait).Int(value);
    }
}

/// <summary>A creature walks, or only turns.</summary>
public sealed record CreatureWalk(long World, long Uid, WalkPath Path, bool Runs, int Direction) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Long(Uid).Bool(true);
        Path.Write(writer);
        writer.Bool(Runs).Int(Direction);
    }
}

/// <summary>A creature does one of the things that its sort does: it eats, plays, sleeps.</summary>
/// <param name="With">The other creature or the building it does it with; 0 for none.</param>
public sealed record CreatureBehaves(long World, int Sector, long Uid, int Behaviour, int Milliseconds, long With) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World).Int(Sector).Long(Uid).Int(Behaviour).Int(Milliseconds).Long(With);
}

public sealed record CreatureDies(long World, long Uid) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World).Long(Uid);
}

/// <summary>Somebody looks after a creature: brushes it, plays with it, buries it.</summary>
public sealed record CreatureCare(long World, long Player, long Uid, int Action) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World).Long(Player).Long(Uid).Int(Action);
}

/// <summary>Whether a creature is in the middle of something, and nothing can be done with it meanwhile.</summary>
public sealed record CreatureBusy(long World, long Uid, bool Busy) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World).Long(Uid).Bool(Busy);
}

/// <summary>A bubble over a creature, which says how it takes something.</summary>
/// <param name="Bubble">Which of the client's particles it is.</param>
public sealed record CreatureReacts(long World, long Uid, int Bubble) : IToClient
{
    private const int OverItsHead = 3;

    // The text is one of the client's by its key, for the chat as well: the bubble says it all.
    public void Write(WireWriter writer) => writer.Long(World).Long(Uid).Text("").Bool(true).Int(Bubble).Byte(OverItsHead).Bool(true);
}

/// <summary>Somebody stops doing what the client shows it do: many of its gestures go on until this.</summary>
/// <param name="Visual">Which of the client's gestures it is.</param>
public sealed record GestureEnds(long Actor, int Visual) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Actor).Int(Visual).Bool(true);
}

/// <summary>The chest of the ranch has more, or less.</summary>
public sealed record RanchRewards(long World, IReadOnlyList<RanchReward> Rewards) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(World).Short(Rewards.Count);
        foreach (RanchReward reward in Rewards)
            reward.Write(writer);
    }
}

/// <summary>Somebody puts one or more buildings of a kind.</summary>
public sealed record RanchBuildRequest(int Building, Turn Turn, IReadOnlyList<(int X, int Y)> Cells)
{
    public static RanchBuildRequest Read(WireReader body)
    {
        int building = body.Int();
        Turn turn = Turn.Read(body);
        var cells = new (int, int)[Math.Clamp((int)body.Short(), 0, body.Left / 8)];
        for (int at = 0; at < cells.Length; at++)
            cells[at] = (body.Int(), body.Int());
        return new(building, turn, cells);
    }
}

public sealed record RanchMoveRequest(long Uid, Turn Turn, int X, int Y)
{
    public static RanchMoveRequest Read(WireReader body) => new(body.Long(), Turn.Read(body), body.Int(), body.Int());
}

/// <summary>Somebody takes some of what is in the chest of the ranch.</summary>
/// <param name="Bag">The bag it wants it in.</param>
public sealed record RanchRewardRequest(IReadOnlyList<long> Rewards, long Bag, int Place)
{
    public static RanchRewardRequest Read(WireReader body)
    {
        var rewards = new long[Math.Clamp((int)body.Short(), 0, body.Left / 8)];
        for (int at = 0; at < rewards.Length; at++)
            rewards[at] = body.Long();
        return new(rewards, body.Long(), body.Short());
    }
}
