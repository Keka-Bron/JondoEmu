using System;
using System.IO;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Packs;
using Jondo.Unity.Launcher.Setup;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>The 2.07 Flash client in the launcher: how it is named, found and made ready, never touching the player's copy.</summary>
public class FlashVersionTests
{
    private static readonly GameVersion Flash = GameVersion.Flash;

    [Fact]
    public void It_is_offered_as_2_07_with_its_date_and_plays_on_the_usual_servers_folder()
    {
        Assert.Contains(Flash, GameVersion.Offered);
        Assert.Equal("2.07 (August 2012)", Flash.Title);
        Assert.Equal("3.8.2.5", GameVersion.Experimental.Title);
        Assert.Same(Flash, GameVersion.ByKey("flash"));
        Assert.Same(GameVersion.Stable, GameVersion.ByProtocol(GameVersion.Stable.Protocol));
        Assert.NotEqual(GameVersion.Stable.ClientPreference, Flash.ClientPreference);
        string root = Path.Combine(Path.GetTempPath(), "jondo-versions");
        Assert.Equal(root, VersionSetup.LayoutOf(Flash, root).Root);
        Assert.True(VersionSetup.ServerThere(Flash) && VersionSetup.ServerReady(Flash));
        Assert.True(new VersionState(Flash, "x", "2.07", true, true).Ready);
        Assert.True(new VersionState(Flash, "x", "", true, true).WrongClient);
    }

    [Fact]
    public void Its_client_is_the_folder_with_DofusInvoker_and_the_build_of_August_2012()
    {
        string root = Directory.CreateTempSubdirectory("jondo-flash-").FullName;
        try
        {
            string client = Path.Combine(root, "Cliente 2.7.6");
            Directory.CreateDirectory(client);
            Assert.Null(ClientInstallation.Find(null, [root], "", Flash));
            string swf = Path.Combine(client, GameVersion.FlashContent);
            File.WriteAllText(swf, "swf");
            Assert.Equal(swf, ClientInstallation.Find(null, [root], "", Flash)!.Executable);
            Assert.Null(ClientVersion.Read(client));
            File.WriteAllText(Path.Combine(client, "uplauncherComponents.xml"), "<component version=\"2.7.6.62571.1\"/>");
            Assert.Equal("2.07", ClientVersion.Read(client));
            File.WriteAllText(Path.Combine(client, "uplauncherComponents.xml"), "<component version=\"2.10.0.1\"/>");
            Assert.Null(ClientVersion.Read(client));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Its_settings_get_the_server_and_language_and_keep_the_rest()
    {
        const string xml = "<config>\n\t<entry key=\"connection.host\">dofus.example</entry>\n\t<entry key=\"connection.port\">5555</entry>\n" +
                           "\t<entry key=\"lang.current\">fr</entry>\n\t<entry key=\"lang.usingIME\">ja</entry>\n</config>";
        string done = FlashClient.Configured(xml, "127.0.0.1", 444, "es");
        Assert.Contains("<entry key=\"connection.host\">127.0.0.1</entry>", done);
        Assert.Contains("<entry key=\"connection.port\">444</entry>", done);
        Assert.Contains("<entry key=\"lang.current\">es</entry>", done);
        Assert.Contains("<entry key=\"lang.usingIME\">ja</entry>", done);
        Assert.Contains("<entry key=\"lang.current\">pt</entry>", FlashClient.Configured("<config>\n</config>", "h", 444, "pt"));
    }

    [Fact]
    public void Its_folder_links_the_players_copy_and_writes_nothing_there()
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Directory.CreateTempSubdirectory("jondo-flash-").FullName;
        string folder = Path.Combine(root, "Dofus 2.07"), client = Path.Combine(root, "Cliente 2.07");
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "Adobe AIR"));
            Directory.CreateDirectory(Path.Combine(folder, "META-INF", "AIR"));
            File.WriteAllText(Path.Combine(folder, "Dofus.exe"), "air");
            File.WriteAllText(Path.Combine(folder, "META-INF", "AIR", "application.xml"), "ours");
            Directory.CreateDirectory(Path.Combine(client, "data", "i18n"));
            Directory.CreateDirectory(Path.Combine(client, "META-INF", "AIR"));
            File.WriteAllText(Path.Combine(client, "META-INF", "AIR", "application.xml"), "theirs");
            File.WriteAllText(Path.Combine(client, "data", "i18n", "i18n_es.d2i"), "texts");
            File.WriteAllText(Path.Combine(client, GameVersion.FlashContent), "swf");
            File.WriteAllText(Path.Combine(client, "DofusMod.exe"), "stub");
            const string settings = "<config>\n\t<entry key=\"lang.current\">fr</entry>\n</config>";
            File.WriteAllText(Path.Combine(client, "config.xml"), settings);

            string executable = FlashClient.Prepare(Path.Combine(client, GameVersion.FlashContent), "es", "127.0.0.1", folder);

            Assert.Equal(Path.Combine(folder, "Dofus.exe"), executable);
            Assert.Equal("texts", File.ReadAllText(Path.Combine(folder, "data", "i18n", "i18n_es.d2i")));
            Assert.NotNull(new DirectoryInfo(Path.Combine(folder, "data")).LinkTarget);
            Assert.Equal("swf", File.ReadAllText(Path.Combine(folder, GameVersion.FlashContent)));
            Assert.Equal("ours", File.ReadAllText(Path.Combine(folder, "META-INF", "AIR", "application.xml")));
            Assert.False(File.Exists(Path.Combine(folder, "DofusMod.exe")));
            Assert.Contains("<entry key=\"lang.current\">es</entry>", File.ReadAllText(Path.Combine(folder, "config.xml")));
            Assert.Equal(settings, File.ReadAllText(Path.Combine(client, "config.xml")));

            // Made again, and with a folder the client no longer has, it stays right and leaves the copy alone.
            Directory.Delete(Path.Combine(client, "data", "i18n"), recursive: true);
            Directory.Move(Path.Combine(client, "data"), Path.Combine(client, "content"));
            FlashClient.Prepare(Path.Combine(client, GameVersion.FlashContent), "en", "127.0.0.1", folder);
            Assert.False(Directory.Exists(Path.Combine(folder, "data")));
            Assert.NotNull(new DirectoryInfo(Path.Combine(folder, "content")).LinkTarget);
            Assert.True(Directory.Exists(Path.Combine(client, "content")));
        }
        finally
        {
            foreach (string entry in Directory.Exists(folder) ? Directory.GetDirectories(folder) : [])
                if (new DirectoryInfo(entry).LinkTarget != null) Directory.Delete(entry);
            Directory.Delete(root, recursive: true);
        }
    }
}
