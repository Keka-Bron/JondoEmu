using Jondo.Unity.Launcher.Packs;

namespace Jondo.Unity.Launcher.Setup;

/// <summary>
/// The part of a client the data importer reads (<c>AssetImport/import-beta.py</c>): its tables, maps and texts,
/// without the game itself. It is how a release makes another version's data without keeping a copy of it.
/// </summary>
internal static class ClientDataBuild
{
    private const string Streaming = "Dofus_Data/StreamingAssets/";

    internal static bool IsData(string file)
        => file.Equals(Streaming + "version", StringComparison.OrdinalIgnoreCase)
           || new[] { "Content/Data/", "Content/Map/Data/", "Content/I18n/" }
               .Any(folder => file.StartsWith(Streaming + folder, StringComparison.OrdinalIgnoreCase));

    public static async Task<int> PrepareAsync(string version, string clientDirectory)
    {
        string root = Path.GetFullPath(clientDirectory);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        try
        {
            var manifest = await ClientCdn.ManifestAsync(Http.Shared, version, ClientCdn.HostPlatform, null, cancel.Token);
            var parts = ClientCdn.Fragments(manifest)
                .Select(fragment => fragment with { Files = fragment.Files.Where(file => IsData(file.Name.Replace('\\', '/'))).ToArray() })
                .Where(fragment => fragment.Files.Length > 0).ToList();
            if (parts.Count == 0) throw new SetupException($"Client {version} has none of the files the data is made from.");
            Console.WriteLine($"Downloading the data of Dofus {version} to {root}: {Format.Bytes(parts.Sum(p => p.Size))}.");
            await ClientCdn.DownloadAsync(Http.Shared, parts, root, null, cancel.Token);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
