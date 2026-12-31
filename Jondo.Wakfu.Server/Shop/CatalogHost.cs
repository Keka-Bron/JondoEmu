using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Jondo.Wakfu.Server.Shop;

// Loopback only when it listens by itself; the server of the game hands over what is asked for at its own address. The optional exchange accepts local shop tickets, never upstream credentials.
public sealed class CatalogHost : IDisposable
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim capacity = new(8);
    public string Address { get; }

    private readonly Func<ShopRequest, Task<ShopReply?>>? relay;
    // GetRate is public in the game client. Only use this key for that read-only query.
    private volatile string rateSession = "";
    private readonly Checkout checkout;
    private readonly Func<string, byte[]?>? artwork;
    private readonly Func<int, string, string>? names;
    private readonly Func<string, string?>? speaks;
    private readonly ConcurrentDictionary<IPAddress, string> lastKeys = new();

    // The client names itself the address it has asked at, and the pictures are to be asked for there too.
    private static bool IsAddress(string host) => host.Length is > 0 and < 256 && host.All(each => char.IsAsciiLetterOrDigit(each) || each is '.' or '-' or ':' or '[' or ']');

    /// <param name="speaks">The language of the client that a key was given to; null when it is nobody's.</param>
    public CatalogHost(Func<ShopRequest, Task<ShopReply?>>? exchange = null, Func<string, byte[]?>? artwork = null, bool listens = true, Func<int, string, string>? names = null,
        Func<string, string?>? speaks = null)
    {
        this.names = names;
        this.speaks = speaks;
        this.artwork = artwork;
        relay = exchange;
        checkout = new(exchange);
        if (!listens)
        {
            Address = "";
            return;
        }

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
                _ = ServeAsync(peer, token, taken: true);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
    }

    /// <param name="taken">Whether it already has one of the places there are.</param>
    internal async Task ServeAsync(TcpClient peer, CancellationToken token, bool taken = false)
    {
        if (!taken)
            await capacity.WaitAsync(token);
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
            string key = "", host = "";
            int length = 0;
            foreach (var header in lines.Skip(1))
            {
                if (header.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase)) return;
                if (header.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) host = header[5..].Trim();
                if (header.StartsWith("APIKEY:", StringComparison.OrdinalIgnoreCase)) key = header[7..].Trim();
                if (header.StartsWith("Authorization: Bearer ", StringComparison.OrdinalIgnoreCase)) key = header[22..].Trim();
                if (header.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase)) return;
                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                    && (!int.TryParse(header[15..], out length) || length < 0 || length > 8192)) return;
            }
            end += 4;
            if (length > data.Length - end) return;
            if (count < end + length)
                await stream.ReadExactlyAsync(data.AsMemory(count, end + length - count), deadline.Token);
            var route = url.Split('?')[0].Trim('/').Split('/');
            if (route is ["json", "Ankama", "v5", .. var rest]) route = rest;   // where our launcher sends what is asked of the account
            string? art = artwork == null ? null : Address.Length > 0 ? Address : IsAddress(host) ? "http://" + host : null;
            byte[]? png = route is ["pts", "art", var file] ? artwork?.Invoke(file) : null;
            string? reply = null;
            // The shop of the client knows no Russian and asks in English for it. Its categories are asked for without a key, so
            // they are given in the language of whoever came last with one from the same machine.
            string? asked = route is [var tongue, "shops", ..] ? tongue : null;
            string? speaker = null;
            if (peer.Client.RemoteEndPoint is IPEndPoint { Address: var machine })
                if (!ShopRequest.ValidKey(key)) lastKeys.TryGetValue(machine, out speaker);
                else if (speaks?.Invoke(key) is not null) lastKeys[machine] = speaker = key;
            if ("en".Equals(asked, StringComparison.OrdinalIgnoreCase) && speaker is not null && speaks?.Invoke(speaker) == "ru") asked = "ru";
            ShopWords words = ShopWords.For(asked, names);
            if (ShopRequest.ValidKey(key)) rateSession = key;
            if (route is ["OgrineToken", "GetRate"] && key.Length == 0) key = rateSession;
            bool stone = route is ["OgrineToken", _];
            if (stone && relay != null && ShopRequest.ValidKey(key))
            {
                bool update = route[1] is "Sell" or "Cancel";
                if (update != lines[0].StartsWith("POST ", StringComparison.Ordinal)) return;
                var args = System.Web.HttpUtility.ParseQueryString(update ? Encoding.UTF8.GetString(data, end, length) : url.Split('?').ElementAtOrDefault(1) ?? "");
                long Number(string name, long fallback = 0) => long.TryParse(args[name], out long n) ? n : fallback;
                var query = new StoneQuery(route[1], Number("token_id"), Number("price"), args["status"] == "ON_SALE",
                    (int)Math.Clamp(Number("page", 1), 1, 10000), (int)Math.Clamp(Number("results_per_page", 20), 1, 100));
                var response = await relay(new(key, Stone: query));
                bool ok = response?.Success == true;
                var bytes = Encoding.UTF8.GetBytes(ok ? response!.Payload ?? "" : "{}");
                string code = !ok ? "403 Forbidden" : update ? "204 No Content" : "200 OK";
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code}\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n"), deadline.Token);
                if (bytes.Length != 0) await stream.WriteAsync(bytes, deadline.Token);
                return;
            }
            using var body = length == 0 ? null : JsonDocument.Parse(data.AsMemory(end, length));
            var request = body?.RootElement ?? default;
            if (route is ["Shop", "GetAccessTokenFromAnkamaApiKey"])
                reply = JsonSerializer.Serialize(new { token = ShopRequest.ValidKey(key) ? key : "jondo-catalog-preview" });
            else if (route is [_, "shops", _, var resource])
            {
                bool optional = (resource == "catalog-pages:get" || resource.StartsWith("articles", StringComparison.Ordinal)) &&
                    (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("category_id", out var category) || category.ToString() is "" or "3") &&
                    ShopRequest.ValidKey(key) && relay != null &&
                    await relay(new(key)) is { Success: true, Payload: PreviewCatalog.SeedKey };
                reply = PreviewCatalog.Read(resource, request, art, optional, resource == "promoteGroup" && artwork?.Invoke(PreviewCatalog.Banner) != null, words);
            }
            if (reply == null && (lines[0].StartsWith("POST ", StringComparison.Ordinal) || route is ["Money", "OgrinsAmount"]))
                reply = await checkout.Handle(key, route, request, art, words);
            var json = png ?? Encoding.UTF8.GetBytes(reply ?? "{}");
            var status = reply == null && png == null ? "404 Not Found" : "200 OK";
            string mime = png == null ? "application/json" : "image/x-tga";
            // The client includes two parent segments in the Windows cache filename.
            // Art paths must keep the host:port out of that name.
            var tag = png == null ? "" : $"ETag: \"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(png))}\"\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n{tag}Content-Type: {mime}\r\nContent-Length: {json.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n"), deadline.Token);
            await stream.WriteAsync(json, deadline.Token);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or HttpRequestException) { }
        finally { capacity.Release(); }
    }

    public void Dispose() { stop.Cancel(); listener.Stop(); stop.Dispose(); }
}
