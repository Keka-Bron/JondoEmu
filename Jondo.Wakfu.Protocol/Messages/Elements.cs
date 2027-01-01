using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>How something to use of the world is now; what it is and where it stands the client already has.</summary>
public sealed record ElementState(long Id, short State)
{
    private const int StatePart = 2, OwnPart = 3, PlacePart = 6, SitterPart = 8;

    public bool Visible { get; init; } = true;
    public bool Usable { get; init; } = true;

    /// <summary>Nobody walks through it.</summary>
    public bool Blocks { get; init; }

    public byte Direction { get; init; }

    /// <summary>For a seat, who sits on it, or 0; null for everything else.</summary>
    public long? Sitter { get; init; }

    /// <summary>Nobody sees through it.</summary>
    public bool Hides { get; init; }

    /// <summary>For what somebody has put there and may take away; null for all that is always there.</summary>
    public FurnitureSpot? Spot { get; init; }

    /// <summary>For the board of a building of a haven world, which one it is of.</summary>
    public long? Building { get; init; }

    /// <summary>For a dummy or a bookcase, what is on it.</summary>
    public ElementContents? Contents { get; init; }

    /// <summary>For a haven bag in the street, whose it is and how it looks.</summary>
    public HavenBagSpot? Bag { get; init; }

    public byte[] Pack()
    {
        List<(int, byte[])> parts = [StateOfIt];
        if (Spot is { } spot)
            parts.Add((spot.IsPlain ? OwnPart : PlacePart, spot.Pack()));
        if (Building is { } building)
            parts.Add((OwnPart, new WireWriter().Long(building).ToArray()));
        if (Contents is { } contents)
            parts.Add((OwnPart, contents.Pack()));
        if (Bag is { } bag)
            parts.Add((OwnPart, bag.Pack()));
        if (Sitter is { } sitter)
            parts.Add((SitterPart, new WireWriter().Long(sitter).ToArray()));
        return SerialParts.Pack([.. parts]);
    }

    private (int, byte[]) StateOfIt => (StatePart, new WireWriter()
        .Short(State)
        .Bool(Visible)
        .Bool(Usable)
        .Bool(false)                                      // taken by somebody else
        .Bool(Blocks)
        .Bool(Hides)
        .Byte(Direction)
        .Int(0)                                           // belongs to a challenge, or to the almanac
        .ToArray());
}

/// <summary>What somebody has put on a piece of furniture, for everybody to see.</summary>
public abstract record ElementContents
{
    public abstract byte[] Pack();
}

/// <summary>What a dummy has on, if anything.</summary>
public sealed record DummyContents(ItemSheet? Item) : ElementContents
{
    private const int Nothing = -1;

    public override byte[] Pack()
    {
        WireWriter writer = new WireWriter().Int(Item?.Kind ?? Nothing);
        (Item ?? new ItemSheet(0, 0, 0)).Write(writer);
        return writer.ToArray();
    }
}

/// <summary>The books of a bookcase, by their items, with 0 for each place that is free: as many as it has places, or its client takes none.</summary>
public sealed record BookcaseContents(IReadOnlyList<int> Books) : ElementContents
{
    public override byte[] Pack()
    {
        WireWriter writer = new WireWriter().Short(Books.Count);
        foreach (int book in Books)
            writer.Int(book);
        return writer.ToArray();
    }
}

/// <summary>What the owner of a bookcase or a dummy changes in it: a book put or taken, one that goes to another place, or what a dummy has on.</summary>
/// <param name="Item">Which one of the bags; below zero, nothing any more.</param>
public readonly record struct FurnitureContentRequest(long Element, FurnitureContentRequest.What Kind, long Item, int Place, int To)
{
    public enum What : short { PutsBook = 1, Dresses = 2, TakesBook = 3, MovesBook = 4 }

    public static FurnitureContentRequest Read(WireReader body)
    {
        (long element, var kind) = (body.Long(), (What)body.Short());
        return kind switch
        {
            What.PutsBook => new(element, kind, body.Long(), body.Byte(), 0),
            What.Dresses => new(element, kind, body.Long(), 0, 0),
            What.TakesBook => new(element, kind, 0, body.Byte(), 0),
            What.MovesBook => new(element, kind, 0, body.Byte(), body.Byte()),
            _ => new(element, kind, 0, 0, 0),
        };
    }
}

