using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Web;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The page of the web where the client reads whose day it is in the Almanax. Its quest of each day has no other name nor words than those, so
/// without the page the player sees the bare key of the text. It is asked for at the very address of the game, in plain HTTP.
/// </summary>
/// <remarks>
/// Who the Meridia of each day is and what is told of it is only in Ankama's web, not in the client. What we answer is what the client itself
/// calls the Almanax and what its guide says of it, in the language that is asked for.
/// </remarks>
/// <param name="translations">Where the languages that the client does not bring are written, as for the names of the items.</param>
public sealed class AlmanaxPage(string clientFolder, string? translations = null)
{
    private const string Name = "content.61.81", Words = "tutorial.questAlmanax.description", Route = "/Almanax/GetEvent";
    private const int Longest = 4096;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    private readonly ConcurrentDictionary<string, (string Name, string Words)> _texts = new();

    /// <summary>Whether what begins to come is a page being asked for; a message of the game begins with its length, which is never so big.</summary>
    internal static async Task<bool> IsAskedAsync(Socket socket, CancellationToken stop)
    {
        byte[] first = new byte[4];
        return await socket.ReceiveAsync(first, SocketFlags.Peek, stop) == first.Length && (first.AsSpan().SequenceEqual("GET "u8) || first.AsSpan().SequenceEqual("POST"u8));
    }

    /// <summary>Whether it is this page that is being asked for, and not one of the shop.</summary>
    internal static async Task<bool> IsForMeAsync(Socket socket, CancellationToken stop)
    {
        byte[] first = new byte[256];
        int count = await socket.ReceiveAsync(first, SocketFlags.Peek, stop);
        return Encoding.ASCII.GetString(first, 0, count).Split('?')[0].EndsWith(Route, StringComparison.Ordinal);
    }

    /// <summary>Answers the one thing that is asked for and no more; whatever else is not found.</summary>
    internal async Task ServeAsync(NetworkStream stream, CancellationToken stop)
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

        string? page = Encoding.ASCII.GetString(asked, 0, count).Split(' ') is ["GET", var url, ..] ? Read(url) : null;
        byte[] body = Encoding.UTF8.GetBytes(page ?? "{}");
        string head = $"HTTP/1.1 {(page is null ? "404 Not Found" : "200 OK")}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), patience.Token);
        await stream.WriteAsync(body, patience.Token);
    }

    /// <summary>The answer for an address, or null when it is not that of a day.</summary>
    internal string? Read(string url)
    {
        string[] parts = url.Split('?', 2);
        if (parts.Length != 2 || !parts[0].EndsWith(Route, StringComparison.Ordinal))
            return null;
        var asked = HttpUtility.ParseQueryString(parts[1]);
        // The client writes the hour too: 2026-12-30 05:29:11,170.
        if (!DateOnly.TryParseExact(asked["date"]?.Split(' ', 'T')[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day))
            return null;
        (string name, string words) = _texts.GetOrAdd(asked["lang"] is "fr" or "es" or "pt" or "ru" ? asked["lang"]! : "en", TextsIn);
        return JsonSerializer.Serialize(new
        {
            @event = new { id = day.DayOfYear, date = $"{day:yyyy-MM-dd}T00:00:00+00:00", name, boss_name = name, boss_text = words },
            month = new { id = day.Month, month = day.Month },
        });
    }

    private (string, string) TextsIn(string language)
    {
        string name = "Almanax", words = "";
        string file = Path.Combine(clientFolder, "contents", "i18n", $"i18n_{language}.jar");
        if (!File.Exists(file))
        {
            if (language == "en")
                return (name, words);
            (name, words) = TextsIn("en");
            if (translations is not null && Path.Combine(translations, language, "wakfu") is var ours && Directory.Exists(ours))
                foreach (string line in Directory.EnumerateFiles(ours, "*.tsv").SelectMany(File.ReadLines))
                    if (line.StartsWith(Name + "\t", StringComparison.Ordinal))
                        name = line[(Name.Length + 1)..];
                    else if (line.StartsWith(Words + "\t", StringComparison.Ordinal))
                        words = line[(Words.Length + 1)..].Replace("\\n", "\n");
            return (name, words);
        }

        using ZipArchive archive = ZipFile.OpenRead(file);
        using var reader = new StreamReader(archive.GetEntry($"texts_{language}.properties")!.Open());
        while (reader.ReadLine() is { } line)
            if (line.StartsWith(Name + "=", StringComparison.Ordinal))
                name = line[(Name.Length + 1)..];
            else if (line.StartsWith(Words + "=", StringComparison.Ordinal))
                words = line[(Words.Length + 1)..].Replace("\\n", "\n");
        return (name, words);
    }
}
