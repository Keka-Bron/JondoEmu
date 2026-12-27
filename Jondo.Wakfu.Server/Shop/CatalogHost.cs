using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Jondo.Wakfu.Server.Shop;

// A loopback-only read adapter. No forwarding, no persistent connections and no credential handling.
public sealed class CatalogHost : IDisposable
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim capacity = new(8);
    public string Address { get; }

    public CatalogHost()
    {
        listener.Start(16);
        Address = "http://" + listener.LocalEndpoint;
        _ = Accept(stop.Token);
    }

    async Task Accept(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await capacity.WaitAsync(token);
                var peer = await listener.AcceptTcpClientAsync(token);
                _ = Serve(peer, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
    }

    async Task Serve(TcpClient peer, CancellationToken token)
    {
        using (peer)
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
        try
        {
            deadline.CancelAfter(4000);
            var stream = peer.GetStream();
            byte[] data = new byte[16384];
            int end = -1, count = 0;
            while (end < 0 && count < data.Length)
            {
                int n = await stream.ReadAsync(data.AsMemory(count), deadline.Token);
                if (n == 0) return;
                count += n;
                end = data.AsSpan(0, count).IndexOf("\r\n\r\n"u8);
            }
            if (end < 0) return;
            var lines = Encoding.ASCII.GetString(data, 0, end).Split("\r\n");
            if (lines[0].Split(' ') is not ["GET" or "POST", var url, "HTTP/1.1"]) return;
            int length = 0;
            foreach (var header in lines.Skip(1))
            {
                if (header.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase)) return;
                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                    && (!int.TryParse(header[15..], out length) || length < 0 || length > 8192)) return;
            }
            end += 4;
            if (length > data.Length - end) return;
            if (count < end + length)
                await stream.ReadExactlyAsync(data.AsMemory(count, end + length - count), deadline.Token);
            var route = url.Split('?')[0].Trim('/').Split('/');
            string? reply = null;
            if (route is ["Shop", "GetAccessTokenFromAnkamaApiKey"])
                reply = "{\"token\":\"jondo-catalog-preview\"}";
            else if (route is [_, "shops", _, var resource])
            {
                using var body = length == 0 ? null : JsonDocument.Parse(data.AsMemory(end, length));
                reply = PreviewCatalog.Read(resource, body?.RootElement ?? default);
            }
            var json = Encoding.UTF8.GetBytes(reply ?? "{}");
            var status = reply == null ? "404 Not Found" : "200 OK";
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {json.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n"), deadline.Token);
            await stream.WriteAsync(json, deadline.Token);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or JsonException) { }
        finally { capacity.Release(); }
    }

    public void Dispose() { stop.Cancel(); listener.Stop(); stop.Dispose(); }
}
