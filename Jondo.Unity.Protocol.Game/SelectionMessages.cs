using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

// The selection screen needs a narrower character projection than the world,
// party and social character unions. Unsupported contexts remain raw-only.
public sealed record CharacterSelectionListEvent(IReadOnlyList<SelectionCharacter> Characters) : GameEvent;
public sealed record SelectionCharacter(long Id, SelectionCharacterCase Content);
[JsonDerivedType(typeof(SelectionCharacterCaseBasic), "Basic")]
public abstract record SelectionCharacterCase;
public sealed record SelectionCharacterCaseBasic(SelectionCharacterBasic Value) : SelectionCharacterCase;
public sealed record SelectionCharacterBasic(string Name, int? Level, SelectionBasicCase Content);
[JsonDerivedType(typeof(SelectionBasicCaseAppearance), "Appearance")]
public abstract record SelectionBasicCase;
public sealed record SelectionBasicCaseAppearance(SelectionCharacterAppearance Value) : SelectionBasicCase;
public sealed record SelectionCharacterAppearance(EntityLook Look, int BreedId, SelectionAppearanceCase Content);
[JsonDerivedType(typeof(SelectionAppearanceCaseIdentity), "Identity")]
public abstract record SelectionAppearanceCase;
public sealed record SelectionAppearanceCaseIdentity(SelectionCharacterIdentity Value) : SelectionAppearanceCase;
public sealed record SelectionCharacterIdentity(Gender Gender);
