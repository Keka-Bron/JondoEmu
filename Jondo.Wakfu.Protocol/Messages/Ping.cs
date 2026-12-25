using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

public sealed record ServerPingRequest(int Server, int Index, long SentAt)
{
    public static ServerPingRequest Read(WireReader body) => new(body.Byte(), body.Int(), body.Long());
}

/// <summary>The request told back, with when it came in and when the answer left.</summary>
public sealed record PingResult(ServerPingRequest Request, long ReceivedAt, long AnsweredAt) : IToClient
{
    public void Write(WireWriter writer) =>
        writer.Byte(Request.Server).Int(Request.Index).Long(Request.SentAt).Long(ReceivedAt).Long(AnsweredAt);
}
