using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

public sealed record StonePurchased(long Token, bool Success) : IToClient
{
    // CONSUMED for a completed exchange, UNKNOWN when the listing is no longer available.
    public void Write(WireWriter writer) => writer.Long(Token).Byte(Success ? 5 : 0).Bool(Success);
}
