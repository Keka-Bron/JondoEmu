using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Launcher.UI.Widgets;
using Xunit;
using Button = Avalonia.Controls.Button;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>The versions of the game one launcher plays: which client and server each takes and what it lacks.</summary>
public class GameVersionTests
{
    private static readonly GameVersion Stable = GameVersion.Stable, Experimental = GameVersion.Experimental;

    [Fact]
    public void A_standalone_protocol_build_uses_its_existing_server_and_bundled_mods()
    {
        using var folder = new Folder();
        folder.Write(UserDirectories.PortableProfileFile, "../Profil");
        Assert.Equal(folder.Path, VersionSetup.LayoutOf(GameVersion.Compiled, folder.Path).Root);
        Assert.True(VersionSetup.UsesBundledMods(GameVersion.Compiled, folder.Path));
        var other = GameVersion.Compiled == Experimental ? Stable : Experimental;
        Assert.NotEqual(folder.Path, VersionSetup.LayoutOf(other, folder.Path).Root);
        folder.Write("JondoFix/JondoFix.dll", "matching portable build");
        Assert.Null(VersionSetup.OwnModRoot(GameVersion.Compiled, folder.Path));
    }

    [Fact]
    public void Each_version_keeps_a_client_and_a_folder_of_its_own()
    {
        Assert.Equal("cliente", Stable.ClientPreference); // the key every launcher so far has written
        Assert.NotEqual(Stable.ClientPreference, Experimental.ClientPreference);
        Assert.Same(Stable, GameVersion.ByKey(null));
        Assert.Same(Stable, GameVersion.ByKey("something else"));
        Assert.Same(Experimental, GameVersion.ByKey("experimental"));
        Assert.Same(Experimental, GameVersion.ByClient("3.8.2.5"));
        Assert.Same(Stable, GameVersion.ByClient("3.6.10.10"));
        Assert.Null(GameVersion.ByClient("3.7.1.1"));
        Assert.Same(Experimental, GameVersion.ByProtocol("3.8.2.5"));

        string root = Path.Combine(Path.GetTempPath(), "jondo-versions");
        Assert.Equal(root, VersionSetup.LayoutOf(Stable, root).Root);
        Assert.Equal(Path.Combine(root, "Experimental 3.8.2.5"), VersionSetup.LayoutOf(Experimental, root).Root);
    }

    [Fact]
    public void A_client_of_another_version_is_not_taken_for_this_ones()
    {
        Assert.True(new VersionState(Stable, "x", "3.6.10.11", true, true).Ready);
        Assert.True(new VersionState(Stable, "x", "3.8.2.5", true, true).WrongClient);
        Assert.True(new VersionState(Experimental, "x", "3.6.10.11", true, true).WrongClient);
        // Unreadable: the usual one is played as it always was; the other needs that very file to be pointed here.
        Assert.True(new VersionState(Stable, "x", "", true, true).Ready);
        Assert.True(new VersionState(Experimental, "x", "", true, true).WrongClient);
        Assert.False(new VersionState(Experimental, "x", "3.8.2.5", true, false).Ready);
        Assert.False(new VersionState(Experimental, "", "", true, true).ClientReady);
        // Its executable is there from the first minute of a download.
        var halfway = new VersionState(Experimental, "x", "3.8.2.5", true, true, Halfway: true);
        Assert.False(halfway.Ready || halfway.WrongClient);
    }

    [Fact]
    public void A_client_is_looked_for_under_its_own_versions_folder()
    {
        using var folder = new Folder();
        string usual = folder.Write("Cliente 3.6.10.11/" + ClientInstallation.ExecutableName, "a");
        string newer = folder.Write("Cliente 3.8.2.5/" + ClientInstallation.ExecutableName, "b");
        Assert.Equal(usual, ClientInstallation.Find(null, [folder.Path], "", Stable)!.Executable);
        Assert.Equal(newer, ClientInstallation.Find(null, [folder.Path], "", Experimental)!.Executable);
        File.Delete(newer);
        Assert.Null(ClientInstallation.Find(null, [folder.Path], "", Experimental));
    }

    [Fact]
    public void The_official_launchers_client_is_recognised_by_its_folder()
    {
        Assert.True(VersionSetup.IsAnkamas(Path.Combine(Path.GetTempPath(), "Ankama", "Dofus-dofus3", "Dofus.exe")));
        Assert.False(VersionSetup.IsAnkamas(Path.Combine(Path.GetTempPath(), "Cliente 3.8.2.5", "Dofus.exe")));
    }

    [Theory]
    [InlineData("Dofus_Data/StreamingAssets/version", true)]
    [InlineData("Dofus_Data/StreamingAssets/Content/Data/data_assets_itemsdataroot.asset.bundle", true)]
    [InlineData("Dofus_Data/StreamingAssets/Content/Map/Data/mapdata_assets_world_1.bundle", true)]
    [InlineData("Dofus_Data/StreamingAssets/Content/I18n/es.bin", true)]
    [InlineData("Dofus_Data/StreamingAssets/aa/StandaloneWindows64/worldassets_assets_all.bundle", true)]
    [InlineData("Dofus_Data/StreamingAssets/aa/StandaloneWindows64/ui_assets_all.bundle", false)]
    [InlineData("Dofus_Data/StreamingAssets/Content/Map/Textures/1x/a.bundle", false)]
    [InlineData("GameAssembly.dll", false)]
    public void A_release_fetches_only_the_data_of_a_client(string file, bool wanted) => Assert.Equal(wanted, ClientDataBuild.IsData(file));

