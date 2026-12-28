using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Network;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Launcher.UI.Widgets;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

[Collection("Launcher runtime")]
public sealed class StatusPollingTests
{
    [AvaloniaTheory]
    [InlineData(true, "Serveur : actif")]
    [InlineData(false, "Serveur : inactif")]
    [InlineData(null, "Serveur : inconnu")]
    public void Mod_status_shows_the_server_indicator_only_when_its_state_is_known(bool? active, string label)
    {
        var status = MainWindow.CreateModStatus(Language.Fr, active);
        var dot = Assert.IsType<StatusDot>(status.Children[0]);
        var text = Assert.IsType<TextBlock>(status.Children[1]);
        Assert.Equal(active.HasValue, dot.IsVisible);
        Assert.Equal(active == true, dot.Online);
        Assert.Equal(label, text.Text);
        Assert.Equal(1, Grid.GetColumn(text));
    }

    [Theory]
    [InlineData(",\"mods\":{\"heroes\":true}", true)]
    [InlineData("", false)]
    public async Task Status_preserves_mod_information_and_supports_older_servers(string extra, bool hasMods)
    {
        var status = await LauncherService.GetStatusAsync((verb, _) => Task.FromResult(
            new ControlClient.Respuesta(true, 200, verb == "estado"
                ? "{\"enLinea\":true,\"base_\":true,\"servicios\":true" + extra + "}" : "{}")),
            CancellationToken.None);
        Assert.Equal(hasMods, status.Mods != null);
        if (hasMods) Assert.True(status.Mods!["heroes"]);
    }

    [AvaloniaFact]
    public async Task Mods_navigation_shows_its_panel_and_status_updates_do_not_show_other_sections()
    {
        var window = new MainWindow();
        try
        {
            window.FindControl<Button>("SeccionMods")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.True(window.FindControl<Border>("PanelMods")!.IsVisible);
            Assert.False(window.FindControl<Border>("PanelJugar")!.IsVisible);
            Assert.False(window.FindControl<Border>("PanelNoticias")!.IsVisible);
            await window.RefreshServerStatusAsync(_ => Task.FromResult(new LauncherService.ServicesStatus
            {
                Online = true, Mods = new() { ["heroes"] = true },
            }));
            Assert.True(window.FindControl<Border>("PanelMods")!.IsVisible);
            Assert.NotEmpty(window.FindControl<TextBlock>("IntroMods")!.Text);
        }
        finally { window.Close(); }
    }

