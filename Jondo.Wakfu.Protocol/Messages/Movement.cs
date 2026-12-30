using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>One step of a walk: one of the eight ways to look, and how much it goes up or down.</summary>
public readonly record struct Step(byte Direction, sbyte Rise)
{
    /// <summary>What each way adds to the cell, in the client's order: east first, then clockwise.</summary>
    private static readonly (int X, int Y)[] Ways = [(1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1)];

    public bool IsWay => Direction < Ways.Length;

    public (int X, int Y) Way => Ways[Direction];

    /// <summary>
    /// The way somebody looks to see a cell that is so far from its own, by the four ways the client's people look (aBO.bp);
    /// null for its own cell.
    /// </summary>
    public static int? Towards(int x, int y) => (x, y) == (0, 0) ? null
        : (-Math.Atan2(y, x) / Math.PI * 4) switch { >= 1 and < 3 => 7, >= -1 and < 1 => 1, >= -3 and < -1 => 3, _ => 5 };
}

/// <summary>A walk: the cell it starts from and its steps.</summary>
public sealed record WalkPath(int X, int Y, short Altitude, IReadOnlyList<Step> Steps)
{
    public static WalkPath Read(WireReader body)
    {
        int x = body.Int(), y = body.Int();
        short altitude = body.Short();
        var steps = new Step[body.Byte()];
        for (int at = 0; at < steps.Length; at++)
        {
            steps[at] = new Step(body.Byte(), unchecked((sbyte)body.Byte()));
            if (!steps[at].IsWay)
                throw new InvalidDataException($"a step towards {steps[at].Direction}");
        }

        return new WalkPath(x, y, altitude, steps);
    }

    public void Write(WireWriter writer)
    {
        writer.Int(X).Int(Y).Short(Altitude).Byte(Steps.Count);
        foreach (Step step in Steps)
            writer.Byte(step.Direction).Byte(step.Rise);
    }

    /// <summary>Every cell it goes through, the first one included.</summary>
    public IEnumerable<(int X, int Y, short Altitude)> Cells()
    {
        (int x, int y, short altitude) = (X, Y, Altitude);
        yield return (x, y, altitude);
        foreach (Step step in Steps)
        {
            (x, y, altitude) = (x + step.Way.X, y + step.Way.Y, (short)(altitude + step.Rise));
            yield return (x, y, altitude);
        }
    }
}

/// <summary>The player walks. The client is already on its way: it does not wait to be told.</summary>
public sealed record WalkRequest(int Kind, WalkPath Path)
{
    private const int Slowly = 0;

    /// <summary>How long the client takes for each cell: it runs unless it is a few steps, or told not to.</summary>
    public TimeSpan PerCell => TimeSpan.FromMilliseconds(Kind == Slowly ? 600 : 300);

    public static WalkRequest Read(WireReader body) => new(body.Int(), WalkPath.Read(body));
}

/// <summary>Somebody else walks.</summary>
public sealed record ActorWalk(long ActorId, WalkPath Path) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(ActorId);
        Path.Write(writer);
    }
}

/// <summary>The gauge of somebody between wakfu and stasis is another: its client moves it and lights it up.</summary>
public sealed record WakfuGaugeNow(long CharacterId, int Value) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Value);
}

/// <summary>The player leaves the world it is in: its client forgets everything of it, and waits for the next one.</summary>
public sealed record WorldLeft : IToClient
{
    public void Write(WireWriter writer)
    {
    }
}

/// <summary>Somebody is all at once somewhere else of the same world.</summary>
public sealed record ActorTeleport(long ActorId, int X, int Y, short Altitude) : IToClient
{
    public void Write(WireWriter writer) =>
        writer.Long(ActorId).Int(X).Int(Y).Short(Altitude).Bool(false).Bool(false);
}

/// <summary>Those who are no longer there.</summary>
public sealed record ActorDespawn(IReadOnlyList<(int Kind, long Id)> Actors) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Bool(false).Bool(false).Byte(Actors.Count);
        foreach (var (kind, id) in Actors)
            writer.Byte(kind).Long(id);
    }
}
