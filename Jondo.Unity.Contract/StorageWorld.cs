namespace Jondo.Unity.ServerMods;

/// <summary>What a character in the world owns, read only, wherever it is kept.</summary>
public interface IStorageWorld
{
    CharacterStorages ReadStorages(ICharacterSession character);
}

/// <param name="Strength">The points the player put in the characteristic himself: no scroll, no equipment.</param>
/// <param name="Worn">The worn slots, 0 to 15.</param>
/// <param name="HavenBag">The haven bag's chest, the account's on that server.</param>
/// <param name="Bank">The bank, the account's on that server.</param>
public sealed record CharacterStorages(long CharacterId, int Breed, int Level,
    int Strength, int Intelligence, int Chance, int Agility,
    IReadOnlyList<StoredUnits> Worn, IReadOnlyList<StoredUnits> Bag,
    IReadOnlyList<StoredUnits> HavenBag, IReadOnlyList<StoredUnits> Bank);

/// <summary>Units of an item in one place, all its stacks together.</summary>
public readonly record struct StoredUnits(int Gid, int Quantity);
