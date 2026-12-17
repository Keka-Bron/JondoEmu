using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Network;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Launcher.UI.Widgets;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

public sealed class StatusPollingTests
{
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
