using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Jondo.Unity.Launcher.UI;

internal static partial class LauncherPreferences
{
    /// <summary>Always the same, so that what is saved of it is found again.</summary>
    internal const string BuiltServerId = "6a6f6e646f0000000000000000000001";

    private static readonly Lazy<SavedServer?> BuiltIn = new(() =>
    {
        try
        {
            return ParseBuiltServer(key => typeof(LauncherPreferences).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value);
        }
        catch (ArgumentException ex)
        {
            Console.WriteLine($"[Launcher] The server this launcher was built with is not valid: {ex.Message}");
            return null;
        }
    });

    /// <summary>The server the build was given (JondoServerUrl and the rest), or null when it was given none.</summary>
    internal static SavedServer? BuiltServer => BuiltIn.Value;

    internal static SavedServer? ParseBuiltServer(Func<string, string?> value)
    {
        string host = (value("JondoServerUrl") ?? "").Trim();
        if (host.Length == 0) return null;
        int Port(string key, int usual) => PublicServerPorts.Parse(value(key), usual, key);
        var usual = PublicServerPorts.Default;
        string name = (value("JondoServerName") ?? "").Trim();
        var server = ValidateServer(new SavedServer
        {
            Id = BuiltServerId,
            Name = name.Length > 0 ? name : host,
            Host = host,
            Ports = new PublicServerPorts
            {
                Game = Port("JondoServerPortGame", usual.Game),
                GameNode = Port("JondoServerPortGameNode", usual.GameNode),
                Chat = Port("JondoServerPortChat", usual.Chat),
                Haapi = Port("JondoServerPortHaapi", usual.Haapi),
                Zaap = Port("JondoServerPortZaap", usual.Zaap),
            },
        });
        Network.RemoteRelay.RoutesFor(server.Host, server.Ports, OperatingSystem.IsWindows());
        return server;
    }

    /// <summary>
    /// Whether these settings say nothing of a server yet. Accounts without one are from before servers were
    /// saved, and belong to the local server.
    /// </summary>
    private static bool KnowsNoServer(Dictionary<string, string> values)
        => !values.ContainsKey(ServerProfilesKey) && !values.ContainsKey(ClaveServidor)
            && !values.ContainsKey(ClaveModoServidor) && !values.ContainsKey(ClaveCuentas);

    /// <summary>
    /// The server chosen in the setup: the saved one it is, when there is one. The build's server is not
    /// overwritten by another choice, so it stays in the list.
    /// </summary>
    internal static void SaveInstalledServer(bool isLocal, string host, PublicServerPorts ports, string? file = null)
    {
        lock (WriteLock)
        {
            var state = ReadSavedServers(file);
            var chosen = new SavedServer
            {
                Name = isLocal ? SetupTexts.LocalServer(Language) : host, IsLocal = isLocal, Host = host, Ports = ports,
            };
            chosen = ValidateServer(chosen);
            var saved = state.Active.SameConnection(chosen) ? state.Active
                : state.Servers.FirstOrDefault(server => server.SameConnection(chosen));
            if (saved == null && state.ActiveId != BuiltServerId)
            {
                SaveServerConnection(isLocal, host, file, ports);
                return;
            }
            saved ??= SaveServerProfile(chosen, file);
            SelectServerProfile(saved.Id, file);
        }
    }
}
