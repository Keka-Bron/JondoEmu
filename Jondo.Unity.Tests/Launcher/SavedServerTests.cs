using System.Text;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Security;
using Jondo.Unity.Launcher.UI;
using Xunit;
using SavedServer = Jondo.Unity.Launcher.UI.LauncherPreferences.SavedServer;
using SavedAccount = Jondo.Unity.Launcher.UI.LauncherPreferences.SavedAccount;

namespace Jondo.Unity.Tests.Launcher;

[CollectionDefinition("Launcher runtime", DisableParallelization = true)]
public sealed class LauncherRuntimeCollection;

[Collection("Launcher runtime")]
public sealed class SavedServerTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "jondo-servers-" + Guid.NewGuid().ToString("N") + ".cfg");
    public void Dispose() => File.Delete(_file);

    private static SavedServer Remote(string name, string host)
        => new() { Name = name, Host = host };

    private static SavedAccount Account(string token)
        => new() { AccountId = 42, Login = "player", Token = token, Selected = true };

    [Fact]
    public void Live_switch_configures_relays_then_persists_and_activates_the_isolated_profile()
    {
        LauncherPreferences.SaveAccounts([Account("first-session")], _file);
        var first = LauncherPreferences.ReadSavedServers(_file).Active;
        var second = LauncherPreferences.SaveServerProfile(Remote("Second", "two.example"), _file);
        var running = first;
        var steps = new List<string>();
        ServerConnectionSwitch.Apply(first, second, () =>
        {
            steps.Add("save");
            LauncherPreferences.SelectServerProfile(second.Id, _file);
        }, server =>
        {
            steps.Add("relay");
            Assert.Equal(first.Id, LauncherPreferences.ReadSavedServers(_file).ActiveId);
            Assert.Equal(second, server);
        }, server =>
        {
            steps.Add("activate");
            Assert.Equal(second.Id, LauncherPreferences.ReadSavedServers(_file).ActiveId);
            running = server;
        });
        Assert.Equal(new[] { "relay", "save", "activate" }, steps);
        Assert.Equal(second, running);
        Assert.Empty(LauncherPreferences.LoadAccounts(_file));
        ServerConnectionSwitch.Apply(second, first,
            () => LauncherPreferences.SelectServerProfile(first.Id, _file), _ => { }, server => running = server);
        Assert.Equal(first, running);
        Assert.Equal("first-session", Assert.Single(LauncherPreferences.LoadAccounts(_file)).Token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Failed_live_switch_restores_the_previous_relay_without_changing_the_running_profile(bool failRelay)
    {
        var first = LauncherPreferences.ReadSavedServers(_file).Active;
        var second = LauncherPreferences.SaveServerProfile(Remote("Second", "two.example"), _file);
        var running = first;
        var relays = new List<string>();
        bool persisted = false;
        Assert.Throws<IOException>(() => ServerConnectionSwitch.Apply(first, second,
            () => { persisted = true; throw new IOException("Cannot save preferences."); },
            server =>
            {
                relays.Add(server.Id);
                if (server == second && failRelay) throw new IOException("Port is occupied.");
            }, server => running = server));
        Assert.Equal(new[] { second.Id, first.Id }, relays);
        Assert.Equal(!failRelay, persisted);
        Assert.Equal(first, running);
        Assert.Equal(first.Id, LauncherPreferences.ReadSavedServers(_file).ActiveId);
    }

    [Fact]
    public void Live_switch_surfaces_both_errors_when_the_previous_relay_cannot_be_restored()
    {
        var first = LauncherPreferences.ReadSavedServers(_file).Active;
        var second = Remote("Second", "two.example");
        var error = Assert.Throws<AggregateException>(() => ServerConnectionSwitch.Apply(first, second,
            () => throw new Exception("Must not persist"),
            server => throw new IOException(server.Name),
            _ => throw new Exception("Must not activate")));
        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.All(error.InnerExceptions, failure => Assert.IsType<IOException>(failure));
    }

    [Theory]
    [InlineData("https://example.org/", "https://example.org")]
    [InlineData("https://example.org:8443/", "https://example.org:8443")]
    [InlineData("http://example.org/", "http://example.org")]
    public void Http_profile_addresses_and_derived_api_ports_survive_save_select_and_reload(string address, string canonical)
    {
        var server = LauncherPreferences.SaveServerProfile(Remote("Gateway", address) with
        {
            Ports = new() { Game = 15555, Haapi = 18888 },
        }, _file);
        LauncherPreferences.SelectServerProfile(server.Id, _file);
        var active = LauncherPreferences.ReadSavedServers(_file).Active;
        Assert.Equal(canonical, active.Host);
        Assert.Equal(new Uri(address).Port, active.Ports.Haapi);
        Assert.Equal(15555, active.Ports.Game);
        Assert.Equal(active.Ports, LauncherPreferences.ReadPublicPorts(_file));
        Assert.Equal(new Uri(address), active.Ports.HaapiUri(active.Host));
        LauncherPreferences.SaveAccounts([Account("http-only-session")], _file);
        LauncherPreferences.SaveServerProfile(active with { Host = "https://another.example" }, _file);
        Assert.Empty(LauncherPreferences.LoadAccounts(_file));
    }

    [Fact]
    public void Legacy_https_addresses_migrate_without_losing_their_scheme()
    {
        File.WriteAllText(_file, "servidor=https://example.org/\nservidorModo=externo\nserverPortHaapi=8888\n");
        var legacy = LauncherPreferences.ReadSavedServers(_file).Active;
        Assert.Equal("https://example.org", legacy.Host);
        Assert.Equal(new Uri("https://example.org").Port, legacy.Ports.Haapi);
        LauncherPreferences.SaveServerProfile(legacy, _file);
        Assert.Equal(legacy, LauncherPreferences.ReadSavedServers(_file).Active);
    }

    [Fact]
    public void An_https_upgrade_clears_the_profiles_old_http_sessions()
    {
        var server = LauncherPreferences.SaveServerProfile(Remote("Gateway", "http://example.org"), _file);
        LauncherPreferences.SelectServerProfile(server.Id, _file);
        LauncherPreferences.SaveAccounts([Account("http-session")], _file);
        var upgraded = LauncherPreferences.SaveServerProfile(server with { Host = "https://example.org" }, _file);
        Assert.False(server.SameConnection(upgraded));
        Assert.Empty(LauncherPreferences.LoadAccounts(_file));
    }

    [Theory]
    [InlineData("", true, "127.0.0.1")]
    [InlineData("servidor=localhost\n", true, "127.0.0.1")]
    [InlineData("servidor=example.org\n", false, "example.org")]
    [InlineData("servidor=127.0.0.1\nservidorModo=externo\n", false, "127.0.0.1")]
    public void Legacy_connection_becomes_the_first_profile_without_changing_the_file(string settings, bool local, string host)
    {
        File.WriteAllText(_file, settings);
        var state = LauncherPreferences.ReadSavedServers(_file);
        var server = Assert.Single(state.Servers);
        Assert.Equal(server.Id, state.ActiveId);
        Assert.Equal(local, server.IsLocal);
        Assert.Equal(host, server.Host);
        Assert.Equal(PublicServerPorts.Default, server.Ports);
        Assert.False(string.IsNullOrWhiteSpace(server.Name));
        Assert.Equal(settings, File.ReadAllText(_file));
    }

    [Fact]
    public void Migration_preserves_public_ports_unrelated_settings_and_old_accounts()
    {
        string oldAccounts = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { Account("legacy-session") })));
        File.WriteAllText(_file, $"servidor=127.0.0.1\nservidorModo=externo\nserverPortHaapi=18888\nidioma=fr\ncuentas={oldAccounts}\n");
        var legacy = LauncherPreferences.ReadSavedServers(_file).Active;
        var added = LauncherPreferences.SaveServerProfile(Remote("Second", "two.example"), _file);
        Assert.Equal(legacy, LauncherPreferences.ReadSavedServers(_file).Active);
        Assert.Equal(18888, legacy.Ports.Haapi);
        Assert.Equal("legacy-session", Assert.Single(LauncherPreferences.LoadAccounts(_file)).Token);
        string stored = File.ReadAllText(_file);
        Assert.Contains("idioma=fr", stored);
        Assert.DoesNotContain(oldAccounts, stored);
        Assert.DoesNotContain("legacy-session", stored);
        Assert.Equal(2, LauncherPreferences.ReadSavedServers(_file).Servers.Count);
        LauncherPreferences.SelectServerProfile(added.Id, _file);
        Assert.Empty(LauncherPreferences.LoadAccounts(_file));
        LauncherPreferences.SelectServerProfile(legacy.Id, _file);
        Assert.Equal("legacy-session", Assert.Single(LauncherPreferences.LoadAccounts(_file)).Token);
    }

    [Fact]
    public void Profiles_keep_independent_encrypted_sessions_and_renames_keep_identity()
    {
        LauncherPreferences.SaveAccounts([Account("first-secret")], _file);
        var first = LauncherPreferences.ReadSavedServers(_file).Active;
        var second = LauncherPreferences.SaveServerProfile(Remote("Second", "two.example") with
        {
            Ports = new() { Haapi = 18888 },
        }, _file);
        LauncherPreferences.SelectServerProfile(second.Id, _file);
        Assert.Equal((false, second.Host), LauncherPreferences.ReadServerConnection(_file));
        Assert.Equal(second.Ports, LauncherPreferences.ReadPublicPorts(_file));
        Assert.Empty(LauncherPreferences.LoadAccounts(_file));
        LauncherPreferences.SaveAccounts([Account("second-secret")], _file);
        var renamed = LauncherPreferences.SaveServerProfile(second with { Name = "Renamed" }, _file);
        Assert.Equal(second.Id, renamed.Id);
        Assert.Equal("second-secret", Assert.Single(LauncherPreferences.LoadAccounts(_file)).Token);
        LauncherPreferences.SelectServerProfile(first.Id, _file);
        Assert.Equal("first-secret", Assert.Single(LauncherPreferences.LoadAccounts(_file)).Token);
        LauncherPreferences.SelectServerProfile(second.Id, _file);
        Assert.Equal("second-secret", Assert.Single(LauncherPreferences.LoadAccounts(_file)).Token);
        string stored = File.ReadAllText(_file);
        Assert.DoesNotContain("first-secret", stored);
        Assert.DoesNotContain("second-secret", stored);
        string profiles = File.ReadAllLines(_file).Single(line => line.StartsWith("serverProfiles="));
        Assert.DoesNotContain("Token", profiles);
        string encrypted = File.ReadAllLines(_file).Single(line => line.StartsWith("cuentas." + second.Id + "=")).Split('=', 2)[1];
        Assert.False(SecretStore.LooksUnprotected(encrypted));
    }

    [Theory]
    [InlineData("host")]
    [InlineData("port")]
    [InlineData("mode")]
    public void Editing_an_inactive_endpoint_clears_only_its_sessions(string change)
    {
        LauncherPreferences.SaveAccounts([Account("keep-first")], _file);
        var first = LauncherPreferences.ReadSavedServers(_file).Active;
        var second = LauncherPreferences.SaveServerProfile(Remote("Second", "two.example"), _file);
        LauncherPreferences.SelectServerProfile(second.Id, _file);
        LauncherPreferences.SaveAccounts([Account("discard-second")], _file);
        LauncherPreferences.SelectServerProfile(first.Id, _file);
        var edited = change switch
        {
            "host" => second with { Host = "changed.example" },
            "port" => second with { Ports = second.Ports with { Haapi = 18888 } },
            _ => second with { IsLocal = true },
        };
        LauncherPreferences.SaveServerProfile(edited, _file);
        Assert.Equal(first.Id, LauncherPreferences.ReadSavedServers(_file).ActiveId);
        Assert.Equal("keep-first", Assert.Single(LauncherPreferences.LoadAccounts(_file)).Token);
        LauncherPreferences.SelectServerProfile(second.Id, _file);
        Assert.Empty(LauncherPreferences.LoadAccounts(_file));
        if (change == "mode")
            Assert.Equal((true, Contract.LocalIp), LauncherPreferences.ReadServerConnection(_file));
    }

    [Fact]
    public void Deleting_profiles_removes_sessions_selects_a_replacement_and_keeps_one_server()
    {
        var first = LauncherPreferences.ReadSavedServers(_file).Active;
        var second = LauncherPreferences.SaveServerProfile(Remote("Second", "two.example"), _file);
        var third = LauncherPreferences.SaveServerProfile(Remote("Third", "three.example"), _file);
        LauncherPreferences.SelectServerProfile(second.Id, _file);
        LauncherPreferences.SaveAccounts([Account("deleted-secret")], _file);
        LauncherPreferences.DeleteServerProfile(third.Id, _file);
        Assert.Equal(second.Id, LauncherPreferences.ReadSavedServers(_file).ActiveId);
        LauncherPreferences.DeleteServerProfile(second.Id, _file);
        Assert.Equal(first.Id, LauncherPreferences.ReadSavedServers(_file).ActiveId);
        Assert.Empty(LauncherPreferences.LoadAccounts(_file));
        Assert.DoesNotContain("cuentas." + second.Id + "=", File.ReadAllText(_file));
        string before = File.ReadAllText(_file);
        Assert.Throws<InvalidOperationException>(() => LauncherPreferences.DeleteServerProfile(first.Id, _file));
        Assert.Equal(before, File.ReadAllText(_file));
    }

    [Theory]
    [InlineData("not json", "legacy", typeof(InvalidDataException))]
    [InlineData("[]", "legacy", typeof(InvalidDataException))]
    [InlineData("[null]", "legacy", typeof(InvalidDataException))]
    [InlineData("[{}]", "legacy", typeof(InvalidDataException))]
    [InlineData("[{\"Id\":\"bad\",\"Name\":\"Server\"}]", "bad", typeof(ArgumentException))]
    [InlineData("[{\"Id\":\"legacy\",\"Name\":\"Server\",\"Ports\":null}]", "legacy", typeof(ArgumentException))]
    [InlineData("[{\"Id\":\"legacy\",\"Name\":\"Server\",\"Ports\":{\"Haapi\":0}}]", "legacy", typeof(ArgumentException))]
    [InlineData("[{\"Id\":\"legacy\",\"Name\":\"Server\"}]", "missing", typeof(InvalidDataException))]
    [InlineData("[{\"Id\":\"legacy\",\"Name\":\"One\"},{\"Id\":\"legacy\",\"Name\":\"Two\"}]", "legacy", typeof(InvalidDataException))]
    public void Invalid_saved_lists_are_rejected_without_overwriting_preferences(string json, string active, Type exception)
    {
        string settings = $"serverProfiles={json}\nactiveServerProfile={active}\nidioma=fr\n";
        File.WriteAllText(_file, settings);
        Assert.Throws(exception, () => LauncherPreferences.ReadSavedServers(_file));
        Assert.Throws(exception, () => LauncherPreferences.SaveServerProfile(Remote("New", "new.example"), _file));
        Assert.Equal(settings, File.ReadAllText(_file));
    }

    private static SavedServer? Built(params (string Key, string Value)[] metadata)
        => LauncherPreferences.ParseBuiltServer(key => metadata.FirstOrDefault(m => m.Key == key).Value);

    [Fact]
    public void A_build_with_a_server_offers_it_chosen_beside_the_local_one_until_a_server_is_saved()
    {
        var built = Built(("JondoServerName", "Mine"), ("JondoServerUrl", "https://play.example:8443"), ("JondoServerPortGame", "15555"))!;
        Assert.Equal("Mine", built.Name);
        Assert.Equal("https://play.example:8443", built.Host);
        Assert.Equal(15555, built.Ports.Game);
        Assert.Equal(8443, built.Ports.Haapi);
        Assert.Equal(PublicServerPorts.Default.Zaap, built.Ports.Zaap);

        var fresh = LauncherPreferences.ReadSavedServers(new Dictionary<string, string> { ["idioma"] = "fr" }, built);
        Assert.Equal(built, fresh.Active);
        Assert.True(Assert.Single(fresh.Servers, server => server.Id != built.Id).IsLocal);

        foreach (string key in new[] { "servidor", "servidorModo", "cuentas" })
        {
            var used = LauncherPreferences.ReadSavedServers(
                new Dictionary<string, string> { [key] = key == "servidorModo" ? "local" : "" }, built);
            Assert.True(Assert.Single(used.Servers).IsLocal);
        }
    }

    [Fact]
    public void A_build_without_a_server_address_has_none_and_a_wrong_one_is_refused()
    {
        Assert.Null(Built());
        Assert.Null(Built(("JondoServerName", "Mine"), ("JondoServerUrl", " ")));
        Assert.Equal("play.example", Built(("JondoServerUrl", "play.example"))!.Name);
        Assert.Throws<ArgumentException>(() => Built(("JondoServerUrl", "https://play.example/path")));
        Assert.Throws<ArgumentException>(() => Built(("JondoServerUrl", "play.example"), ("JondoServerPortGame", "70000")));
    }

    [Fact]
    public void The_setup_keeps_the_builds_server_whatever_is_chosen()
    {
        var built = Built(("JondoServerUrl", "play.example"), ("JondoServerPortGame", "15555"))!;
        LauncherPreferences.SaveServerProfile(built, _file);
        LauncherPreferences.SelectServerProfile(built.Id, _file);

        LauncherPreferences.SaveInstalledServer(false, built.Host, built.Ports, _file);
        Assert.Equal(built, LauncherPreferences.ReadSavedServers(_file).Active);

        LauncherPreferences.SaveInstalledServer(true, "", PublicServerPorts.Default, _file);
        var local = LauncherPreferences.ReadSavedServers(_file);
        Assert.Equal("legacy", local.ActiveId);
        Assert.Contains(built, local.Servers);

        LauncherPreferences.SelectServerProfile(built.Id, _file);
        LauncherPreferences.SaveInstalledServer(false, "other.example", PublicServerPorts.Default, _file);
        var other = LauncherPreferences.ReadSavedServers(_file);
        Assert.Equal("other.example", other.Active.Host);
        Assert.Contains(built, other.Servers);
    }

    [Fact]
    public void Invalid_edits_and_unknown_selections_do_not_change_the_saved_configuration()
    {
        var added = LauncherPreferences.SaveServerProfile(Remote("Second", "two.example"), _file);
        string before = File.ReadAllText(_file);
        Assert.Throws<ArgumentException>(() => LauncherPreferences.SaveServerProfile(added with { Host = "host\ninjected=value" }, _file));
        Assert.Throws<ArgumentException>(() => LauncherPreferences.SaveServerProfile(added with { Name = " " }, _file));
        Assert.Throws<ArgumentException>(() => LauncherPreferences.SaveServerProfile(added with { Ports = new() { Haapi = 0 } }, _file));
        Assert.Throws<ArgumentException>(() => LauncherPreferences.SaveServerProfile(added with
        {
            Host = Contract.LocalIp,
            Ports = new() { Game = ClientPorts.Haapi, Haapi = ClientPorts.Game },
        }, _file));
        Assert.Throws<ArgumentException>(() => LauncherPreferences.SelectServerProfile("missing", _file));
        Assert.Throws<ArgumentException>(() => LauncherPreferences.DeleteServerProfile("missing", _file));
        Assert.Equal(before, File.ReadAllText(_file));
    }
}
