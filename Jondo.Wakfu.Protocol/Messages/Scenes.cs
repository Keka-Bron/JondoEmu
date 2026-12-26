using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Something happens in one of the scenes the client knows how to play.</summary>
/// <param name="Scene">Its number, which is that of its script.</param>
/// <param name="Moment">What of it, by the number of its function there.</param>
/// <param name="Given">What the function is told.</param>
public sealed record SceneMoment(int Scene, int Moment, params long[] Given) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Bool(false).Int(Moment).Int(Scene).Byte(Given.Length);
        foreach (long value in Given)
            writer.Long(value);
    }
}
