using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Jondo.Unity.Server.Mods;

/// <summary>Reads mod metadata without loading or running the assembly.</summary>
internal static class EmbeddedServerModManifest
{
    private const string ResourceName = "Jondo.ServerMod.manifest.json";
    private const int MaxManifestBytes = 1024 * 1024;

    internal static bool IsPresent(Stream stream)
    {
        try
        {
            using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
            return Find(pe) != null;
        }
        catch (BadImageFormatException) { return false; }
        catch (InvalidDataException) { return true; }
        finally { stream.Position = 0; }
    }

    internal static byte[]? Read(Stream stream)
    {
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        if (Find(pe) is not { } entry) return null;
        var resources = pe.PEHeaders.CorHeader!.ResourcesDirectory;
        if (!entry.Implementation.IsNil || entry.Offset > resources.Size - sizeof(int))
            throw new InvalidDataException("The server mod manifest must be an embedded resource.");
        int offset = checked((int)entry.Offset);
        var block = pe.GetSectionData(resources.RelativeVirtualAddress);
        if (block.Length < resources.Size)
            throw new InvalidDataException("Invalid server mod resource table.");
        var reader = block.GetReader(offset, resources.Size - offset);
        int size = reader.ReadInt32();
        if (size <= 0 || size > MaxManifestBytes || size > reader.RemainingBytes)
            throw new InvalidDataException("Invalid embedded server mod manifest length.");
        return reader.ReadBytes(size);
    }

    private static ManifestResource? Find(PEReader pe)
    {
        if (!pe.HasMetadata) return null;
        var metadata = pe.GetMetadataReader();
        ManifestResource? found = null;
        foreach (var handle in metadata.ManifestResources)
        {
            var entry = metadata.GetManifestResource(handle);
            if (!metadata.StringComparer.Equals(entry.Name, ResourceName)) continue;
            if (found != null) throw new InvalidDataException("The assembly declares more than one server mod manifest.");
            found = entry;
        }
        return found;
    }
}
