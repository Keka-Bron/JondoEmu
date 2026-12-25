using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol;

/// <summary>A message the server sends. Its type name is the one the version profile gives an opcode to.</summary>
public interface IToClient
{
    void Write(WireWriter writer);
}
