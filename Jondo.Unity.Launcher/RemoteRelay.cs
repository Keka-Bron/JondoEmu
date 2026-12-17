using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.Unity.Launcher.Network
{
    /// <summary>
    /// Relays the client's loopback endpoints to a server on another machine.
    ///
    /// Dofus still talks to 127.0.0.1, through JondoFix on Windows or the native Linux configuration.
    /// Up to five Windows listeners or four Linux listeners bridge those connections to the host and
    /// public ports in the preferences. Unchanged loopback endpoints need no relay. This forwarding needs
    /// neither administrator rights nor persistent netsh port-proxy rules.
    /// </summary>
    internal static class RemoteRelay
    {
        private static readonly object Gate = new object();
        private static readonly List<TcpListener> Listeners = new List<TcpListener>();
        private static CancellationTokenSource? _stop;
        private static string _host = "";
        private static PublicServerPorts? _ports;

        internal static (int LocalPort, int PublicPort)[] RoutesFor(string host, PublicServerPorts ports,
            bool includeChat)
        {
            ports.Validate();
            var routes = ports.Routes(includeChat);
            bool loopback = UI.LauncherPreferences.IsThisMachine(host)
                || (IPAddress.TryParse(host, out var address) && address.Equals(IPAddress.Loopback));
            if (!loopback) return routes;
            routes = routes.Where(r => r.LocalPort != r.PublicPort).ToArray();
            if (routes.Any(r => routes.Any(other => other.LocalPort == r.PublicPort)))
                throw new ArgumentException("Public loopback ports overlap the local relay ports.");
            return routes;
        }

        public static bool IsRunning
        {
            get { lock (Gate) return _stop != null; }
        }

        public static void Start(string host, PublicServerPorts ports)
        {
            if (string.IsNullOrWhiteSpace(host))
                throw new ArgumentException("A remote server host is required.", nameof(host));

            var routes = RoutesFor(host, ports, OperatingSystem.IsWindows());
            lock (Gate)
            {
                if (_stop != null)
                {
                    if (string.Equals(_host, host.Trim(), StringComparison.OrdinalIgnoreCase) && _ports == ports) return;
                    throw new InvalidOperationException("The remote relay is already running for another host.");
                }

                _host = host.Trim();
                _ports = ports;
                _stop = new CancellationTokenSource();
                try
                {
                    foreach (var route in routes)
                    {
                        var listener = new TcpListener(IPAddress.Loopback, route.LocalPort);
                        listener.Start();
                        Listeners.Add(listener);
                        _ = AcceptAsync(listener, _host, route.PublicPort, _stop.Token);
                    }
                }
                catch
                {
                    StopLocked();
                    throw;
                }
            }
        }

        public static void Stop()
        {
            lock (Gate) StopLocked();
        }

        private static void StopLocked()
        {
            _stop?.Cancel();
            foreach (var listener in Listeners)
            {
                try { listener.Stop(); } catch { }
            }
            Listeners.Clear();
            _stop?.Dispose();
            _stop = null;
            _host = "";
            _ports = null;
        }

        private static async Task AcceptAsync(TcpListener listener, string host, int port,
                                              CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var client = await listener.AcceptTcpClientAsync(stop);
                    _ = ForwardAsync(client, host, port, stop);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    break;
                }
                catch (ObjectDisposedException) when (stop.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"Remote relay accept on {port} failed: {ex.Message}");
                }
            }
        }

        internal static async Task ForwardAsync(TcpClient local, string host, int port,
                                               CancellationToken stop)
        {
            using (local)
            using (var remote = new TcpClient())
            {
                try
                {
                    local.NoDelay = true;
                    remote.NoDelay = true;
                    await remote.ConnectAsync(host, port, stop);

                    using NetworkStream fromClient = local.GetStream();
                    using NetworkStream fromServer = remote.GetStream();
                    Task upload = fromClient.CopyToAsync(fromServer, stop);
                    Task download = fromServer.CopyToAsync(fromClient, stop);

                    Task first = await Task.WhenAny(upload, download);
                    await first;
                    try
                    {
                        if (ReferenceEquals(first, upload)) remote.Client.Shutdown(SocketShutdown.Send);
                        else local.Client.Shutdown(SocketShutdown.Send);
                    }
                    catch { }
                    await Task.WhenAll(upload, download);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    Program.LogDebug($"Remote relay {host}:{port} failed: {ex.Message}");
                }
            }
        }
    }
}
