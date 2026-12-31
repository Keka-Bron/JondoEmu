using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Jondo.Unity.Cytrus;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Packs;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>Wakfu as one more version of the launcher: where its client comes from, how it is known and started.</summary>
public sealed class WakfuVersionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jondo-wakfu-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Client()
    {
        string folder = Path.Combine(_root, "Cliente Wakfu 1.94.3");
        Directory.CreateDirectory(Path.Combine(folder, "contents", "i18n"));
        Directory.CreateDirectory(Path.Combine(folder, "jre", "bin"));
        foreach (string code in new[] { "en", "es", "fr", "pt" })
            File.WriteAllText(Path.Combine(folder, "contents", "i18n", $"i18n_{code}.jar"), "");
        File.WriteAllText(Path.Combine(folder, "sentry.properties"), "environment=prod\nrelease=1.94.3+82\n");
        File.WriteAllText(Path.Combine(folder, "config.properties"),
            "# dispatchAddresses=commented\nbranch=prod\ninterChatUrl=chat.example:1\nmetricsUrl=https://metrics.example\ndispatchAddresses=official.example:5558;80");
        File.WriteAllText(WakfuClient.Java(folder), "");
        return folder;
    }

    [Fact]
    public void It_is_offered_and_any_server_plays_it()
    {
        Assert.Contains(GameVersion.Wakfu, GameVersion.Offered);
        Assert.Same(GameVersion.Wakfu, GameVersion.ByKey("wakfu"));
        Assert.Same(GameVersion.Wakfu, GameVersion.ByClient("1.94.3"));
        Assert.True(VersionSetup.ServerReady(GameVersion.Wakfu));
        Assert.Equal(_root, VersionSetup.LayoutOf(GameVersion.Wakfu, _root).Root);
        Assert.Equal(4, new[] { ServerPorts.Wakfu, ServerPorts.Game, ServerPorts.GameNode, FlashClient.LoginPort }.Distinct().Count());
    }

    [Fact]
    public void Its_client_is_known_by_its_folder_whatever_its_name()
    {
        string folder = Client();
        var found = ClientInstallation.Find(null, [_root], "", GameVersion.Wakfu);
        Assert.Equal(folder, found?.Root);
        Assert.Equal("1.94.3", ClientVersion.Read(folder));
        Assert.Null(ClientInstallation.InDirectory(folder, GameVersion.Stable));
        // Russian is ours.
        Assert.Equal(["en", "es", "fr", "pt", "ru"], GameLanguages.Available(found!.Executable).Order());
        Assert.Equal("pt", GameLanguages.ForLaunch(Language.Es, "pt", found.Executable));
        Assert.Equal("es", GameLanguages.ForLaunch(Language.Es, "de", found.Executable));
    }

    [Fact]
    public void Its_files_come_from_its_own_place_in_the_cdn_and_dofus_keeps_its()
    {
        Assert.Equal(CytrusCdn.Host + "/wakfu/releases/main/windows/6.0_1.94.3.5490.345.manifest", ManifestStore.UrlFor("1.94.3"));
        Assert.Equal(CytrusCdn.Host + "/dofus/releases/dofus3/windows/6.0_3.6.10.11.manifest", ManifestStore.UrlFor("3.6.10.11"));
        var store = new ManifestStore(null!, _root);
        // Each game's list in a folder of its own: a new one clears the old ones of its folder.
        Assert.NotEqual(Path.GetDirectoryName(store.PathFor("1.94.3")), Path.GetDirectoryName(store.PathFor("3.6.10.11")));
        Assert.Equal(Path.Combine(_root, "windows", "6.0_3.6.10.11.manifest"), store.PathFor("3.6.10.11"));
        Assert.Equal("Cliente Wakfu 1.94.3", ClientCdn.FolderName("1.94.3", ClientCdn.Windows));
        foreach (var (memory, fine) in new[] { (16L << 30, true), (4L << 30, true), (2L << 30, false) })
        {
            Assert.Equal(fine, ClientCdn.IsPartOfTheClient("texturesHD", memory));
            Assert.Equal(!fine, ClientCdn.IsPartOfTheClient("texturesSD", memory));
        }
    }

    [Fact]
    public void It_starts_towards_the_emulator_and_the_players_copy_is_not_touched()
    {
        string folder = Client(), own = Path.Combine(_root, "own"), before = File.ReadAllText(Path.Combine(folder, "config.properties"));
        var start = WakfuClient.StartInfo(folder, "10.0.0.5", "fr", 7, "the-hash", own);

        string[] settings = File.ReadAllLines(Path.Combine(own, "config.properties"));
        Assert.Contains("dispatchAddresses=10.0.0.5:5558", settings);
        Assert.Contains("# dispatchAddresses=commented", settings);
        Assert.Contains("branch=prod", settings);
        Assert.DoesNotContain(settings, line => line.Contains("example"));
        Assert.Equal(before, File.ReadAllText(Path.Combine(folder, "config.properties")));

        Assert.Equal(folder, start.WorkingDirectory);
        Assert.Equal(("fr", "7", "the-hash", "wakfu"), (start.Environment["WAKFU_LANGUAGE"], start.Environment["ZAAP_INSTANCE_ID"],
                                                        start.Environment["ZAAP_HASH"], start.Environment["ZAAP_GAME"]));
        Assert.StartsWith(own, start.Environment["WAKFU_PREF_FILE_DIRECTORY"]);
        Assert.Contains("-Dsentry.dsn=noop://localhost", start.ArgumentList);
        Assert.Single(start.ArgumentList, argument => argument is "-XX:+UseG1GC" or "-XX:+UseZGC");
        Assert.Equal(Path.Combine(own, "config.properties"), start.ArgumentList[^1]);
    }

    /// <summary>The client opens the browser at them for the player to pay, or to make an account that is of no use here.</summary>
    [Fact]
    public void No_button_of_it_leads_to_a_real_payment()
    {
        IReadOnlyDictionary<string, string> settings = WakfuClient.Settings("10.0.0.5");
        foreach (string name in new[] { "shopBuyOgrinesUrl", "webShopArticleUrl", "payementHandleUrl", "shopServices", "accountCreationUrl", "accountValidationUrl", "forgottenPasswordUrl", "linkSteamAccountUrl", "antiAddictionAccountCheckURL" })
            Assert.StartsWith("http://10.0.0.5:5558/jondo/", settings[name]);
        Assert.DoesNotContain(settings.Values, value => value.Contains("ankama.", StringComparison.OrdinalIgnoreCase) || value.Contains("wakfu.com", StringComparison.OrdinalIgnoreCase));
        if (GroundOfTheRealOne() is not { } real)
            return;
        // Those that are left only help with the machine and with a complaint.
        string[] left = [.. File.ReadAllLines(real).Where(line => !line.StartsWith('#') && line.Contains("https://", StringComparison.Ordinal)).Select(line => line[..line.IndexOf('=')].Trim()).Where(name => !settings.ContainsKey(name)).Order()];
        Assert.Equal(["bugReport.url", "gameRequirements.url"], left);
    }

    private static string? GroundOfTheRealOne() =>
        Environment.GetEnvironmentVariable("JONDO_WAKFU_CLIENT") is { Length: > 0 } folder && Path.Combine(folder, "config.properties") is var file && File.Exists(file) ? file : null;

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_window_offers_it_beside_the_others(bool there)
    {
        var window = new MainWindow { Width = 1280, Height = 800 };
        window.Show();
        try
        {
            window.HablarDeMentira(Language.Es);
            window.MeterCuentasDeMentira(2);
            window.MostrarSeccionDeMentira("jugar");
            if (!there) window.MedirDeMentira(GameVersion.Wakfu, 3_100_000_000);
            window.MostrarVersionesDeMentira(GameVersion.Wakfu,
                new VersionState(GameVersion.Stable, "x", "3.6.10.11", true, true),
                there ? new VersionState(GameVersion.Wakfu, "x", "1.94.3", true, true) : new VersionState(GameVersion.Wakfu, "", "", true, true));
            Assert.Equal(!there, window.GetControl<Border>("TarjetaVersion").IsVisible);
            Assert.Equal(there, window.GetControl<TextBlock>("NotaVersion").IsVisible);
            string pictures = Path.Combine(LauncherShotTests.RaizDeLaSolucion(), "capturas-lanzador");
            Directory.CreateDirectory(pictures);
            window.CaptureRenderedFrame()!.Save(Path.Combine(pictures, there ? "version-wakfu.png" : "version-wakfu-download.png"));
        }
        finally { window.Close(); }
    }

    [Theory]
    [InlineData(32, "2G", "4G")]
    [InlineData(8, "2G", "2G")]
    [InlineData(4, "1G", "2G")]
    public void It_takes_the_memory_the_machine_can_give(int gigabytes, string from, string upTo)
        => Assert.Equal((from, upTo), WakfuClient.Memory(gigabytes * (1L << 30)));

    [Theory]
    [InlineData(32, true, "-XX:+UseZGC")]
    [InlineData(32, false, "-XX:+UseG1GC")]
    [InlineData(8, true, "-XX:+UseG1GC")]
    public void It_clears_its_memory_without_stops_where_there_is_room_for_it(int gigabytes, bool able, string how)
        => Assert.Contains(how, WakfuClient.Collector(gigabytes * (1L << 30), able));
}
