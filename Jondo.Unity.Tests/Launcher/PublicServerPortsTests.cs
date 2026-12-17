using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Network;
using Jondo.Unity.Launcher.UI;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

public sealed class PublicServerPortsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Missing_ports_keep_the_current_defaults(string? value)
        => Assert.Equal(ServerPorts.Game, PublicServerPorts.Parse(value, ServerPorts.Game, "game"));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("65536")]
    [InlineData("game")]
    public void Invalid_explicit_ports_are_not_silently_replaced(string value)
        => Assert.Throws<ArgumentException>(() => PublicServerPorts.Parse(value, ServerPorts.Game, "game"));

    [Fact]
    public void Public_ports_round_trip_without_changing_client_or_server_ports()
    {
        string file = Path.Combine(Path.GetTempPath(), "jondo-ports-" + Guid.NewGuid().ToString("N") + ".cfg");
        try
        {
            File.WriteAllText(file, "servidor=example.org\nidioma=fr\nserverPortGame=\n");
            Assert.Equal(PublicServerPorts.Default, LauncherPreferences.ReadPublicPorts(file));
            var ports = new PublicServerPorts { Game = 15555, GameNode = 15556, Chat = 16337, Haapi = 18888, Zaap = 25881 };
            LauncherPreferences.SaveServerConnection(false, "example.org", file, ports);
            Assert.Equal(ports, LauncherPreferences.ReadPublicPorts(file));
            Assert.Contains("idioma=fr", File.ReadAllText(file));
            Assert.Equal((false, "example.org"), LauncherPreferences.ReadServerConnection(file));
            Assert.Equal(new Uri("http://example.org:18888/"), ports.HaapiUri("example.org"));
            File.AppendAllText(file, "\nserverPortHaapi=invalid\n");
            Assert.Throws<ArgumentException>(() => LauncherPreferences.ReadPublicPorts(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Remote_routes_keep_local_endpoints_and_use_public_destinations()
    {
        var ports = new PublicServerPorts { Game = 15555, Haapi = 18888 };
        var windows = RemoteRelay.RoutesFor("example.org", ports, true);
        Assert.Contains((ClientPorts.Game, ports.Game), windows);
        Assert.Contains((ClientPorts.Haapi, ports.Haapi), windows);
        Assert.Contains((ClientPorts.Chat, ports.Chat), windows);
        Assert.DoesNotContain(RemoteRelay.RoutesFor("example.org", ports, false),
            route => route.LocalPort == ClientPorts.Chat);
        // A separate loopback IP still requires forwarding even when port numbers are identical.
        Assert.NotEmpty(RemoteRelay.RoutesFor("127.0.0.2", PublicServerPorts.Default, true));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public void Docker_on_loopback_relays_only_changed_ports(string host)
    {
        Assert.Empty(RemoteRelay.RoutesFor(host, PublicServerPorts.Default, true));
        var ports = new PublicServerPorts { Game = 15555 };
        Assert.Equal(new[] { (ClientPorts.Game, ports.Game) }, RemoteRelay.RoutesFor(host, ports, true));
        Assert.True(Jondo.Unity.Launcher.Program.NeedsRelay(false, host, ports));
        Assert.False(Jondo.Unity.Launcher.Program.NeedsRelay(true, host, ports));
    }

    [Fact]
    public void Loopback_cycles_and_duplicate_public_ports_are_rejected()
    {
        var cycle = new PublicServerPorts { Game = ClientPorts.Haapi, Haapi = ClientPorts.Game };
        Assert.Throws<ArgumentException>(() => RemoteRelay.RoutesFor("127.0.0.1", cycle, true));
        Assert.Throws<ArgumentException>(() => new PublicServerPorts { Haapi = ServerPorts.Game }.Validate());
    }

    [Fact]
    public async Task Relay_forwards_both_directions_to_the_public_destination()
    {
        using var destination = new TcpListener(IPAddress.Loopback, 0);
        using var localListener = new TcpListener(IPAddress.Loopback, 0);
        destination.Start();
        localListener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)localListener.LocalEndpoint).Port, timeout.Token);
        using var accepted = await localListener.AcceptTcpClientAsync(timeout.Token);
        var ports = new PublicServerPorts { Game = ((IPEndPoint)destination.LocalEndpoint).Port };
        var route = RemoteRelay.RoutesFor("127.0.0.1", ports, true).Single();
        Task forwarding = RemoteRelay.ForwardAsync(accepted, "127.0.0.1", route.PublicPort, timeout.Token);
        try
        {
            using var server = await destination.AcceptTcpClientAsync(timeout.Token);
            await client.GetStream().WriteAsync(new byte[] { 42 }, timeout.Token);
            byte[] received = new byte[1];
            await server.GetStream().ReadExactlyAsync(received, timeout.Token);
            Assert.Equal(42, received[0]);
            await server.GetStream().WriteAsync(new byte[] { 24 }, timeout.Token);
            await client.GetStream().ReadExactlyAsync(received, timeout.Token);
            Assert.Equal(24, received[0]);
        }
        finally
        {
            timeout.Cancel();
            await forwarding;
        }
    }
}
