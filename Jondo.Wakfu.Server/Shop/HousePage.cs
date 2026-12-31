using System.Net.Sockets;
using System.Text;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>
/// The page that our launcher gives the client instead of those of Ankama's web where something is bought or an account is made: the client
/// opens the browser at them, and a player of ours has nothing to pay there. It is there whether the shop is on or not.
/// </summary>
internal static class HousePage
{
    /// <summary>What its address begins with; then what it is about, and the language.</summary>
    internal const string Route = "/jondo/";

    private const string Account = "account";
    private const int Longest = 8192;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    internal static async Task<bool> IsForMeAsync(Socket socket, CancellationToken stop)
    {
        byte[] first = new byte[64];
        int count = await socket.ReceiveAsync(first, SocketFlags.Peek, stop);
        return Encoding.ASCII.GetString(first, 0, count).StartsWith("GET " + Route, StringComparison.Ordinal);
    }

    internal static async Task ServeAsync(NetworkStream stream, bool shop, CancellationToken stop)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(Patience);
        byte[] asked = new byte[Longest];
        int count = 0;
        while (asked.AsSpan(0, count).IndexOf("\r\n\r\n"u8) < 0)
        {
            int more = count < asked.Length ? await stream.ReadAsync(asked.AsMemory(count), patience.Token) : 0;
            if (more == 0)
                return;
            count += more;
        }

        string[] line = Encoding.ASCII.GetString(asked, 0, count).Split(' ', 3);
        string[] about = line[1].Split('?')[0][Route.Length..].Split('/');
        string language = about.Length > 1 ? about[1].ToLowerInvariant() : "";
        byte[] page = Encoding.UTF8.GetBytes(Write(about[0] == Account, shop, language));
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n"
            + $"Content-Length: {page.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"), patience.Token);
        await stream.WriteAsync(page, patience.Token);
    }

    /// <summary>Nothing of what is asked for goes in it, only the language if it is one of the client's.</summary>
    internal static string Write(bool account, bool shop, string language)
    {
        string text = account ? Texts.AccountPage(language) : shop ? Texts.ShopPage(language) : Texts.ShopShutPage(language);
        return $"<!DOCTYPE html><html lang=\"{(language is "es" or "fr" or "pt" or "ru" ? language : "en")}\"><head><meta charset=\"utf-8\"><title>Jondo</title></head>"
            + "<body style=\"font:18px sans-serif;max-width:36em;margin:4em auto;padding:0 1em\">"
            + $"<h1>Jondo</h1><p>{text}</p></body></html>";
    }
}
