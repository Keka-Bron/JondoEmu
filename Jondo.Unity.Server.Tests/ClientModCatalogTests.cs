using System.Security.Cryptography;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ClientModCatalogTests
{
    [Fact]
    public void Standalone_client_metadata_is_published_only_with_the_enabled_dll()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, "NpcPortraits.dll"), [1]);
            string path = Path.Combine(folder.FullName, "NpcPortraits.manifest.json");
            File.WriteAllText(path, """
                {"id":"NpcPortraits.dll","clientAsset":"NpcPortraits.dll",
                 "description":{"fr":"Portrait animé"},"settings":{"title":{"fr":"Portraits des PNJ"}}}
                """);
            Assert.Empty(new ClientModCatalog(folder.FullName, []).CreateManifest().Mods);
            var catalog = new ClientModCatalog(folder.FullName, ["NpcPortraits.dll"]);
            var entry = Assert.Single(catalog.CreateManifest().Mods);
            Assert.Equal("NpcPortraits.dll", entry.Id);
            Assert.Equal("Portrait animé", entry.Description!["fr"]);
            Assert.Equal("Portraits des PNJ", entry.Title!["fr"]);

            File.WriteAllText(path, "{");
            Assert.Null(Assert.Single(catalog.CreateManifest().Mods).Description);
            using var download = catalog.OpenDownload("NpcPortraits.dll");
            Assert.NotNull(download);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void Package_metadata_is_published_with_its_client_asset()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, "Heroes.dll"), [1]);
            var asset = new ClientModCatalog.Asset(folder.FullName, "Heroes.dll")
            {
                Id = "heroes", Description = new() { ["fr"] = "Groupe de héros" },
                Title = new() { ["fr"] = "Héros" },
            };
            var entry = Assert.Single(new ClientModCatalog(folder.FullName, [], [asset]).CreateManifest().Mods);
            Assert.Equal("heroes", entry.Id);
            Assert.Equal("Groupe de héros", entry.Description!["fr"]);
            Assert.Equal("Héros", entry.Title!["fr"]);
        }
        finally { folder.Delete(recursive: true); }
    }
    [Fact]
    public void Manifest_preserves_configured_order_and_omits_unavailable_mods()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, "Alpha.dll"), [1]);
            File.WriteAllBytes(Path.Combine(folder.FullName, "Beta.dll"), [2, 3]);
            File.WriteAllBytes(Path.Combine(folder.FullName, "Unconfigured.dll"), [4]);

            string[] configured = ["Beta.dll", "Missing.dll", "Alpha.dll"];
            var catalog = new ClientModCatalog(folder.FullName, configured);
            ClientModManifest manifest = catalog.CreateManifest();

            Assert.Equal(new[] { "Beta.dll", "Alpha.dll" }, manifest.Mods.Select(mod => mod.Name));
            Assert.Equal(2, manifest.Mods[0].Size);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(new byte[] { 2, 3 })), manifest.Mods[0].Sha256);
            Assert.Null(catalog.OpenDownload("Missing.dll"));
            Assert.Null(catalog.OpenDownload("Unconfigured.dll"));

            using var download = catalog.OpenDownload("Beta.dll");
            Assert.NotNull(download);
            Assert.Equal(2, download.ReadByte());

            ControlApi.Respuesta response = ControlApi.Mods("GET", catalog);
            Assert.Equal(200, response.Codigo);
            using var body = JsonDocument.Parse(response.Json);
            JsonElement entry = body.RootElement.GetProperty("mods")[0];
            Assert.Equal("Beta.dll", entry.GetProperty("name").GetString());
            Assert.Equal(2, entry.GetProperty("size").GetInt64());
            Assert.Equal(manifest.Mods[0].Sha256, entry.GetProperty("sha256").GetString());

            Assert.Empty(new ClientModCatalog(Path.Combine(folder.FullName, "absent"), configured).CreateManifest().Mods);
            File.WriteAllBytes(Path.Combine(folder.FullName, "Empty.dll"), []);
            Assert.Equal(503, ControlApi.Mods("GET", new ClientModCatalog(folder.FullName, ["Empty.dll"])).Codigo);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Loose_client_mods_in_the_mods_folder_are_served_only_once_turned_on()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, "NpcPortraits.dll"), [1]);
            File.WriteAllBytes(Path.Combine(folder.FullName, ServerSettings.OpenWorldClientDll), [2]);
            Assert.Equal([ServerSettings.OpenWorldClientDll, "NpcPortraits.dll"], ClientModCatalog.ListAvailable(folder.FullName));

            var fresh = ServerSettings.Read("{}");
            Assert.Empty(new ClientModCatalog(folder.FullName, fresh.ServedClientMods()).CreateManifest().Mods);

            var on = new ServerSettings { ClientMods = ["NpcPortraits.dll"], OpenWorld = true };
            Assert.Equal(["NpcPortraits.dll", ServerSettings.OpenWorldClientDll],
                new ClientModCatalog(folder.FullName, on.ServedClientMods()).CreateManifest().Mods.Select(mod => mod.Name));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("../Alpha.dll")]
    [InlineData("sub\\Alpha.dll")]
    [InlineData("Alpha.dll:Other.dll")]
    [InlineData("NUL.dll")]
    [InlineData("JondoMODloader.dll")]
    public void Download_rejects_unsafe_names_even_if_configured(string name)
    {
        Assert.False(ClientModManifest.IsDllName(name));
        var catalog = new ClientModCatalog(Path.GetTempPath(), [name]);
        Assert.Null(catalog.OpenDownload(name));
        Assert.Equal(503, ControlApi.Mods("GET", catalog).Codigo);
    }
}
