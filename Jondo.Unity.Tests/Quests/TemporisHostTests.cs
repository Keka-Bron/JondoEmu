using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

/// <summary>What a Temporis edition's process gets from the classic server, and what each tells its clients.</summary>
public sealed class TemporisHostTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "jondo-edition-" + Guid.NewGuid().ToString("N"));

    public TemporisHostTests() => Directory.CreateDirectory(Path.Combine(_home, "bases"));
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_home, recursive: true);
    }

    [Theory]
    [InlineData(7, "--temporis-vii")]
    [InlineData(8, "--temporis-viii")]
    public void An_editions_process_reads_its_own_folder_and_knows_the_client_chosen_in_the_launcher(int season, string argument)
    {
        const string content = "JONDO_CONTENT_ROOT";
        string? before = Environment.GetEnvironmentVariable(content);
        // What is read by default anyway, so that nothing running beside this test notices.
        if (before == null) Environment.SetEnvironmentVariable(content, Path.Combine(Paths.Root, "content"));
        try
        {
            var start = TemporisHost.ChildStart(Path.Combine("server", "Jondo Server.exe"), "ignored.dll", _home, season, "catalogue", "client");
            Assert.Equal(["--headless", argument], start.ArgumentList);
            Assert.Equal(_home, start.WorkingDirectory);
            Assert.True(start.RedirectStandardInput);
            Assert.False(start.Environment.ContainsKey(content));
            Assert.Equal(_home, start.Environment["JONDO_EMULATOR_ROOT"]);
            Assert.Equal("catalogue", start.Environment["JONDO_OSATOPIA_CATALOGUE"]);
            Assert.Equal("client", start.Environment["JONDO_CLIENT_EXECUTABLE"]);
            Assert.StartsWith(_home, start.Environment["JONDO_PREFERENCES"]);
        }
        finally { Environment.SetEnvironmentVariable(content, before); }

        var built = TemporisHost.ChildStart("dotnet", "Server.dll", _home, season, "catalogue", null);
        Assert.Equal([Path.GetFullPath("Server.dll"), "--headless", argument], built.ArgumentList);
    }

    [Fact]
    public void An_edition_does_not_share_the_accounts_of_another_world()
    {
        foreach (string file in new[] { ".jondo-root", "catalogue.json", "bases/world.db", "datos/quests_3.6.10.10.json", "content/quests/objectives.json" })
        {
            string path = Path.Combine(_home, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }
        string link = Path.Combine(_home, "bases", Paths.SharedAccountsFile);
        File.WriteAllText(link, "../..");
        Assert.Contains(Paths.SharedAccountsFile, Assert.Throws<InvalidDataException>(() => TemporisHost.CheckProfile(_home, 7)).Message);
        File.Delete(link);
        // Past that, it is the empty catalogue that is refused.
        Assert.ThrowsAny<JsonException>(() => TemporisHost.CheckProfile(_home, 7));
    }

    [Fact]
    public void A_new_edition_starts_with_empty_databases_of_its_own_and_keeps_the_ones_it_has()
    {
        string auth = Path.Combine(_home, "bases", "auth.db"), telemetry = Path.Combine(_home, "bases", "paquetes.db");
        TemporisHost.OwnDatabases(_home);
        Assert.True(File.Exists(auth) && File.Exists(telemetry));
        // The backup taken before each start accepts an empty one.
        Assert.Single(DatabaseBackups.Create([auth], Path.Combine(_home, "backups")).Files);

        using (var connection = new SqliteConnection("Data Source=" + auth))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Kept (Id INTEGER);";
            command.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        long size = new FileInfo(auth).Length;
        TemporisHost.OwnDatabases(_home);
        Assert.Equal(size, new FileInfo(auth).Length);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1000, 0, 0)]    // the classic world has only its own ports
    [InlineData(0, 7, 0)]       // through a launcher's relay on another computer
    [InlineData(1000, 7, 1000)]
    [InlineData(2000, 7, 0)]    // another edition's
    [InlineData(2000, 8, 2000)]
    [InlineData(4294968296, 7, 0)]
    public void A_client_is_told_the_editions_ports_only_when_it_was_started_on_them(long asked, int season, int told)
        => Assert.Equal(told, TemporisHost.PortsForClient(asked, season).Offset);

    [Fact]
    public void The_configuration_has_the_ports_of_the_client_that_asks()
    {
        using var edition = JsonDocument.Parse(HaapiServer.Dofus3ConfigResponse(LaunchPorts.At(1000)));
        var root = edition.RootElement;
        Assert.Equal("JMBouftou:127.0.0.1:6555", root.GetProperty("connectionHosts")[0].GetString());
        Assert.Equal(7337, root.GetProperty("chatServerPort").GetInt32());
        Assert.Equal("http://127.0.0.1:9888/json/Ankama/v5/", root.GetProperty("haapiAnkamaUrl").GetString());
        Assert.Equal("http://127.0.0.1:9888/json/Dofus/v3/", root.GetProperty("haapiDofusUrl").GetString());
        Assert.Equal("http://127.0.0.1:9888/json/Shop/v1", root.GetProperty("shopiDofusUrl").GetString());
        Assert.Equal(6555, root.GetProperty("login").GetProperty("ports")[0].GetInt32());

        // The classic server gives its own whatever it is asked.
        string classic = HaapiServer.RouteHaapi("/config/dofus3.json", "GET", "", 0);
        Assert.Equal(classic, HaapiServer.RouteHaapi("/config/dofus3.json", "GET", "", 0, "1000"));
        Assert.Contains("\"JMBouftou:127.0.0.1:5555\"", classic);
    }

    [Fact]
    public async Task A_launch_remembers_the_ports_its_client_was_started_on()
    {
        const long classic = 98_201, edition = 98_202;
        string hash = Guid.NewGuid().ToString("N");
        var one = ClientLaunchRegistry.Register(classic, "", Guid.NewGuid().ToString("N"), "es", "temporis-host-test");
        var other = ClientLaunchRegistry.Register(edition, "", hash, "pt", "temporis-host-test", LaunchPorts.At(1000));
        try
        {
            Assert.Equal(5555, ClientLaunchRegistry.PortsOf(classic).Game);
            Assert.Equal(6555, ClientLaunchRegistry.PortsOf(edition).Game);
            Assert.Equal(5555, ClientLaunchRegistry.PortsOf(98_203).Game);
            Assert.True(ClientLaunchRegistry.TryConnect(other.InstanceId, hash, out string session));
            Assert.Equal("6555", await new ZaapHandler().settings_get(session, "connectionPort"));
        }
        finally
        {
            ClientLaunchRegistry.Remove(one);
            ClientLaunchRegistry.Remove(other);
        }
    }

    [Fact]
    public void The_classic_servers_status_says_it_is_no_edition_and_which_ones_it_has_open()
    {
        var answer = ControlApi.Responder("/api/estado", "POST", "{}", "127.0.0.1");
        Assert.NotNull(answer);
        using var status = JsonDocument.Parse(answer!.Value.Json);
        Assert.Equal(0, status.RootElement.GetProperty("temporis").GetInt32());
        Assert.Empty(status.RootElement.GetProperty("ediciones").EnumerateArray());
    }

    [Theory]
    [InlineData("es", "Alterados (2/6)")]
    [InlineData("en", "Modsters (2/6)")]
    [InlineData("fr", "Altérés (2/6)")]
    [InlineData("pt", "Alterados (2/6)")]
    public void The_teams_messages_are_in_the_clients_language(string language, string start)
        => Assert.StartsWith(start, CommandTexts.Get(language, "alteres.team", 2, 6, "1. A"));

    [Fact]
    public void Portuguese_has_the_teams_messages_and_English_for_the_rest()
    {
        CommandTexts.AssertCatalogs();
        Assert.NotEqual(CommandTexts.Get("en", "alteres.locked"), CommandTexts.Get("pt", "alteres.locked"));
        Assert.NotEqual(CommandTexts.Get("es", "alteres.locked"), CommandTexts.Get("pt", "alteres.locked"));
        Assert.Equal(CommandTexts.Get("en", "skin.removed"), CommandTexts.Get("pt", "skin.removed"));
    }
}
