using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Somebody who is not a player and only stands there; how it looks and what it can do is in its kind's row.</summary>
public sealed record NpcSheet(long Id, int Kind, short Level)
{
    private const int RemoteForm = 11;
    private const int NpcActor = 1;
    private const int NoObstacle = -1, NoFight = -1;

    public long World { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public short Altitude { get; init; }
    public byte Direction { get; init; }

    /// <summary>The same form another player travels in, with what only a character has left out.</summary>
    public byte[] ToBytes()
    {
        WireWriter writer = new WireWriter().Byte(RemoteForm);
        writer.Long(Id).Byte(NpcActor).Long(0).Text("").Short(Kind); // without a name it takes the one of its kind
        writer.Int(X).Int(Y).Short(Altitude).Long(World).Byte(Direction);
        writer.Bool(false);
        writer.Int(X).Int(Y).Short(Altitude).Long(World);
        writer.Bool(true);                               // seen
        writer.Short(Level).Short(0);                    // level and characteristics
        writer.Bool(false);                              // properties in a fight
        writer.Int(NoFight).Bool(false).Bool(false).Bool(false).Bool(false).Byte(NoObstacle).Bool(false);
        writer.Bool(false);                              // properties in the world
        writer.Long(Id).Short(0);                        // a group of its own
        writer.Short(0).Short(0);                        // how far it sees and attacks
        writer.Short(0);                                 // what cannot be gathered from it
        writer.Bool(false).Bool(false);                  // path being walked, and whether on a mount
        writer.Long(0).Long(0);                          // whose companion it is
        writer.Short(0);                                 // level lowered to
        writer.Bool(false);                              // hero of a player
        return writer.ToArray();
    }
}

/// <summary>The player chose one of the things its menu offers on somebody, such as talking.</summary>
public sealed record NpcActionRequest(long NpcId, long Action)
{
    public static NpcActionRequest Read(WireReader body) => new(body.Long(), body.Long());
}

/// <summary>Opens the conversation window with what somebody says first.</summary>
public sealed record DialogOpen(int DialogId, long NpcId) : IToClient
{
    private const int WithNpc = 2;

    public void Write(WireWriter writer) => writer.Int(DialogId).Byte(WithNpc).Long(NpcId);
}

/// <summary>What is said after a reply; 0 ends the conversation.</summary>
public sealed record DialogStep(int DialogId) : IToClient
{
    public const int End = 0;

    public void Write(WireWriter writer) => writer.Int(DialogId);
}

public sealed record DialogReplyRequest(int DialogId, int ReplyId)
{
    public static DialogReplyRequest Read(WireReader body) => new(body.Int(), body.Int());
}
