using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>The characters of the account, each one already serialized. An empty list opens the creation screen.</summary>
public sealed record CharacterList(IReadOnlyList<byte[]> Characters) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte(Characters.Count);
        foreach (var character in Characters) writer.Block(character);
        writer.Byte(0);
    }
}

/// <summary>Zero when the character was created.</summary>
public sealed record CharacterCreationResult(int Code) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(Code);
}

/// <summary>What somebody may change of a character that is made already, all of it added together.</summary>
public static class LookChange
{
    public const int Sex = 1, Name = 2, Colour = 4, Look = 8, Breed = 16, Everything = 127;

    /// <summary>What changing of breed lets one do, with two marks more that nothing in the client asks about.</summary>
    public const int NewBreed = Everything - Name;
}

/// <summary>The client is told to wait: the window where characters are made comes next.</summary>
public sealed record LookChangeWait(int Change) : IToClient
{
    public void Write(WireWriter writer) => writer.Short(Change);
}

/// <summary>Opens the window where characters are made with one that is made already. What it answers is a creation with its number.</summary>
public sealed record LookChangeStarts(long CharacterId, string Name, int Change) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).ShortText(Name).Short(Change).Byte(0);
}

public sealed record CharacterRenameResult(int Code, string Name) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(Code).LongText(Name);
}

/// <summary>Two characters have changed places in the list.</summary>
public sealed record CharactersSwapped(bool Done, long First, int FirstPlace, long Second, int SecondPlace) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(Done).Long(First).Short(FirstPlace).Long(Second).Short(SecondPlace);
}

public sealed record CharacterDeletionResult(long CharacterId, int Code) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Byte(Code);
}

public sealed record CharacterNameSuggestions(IReadOnlyList<string> Names) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte(Names.Count);
        foreach (var name in Names) writer.ShortText(name);
    }
}

/// <summary>Zero lets the client build the world.</summary>
public sealed record CharacterSelectionResult(int Code) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(Code);
}

/// <summary>The appearance is kept as the client packed it: only the client draws it.</summary>
/// <param name="Tutorial">What the player has said when asked whether it wants to do it.</param>
public sealed record CharacterCreationRequest(long CharacterId, int Breed, string Name, bool Tutorial, byte[] Appearance)
{
    public static CharacterCreationRequest Read(WireReader body) =>
        new(body.Long(), body.Short(), body.ShortText(), body.Bool(), body.Raw((ushort)body.Short()).ToArray());
}

public sealed record CharacterSelectionRequest(long CharacterId, string Name)
{
    public static CharacterSelectionRequest Read(WireReader body) => new(body.Long(), body.LongText());
}

public sealed record CharacterDeletionRequest(long CharacterId)
{
    public static CharacterDeletionRequest Read(WireReader body) => new(body.Long());
}

public sealed record CharacterOrderSaveRequest(IReadOnlyList<long> Characters)
{
    public static CharacterOrderSaveRequest Read(WireReader body)
    {
        var count = body.Int();
        if (count < 0 || count > body.Left / sizeof(long))
            throw new InvalidDataException($"an order of {count} characters does not fit its message");
        var ids = new long[count];
        for (var i = 0; i < count; i++) ids[i] = body.Long();
        return new(ids);
    }
}