    [Fact]
    public void A_second_version_reads_the_accounts_of_the_first()
    {
        using var folder = new Folder();
        string root = Path.Combine(folder.Path, "Experimental 3.8.2.5"), accounts = folder.Write("bases/auth.db", "");
        folder.Write("config/events.json", "{}");
        Assert.Null(Paths.ReadSharedAccounts(root));

        VersionInstaller.Share(folder.Path, root, accounts);
        Assert.Equal(accounts, Paths.ReadSharedAccounts(root));
        Assert.Equal("../bases/auth.db", File.ReadAllText(Path.Combine(root, "bases", Paths.SharedAccountsFile)));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(root, "config", "events.json")));

        // What its owner sets on it afterwards is kept.
        File.WriteAllText(Path.Combine(root, "config", "events.json"), "{\"a\":1}");
        VersionInstaller.Share(folder.Path, root, accounts);
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(root, "config", "events.json")));

        // A folder moved without the emulator around it falls back on its own.
        File.WriteAllText(Path.Combine(root, "bases", Paths.SharedAccountsFile), "../../gone/auth.db");
        Assert.Null(Paths.ReadSharedAccounts(root));
    }

    /// <summary>What both versions share is copied, what differs comes from the version's zip and what an older one left goes.</summary>
    [Fact]
    public void Only_a_version_played_without_the_emulators_mods_has_one_of_its_own()
    {
        using var folder = new Folder();
        Assert.Null(VersionSetup.OwnModRoot(Experimental, folder.Path)); // its release brought none

        folder.Write("JondoFix/JondoFix.dll", "the usual client's");
        Assert.Null(VersionSetup.OwnModRoot(Stable, folder.Path));
        Assert.Null(VersionSetup.OwnModRoot(Experimental, folder.Path));

        folder.Write("Experimental 3.8.2.5/JondoFix/JondoFix.dll", "its own");
        Assert.Equal(Path.Combine(folder.Path, "Experimental 3.8.2.5"), VersionSetup.OwnModRoot(Experimental, folder.Path));
    }

    [Fact]
    public async Task Its_folder_is_made_from_the_emulators_files_and_the_versions_zip()
    {
        using var folder = new Folder();
        folder.Write("emulator/datos/shared.json", "shared");
        folder.Write("emulator/datos/maps.json", "the usual maps");
        var target = new InstallLayout(Path.Combine(folder.Path, "emulator", "Experimental 3.8.2.5"));
        folder.Write("emulator/Experimental 3.8.2.5/datos/gone.json", "old");
        folder.Write("emulator/Experimental 3.8.2.5/bases/world.db", "a save");
        target.Save(new InstallState { Version = "v1", Files = { ["datos/gone.json"] = new string('0', 64) } });

        folder.Write("zip/datos/maps.json", "the newer maps");
        folder.Write("zip/Jondo Server.exe", "the newer server");
        string zip = Path.Combine(folder.Path, "experimental.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(folder.Path, "zip"), zip);

        ManifestFile File_(string path, string content) => new()
        {
            Path = path, Size = Encoding.UTF8.GetByteCount(content),
            Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant(),
        };
        var manifest = new ReleaseManifest
        {
            Version = "v2", Full = "experimental.zip",
            Files = { File_("datos/shared.json", "shared"), File_("datos/maps.json", "the newer maps"), File_("Jondo Server.exe", "the newer server") },
        };

        using var listener = new OneFileServer(zip);
        var release = new Release("v2", "", "", DateTime.Now, [new ReleaseAsset("experimental.zip", listener.Url, new FileInfo(zip).Length)]);
        var step = new SetupStep("version-files", "", 1, TimeSpan.FromSeconds(1));
        await VersionInstaller.InstallAsync(Path.Combine(folder.Path, "emulator"), target, manifest, release,
            new ReleaseFeed("owner/name"), step, CancellationToken.None);

        string Read(string path) => File.ReadAllText(Path.Combine(target.Root, path));
        Assert.Equal("shared", Read("datos/shared.json"));
        Assert.Equal("the newer maps", Read("datos/maps.json"));
        Assert.Equal("the newer server", Read("Jondo Server.exe"));
        Assert.Equal("a save", Read("bases/world.db"));
        Assert.False(File.Exists(Path.Combine(target.Root, "datos/gone.json")));
        Assert.False(Directory.Exists(target.DownloadsDirectory));
        Assert.Equal("the usual maps", File.ReadAllText(Path.Combine(folder.Path, "emulator/datos/maps.json")));
        Assert.Equal(1, listener.Served);

        // Again, with all in place: nothing is fetched.
        await VersionInstaller.InstallAsync(Path.Combine(folder.Path, "emulator"), target, manifest, release,
            new ReleaseFeed("owner/name"), step, CancellationToken.None);
        Assert.Equal(1, listener.Served);
    }

    [AvaloniaFact]
    public void The_stable_version_calls_to_the_new_one_until_it_has_been_set_up()
    {
        var usual = new VersionState(Stable, "x", "3.6.10.11", true, true);
        var window = new MainWindow { Width = 1280, Height = 800 };
        window.Show();
        try
        {
            window.HablarDeMentira(Language.Es);
            window.MeterCuentasDeMentira(2);
            window.MostrarSeccionDeMentira("jugar");
            window.MostrarVersionesDeMentira(Stable, usual, new VersionState(Experimental, "", "", false, false));
            var call = window.GetControl<Button>("BotonNovedad");
            Assert.True(call.IsVisible);
            Assert.Contains("3.8.2.5", call.Content?.ToString());

            call.RaiseEvent(new(Button.ClickEvent));
            Assert.True(window.GetControl<ComboBox>("SelectorVersion").IsDropDownOpen);
            string pictures = Path.Combine(LauncherShotTests.RaizDeLaSolucion(), "capturas-lanzador");
            Directory.CreateDirectory(pictures);
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, "version-stable.png"));

            window.MostrarVersionesDeMentira(Stable, usual, new VersionState(Experimental, "x", "3.8.2.5", true, true));
            Assert.False(call.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("ready")]
    [InlineData("no-client")]
    [InlineData("wrong-client")]
    [InlineData("no-server")]
    public void The_window_says_what_the_version_lacks_and_the_button_gets_it(string what)
    {
        var usual = new VersionState(Stable, "x", "3.6.10.11", true, true);
        var newer = what switch
        {
            "ready" => new VersionState(Experimental, "x", "3.8.2.5", true, true),
            "no-client" => new VersionState(Experimental, "", "", false, false),
            "wrong-client" => new VersionState(Experimental, "x", "3.6.10.11", false, false),
            _ => new VersionState(Experimental, "x", "3.8.2.5", false, false),
        };
        var window = new MainWindow { Width = 1280, Height = 800 };
        window.Show();
        try
        {
            window.HablarDeMentira(Language.Es);
            window.MeterCuentasDeMentira(2);
            window.MostrarSeccionDeMentira("jugar");
            if (what == "no-client") window.MedirDeMentira(Experimental, 13_300_000_000);
            window.MostrarVersionesDeMentira(Experimental, usual, newer);

            var choice = window.GetControl<ComboBox>("SelectorVersion");
            Assert.Equal(2, choice.ItemCount);
            Assert.Equal(1, choice.SelectedIndex);
            Assert.Equal(what != "ready", window.GetControl<Border>("TarjetaVersion").IsVisible);
            Assert.Equal(what is "no-client" or "wrong-client", window.GetControl<Button>("BotonYaLoTengo").IsEffectivelyVisible);
            string button = window.GetControl<SpacedText>("TextoJugar").Text ?? "";
            string title = window.GetControl<TextBlock>("TituloFalta").Text ?? "";
            switch (what)
            {
                case "ready": Assert.DoesNotContain("3.8.2.5", button); break;
                case "no-client":
                    Assert.Equal("DESCARGAR LA 3.8.2.5", button);
                    Assert.Contains("No encuentro", title);
                    Assert.Contains("12,4 GB", (window.GetControl<TextBlock>("TextoFalta").Text ?? "").Replace('.', ','));
                    break;
                case "wrong-client": Assert.Contains("3.6.10.11", title); break;
                default: Assert.Equal("PREPARAR LA 3.8.2.5", button); break;
            }
            Assert.True(what == "ready" || window.GetControl<Button>("BotonJugar").IsEnabled);

            string pictures = Path.Combine(LauncherShotTests.RaizDeLaSolucion(), "capturas-lanzador");
            Directory.CreateDirectory(pictures);
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, $"version-{what}.png"));
        }
        finally { window.Close(); }
    }

    private sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("jondo-version-").FullName;

        public string Write(string relative, string content)
        {
            string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, relative));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    /// <summary>A file over HTTP on this machine, and how many times it was asked for.</summary>
    internal sealed class OneFileServer : IDisposable
    {
        private readonly System.Net.Sockets.TcpListener _listener = new(System.Net.IPAddress.Loopback, 0);

        public OneFileServer(string file)
        {
            _listener.Start();
            Url = $"http://127.0.0.1:{((System.Net.IPEndPoint)_listener.LocalEndpoint).Port}/{System.IO.Path.GetFileName(file)}";
            _ = ServeAsync(File.ReadAllBytes(file));
        }

        public string Url { get; }
        public int Served { get; private set; }

        private async Task ServeAsync(byte[] content)
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var buffer = new byte[4096];
                    int read = await stream.ReadAsync(buffer);
                    if (read == 0) continue;
                    Served++;
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n"));
                    await stream.WriteAsync(content);
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or System.Net.Sockets.SocketException or IOException) { }
        }

        public void Dispose() => _listener.Stop();
    }
}
