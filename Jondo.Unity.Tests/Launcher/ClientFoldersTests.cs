using Jondo.Unity.Launcher;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>
/// The server of another version of the game has its data in a folder within the emulator's, and the clients every server
/// plays are beside the emulator or in it: both find the same ones.
/// </summary>
public sealed class ClientFoldersTests : IDisposable
{
    private readonly string _disk = Directory.CreateTempSubdirectory("jondo-clients").FullName;
    private string Emulator => Path.Combine(_disk, "JondoEmu");
    private string Experimental => Path.Combine(Emulator, GameVersion.Experimental.Folder);

    public ClientFoldersTests()
    {
        foreach (string root in new[] { Emulator, Experimental })
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, ".jondo-root"), "");
        }
    }

    public void Dispose() => Directory.Delete(_disk, recursive: true);

    private static string Wakfu(string parent)
    {
        string client = Path.Combine(parent, GameVersion.Wakfu.FolderPrefix + GameVersion.Wakfu.Client);
        foreach (string part in new[] { "maps/tplg", "maps/env", "bdata", "scripts", "i18n", "hm" })
            Directory.CreateDirectory(Path.Combine(client, "contents", part));
        foreach (string file in new[] { "contents/maps/data.jar", "contents/scripts/scripts.jar", "contents/hm/hm.jar", GameVersion.WakfuContent })
            File.WriteAllText(Path.Combine(client, file), "");
        return client;
    }

    private static string? Found(string root, GameVersion game)
        => ClientInstallation.Find(null, ClientInstallation.ParentsFor(root), "", game)?.Root;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_servers_find_the_client_beside_the_emulator_or_in_it(bool inside)
    {
        string client = Wakfu(inside ? Emulator : _disk);
        Assert.Equal(client, Found(Emulator, GameVersion.Wakfu));
        Assert.Equal(client, Found(Experimental, GameVersion.Wakfu));
    }

    [Fact]
    public void They_do_not_look_beyond_the_emulators_own_neighbours()
    {
        string away = Path.Combine(_disk, "a", "b");
        Directory.CreateDirectory(away);
        File.WriteAllText(Path.Combine(away, ".jondo-root"), "");
        Wakfu(_disk);
        Assert.Null(Found(away, GameVersion.Wakfu));
    }

    [Fact]
    public void A_client_that_is_still_coming_down_is_not_read()
    {
        string client = Wakfu(_disk);
        Assert.True(Unity.Server.Wakfu.WakfuFrontend.HasWorlds(client));

        string work = Path.Combine(client, ClientInstallation.SetupFolder);
        Directory.CreateDirectory(work);
        Assert.False(Unity.Server.Wakfu.WakfuFrontend.HasWorlds(client));
        Directory.Delete(work);

        File.Delete(Path.Combine(client, "contents", "scripts", "scripts.jar"));
        Assert.False(Unity.Server.Wakfu.WakfuFrontend.HasWorlds(client));
    }
}
