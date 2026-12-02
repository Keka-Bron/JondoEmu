using System.Text.Json;
using Xunit;

namespace Jondo.Unity.Server.Tests;

/// <summary>
/// Mod settings live in mods\config\&lt;id&gt;.json, one file per mod, apart from the package folder; the server's
/// own settings and unknown fields stay in server_settings.json.
/// </summary>
public sealed class ModConfigFilesTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private string SettingsFile => Path.Combine(_root.FullName, "config", "server_settings.json");
    private string ModDirectory => Path.Combine(_root.FullName, "mods", "config");
    private string LegacyDirectory => Path.Combine(_root.FullName, "config", "mods");
    private readonly List<string> _log = [];

    [Fact]
    public void A_package_section_moves_to_its_own_file_and_comes_back_on_load()
    {
        var settings = ServerSettings.Read("""{ "ServerMods": ["heroes"], "heroes": { "Enabled": true, "MaxHeroes": 3 }, "UnknownFlag": 7, "notinstalled": { "A": 1 } }""");

        settings.Save(SettingsFile, ModDirectory, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "heroes" });

        using (var server = JsonDocument.Parse(File.ReadAllText(SettingsFile)))
        {
            Assert.False(server.RootElement.TryGetProperty("heroes", out _));
            Assert.Equal(7, server.RootElement.GetProperty("UnknownFlag").GetInt32());
            Assert.True(server.RootElement.TryGetProperty("notinstalled", out _));
        }
        using (var mod = JsonDocument.Parse(File.ReadAllText(Path.Combine(ModDirectory, "heroes.json"))))
            Assert.Equal(3, mod.RootElement.GetProperty("MaxHeroes").GetInt32());

        var loaded = ServerSettings.Read(File.ReadAllText(SettingsFile));
        loaded.ReadModFiles(ModDirectory, _log.Add);
        Assert.Equal(3, loaded.ModSettings["heroes"].GetProperty("MaxHeroes").GetInt32());
        Assert.Empty(_log);
        Assert.False(loaded.DiffersFrom(settings));
    }

    [Fact]
    public void The_file_wins_over_a_section_left_by_an_older_version()
    {
        Directory.CreateDirectory(ModDirectory);
        File.WriteAllText(Path.Combine(ModDirectory, "heroes.json"), """{ "MaxHeroes": 5 }""");
        var settings = ServerSettings.Read("""{ "heroes": { "MaxHeroes": 2 } }""");

        settings.ReadModFiles(ModDirectory, _log.Add);

        Assert.Equal(5, settings.ModSettings["heroes"].GetProperty("MaxHeroes").GetInt32());
    }

    [Fact]
    public void Migration_preserves_legacy_files_and_prefers_an_existing_destination()
    {
        Directory.CreateDirectory(LegacyDirectory);
        Directory.CreateDirectory(ModDirectory);
        string legacy = Path.Combine(LegacyDirectory, "heroes.json");
        const string edited = "{\n  // owner settings\n  \"MaxHeroes\": 5,\n}\n";
        File.WriteAllText(legacy, edited);
        File.WriteAllText(Path.Combine(LegacyDirectory, "other.json"), """{ "Name": "old" }""");
        File.WriteAllText(Path.Combine(ModDirectory, "other.json"), """{ "Name": "current" }""");
        var settings = ServerSettings.Read("""{ "heroes": { "MaxHeroes": 2 } }""");

        settings.ReadModFiles(ModDirectory, _log.Add, LegacyDirectory);
        Assert.True(File.Exists(legacy));
        Assert.Equal(5, settings.ModSettings["heroes"].GetProperty("MaxHeroes").GetInt32());
        settings.ReadModFiles(ModDirectory, _log.Add, LegacyDirectory, migrate: true);

        Assert.False(File.Exists(legacy));
        Assert.Equal(edited, File.ReadAllText(Path.Combine(ModDirectory, "heroes.json")));
        Assert.Equal(5, settings.ModSettings["heroes"].GetProperty("MaxHeroes").GetInt32());
        Assert.Equal("current", settings.ModSettings["other"].GetProperty("Name").GetString());
        Assert.True(File.Exists(Path.Combine(LegacyDirectory, "other.json")));
        Assert.Single(_log, line => line.Contains("Moved"));

        var restarted = new ServerSettings();
        restarted.ReadModFiles(ModDirectory, _log.Add, LegacyDirectory);
        Assert.False(restarted.DiffersFrom(settings));
    }

    [Fact]
    public void A_file_with_a_typo_is_reported_and_never_overwritten()
    {
        Directory.CreateDirectory(ModDirectory);
        string path = Path.Combine(ModDirectory, "heroes.json");
        File.WriteAllText(path, """{ "MaxHeroes": 5, """ + "\n");
        var settings = ServerSettings.Read("""{ "heroes": { "MaxHeroes": 2 } }""");

        settings.ReadModFiles(ModDirectory, _log.Add);
        settings.Save(SettingsFile, ModDirectory, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "heroes" });

        Assert.Single(_log, line => line.Contains("heroes.json") && line.Contains("left as it is"));
        Assert.Equal("""{ "MaxHeroes": 5, """ + "\n", File.ReadAllText(path));
        using var server = JsonDocument.Parse(File.ReadAllText(SettingsFile));
        Assert.False(server.RootElement.TryGetProperty("heroes", out _));
    }

    [Fact]
    public void Comments_and_trailing_commas_in_a_hand_edited_file_are_accepted()
    {
        Directory.CreateDirectory(ModDirectory);
        File.WriteAllText(Path.Combine(ModDirectory, "heroes.json"), "{\n  // three at most\n  \"MaxHeroes\": 3,\n}\n");
        var settings = new ServerSettings();

        settings.ReadModFiles(ModDirectory, _log.Add);

        Assert.Equal(3, settings.ModSettings["heroes"].GetProperty("MaxHeroes").GetInt32());
    }

    public void Dispose() => _root.Delete(recursive: true);
}
