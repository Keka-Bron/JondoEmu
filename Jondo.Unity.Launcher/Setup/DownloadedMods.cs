using System.Text.Json;

namespace Jondo.Unity.Launcher.Setup;

internal sealed record DownloadedMod(string Id, string Name, Dictionary<string, string>? Title,
    Dictionary<string, string>? Description)
{
    internal static string? Localize(Dictionary<string, string>? text, string language)
    {
        if (text == null) return null;
        foreach (string code in new[] { language, "en", "es", "fr", "pt", "ru" }.Distinct())
            if (text.TryGetValue(code, out string? value) && !string.IsNullOrWhiteSpace(value)) return value;
        return null;
    }

    internal bool? ActiveOn(IReadOnlyDictionary<string, bool>? active)
    {
        if (active == null) return null;
        return active.Any(pair => pair.Key.Equals(Id, StringComparison.OrdinalIgnoreCase) && pair.Value);
    }
}

internal static class DownloadedMods
{
    internal static IReadOnlyList<DownloadedMod> Read(string root, string cache, Action<string> report)
    {
        var mods = new Dictionary<string, DownloadedMod>(StringComparer.OrdinalIgnoreCase);
        var clientNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string directory = Path.Combine(root, "mods");
        if (Directory.Exists(directory))
        {
            foreach (string package in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
            {
                string manifest = Path.Combine(package, "manifest.json");
                if (File.Exists(manifest)) ReadFile(manifest, () => File.ReadAllBytes(manifest));
            }
            foreach (string dll in Directory.EnumerateFiles(directory, "*.dll").Order(StringComparer.Ordinal))
            {
                string sidecar = Path.ChangeExtension(dll, ".manifest.json");
                ReadFile(dll, () =>
                {
                    if (File.Exists(sidecar)) return File.ReadAllBytes(sidecar);
                    using var file = File.OpenRead(dll);
                    try { return EmbeddedServerModManifest.Read(file); }
                    catch (BadImageFormatException) { return null; }
                }, Path.GetFileName(dll));
            }
        }

        string manifests = Path.Combine(cache, "manifests");
        if (Directory.Exists(manifests))
        {
            foreach (string path in Directory.EnumerateFiles(manifests, "*.json").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    var manifest = JsonSerializer.Deserialize<ClientModManifest>(File.ReadAllBytes(path));
                    if (manifest?.Mods == null) throw new InvalidDataException("Invalid cached mod manifest.");
                    foreach (var entry in manifest.Mods)
                    {
                        if (entry == null) throw new InvalidDataException("Invalid cached mod entry.");
                        if (!ClientModManifest.IsDllName(entry.Name) || entry.Sha256 is not { Length: 64 }
                            || !entry.Sha256.All(Uri.IsHexDigit)) continue;
                        string blob = Path.Combine(cache, "blobs", entry.Sha256.ToLowerInvariant() + ".dll");
                        if (!File.Exists(blob) || new FileInfo(blob).Length != entry.Size || !clientNames.Add(entry.Name)) continue;
                        string id = entry.Id ?? entry.Name;
                        mods.TryAdd(id, new(id, entry.Name, entry.Title, entry.Description));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    report($"{path}: {ex.Message}");
                }
            }
        }
        return mods.Values.OrderBy(mod => mod.Id, StringComparer.OrdinalIgnoreCase).ToArray();

        void ReadFile(string path, Func<byte[]?> read, string? looseName = null)
        {
            try
            {
                byte[]? bytes = read();
                if (bytes == null)
                {
                    if (looseName != null && ClientModManifest.IsDllName(looseName) && clientNames.Add(looseName))
                        mods.TryAdd(looseName, new(looseName, looseName, null, null));
                    return;
                }
                using var document = JsonDocument.Parse(bytes);
                var metadata = document.RootElement;
                string? id = metadata.GetProperty("id").GetString();
                if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Missing mod id.");
                string name = id;
                Dictionary<string, string>? title = null;
                if (metadata.TryGetProperty("settings", out var settings))
                {
                    if (settings.TryGetProperty("name", out var label)) name = label.GetString() ?? id;
                    if (settings.TryGetProperty("title", out var labels)) title = labels.Deserialize<Dictionary<string, string>>();
                }
                string? asset = metadata.TryGetProperty("clientAsset", out var client) ? Path.GetFileName(client.GetString()) : null;
                if (asset != null) clientNames.Add(asset);
                if (looseName != null) clientNames.Add(looseName);
                mods.TryAdd(id, new(id, looseName ?? asset ?? name, title,
                    metadata.TryGetProperty("description", out var description)
                        ? description.Deserialize<Dictionary<string, string>>() : null));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or InvalidOperationException or KeyNotFoundException or BadImageFormatException)
            {
                report($"{path}: {ex.Message}");
                if (looseName != null && ClientModManifest.IsDllName(looseName) && clientNames.Add(looseName))
                    mods.TryAdd(looseName, new(looseName, looseName, null, null));
            }
        }
    }
}
