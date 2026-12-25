using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>
/// The points a build has put in its aptitudes: none yet. It has to be there all the same, one for each build, or the
/// client cannot open the window with the spells.
/// </summary>
public sealed record AptitudeSheet(int Build, int Level)
{
    public byte[] Pack() => new ProtoWriter()
        .Message(2, new ProtoWriter().Number(1, Build).Message(2, new ProtoWriter().Number(3, Level))).ToArray();
}
