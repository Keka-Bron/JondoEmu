using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Somebody near has thrown some dice.</summary>
public sealed record DiceThrown(string Name, int Sides, IReadOnlyList<int> Points) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte(Points.Count).Short(Sides);
        foreach (int points in Points)
            writer.Short(points);
        writer.ShortText(Name);
    }
}

/// <summary>How long the player has played its character.</summary>
public sealed record PlayedTime(TimeSpan Time) : IToClient
{
    public void Write(WireWriter writer) => writer.Long((long)Time.TotalMilliseconds);
}

/// <summary>Somebody looks another way without a step.</summary>
public sealed record ActorTurns(long ActorId, int Direction) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(ActorId).Byte(Direction);
}
