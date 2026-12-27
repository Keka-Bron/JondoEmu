using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>
/// Somebody lies dead in the world, or gets up, which its client takes only as <see cref="Occupation.Cancelled"/>.
/// The client of who is dead asks it what to do.
/// </summary>
/// <param name="CanBeRevived">Whether an item can bring it back where it is, and not only its phoenix.</param>
public sealed record Dead(long CharacterId, bool CanBeRevived, byte State = Occupation.Begins) : IToClient
{
    public void Write(WireWriter writer) =>
        writer.Byte(State).Short(Occupation.Dead).Long(CharacterId).Block(new WireWriter().Bool(CanBeRevived).ToArray());
}

/// <summary>The player uses something of its bags for what it does to who uses it, and not for an action of its own.</summary>
/// <param name="At">Where it is used, for what is thrown somewhere.</param>
public sealed record ItemEffectsRequest(long Uid, Cell? At)
{
    public static ItemEffectsRequest Read(WireReader body) => new(body.Long(), body.Bool() ? Cell.Read(body) : null);
}
