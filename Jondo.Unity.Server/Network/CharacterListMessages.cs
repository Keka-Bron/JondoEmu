using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>The account's selection-screen characters, resolved before serialization.</summary>
internal sealed class CharacterListMessages(Func<DbCharacter, EntityLook> look,
    Func<DbCharacter, CharacterRemodelingInformation?>? remodel = null)
{
    internal static CharacterListMessages Live { get; } = new(character => CharacterLookBuilder.SemanticLook(character),
        CharacterRemodel.SelectionFor);

    internal CharacterListEvent Snapshot(IReadOnlyList<DbCharacter> characters)
        => new(ConnectionProtocol.MostRecentFirst(characters).Select(Character).ToArray());

    internal GameEvent SelectionSnapshot(IReadOnlyList<DbCharacter> characters)
    {
        var ordered = ConnectionProtocol.MostRecentFirst(characters).ToArray();
        var basic = ordered.Select(Character).ToArray();
        var pending = new List<Character>();
        foreach (var character in ordered)
            if (remodel?.Invoke(character) is { } change)
                pending.Add(new(character.Id, new CharacterComplementCaseCharacterRemodelingInformation(
                    change with { Colors = change.Colors.ToArray() })));

        // The native selection screen always reads basic information for every card.
        // Its remodel event carries a second list; replacing a card's basic oneof makes
        // the native list builder dereference null before the selection screen appears.
        return pending.Count == 0 ? new CharacterListEvent(basic)
            : new CharacterListWithRemodelingEvent(basic, pending.ToArray());
    }

    private Character Character(DbCharacter character)
    {
        var gender = character.Sex switch
        {
            0 => Gender.Male,
            1 => Gender.Female,
            _ => throw new GameConversionException($"Unsupported character gender {character.Sex}."),
        };
        var identity = new CharacterBaseInformation(gender, new CharacterBaseInformationComplementCaseNone());
        // Dates order the list, but the selection screen's existing payload omits both.
        // Selection success has its own date policy in CharacterSelectionMessages.
        var appearance = new CharacterLook(Snapshot(look(character)), character.Breed, "", "",
            new CharacterLookComplementCaseBaseInformation(identity));
        var basic = new CharacterBasicInformation(character.Name, character.Level == 0 ? null : character.Level,
            new CharacterBasicInformationComplementCaseCharacterLook(appearance));
        return new(character.Id, new CharacterComplementCaseCharacterBasicInformation(basic));
    }

    private static EntityLook Snapshot(EntityLook value) => new(value.Colors.ToArray(), value.LookType,
        value.Bones, value.Scales.ToArray(), value.Skins.ToArray(), value.SubEntities.Select(child =>
            child with { SubEntityLook = Snapshot(child.SubEntityLook) }).ToArray());
}
