using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>
/// A monster in the world as the clients around know it. The form is the one of another player, but the client reads
/// it with the parts of its monsters: fewer, and some of them other ones.
/// </summary>
public sealed record MonsterSheet(long Id, int Breed, int Level, long GroupId)
{
    /// <summary>For one that has a name of its own; without it, that of its breed.</summary>
    public string Name { get; init; } = "";
    public long World { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public short Altitude { get; init; }
    public int Direction { get; init; }

    /// <summary>The breed and the level of each one of its group, itself included.</summary>
    public IReadOnlyList<(int Breed, int Level)> Group { get; init; } = [];

    private const int NoObstacle = -1;

    /// <summary>Zero would be a fight like any other, and the client lets nobody attack who is already in one.</summary>
    private const int NoFight = -1;

    /// <summary>One of <see cref="ActorKind"/>.</summary>
    public int Kind { get; init; } = ActorKind.Monster;

    /// <summary>For a companion: its account, the character that brings it and which one it is.</summary>
    public long OwnerId { get; init; }
    public long BroughtBy { get; init; }
    public long Companion { get; init; }

    public byte[] Pack()
    {
        var writer = new WireWriter().Byte((int)CharacterForm.OtherPlayer);
        writer.Long(Id).Byte(Kind).Long(OwnerId);
        writer.Text(Name);
        writer.Short(Breed);
        writer.Int(X).Int(Y).Short(Altitude).Long(World).Byte(Direction).Bool(false);
        writer.Int(X).Int(Y).Short(Altitude).Long(World); // where it was before
        writer.Bool(true);                               // seen
        writer.Short(Level).Short(0);                    // and in no state
        writer.Bool(false);                              // properties in a fight
        writer.Int(NoFight).Bool(false).Bool(false).Bool(false).Bool(false).Byte(NoObstacle).Bool(false);
        writer.Bool(false);                              // properties in the world
        writer.Long(GroupId).Short(Group.Count);
        foreach (var (breed, level) in Group)
            writer.Short(breed).Short(level);
        writer.Short(0).Short(0);                        // how far it sees and attacks: what its breed says
        writer.Short(0);                                 // what cannot be taken from it now
        writer.Bool(false).Bool(false);                  // path being walked, and whether on a mount
        writer.Long(BroughtBy).Long(Companion);
        writer.Short(0);                                 // level lowered to
        writer.Bool(false);                              // hero of another player
        return writer.ToArray();
    }
}
