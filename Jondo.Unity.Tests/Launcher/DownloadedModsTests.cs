using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Setup;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

public sealed class DownloadedModsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    [Fact]
    public void Standalone_client_manifests_provide_descriptions_without_requiring_a_server_package()
    {
        string mods = Directory.CreateDirectory(Path.Combine(_root.FullName, "mods")).FullName;
        File.WriteAllBytes(Path.Combine(mods, "NpcPortraits.dll"), [1]);
        File.WriteAllText(Path.Combine(mods, "NpcPortraits.manifest.json"), """
            {"id":"NpcPortraits.dll","clientAsset":"NpcPortraits.dll",
             "description":{"fr":"Portrait animé"},"settings":{"title":{"fr":"Portraits des PNJ"}}}
            """);
        var errors = new List<string>();
        var mod = Assert.Single(DownloadedMods.Read(_root.FullName, _root.FullName, errors.Add));
        Assert.Equal("Portrait animé", DownloadedMod.Localize(mod.Description, "fr"));
        Assert.Equal("Portraits des PNJ", DownloadedMod.Localize(mod.Title, "fr"));
        Assert.True(mod.ActiveOn(new Dictionary<string, bool> { ["NpcPortraits.dll"] = true }));
        Assert.Empty(errors);

        File.WriteAllText(Path.Combine(mods, "NpcPortraits.manifest.json"), "{");
        var invalid = Assert.Single(DownloadedMods.Read(_root.FullName, _root.FullName, errors.Add));
        Assert.Equal("NpcPortraits.dll", invalid.Id);
        Assert.Null(invalid.Description);
        Assert.Single(errors);
    }

    [Fact]
    public void Installed_packages_and_downloaded_blobs_are_listed_without_duplicates_or_missing_downloads()
    {
        string package = Directory.CreateDirectory(Path.Combine(_root.FullName, "mods", "heroes")).FullName;
        File.WriteAllText(Path.Combine(package, "manifest.json"), """
            {"id":"heroes","clientAsset":"Heroes.dll","description":{"fr":"Groupe de héros","en":"Hero group"},
             "settings":{"name":"Heroes","title":{"fr":"Héros"}}}
            """);
        File.WriteAllBytes(Path.Combine(package, "Heroes.dll"), [1]);
        File.WriteAllBytes(Path.Combine(_root.FullName, "mods", "Legacy.dll"), [2]);
        string cache = Path.Combine(_root.FullName, "cache");
        string manifests = Directory.CreateDirectory(Path.Combine(cache, "manifests")).FullName;
        string blobs = Directory.CreateDirectory(Path.Combine(cache, "blobs")).FullName;
        string hash = new('a', 64);
        File.WriteAllBytes(Path.Combine(blobs, hash + ".dll"), [3]);
        var remote = new ClientModEntry("Remote.dll", 1, hash, "remote", new() { ["en"] = "Remote description" });
        File.WriteAllText(Path.Combine(manifests, "first.json"), JsonSerializer.Serialize(new ClientModManifest([
            new("Heroes.dll", 1, hash, "heroes"), remote, new("Missing.dll", 1, new string('b', 64))])));
        File.WriteAllText(Path.Combine(manifests, "second.json"), JsonSerializer.Serialize(new ClientModManifest([remote])));
        var errors = new List<string>();

        var mods = DownloadedMods.Read(_root.FullName, cache, errors.Add);

        Assert.Equal(["heroes", "Legacy.dll", "remote"], mods.Select(mod => mod.Id));
        Assert.Equal("Héros", DownloadedMod.Localize(mods[0].Title, "fr"));
        Assert.Equal("Groupe de héros", DownloadedMod.Localize(mods[0].Description, "fr"));
        Assert.Equal("Remote description", DownloadedMod.Localize(mods[2].Description, "pt"));
        Assert.Null(mods[1].Description);
        Assert.Empty(errors);
    }

    [Fact]
    public void Invalid_metadata_is_reported_without_hiding_other_installed_mods()
    {
        string bad = Directory.CreateDirectory(Path.Combine(_root.FullName, "mods", "broken")).FullName;
        File.WriteAllText(Path.Combine(bad, "manifest.json"), "{");
        File.WriteAllBytes(Path.Combine(_root.FullName, "mods", "Valid.dll"), [1]);
        var errors = new List<string>();

        Assert.Equal("Valid.dll", Assert.Single(DownloadedMods.Read(_root.FullName, _root.FullName, errors.Add)).Id);
        Assert.Contains("manifest.json", Assert.Single(errors));
    }

    [Fact]
    public void Status_uses_case_insensitive_ids_and_distinguishes_unknown_from_inactive()
    {
        var mod = new DownloadedMod("heroes", "Heroes.dll", null, null);
        Assert.Null(mod.ActiveOn(null));
        Assert.False(mod.ActiveOn(new Dictionary<string, bool>()));
        Assert.True(mod.ActiveOn(new Dictionary<string, bool> { ["HEROES"] = true }));
        Assert.False(mod.ActiveOn(new Dictionary<string, bool> { ["heroes.dll"] = true }));
        Assert.True(new DownloadedMod("Heroes.dll", "Heroes.dll", null, null)
            .ActiveOn(new Dictionary<string, bool> { ["heroes.dll"] = true }));
        Assert.False(mod.ActiveOn(new Dictionary<string, bool> { ["heroes"] = false }));
    }

    public void Dispose() => _root.Delete(recursive: true);
}
