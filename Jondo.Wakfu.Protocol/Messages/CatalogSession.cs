using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Public marker for the launcher's read-only shop. Never contains account credentials.</summary>
public sealed record CatalogSession(long Expires) : IToClient
{
    public void Write(WireWriter writer) => writer.LongText("jondo-catalog-preview").Long(Expires);
}
