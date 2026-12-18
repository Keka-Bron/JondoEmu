using System;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.Unity.Launcher.Network;

internal static partial class RemoteRelay
{
    internal static async Task ForwardHttpAsync(TcpClient local, Uri api, CancellationToken stop,
        SslClientAuthenticationOptions? tlsOptions = null)
    {
        using (local)
        using (var remote = new TcpClient())
        {
            try
            {
                local.NoDelay = true;
                remote.NoDelay = true;
                await remote.ConnectAsync(api.IdnHost, api.Port, stop);
                using NetworkStream fromClient = local.GetStream();
                using NetworkStream network = remote.GetStream();
                using SslStream? tls = api.Scheme == Uri.UriSchemeHttps ? new SslStream(network, leaveInnerStreamOpen: true) : null;
                if (tls != null)
                {
                    tlsOptions ??= new SslClientAuthenticationOptions();
                    tlsOptions.TargetHost = api.IdnHost;
                    await tls.AuthenticateAsClientAsync(tlsOptions, stop);
                }
                Stream upstream = tls ?? (Stream)network;
                await ForwardHttpHeadersAsync(fromClient, upstream, api, stop);
                using var transfer = CancellationTokenSource.CreateLinkedTokenSource(stop);
                Task upload = fromClient.CopyToAsync(upstream, transfer.Token);
                Task download = upstream.CopyToAsync(fromClient, transfer.Token);
                try
                {
                    Task first = await Task.WhenAny(upload, download);
                    await first;
                    if (ReferenceEquals(first, upload))
                    {
                        if (tls != null) await tls.ShutdownAsync();
                        else remote.Client.Shutdown(SocketShutdown.Send);
                        await download;
                    }
                }
                finally
                {
                    transfer.Cancel();
                    try { await Task.WhenAll(upload, download); }
                    catch (OperationCanceledException) when (transfer.IsCancellationRequested) { }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Program.LogDebug($"HTTP relay to {api.GetLeftPart(UriPartial.Authority)} failed: {ex.Message}");
            }
        }
    }

    private static async Task ForwardHttpHeadersAsync(Stream source, Stream destination, Uri api, CancellationToken stop)
    {
        const int maxHeaderBytes = 32 * 1024;
        using var pending = new MemoryStream();
        byte[] buffer = new byte[4096];
        while (true)
        {
            int read = await source.ReadAsync(buffer, stop);
            if (read == 0) throw new EndOfStreamException("The client closed before sending its HTTP headers.");
            pending.Write(buffer, 0, read);
            int length = checked((int)pending.Length);
            int end = pending.GetBuffer().AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if ((end < 0 && length >= maxHeaderBytes) || end > maxHeaderBytes)
                throw new InvalidDataException("The client's HTTP headers are too large.");
            if (end < 0) continue;

            var lines = Encoding.Latin1.GetString(pending.GetBuffer(), 0, end).Split("\r\n");
            if (!lines[0].EndsWith(" HTTP/1.1", StringComparison.Ordinal)
                && !lines[0].EndsWith(" HTTP/1.0", StringComparison.Ordinal))
                throw new InvalidDataException("The local API endpoint expects HTTP/1.x requests.");
            bool upgrade = lines.Skip(1).Any(line => line.StartsWith("Upgrade:", StringComparison.OrdinalIgnoreCase));
            var headers = lines.Where((line, index) => index == 0
                || (!line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)
                    && !line.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)
                    && !line.StartsWith("Proxy-Connection:", StringComparison.OrdinalIgnoreCase)));
            // A new connection rewrites Host again; upgrades remain a bidirectional tunnel.
            string authority = new UriBuilder(api.Scheme, api.IdnHost, api.Port).Uri.Authority;
            string rewritten = string.Join("\r\n", headers) + "\r\nHost: " + authority
                + "\r\nConnection: " + (upgrade ? "Upgrade" : "close") + "\r\n\r\n";
            await destination.WriteAsync(Encoding.Latin1.GetBytes(rewritten), stop);
            await destination.WriteAsync(pending.GetBuffer().AsMemory(end + 4, length - end - 4), stop);
            return;
        }
    }
}
