using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Network;
using Jondo.Unity.Launcher.UI;
using Xunit;
using SavedServer = Jondo.Unity.Launcher.UI.LauncherPreferences.SavedServer;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>Playing a Temporis edition on the machine that hosts it, with the classic world open beside it.</summary>
[Collection("Launcher runtime")]
public sealed class TemporisLaunchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "jondo-editions-" + Guid.NewGuid().ToString("N"));
    private string Preferences => Path.Combine(_root, "launcher.cfg");

    public TemporisLaunchTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ProcessStartInfo Start(LaunchPorts? ports = null)
    {
        string client = Path.Combine(_root, "Dofus.exe");
        File.WriteAllText(client, "");
        return ports == null
            ? LauncherService.ClientStartInfo(client, 1280, 720, 5, "hash", "es", "", _root, _root)
            : LauncherService.ClientStartInfo(client, 1280, 720, 5, "hash", "es", "", _root, _root, ports: ports);
    }

    private static string After(ProcessStartInfo start, string argument)
        => start.ArgumentList[start.ArgumentList.IndexOf(argument) + 1];

    [Fact]
    public void The_classic_ports_and_addresses_are_the_ones_clients_have_always_used()
    {
        var ports = LaunchPorts.At(0);
        Assert.Same(LaunchPorts.Classic, ports);
        Assert.Equal((5555, 5556, 6337, 8888, 15881), (ports.Game, ports.GameNode, ports.Chat, ports.Haapi, ports.Zaap));
        Assert.Equal(ClientPorts.HaapiUrl, ports.HaapiUrl);
        Assert.Equal(ClientPorts.ApiUrl, ports.ApiUrl);
        Assert.Equal(ClientPorts.ConfigUrl, ports.ConfigUrl);
        // This process was not started by a launcher, as no classic client is with an offset.
        Assert.Equal(0, LaunchPorts.Current.Offset);
    }

    [Theory]
    [InlineData(7, 6555, 6556, 7337, 9888, 16881)]
    [InlineData(8, 7555, 7556, 8337, 10888, 17881)]
    public void An_edition_moves_every_port_by_the_same_offset(int season, int game, int node, int chat, int haapi, int zaap)
    {
        var client = LaunchPorts.At(TemporisEditions.OffsetOf(season));
        var server = TemporisEditions.PortsOf(season);
        Assert.Equal((game, node, chat, haapi, zaap), (client.Game, client.GameNode, client.Chat, client.Haapi, client.Zaap));
        Assert.Equal((game, node, chat, haapi, zaap), (server.Game, server.GameNode, server.Chat, server.Haapi, server.Zaap));
        Assert.Equal($"http://127.0.0.1:{haapi}/config/dofus3.json?portOffset={client.Offset}", client.ConfigUrl);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("0", 0)]
    [InlineData("1000", 1000)]
    [InlineData("-1000", 0)]
    [InlineData("1e3", 0)]
    [InlineData("60000", 0)]
    [InlineData("99999999999", 0)]
    public void Anything_that_is_not_an_offset_means_the_classic_ports(string? said, int offset)
        => Assert.Equal(offset, LaunchPorts.ReadOffset(said));

    [Fact]
    public void A_classic_launch_has_the_same_ports_and_environment_as_before()
    {
        // Whatever the shell the launcher came from had set of an edition stays out of it.
        string[] seasonal = ["JONDO_OSATOPIA_ICONS", "JONDO_OSATOPIA_BONES", "JONDO_OSATOPIA_FRAMES", LaunchPorts.OffsetVariable];
        foreach (string name in seasonal) Environment.SetEnvironmentVariable(name, "1000");
        ProcessStartInfo start;
        try { start = Start(); }
        finally { foreach (string name in seasonal) Environment.SetEnvironmentVariable(name, null); }

        Assert.DoesNotContain(start.Environment.Keys, key => key.StartsWith("JONDO_OSATOPIA_", StringComparison.OrdinalIgnoreCase));
        Assert.False(start.Environment.ContainsKey(LaunchPorts.OffsetVariable));
        Assert.Equal("15881", start.Environment["ZAAP_PORT"]);
        Assert.Equal("15881", After(start, "--port"));
        Assert.Equal("5555", After(start, "--connectionPort"));
        if (!OperatingSystem.IsWindows()) return; // Wine adds its own
        var own = Environment.GetEnvironmentVariables().Keys.Cast<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] expected = ["ZAAP_PORT", "ZAAP_HASH", "ZAAP_GAME", "ZAAP_RELEASE", "ZAAP_INSTANCE_ID", "ZAAP_CAN_AUTH", "JONDO_EMULATOR_ROOT"];
        Assert.Empty(start.Environment.Keys.Where(key => !own.Contains(key)).Except(expected));
    }

    [Fact]
    public void An_editions_launch_tells_the_client_and_its_mods_the_editions_ports()
    {
        var start = Start(LaunchPorts.At(TemporisEditions.OffsetOf(8)));
        Assert.Equal("2000", start.Environment[LaunchPorts.OffsetVariable]);
        Assert.Equal("17881", start.Environment["ZAAP_PORT"]);
        Assert.Equal("17881", After(start, "--port"));
        Assert.Equal("7555", After(start, "--connectionPort"));
    }

    [Fact]
    public void An_editions_client_gets_the_files_prepared_for_it_and_only_those_there_are()
    {
        var start = new ProcessStartInfo();
        Assert.Throws<FileNotFoundException>(() => LauncherService.SetEditionEnvironment(start, _root, 7));
        string home = TemporisEditions.HomeOf(_root, 7);
        Directory.CreateDirectory(Path.Combine(home, "icons"));
        File.WriteAllText(Path.Combine(home, "catalogue.json"), "{}");
        LauncherService.SetEditionEnvironment(start, _root, 7);
        Assert.Equal(Path.Combine(_root, "temporis", "vii", "catalogue.json"), start.Environment["JONDO_OSATOPIA_CATALOGUE"]);
        Assert.Equal(Path.Combine(home, "icons"), start.Environment["JONDO_OSATOPIA_ICONS"]);
        Assert.False(start.Environment.ContainsKey("JONDO_OSATOPIA_BONES"));
    }

    [Fact]
    public void An_edition_is_saved_when_it_is_used_and_needs_no_relay()
    {
        var edition = LauncherPreferences.EditionServer(7);
        Assert.Equal(edition, LauncherPreferences.ValidateServer(edition));
        Assert.True(edition.RunsHere);
        Assert.False(Jondo.Unity.Launcher.Program.NeedsRelay(edition));
        // The same address without being the edition is some server behind other ports, as it always was.
        Assert.True(Jondo.Unity.Launcher.Program.NeedsRelay(edition with { Edition = 0 }));

        LauncherPreferences.UseServerProfile(edition, Preferences);
        LauncherPreferences.UseServerProfile(edition, Preferences);
        var state = LauncherPreferences.ReadSavedServers(Preferences);
        Assert.Equal(edition, state.Active);
        Assert.Equal(2, state.Servers.Count);
        Assert.True(state.Servers[0].IsLocal);
        LauncherPreferences.UseServerProfile(state.Servers[0], Preferences);
        Assert.True(LauncherPreferences.ReadSavedServers(Preferences).Active.IsLocal);
    }

    [Fact]
    public void An_edition_pointed_somewhere_else_is_a_server_like_any_other()
    {
        var edition = LauncherPreferences.EditionServer(8);
        Assert.Equal(0, LauncherPreferences.ValidateServer(edition with { Host = "nas.example" }).Edition);
        Assert.Equal(0, LauncherPreferences.ValidateServer(edition with { Ports = edition.Ports with { Chat = 9999 } }).Edition);
        Assert.Equal(0, LauncherPreferences.ValidateServer(edition with { Edition = 9 }).Edition);
    }

    [Fact]
    public void The_saved_list_of_whoever_has_no_edition_does_not_change()
    {
        LauncherPreferences.SaveServerProfile(new SavedServer { Name = "Remote", Host = "remote.example" }, Preferences);
        string saved = File.ReadAllText(Preferences);
        Assert.DoesNotContain("Edition", saved);
        Assert.DoesNotContain("RunsHere", saved);
    }

    [Theory]
    [InlineData("""{"enLinea":true}""", new int[0])]
    [InlineData("""{"ediciones":[]}""", new int[0])]
    [InlineData("""{"ediciones":[8,7,7]}""", new[] { 7, 8 })]
    [InlineData("""{"ediciones":[6,"7",7.5,99999999999]}""", new int[0])]
    [InlineData("""{"ediciones":"7"}""", new int[0])]
    [InlineData("[]", new int[0])]
    public void The_open_editions_are_read_from_the_servers_status(string status, int[] editions)
        => Assert.Equal(editions, ControlClient.EditionsIn(JsonDocument.Parse(status).RootElement));

    [Fact]
    public async Task The_status_of_a_server_brings_its_editions()
    {
        var status = await LauncherService.GetStatusAsync((verb, _) => Task.FromResult(new ControlClient.Respuesta(true, 200,
            verb == "estado" ? """{"enLinea":true,"base_":true,"servicios":true,"temporis":0,"ediciones":[7]}""" : "{}")), default);
        Assert.True(status.Online);
        Assert.Equal([7], status.Editions);
    }

    [AvaloniaFact]
    public async Task An_edition_is_offered_while_it_answers()
    {
        var local = new SavedServer { Id = "legacy", Name = "Local", IsLocal = true };
        var window = new MainWindow();
        try
        {
            window.DisplayServerProfiles(new([local], local.Id));
            var selector = window.FindControl<ComboBox>("ServerProfileSelector")!;
            string[] Names() => selector.Items.Cast<SavedServer>().Select(server => server.Name).ToArray();
            Task Pulse(int[] open, params int[] answering)
                => window.RefreshEditionsAsync(open, (season, _) => Task.FromResult(answering.Contains(season)), default);

            // Still loading: not yet.
            await Pulse([7, 8]);
            Assert.Equal(["Local"], Names());
            await Pulse([7, 8], 7);
            Assert.Equal(["Local", TemporisEditions.NameOf(7)], Names());
            Assert.Equal(local, selector.SelectedItem);

            // Looked at, it can be used but not deleted: nothing of it is saved.
            selector.SelectedItem = LauncherPreferences.EditionServer(7);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Button>("UseServerProfileButton")!.IsEnabled);
            Assert.False(window.FindControl<Button>("DeleteServerProfileButton")!.IsEnabled);
            Assert.Equal(LauncherPreferences.EditionServer(7), window.ReadServerEditor());

            await Pulse([8], 8);
            Assert.Equal(["Local", TemporisEditions.NameOf(8)], Names());
            Assert.Equal(local, selector.SelectedItem);
            await Pulse([]);
            Assert.Equal(["Local"], Names());

            // Saved, it is there once, open or not.
            var saved = LauncherPreferences.EditionServer(7) with { Name = "Mine" };
            window.DisplayServerProfiles(new([local, saved], local.Id));
            await Pulse([7], 7);
            Assert.Equal(["Local", "Mine"], Names());
        }
        finally { window.Close(); }
    }
}
