using System.Net.Sockets;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Network;
using Jondo.Wakfu.Server;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Wakfu;

/// <summary>
/// Starts the Wakfu server beside the Dofus ones, with a port and characters of its own and the accounts of the
/// emulator. The ground, the spells and the people of the worlds come from the client's folder: nobody comes in before
/// they have been read.
/// </summary>
public static class WakfuFrontend
{
    private static WakfuServer? _server;
    private static ClientData? _worlds;

    /// <summary>Whether it has read the worlds of the client, for the launcher (<see cref="GameData"/>).</summary>
    public static string Worlds => _worlds?.State ?? GameData.Off;

    /// <summary>What the operator changes of Wakfu from the settings window.</summary>
    internal static readonly GameSettings<WakfuRules> Rules = new("wakfu_settings.json", rules => rules.Sound());

    public static bool Running => _server is not null;

    /// <summary>Whether the account has a Wakfu client connected.</summary>
    public static bool HasConnected(long accountId) => _server?.IsHere(accountId) == true;

    /// <summary>Cuts the account's Wakfu client off, if it has one.</summary>
    internal static void Disconnect(long accountId) => _server?.Disconnect(accountId);

    public static void Start()
    {
        if (Running) return;
        try
        {
            var settings = new WakfuSettings
            {
                Port = ServerPorts.Wakfu, Address = ServerBinding.TcpAddress, Rules = () => Rules.Current,
                ContentFolder = Path.Combine(Paths.ContentDir, "wakfu"), NeedsWorlds = true,
            };
            BringPlayers();
            // The purses are there from the start, so that the shop can be opened and shut from the settings with the server going.
            // Its Ogrines are not worth anything: the packs of them are given and nothing is ever paid for.
            settings = settings with { Store = new Jondo.Wakfu.Server.Shop.ShopWallet(Paths.WakfuConnectionString, simulateReloads: true) { SellsSeeds = () => Rules.Current.AscensionSeed } };
            var server = _server = new WakfuServer(settings, new WakfuAccounts(), WakfuStorage.In(Paths.WakfuConnectionString), Log);
            _server.Start();
            Log($"Wakfu {settings.ClientVersion} server ready on port {_server.Port}");
            var worlds = _worlds = new ClientData("Wakfu", ClientFolder, folder =>
            {
                server.UseClient(folder);
                Log($"the ground of the worlds comes from {folder}");
            }, Log);
            _ = Task.Run(() => worlds.LookUntilReadAsync(() => ReferenceEquals(_server, server)));
        }
        catch (SocketException e)
        {
            // Another server on this machine may have it; the Dofus side does not depend on this one.
            Log($"Wakfu server off, port {ServerPorts.Wakfu}: {e.SocketErrorCode}");
        }
    }

    /// <summary>Those of when each version kept its own in its world. Failing, they stay there for the next time.</summary>
    private static void BringPlayers()
    {
        try
        {
            if (WakfuMove.Bring(Paths.WorldConnectionString, Paths.WakfuConnectionString) is > 0 and var came)
                Log($"{came} characters brought from this version's world to {Paths.WakfuDb}, shared by all of them");
        }
        catch (Exception e) when (e is SqliteException or IOException or System.Text.Json.JsonException or FormatException)
        {
            Log($"the characters of this version's world could not be brought: {e.Message}");
        }
    }

    private static readonly TimeSpan StopWithin = TimeSpan.FromSeconds(15);

    /// <summary>Takes everybody out of the world, the simulated players first, on the way down.</summary>
    public static void Stop()
    {
        if (Interlocked.Exchange(ref _server, null) is { } server)
            server.DisposeAsync().AsTask().Wait(StopWithin);
    }

    /// <summary>JONDO_WAKFU_CLIENT, else the client the launcher knows or its folder beside the emulator or in it.</summary>
    internal static string? ClientFolder()
    {
        string? set = Environment.GetEnvironmentVariable("JONDO_WAKFU_CLIENT");
        if (!string.IsNullOrWhiteSpace(set) && HasWorlds(set)) return Path.GetFullPath(set);
        if (ClientInstallation.Find(GameVersion.Wakfu) is { } known && HasWorlds(known.Root)) return known.Root;
        string name = GameVersion.Wakfu.FolderPrefix + GameVersion.Wakfu.Client;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Path.Combine(dir.FullName, name) is var folder && HasWorlds(folder)) return folder;
        return null;
    }

    /// <summary>What is read of a client. One that is still coming down has some of it, and a server that read it then had half a world until it was opened again.</summary>
    private static readonly string[] Parts = ["maps/tplg", "maps/env", "maps/data.jar", "bdata", "scripts/scripts.jar", "hm/hm.jar", "i18n"];

    internal static bool HasWorlds(string folder) => !ClientInstallation.IsHalfway(folder)
        && Parts.All(part => Path.Exists(Path.Combine(folder, "contents", part)));

    private static void Log(string line) => Console.WriteLine($"[Wakfu] {line}");
}
