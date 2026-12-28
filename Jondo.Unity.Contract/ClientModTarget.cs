using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Jondo.Unity.Launcher;

/// <summary>
/// Which client a mod's DLL was built for, read without loading it. The game's scrambled names change with every
/// version, so one built for another client breaks in this one.
/// </summary>
/// <remarks>Our builds write it in the DLL (JondoClientMod in Directory.Build.targets).</remarks>
public static class ClientModTarget
{
    public const string MetadataKey = "JondoClient";

    // The assemblies with the game's own code; Unity's are the same for every mod.
    private static readonly string[] GameAssemblies = ["Il2CppCore", "Il2CppAnkama."];

    /// <summary>
    /// The client's number. A DLL that uses the game's code and does not say which is taken for the usual client's,
    /// the only one there were mods for before they said it. Null when it does not depend on the client, or is no
    /// assembly at all.
    /// </summary>
    public static string? Of(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Of(file);
    }

    public static string? Of(Stream file)
    {
        try
        {
            using var pe = new PEReader(file, PEStreamOptions.LeaveOpen);
            if (!pe.HasMetadata) return null;
            var metadata = pe.GetMetadataReader();
            if (Written(metadata) is { } client) return client;
            bool usesTheGame = metadata.AssemblyReferences
                .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
                .Any(name => GameAssemblies.Any(game => name.StartsWith(game, StringComparison.OrdinalIgnoreCase)));
            return usesTheGame ? GameVersion.Stable.Client : null;
        }
        catch (BadImageFormatException) { return null; }
        finally { file.Position = 0; }
    }

    public static bool Fits(string path, GameVersion game) => Of(path) is not { } client || game.Supports(client);

    private static string? Written(MetadataReader metadata)
    {
        if (!metadata.IsAssembly) return null;
        foreach (var handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = metadata.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
            var type = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (type.Kind != HandleKind.TypeReference || !metadata.StringComparer.Equals(
                    metadata.GetTypeReference((TypeReferenceHandle)type).Name, "AssemblyMetadataAttribute")) continue;
            var value = metadata.GetBlobReader(attribute.Value);
            if (value.ReadUInt16() == 1 && value.ReadSerializedString() == MetadataKey) return value.ReadSerializedString();
        }
        return null;
    }
}