/// <summary>Where a piece of furniture has been put, and whose it is.</summary>
/// <param name="IsPlain">Whether it is only there to be looked at, which the client writes elsewhere.</param>
/// <param name="HasLook">Whether it says which item it looks like.</param>
public sealed record FurnitureSpot(int X, int Y, short Altitude, byte Turn, long Owner, bool IsPlain, bool HasLook)
{
    private const int ByItsModel = -1;

    public byte[] Pack()
    {
        WireWriter writer = new WireWriter().Int(X).Int(Y).Short(Altitude).Byte(Turn).Long(Owner).Bool(false);
        return (HasLook ? writer.Int(ByItsModel) : writer).ToArray();
    }
}

/// <summary>
/// The player is around this cell: the client loads the squares of map near it, and forgets what was in the others.
/// It never does by itself, however far it walks.
/// </summary>
public sealed record MapCenter(int X, int Y) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(X).Int(Y);
}

/// <summary>The things to use around the player. The client only takes those of the squares of map it has loaded.</summary>
public sealed record ElementsAppear(IReadOnlyList<ElementState> Elements) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Short(Elements.Count);
        foreach (ElementState element in Elements)
        {
            byte[] data = element.Pack();
            writer.Long(element.Id).Short(data.Length).Raw(data);
        }
    }
}

/// <summary>Things to use that the map does not have, each made like one of the client's models and put in a cell.</summary>
public sealed record ElementsPut(IReadOnlyList<(ElementState Element, long Model, int X, int Y, short Altitude)> Elements) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Short(Elements.Count);
        foreach (var (element, model, x, y, altitude) in Elements)
        {
            byte[] data = element.Pack();
            writer.Long(element.Id).Long(model).Short(data.Length).Raw(data).Long(Cell(x, y, altitude));
        }
    }

    /// <summary>A cell in one number, as the client packs them.</summary>
    private static long Cell(int x, int y, short altitude) => ((x + 131071L) & 262143) << 28 | ((y + 131071L) & 262143) << 10 | ((altitude + 511L) & 1023);
}

/// <summary>Things to use that are there no more.</summary>
public sealed record ElementsGone(IReadOnlyList<long> Ids) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Short(Ids.Count);
        foreach (long id in Ids)
            writer.Long(id);
    }
}

/// <summary>What the player does with an element takes a while: its client shows a bar for it, until it is over or cancelled.</summary>
public sealed record ActionTakes(byte State, long Milliseconds) : IToClient
{
    private const byte Started = 1, Cancelled = 2;

    public static ActionTakes Begins(TimeSpan lasts) => new(Started, (long)lasts.TotalMilliseconds);

    public static readonly ActionTakes Stops = new(Cancelled, 0);

    public void Write(WireWriter writer) => writer.Byte(State).Long(Milliseconds);
}

/// <summary>Something to use that is around has changed.</summary>
public sealed record ElementChanges(ElementState Element) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] data = Element.Pack();
        writer.Long(Element.Id).Short(data.Length).Raw(data);
    }
}

/// <summary>Somebody sits down on a seat.</summary>
public sealed record SitsDown(long CharacterId, long SeatId) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(Occupation.Begins).Short(Occupation.Sitting).Long(SeatId).Long(CharacterId);
}

/// <summary>
/// The player begins to take something out of a well, a chest and the like: its client makes the gesture of that one, fills a bar and says when it is done.
/// It is only for who does it, for a client takes it as its own player's whoever it names.
/// </summary>
public sealed record DrawStarts(long CharacterId, long ElementId, long Milliseconds) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(Occupation.Begins).Short(Occupation.Drawing).Long(CharacterId).Long(ElementId).Long(Milliseconds);
}

/// <summary>Somebody gets up from its seat.</summary>
/// <param name="Slowly">Being seen to; otherwise it is on its feet at once.</param>
public sealed record GetsUp(long CharacterId, bool Slowly) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(Slowly ? Occupation.Cancelled : Occupation.Ends).Short(Occupation.Sitting).Long(CharacterId).Int(0); // and nothing else to say
}

/// <summary>One of the exchanges of a machine, so many times.</summary>
public readonly record struct MachineExchangeRequest(int Exchange, long ElementId, int Machine, int Times, long CharacterId)
{
    public static MachineExchangeRequest Read(WireReader body)
    {
        int machine = body.Int();
        long element = body.Long();
        return new(body.Int(), element, machine, body.Short(), body.Long());
    }
}

