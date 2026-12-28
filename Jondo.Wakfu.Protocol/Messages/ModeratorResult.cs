using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>A typed reply to the native moderation panel.</summary>
public sealed record ModeratorResult(short Command, byte[] Payload) : IToClient
{
    public void Write(WireWriter writer) => writer.Short(Command).Short(Payload.Length).Raw(Payload);
}
