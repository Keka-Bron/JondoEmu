using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>How something to use of the world is now; what it is and where it stands the client already has.</summary>
public sealed record ElementState(long Id, short State)
{
    private const int StatePart = 2;

    public bool Visible { get; init; } = true;
    public bool Usable { get; init; } = true;

    /// <summary>Nobody walks through it.</summary>
    public bool Blocks { get; init; }

    public byte Direction { get; init; }

    public byte[] Pack() => SerialParts.Pack((StatePart, new WireWriter()
        .Short(State)
        .Bool(Visible)
        .Bool(Usable)
        .Bool(false)                                      // taken by somebody else
        .Bool(Blocks)
        .Bool(false)                                      // stops the eye
        .Byte(Direction)
        .Int(0)                                           // belongs to a challenge, or to the almanac
        .ToArray()));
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

/// <summary>The player does something with an element: 0 is to use it, 24 to learn it, as with a zaap.</summary>
public sealed record ElementActionRequest(long ElementId, short Action)
{
    public static ElementActionRequest Read(WireReader body) => new(body.Long(), body.Short());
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