    [Theory]
    [InlineData("""{"enLinea":true}""", true)]
    [InlineData("""{"enLinea":false}""", false)]
    [InlineData("""{"enLinea":"true"}""", false)]
    [InlineData("[]", false)]
    [InlineData("<html>Proxy login</html>", false)]
    public async Task Server_availability_probes_are_anonymous_and_validate_the_api_response(string json, bool online)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        string previous = ControlClient.Token;
        ControlClient.Token = "synthetic-active-server-session";
        try
        {
            Task<bool> checking = ControlClient.ProbeAsync(new Uri($"http://127.0.0.1:{port}"), deadline.Token);
            using var connection = await listener.AcceptTcpClientAsync(deadline.Token);
            using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            Assert.Equal("POST /api/estado HTTP/1.1", await reader.ReadLineAsync(deadline.Token));
            int contentLength = 0;
            string? line;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(deadline.Token)))
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    contentLength = int.Parse(line.Split(':')[1]);
            Assert.True(contentLength > 0);
            var body = new char[contentLength];
            Assert.Equal(contentLength, await reader.ReadBlockAsync(body, deadline.Token));
            using var payload = JsonDocument.Parse(new string(body));
            Assert.Equal("", payload.RootElement.GetProperty("token").GetString());
            byte[] response = Encoding.UTF8.GetBytes(json);
            byte[] headers = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {response.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers, deadline.Token);
            await stream.WriteAsync(response, deadline.Token);
            Assert.Equal(online, await checking);
            Assert.Equal("synthetic-active-server-session", ControlClient.Token);
        }
        finally { ControlClient.Token = previous; }
    }

    [AvaloniaFact]
    public async Task Pausing_for_a_server_switch_cancels_the_old_status_and_rejects_late_results()
    {
        var window = new MainWindow();
        var response = new TaskCompletionSource<LauncherService.ServicesStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken requestToken = default;
        Task polling = window.RefreshServerStatusAsync(cancel =>
        {
            requestToken = cancel;
            return response.Task;
        });
        try
        {
            await window.PauseServerActivitiesAsync();
            Assert.True(requestToken.IsCancellationRequested);
            response.SetResult(new LauncherService.ServicesStatus { Online = true });
            await polling;
            Assert.False(window.FindControl<StatusDot>("PuntoEstado")!.Online);
        }
        finally
        {
            response.TrySetResult(new LauncherService.ServicesStatus());
            await polling;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Slow_status_requests_leave_the_dispatcher_responsive_and_do_not_overlap()
    {
        var window = new MainWindow();
        var response = new TaskCompletionSource<LauncherService.ServicesStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0;
        Task<LauncherService.ServicesStatus> Read(CancellationToken cancel)
        {
            requests++;
            return response.Task;
        }

        Task polling = window.RefreshServerStatusAsync(Read);
        try
        {
            Assert.False(polling.IsCompleted);
            bool dispatched = false;
            Dispatcher.UIThread.Post(() => dispatched = true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(dispatched);
            await window.RefreshServerStatusAsync(Read);
            Assert.Equal(1, requests);
            response.SetResult(new LauncherService.ServicesStatus());
            await polling;
            await window.RefreshServerStatusAsync(Read);
            Assert.Equal(2, requests);
        }
        finally
        {
            response.TrySetResult(new LauncherService.ServicesStatus());
            await polling;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Closing_the_window_cancels_polling_and_ignores_late_results()
    {
        var window = new MainWindow();
        window.Show();
        var response = new TaskCompletionSource<LauncherService.ServicesStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken requestToken = default;
        Task polling = window.RefreshServerStatusAsync(cancel =>
        {
            requestToken = cancel;
            return response.Task;
        });
        try
        {
            window.Close();
            Assert.True(requestToken.IsCancellationRequested);
            response.SetResult(new LauncherService.ServicesStatus { Online = true });
            await polling;
            Assert.False(window.FindControl<StatusDot>("PuntoEstado")!.Online);
            bool requestedAgain = false;
            await window.RefreshServerStatusAsync(_ =>
            {
                requestedAgain = true;
                return response.Task;
            });
            Assert.False(requestedAgain);
        }
        finally
        {
            response.TrySetResult(new LauncherService.ServicesStatus());
            await polling;
            if (window.IsVisible) window.Close();
        }
    }

    [Fact]
    public async Task Status_polling_awaits_both_requests_and_propagates_cancellation()
    {
        var activeResponse = new TaskCompletionSource<ControlClient.Respuesta>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();
        var routes = new List<string>();
        Task<ControlClient.Respuesta> Request(string route, CancellationToken stop)
        {
            routes.Add(route);
            return route == "estado"
                ? Task.FromResult(new ControlClient.Respuesta(true, 200,
                    """{"enLinea":true,"base_":true,"servicios":true}"""))
                : activeResponse.Task.WaitAsync(stop);
        }

        Task<LauncherService.ServicesStatus> polling = LauncherService.GetStatusAsync(Request, cancel.Token);
        Assert.False(polling.IsCompleted);
        Assert.Equal(new[] { "estado", "activos" }, routes);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => polling);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pending_control_requests_use_the_short_active_timeout_or_caller_cancellation(bool cancelRequest)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        // Shorter than the command timeout: "activos" must use the probe timeout instead.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        Task<ControlClient.Respuesta> request = ControlClient.PedirEnAsync($"http://127.0.0.1:{port}",
            "activos", cancel: cancel.Token);
        using var connection = await listener.AcceptTcpClientAsync(deadline.Token);
        Assert.False(request.IsCompleted);
        if (cancelRequest)
        {
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        }
        else
        {
            var response = await request;
            Assert.False(response.Llego);
            Assert.False(deadline.IsCancellationRequested);
        }
    }
}
