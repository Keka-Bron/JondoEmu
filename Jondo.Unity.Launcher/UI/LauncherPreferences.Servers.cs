using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace Jondo.Unity.Launcher.UI;

internal static partial class LauncherPreferences
{
    private const string ServerProfilesKey = "serverProfiles";
    private const string ActiveServerKey = "activeServerProfile";
    private static SavedServer? _serverForRun;

    internal sealed record SavedServer
    {
        [JsonRequired]
        public string Id { get; init; } = Guid.NewGuid().ToString("N");
        public string Name { get; init; } = "";
        public bool IsLocal { get; init; }
        public string Host { get; init; } = Contract.LocalIp;
        public PublicServerPorts Ports { get; init; } = PublicServerPorts.Default;

        /// <summary>
        /// The Temporis edition it is, open on this machine beside the classic world; zero for any other. Its client
        /// is started on the edition's own ports and needs no relay.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Edition { get; init; }

        /// <summary>Whether this machine's own server opens it, being that server or an edition of it.</summary>
        [JsonIgnore]
        public bool RunsHere => IsLocal || Edition != 0;

        public override string ToString() => Name;

        public bool SameConnection(SavedServer other)
            => IsLocal == other.IsLocal && Edition == other.Edition && Ports.HaapiUri(Host) == other.Ports.HaapiUri(other.Host)
                && Ports == other.Ports;
    }

    internal sealed record SavedServers(IReadOnlyList<SavedServer> Servers, string ActiveId)
    {
        public SavedServer Active => Servers.Single(server => server.Id == ActiveId);
    }

    /// <summary>
    /// The entry of an edition open on this machine. Always with the same id, so that its accounts are found again
    /// after it is taken off the list; it is only saved when the player uses it.
    /// </summary>
    internal static SavedServer EditionServer(int season) => new()
    {
        Id = $"7e3b0515000000000000{season:D12}",
        Name = TemporisEditions.NameOf(season),
        Host = Contract.LocalIp,
        Ports = TemporisEditions.PortsOf(season),
        Edition = season,
    };

    internal static SavedServer ServerForRun => Volatile.Read(ref _serverForRun) ?? ReadSavedServers().Active;

    // Persistence alone must not redirect requests before the old session has been cancelled.
    internal static void CaptureServerForRun() => _serverForRun = ReadSavedServers().Active;
    internal static void UseServerForRun(SavedServer server) => Volatile.Write(ref _serverForRun, server);

    internal static SavedServers ReadSavedServers(string? file = null)
        => ReadSavedServers(Leer(file, strict: true));

    private static SavedServers ReadSavedServers(Dictionary<string, string> values)
        => ReadSavedServers(values, BuiltServer);

    internal static SavedServers ReadSavedServers(Dictionary<string, string> values, SavedServer? built)
    {
        if (!values.TryGetValue(ServerProfilesKey, out string? json))
        {
            var connection = ReadLegacyServerConnection(values);
            var legacy = new SavedServer
            {
                Id = "legacy",
                Name = connection.IsLocal ? SetupTexts.LocalServer(LanguageIn(values)) : connection.Host,
                IsLocal = connection.IsLocal,
                Host = connection.IsLocal ? Contract.LocalIp : connection.Host,
                Ports = connection.IsLocal ? PublicServerPorts.Default : ReadPublicPorts(values),
            };
            legacy = ValidateServer(legacy);
            return built != null && KnowsNoServer(values)
                ? new SavedServers([built, legacy], built.Id)
                : new SavedServers([legacy], legacy.Id);
        }

        List<SavedServer> servers;
        try
        {
            servers = JsonSerializer.Deserialize<List<SavedServer>>(json)
                ?? throw new InvalidDataException("The saved server list is null.");
        }
        catch (JsonException ex) { throw new InvalidDataException("The saved server list is invalid.", ex); }
        if (servers.Count == 0 || servers.Any(server => server == null))
            throw new InvalidDataException("At least one saved server is required.");
        servers = servers.Select(ValidateServer).ToList();
        if (servers.Select(server => server.Id).Distinct(StringComparer.Ordinal).Count() != servers.Count)
            throw new InvalidDataException("Saved server IDs must be unique.");
        string active = values.GetValueOrDefault(ActiveServerKey, "");
        if (!servers.Any(server => server.Id == active))
            throw new InvalidDataException("The active saved server does not exist.");
        return new SavedServers(servers, active);
    }

    internal static SavedServer ValidateServer(SavedServer server)
    {
        if (server.Id != "legacy" && (!Guid.TryParseExact(server.Id, "N", out var id) || server.Id != id.ToString("N")))
            throw new ArgumentException("Invalid saved server ID.");
        if (string.IsNullOrWhiteSpace(server.Name))
            throw new ArgumentException("A server name is required.");
        if (server.Host == null || server.Host.IndexOfAny(['\r', '\n']) >= 0
            || (!server.IsLocal && string.IsNullOrWhiteSpace(server.Host)))
            throw new ArgumentException("An external server needs a valid address.");
        if (server.Ports == null) throw new ArgumentException("Server ports are required.");
        string host = server.IsLocal ? Contract.LocalIp : server.Host.Trim();
        var ports = server.IsLocal ? PublicServerPorts.Default : server.Ports;
        var api = ports.HaapiUri(host);
        if (!server.IsLocal && host.Contains("://", StringComparison.Ordinal))
        {
            host = api.GetLeftPart(UriPartial.Authority);
            ports = ports with { Haapi = api.Port };
        }
        ports.Validate();
        // Pointed at another address or other ports, it is a server like any other.
        bool edition = !server.IsLocal && TemporisEditions.All.Contains(server.Edition)
            && host == Contract.LocalIp && ports == TemporisEditions.PortsOf(server.Edition);
        return server with
        {
            Name = server.Name.Trim(),
            Host = host,
            Ports = ports,
            Edition = edition ? server.Edition : 0,
        };
    }

