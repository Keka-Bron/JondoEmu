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
