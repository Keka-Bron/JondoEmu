using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>An empty client mod for the tests: it uses the game's code and, when told, says the client it was built for.</summary>
internal static class ClientModDll
{
    public static byte[] For(string? client, bool usesTheGame = true)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString("Mod.dll"), metadata.GetOrAddGuid(System.Guid.NewGuid()), default, default);
        metadata.AddTypeDefinition(default, default, metadata.GetOrAddString("<Module>"), default,
            MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        var assembly = metadata.AddAssembly(metadata.GetOrAddString("Mod"), new(1, 0, 0, 0), default, default, default, default);
        AssemblyReferenceHandle Reference(string name)
            => metadata.AddAssemblyReference(metadata.GetOrAddString(name), new(1, 0, 0, 0), default, default, default, default);
        var runtime = Reference("System.Runtime");
        Reference("UnityEngine.CoreModule");
        if (usesTheGame) Reference("Il2CppCore");
        if (client != null)
        {
            var type = metadata.AddTypeReference(runtime, metadata.GetOrAddString("System.Reflection"),
                metadata.GetOrAddString(nameof(AssemblyMetadataAttribute)));
            var signature = new BlobBuilder();
            new BlobEncoder(signature).MethodSignature(isInstanceMethod: true).Parameters(2, r => r.Void(), p =>
            {
                p.AddParameter().Type().String();
                p.AddParameter().Type().String();
            });
            var constructor = metadata.AddMemberReference(type, metadata.GetOrAddString(".ctor"), metadata.GetOrAddBlob(signature));
            var value = new BlobBuilder();
            value.WriteUInt16(1);
            value.WriteSerializedString(ClientModTarget.MetadataKey);
            value.WriteSerializedString(client);
            value.WriteUInt16(0);
            metadata.AddCustomAttribute(assembly, constructor, metadata.GetOrAddBlob(value));
        }
        var image = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), new BlobBuilder()).Serialize(image);
        return image.ToArray();
    }
}