/// <summary>What has come out of some items that have been broken.</summary>
public sealed record ItemsRecycled(int Items, int Got) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Got).Int(Items);
}

/// <summary>The player does something with an element: 0 is to use it, 24 to learn it, as with a zaap.</summary>
public sealed record ElementActionRequest(long ElementId, short Action)
{
    public static ElementActionRequest Read(WireReader body) => new(body.Long(), body.Short());
}

/// <summary>Run a generic interactive element action from the client tables, for its reader only.</summary>
public sealed record ElementScript(long ElementId, int StepId, long? UserId = null) : IToClient
{
    private const byte GenericElement = 1;

    public void Write(WireWriter writer)
    {
        writer.Long(ElementId).Int(StepId).Byte(GenericElement)
            .Int(UserId.HasValue ? 2 : 1).LongText("elementId").Long(ElementId);
        if (UserId is long who)
            writer.LongText("userId").Long(who);
    }
}

/// <summary>Run what the client has for the use of an item, with who uses it and where it goes off.</summary>
public sealed record ItemScript(int Use, long UserId, (int X, int Y, int Altitude) At) : IToClient
{
    private const byte Item = 0;

    public void Write(WireWriter writer)
    {
        (string Name, long Value)[] named = [("user", UserId), ("castCellX", At.X), ("castCellY", At.Y), ("castCellZ", At.Altitude)];
        writer.Long(0).Int(Use).Byte(Item).Int(named.Length);
        foreach (var (name, value) in named)
            writer.LongText(name).Long(value);
    }
}

/// <summary>The player goes through a teleporter, by the exit it chose or the only one there is.</summary>
public sealed record TeleporterUseRequest(long ElementId, int ExitId)
{
    /// <summary>For a dungeon: playing at its own level for the better winnings, and how hard.</summary>
    public bool Competitive { get; init; }
    public int Stasis { get; init; }

    public static TeleporterUseRequest Read(WireReader body) =>
        new(body.Long(), body.Int()) { Competitive = body.Bool(), Stasis = body.Int() };
}

/// <summary>What something of the world that wants to be given things has been given so far, by their kinds.</summary>
public sealed record ReceptacleContent(long ElementId, long Kamas, IReadOnlyDictionary<int, int> Items) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(ElementId).Long(Kamas).Short(Items.Count);
        foreach (var (kind, quantity) in Items)
            writer.Int(kind).Int(quantity);
    }
}

/// <summary>
/// Somebody is through with looking into something. Its client closes the window by itself, but goes on being busy with it until it is
/// told this, and meanwhile it cannot use anything of its bags.
/// </summary>
public sealed record LooksAway(long CharacterId) : IToClient
{
    private const byte Over = 2;

    public void Write(WireWriter writer) => writer.Byte(Over).Short(Occupation.LookingIn).Long(CharacterId).Int(0);
}

/// <summary>What the player puts in what it is looking into, by the kinds of the items; the client does not say what that is.</summary>
public sealed record ReceptacleFillRequest(long Kamas, IReadOnlyList<(int Item, int Quantity)> Items)
{
    public static ReceptacleFillRequest Read(WireReader body)
    {
        long kamas = body.Long();
        List<(int, int)> items = [];
        while (body.Left >= 8)
            items.Add((body.Int(), body.Int()));
        return new(kamas, items);
    }
}

/// <summary>The player leaves from a zaap or its like towards another; both are numbered as the elements they are.</summary>
public sealed record TravelRequest(long FromId, long ToId)
{
    public static TravelRequest Read(WireReader body) => new(body.Long(), body.Long());
}

/// <summary>The ways to travel the client tells apart.</summary>
public enum TravelKind : byte
{
    Zaap = 1,
    Drago = 2,
}

/// <summary>Where the account can travel to. It stays until the client closes.</summary>
public sealed record KnownTravels(IReadOnlyDictionary<TravelKind, IReadOnlyList<int>> Known) : IToClient
{
    /// <summary>The place of this among all that the client keeps with the account.</summary>
    private const int TransportsBlock = 12;

    public void Write(WireWriter writer)
    {
        var all = new ProtoWriter();
        foreach ((TravelKind kind, IReadOnlyList<int> ids) in Known)
        {
            ProtoWriter one = new ProtoWriter().Number(1, (int)kind);
            foreach (int id in ids)
                one.Number(2, id);
            all.Message(1, one);
        }

        writer.Int(1).Int(TransportsBlock).Block(all.ToArray());
    }
}