    internal static SavedServer SaveServerProfile(SavedServer server, string? file = null)
    {
        server = ValidateServer(server);
        if (!server.IsLocal) Network.RemoteRelay.RoutesFor(server.Host, server.Ports, OperatingSystem.IsWindows());
        lock (WriteLock)
        {
            file ??= Path;
            var values = Leer(file, strict: true);
            var state = ReadSavedServers(values);
            var servers = state.Servers.ToList();
            int index = servers.FindIndex(entry => entry.Id == server.Id);
            bool changedEndpoint = index >= 0 && !server.SameConnection(servers[index]);
            if (index < 0) servers.Add(server);
            else servers[index] = server;
            PersistServers(new SavedServers(servers, state.ActiveId), values, file,
                changedEndpoint ? server.Id : null);
            return server;
        }
    }

    /// <summary>Makes it the server in use, saving first an edition the list only showed for being open.</summary>
    internal static void UseServerProfile(SavedServer server, string? file = null)
    {
        lock (WriteLock)
        {
            if (server.Edition != 0) SaveServerProfile(server, file);
            SelectServerProfile(server.Id, file);
        }
    }

    internal static void SelectServerProfile(string id, string? file = null)
    {
        lock (WriteLock)
        {
            file ??= Path;
            var values = Leer(file, strict: true);
            var state = ReadSavedServers(values);
            if (!state.Servers.Any(server => server.Id == id))
                throw new ArgumentException("The saved server does not exist.", nameof(id));
            PersistServers(state with { ActiveId = id }, values, file);
        }
    }

    internal static void DeleteServerProfile(string id, string? file = null)
    {
        lock (WriteLock)
        {
            file ??= Path;
            var values = Leer(file, strict: true);
            var state = ReadSavedServers(values);
            if (!state.Servers.Any(server => server.Id == id))
                throw new ArgumentException("The saved server does not exist.", nameof(id));
            if (state.Servers.Count == 1) throw new InvalidOperationException("Keep at least one saved server.");
            var remaining = state.Servers.Where(server => server.Id != id).ToList();
            PersistServers(new SavedServers(remaining, state.ActiveId == id ? remaining[0].Id : state.ActiveId),
                values, file, removedId: id);
        }
    }

    private static string AccountKey(string id) => ClaveCuentas + "." + id;

    private static void PersistServers(SavedServers state, Dictionary<string, string> values, string file,
        string? clearedAccountsId = null, string? removedId = null, string? encryptedAccounts = null)
    {
        var changes = new Dictionary<string, string>
        {
            [ServerProfilesKey] = JsonSerializer.Serialize(state.Servers),
            [ActiveServerKey] = state.ActiveId,
        };
        if (!values.ContainsKey(ServerProfilesKey))
            changes[AccountKey("legacy")] = values.GetValueOrDefault(ClaveCuentas, "");
        if (clearedAccountsId != null) changes[AccountKey(clearedAccountsId)] = "";
        if (encryptedAccounts != null) changes[AccountKey(state.ActiveId)] = encryptedAccounts;
        var active = state.Active;
        changes[ClaveServidor] = active.IsLocal ? "" : active.Host;
        changes[ClaveModoServidor] = active.IsLocal ? "local" : "externo";
        changes["serverPortGame"] = active.Ports.Game.ToString(System.Globalization.CultureInfo.InvariantCulture);
        changes["serverPortGameNode"] = active.Ports.GameNode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        changes["serverPortChat"] = active.Ports.Chat.ToString(System.Globalization.CultureInfo.InvariantCulture);
        changes["serverPortHaapi"] = active.Ports.Haapi.ToString(System.Globalization.CultureInfo.InvariantCulture);
        changes["serverPortZaap"] = active.Ports.Zaap.ToString(System.Globalization.CultureInfo.InvariantCulture);
        changes[ClaveCuentas] = changes.GetValueOrDefault(AccountKey(state.ActiveId),
            values.GetValueOrDefault(AccountKey(state.ActiveId), ""));
        if (removedId != null) changes.Remove(AccountKey(removedId));
        WriteValues(file, changes, removedId == null ? null : [AccountKey(removedId)]);
    }

    private static string ReadEncryptedAccounts(string? file)
    {
        var values = Leer(file, strict: true);
        var state = ReadSavedServers(values);
        string id = file == null && _serverForRun != null ? _serverForRun.Id : state.ActiveId;
        return values.GetValueOrDefault(AccountKey(id),
            !values.ContainsKey(ServerProfilesKey) ? values.GetValueOrDefault(ClaveCuentas, "") : "");
    }

    private static void SaveEncryptedAccounts(string encryptedAccounts, string? file)
    {
        lock (WriteLock)
        {
            bool runningProfile = file == null && _serverForRun != null;
            file ??= Path;
            var values = Leer(file, strict: true);
            var state = ReadSavedServers(values);
            if (runningProfile && (state.ActiveId != _serverForRun!.Id
                || !state.Active.SameConnection(_serverForRun)))
                throw new InvalidOperationException("The server connection changed; restart the launcher before saving accounts.");
            PersistServers(state, values, file, encryptedAccounts: encryptedAccounts);
        }
    }
}
