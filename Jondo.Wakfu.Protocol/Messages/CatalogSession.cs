using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Short-lived local shop session issued to an authenticated game connection.</summary>
public sealed record CatalogSession(long Expires, string Key = "jondo-catalog-preview") : IToClient
{
    public void Write(WireWriter writer) => writer.LongText(Key).Long(Expires);
}
