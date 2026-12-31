using System.Security.Cryptography;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Mods;

namespace Jondo.Unity.Server.Network;

internal sealed class ClientModCatalog
{
    internal sealed record Asset(string Directory, string RelativePath)
    {
        public string Name => Path.GetFileName(RelativePath);
        public string? Id { get; init; }
        public Dictionary<string, string>? Description { get; init; }
        public Dictionary<string, string>? Title { get; init; }
    }

    private readonly List<Asset> _ordered = [];
    private readonly Dictionary<string, Asset> _downloads = new(StringComparer.Ordinal);
    private readonly string? _orderError;
    private readonly HashSet<string> _told = new(StringComparer.OrdinalIgnoreCase);

    public ClientModCatalog(string directory, IReadOnlyList<string> names, IReadOnlyList<Asset>? packageAssets = null)
    {
        var packages = new Dictionary<string, Asset>(StringComparer.OrdinalIgnoreCase);
        foreach (Asset asset in packageAssets ?? [])
            if (!ClientModManifest.IsRequiredClientDll(asset.Name)) packages.TryAdd(asset.Name, asset);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in names)
        {
            if (ClientModManifest.IsRequiredClientDll(name)) continue;
            if (!ClientModManifest.IsDllName(name) || !seen.Add(name))
            {
                _orderError ??= $"Invalid or repeated client mod filename: {name}";
                continue;
            }

            Add(packages.Remove(name, out var replacement) ? replacement : new Asset(directory, name));
        }

        foreach (Asset asset in packageAssets ?? [])
        {
            if (packages.Remove(asset.Name, out var remaining)) Add(remaining);
        }
    }

    private void Add(Asset asset)
    {
        _ordered.Add(asset);
        _downloads.Add(asset.Name, asset);
    }

    public static string[] ListAvailable(string directory)
    {
        try
        {
            if (!Directory.Exists(directory) || IsLink(directory)) return [];

            return Directory.EnumerateFiles(directory, "*", new EnumerationOptions
                {
                    AttributesToSkip = FileAttributes.ReparsePoint,
                })
                .Select(Path.GetFileName)
                .Where(ClientModManifest.IsDllName)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[Control] Could not discover client mods: {ex.Message}");
            return [];
        }
    }

    public ClientModManifest CreateManifest()
    {
        if (_orderError != null) throw new InvalidDataException(_orderError);

        var entries = new List<ClientModEntry>(Math.Min(_ordered.Count, ClientModManifest.MaxEntries));
        foreach (Asset asset in _ordered)
        {
            using FileStream? file = OpenFile(asset);
            if (file == null || !Fits(asset, file)) continue;

            if (entries.Count == ClientModManifest.MaxEntries)
                throw new InvalidDataException($"Client mod order exceeds {ClientModManifest.MaxEntries} available DLLs.");

            Asset metadata = ReadStandaloneMetadata(asset);
            entries.Add(new ClientModEntry(asset.Name, file.Length, Convert.ToHexStringLower(SHA256.HashData(file)),
                metadata.Id, metadata.Description, metadata.Title));
        }

        return new ClientModManifest(entries.ToArray());
    }

    /// <summary>The client a mod's DLL was built for when it is not the one this server speaks to; null when it serves or is not there.</summary>
    /// <param name="server">The version of that server, when it is not this one.</param>
    internal static string? OtherClientOf(string path, GameVersion? server = null)
    {
        try
        {
            return File.Exists(path) && ClientModTarget.Of(path) is { } client && !(server ?? GameVersion.Compiled).Supports(client) ? client : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // The game's names are others in every client: a mod built for another one only breaks there.
    private bool Fits(Asset asset, FileStream file)
    {
        if (ClientModTarget.Of(file) is not { } client || GameVersion.Compiled.Supports(client)) return true;
        lock (_told)
            if (_told.Add(asset.Name))
                Console.WriteLine($"[Control] {asset.Name} was built for the client {client}: it is not given to {GameVersion.Compiled.Client}.");
        return false;
    }

    private static Asset ReadStandaloneMetadata(Asset asset)
    {
        if (asset.Id != null || asset.RelativePath != asset.Name) return asset;
        string path = Path.Combine(asset.Directory, Path.ChangeExtension(asset.RelativePath, ".manifest.json"));
        if (!File.Exists(path)) return asset;
        try
        {
            if (IsLink(path) || new FileInfo(path).Length > ClientModManifest.MaxManifestBytes)
                throw new InvalidDataException("Invalid standalone client mod manifest.");
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var manifest = document.RootElement;
            if (!string.Equals(manifest.GetProperty("id").GetString(), asset.Name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A standalone client mod id must match its DLL filename.");
            return asset with
            {
                Id = asset.Name,
                Description = manifest.TryGetProperty("description", out var description)
                    ? description.Deserialize<Dictionary<string, string>>() : null,
                Title = manifest.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object
                    && settings.TryGetProperty("title", out var title) ? title.Deserialize<Dictionary<string, string>>() : null,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or KeyNotFoundException)
        {
            Console.WriteLine($"[Control] Could not read client mod metadata '{path}': {ex.Message}");
            return asset;
        }
    }

    public FileStream? OpenDownload(string? name)
        => name != null && _downloads.TryGetValue(name, out Asset? asset) ? OpenFile(asset) : null;

    private static FileStream? OpenFile(Asset asset)
    {
        string path = Path.Combine(asset.Directory, asset.RelativePath);
        try
        {
            const FileAttributes DirectoryOrLink = FileAttributes.Directory | FileAttributes.ReparsePoint;
            string directory = asset.Directory;
            if ((File.GetAttributes(directory) & DirectoryOrLink) != FileAttributes.Directory) return null;
            string parents = Path.GetDirectoryName(asset.RelativePath) ?? "";
            foreach (string segment in parents.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                directory = Path.Combine(directory, segment);
                if ((File.GetAttributes(directory) & DirectoryOrLink) != FileAttributes.Directory) return null;
            }
            if ((File.GetAttributes(path) & DirectoryOrLink) != 0) return null;

            if (!ClientModManifest.IsDllSize(new FileInfo(path).Length)) throw InvalidSize(asset.Name);

            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (ClientModManifest.IsDllSize(file.Length))
            {
                if (asset.RelativePath != asset.Name || !EmbeddedServerModManifest.IsPresent(file)) return file;
                file.Dispose();
                return null;
            }

            file.Dispose();
            throw InvalidSize(asset.Name);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static InvalidDataException InvalidSize(string name)
        => new($"Client mod {name} must be between 1 and {ClientModManifest.MaxDllBytes} bytes.");

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
}
