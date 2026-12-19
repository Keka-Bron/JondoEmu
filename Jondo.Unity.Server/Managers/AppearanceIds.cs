namespace Jondo.Unity.Server.Managers;

/// <summary>Stable character appearance identifiers shared by storage and presentation.</summary>
internal static class AppearanceIds
{
    internal static string Look(long characterId) => Create(characterId);

    internal static string DefaultOutfit(long characterId) => Create(unchecked(characterId * 17 + 3));

    internal static string Draft(long characterId) => Create(unchecked(characterId * 31 + 7));

    // Existing outfit rows depend on the original seed, wrapping multiplication and GUID layout.
    private static string Create(long seed)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(seed).CopyTo(bytes, 0);
        BitConverter.GetBytes(unchecked(seed * 2654435761L)).CopyTo(bytes, 8);
        return new Guid(bytes).ToString();
    }
}
