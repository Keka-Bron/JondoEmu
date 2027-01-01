using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>The player's own character, whole, with its equipment builds and its aptitudes.</summary>
public sealed record CharacterInformation(CharacterSheet Character) : IToClient
{
    /// <summary>Numbers the client may give to things of its own.</summary>
    public IReadOnlyList<long> ReservedIds { get; init; } = [];

    public required BuildSheets Builds { get; init; }

    /// <summary>Packed as protobuf; empty is a character that has spent no point.</summary>
    public byte[] Aptitudes { get; init; } = [];

    public void Write(WireWriter writer)
    {
        writer.Short(ReservedIds.Count);
        foreach (long id in ReservedIds)
            writer.Long(id);
        writer.Block(Character.ForItsPlayer()).Block(Builds.Pack()).Block(Aptitudes);
    }
}

/// <summary>All there is to know of another character of the account, that plays together with the one it came in with.</summary>
public sealed record HeroInformation(CharacterInformation Information) : IToClient
{
    public void Write(WireWriter writer) => writer.Block(Information.Character.ForItsPlayer()).Block(Information.Builds.Pack()).Block(Information.Aptitudes);
}

/// <summary>
/// The levels of difficulty of a place: a dungeon has some, and anywhere else says it has none. The client opens the page of a monster at the level of where its player is
/// (btA.dKb), so that of anywhere else is the second one, which is the one the client begins with itself (eZo, bty).
/// </summary>
public sealed record PlaceDifficulty(int MinLevel = 0, int MaxLevel = 0, int Level = PlaceDifficulty.Usual)
{
    public const int Usual = 2;

    public bool Available { get; init; }
    public bool CanBeRaised { get; init; }
    public bool FightGoingOn { get; init; }
    public bool CompetitionCancelled { get; init; }

    public byte[] Pack() => new ProtoWriter()
        .Number(1, MaxLevel).Number(2, Level).Flag(3, Available).Flag(4, CanBeRaised)
        .Flag(5, FightGoingOn).Flag(6, CompetitionCancelled).Number(8, MinLevel).ToArray();
}

/// <summary>A dungeon is now harder or easier for one who is in it.</summary>
public sealed record DungeonDifficulty(long CharacterId, PlaceDifficulty Difficulty) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] difficulty = Difficulty.Pack();
        writer.Long(CharacterId).Int(difficulty.Length).Raw(difficulty);
    }
}

/// <summary>Somebody of the party is in a dungeon: until they hear of it, only the leader can go in by its door.</summary>
public sealed record PartyDungeon(long World, PlaceDifficulty Difficulty) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World).Block(Difficulty.Pack());
}

/// <summary>Nobody of the party is in that dungeon any more.</summary>
public sealed record PartyDungeonOver(long World) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(World);
}

/// <summary>The player makes the dungeon it is in harder or easier.</summary>
public sealed record DungeonDifficultyRequest(long CharacterId, int Stasis)
{
    public static DungeonDifficultyRequest Read(WireReader body) => new(body.Long(), body.Int());
}

/// <summary>Takes the player into a world: the client clears the scene and loads the map around the character.</summary>
public sealed record EnterWorld(byte[] Position) : IToClient
{
    public PlaceDifficulty Difficulty { get; init; } = new();
    public IReadOnlyList<ProtectorSheet> Protectors { get; init; } = [];

    public void Write(WireWriter writer)
    {
        byte[] difficulty = Difficulty.Pack();
        writer.Short(Position.Length).Raw(Position);
        WireWriter protectors = new WireWriter().Short(Protectors.Count);
        foreach (byte[] protector in Protectors.Select(each => each.Pack()))
            protectors.Short(protector.Length).Raw(protector);
        writer.Short(protectors.Length).Raw(protectors.ToArray());
        writer.Short(sizeof(short)).Short(0);            // the territories that have changed hands
        writer.Short(difficulty.Length).Raw(difficulty);
    }
}

/// <summary>The time in the world, the real one: some doors and zaaps only open on certain days.</summary>
/// <param name="Ahead">How far that is ahead of the real time, in milliseconds: all that this client is told of goes by it from then on.</param>
public sealed record WorldClock(DateTimeOffset Now, long Ahead = 0) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Now.ToUnixTimeMilliseconds());
}

/// <summary>True opens the first batch of actors of a world: the client holds its loading screen until false.</summary>
public sealed record ActorSpawnPhase(bool Starting) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(Starting);
}

/// <summary>What an actor is, for the client to know how to read it.</summary>
public static class ActorKind
{
    public const int Player = 0;

    /// <summary>Monsters and the people the server plays: below zero, which is how the client tells them from players.</summary>
    public const int Monster = 1, Npc = 1;

    /// <summary>One more fighter of a player. It comes to sight as a monster does, and says in its sheet what it is.</summary>
    public const int Companion = 5;

    /// <summary>What is left on the ground of a fight.</summary>
    public const int Ground = 2;
}

/// <summary>Somebody who appears; the bytes are a serialized character or its like, by kind.</summary>
public sealed record SpawnedActor(int Kind, long Id, byte[] Data);

public sealed record ActorSpawn(IReadOnlyList<SpawnedActor> Actors) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Bool(false).Byte(Actors.Count);
        foreach (SpawnedActor actor in Actors)
            writer.Byte(actor.Kind).Long(actor.Id).Short(actor.Data.Length).Raw(actor.Data);
    }
}

/// <summary>How many times over the monsters of this server leave things: the client counts it in what it says of each one.</summary>
public sealed record LootOfTheServer(float Times) : IToClient
{
    private const long Everybody = -1;

    public void Write(WireWriter writer) => writer.Short(1).Long(Everybody).Float(Times);
}

/// <summary>The language the player reads: what the server writes to it goes in that one.</summary>
public sealed record PlayerLanguage(string Code)
{
    public static PlayerLanguage Read(WireReader body) => new(System.Text.Encoding.UTF8.GetString(body.Rest()));
}
